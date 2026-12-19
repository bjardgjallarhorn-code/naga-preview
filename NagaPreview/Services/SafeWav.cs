using System.Buffers.Binary;
using System.IO;
namespace NagaPreview.Services;

// v0.14.2: custom alert sounds. A WAV the user picks is never handed to Windows as it is. This reads it with strict
// bounds checks and writes a new, plain WAV (16-bit PCM, mono or stereo, no extra chunks, at most a few seconds),
// so Windows' audio decoders only ever see a file Naga Preview made itself. Managed code only, no UI.
//
// Accepted input: RIFF/WAVE with a "fmt " chunk of PCM (8, 16, 24 or 32 bit) or 32-bit float audio, 1 or 2 channels,
// 8,000-96,000 Hz, also in the WAVE_FORMAT_EXTENSIBLE wrapper. Anything else (MP3-in-WAV, ADPCM, surround, odd
// sizes, truncated or self-contradicting headers) is refused with a readable message.
public static class SafeWav
{
    public const int MaxInputBytes = 20 * 1024 * 1024;
    public const int MinRate = 8000, MaxRate = 96000;

    public readonly record struct Info(int Channels, int SampleRate, int SourceBits, bool SourceFloat, TimeSpan SourceLength, bool Trimmed);

    private static InvalidDataException Bad(string why) => new(why);

    // Returns the clean WAV. Throws InvalidDataException when the file is not an audio file this can handle.
    public static byte[] Sanitize(byte[] input, TimeSpan maxLength, out Info info)
    {
        if (maxLength <= TimeSpan.Zero || maxLength > TimeSpan.FromSeconds(60)) throw new ArgumentOutOfRangeException(nameof(maxLength));
        if (input.Length < 44) throw Bad("it is too small to be a WAV file.");
        if (input.Length > MaxInputBytes) throw Bad("it is larger than 20 MB. Pick a short sound clip.");
        if (!Is(input, 0, "RIFF") || !Is(input, 8, "WAVE")) throw Bad("it is not a WAV file (no RIFF/WAVE header).");

        bool haveFmt = false;
        int format = 0, channels = 0, rate = 0, bits = 0, blockAlign = 0;
        long dataStart = -1, dataLen = 0;
        long pos = 12;
        while (pos + 8 <= input.Length)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan((int)pos + 4));
            long body = pos + 8;
            long avail = input.Length - body;
            if (Is(input, (int)pos, "fmt "))
            {
                if (haveFmt) throw Bad("it has two format chunks.");
                if (size < 16 || size > avail) throw Bad("its format chunk is damaged.");
                var f = input.AsSpan((int)body, (int)size);
                format = BinaryPrimitives.ReadUInt16LittleEndian(f);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(f[2..]);
                rate = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(f[4..]), int.MaxValue);
                blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(f[12..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(f[14..]);
                if (format == 0xFFFE)   // WAVE_FORMAT_EXTENSIBLE: the real format is the first part of the sub-format GUID
                {
                    if (size < 40 || BinaryPrimitives.ReadUInt16LittleEndian(f[16..]) < 22) throw Bad("its extended format chunk is damaged.");
                    var guid = f.Slice(24, 16);
                    ReadOnlySpan<byte> tail = new byte[] { 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71 };
                    if (!guid[4..].SequenceEqual(tail)) throw Bad("it uses a special audio format.");
                    format = (int)BinaryPrimitives.ReadUInt32LittleEndian(guid);
                }
                haveFmt = true;
            }
            else if (Is(input, (int)pos, "data"))
            {
                if (!haveFmt) throw Bad("its audio comes before its format chunk.");
                dataStart = body;
                dataLen = size == uint.MaxValue ? avail : Math.Min(size, avail);   // streaming writers leave the size open
                break;
            }
            else
            {
                if (size > avail) throw Bad("it has a chunk that runs past the end of the file.");
                pos = Math.Min(input.Length, body + size + (size & 1));
                continue;
            }
            pos = Math.Min(input.Length, body + size + (size & 1));
        }
        if (!haveFmt) throw Bad("it has no format chunk.");
        if (dataStart < 0) throw Bad("it has no audio data.");

        bool isFloat = format == 3;
        if (format != 1 && format != 3) throw Bad("it is compressed audio inside a WAV (only plain PCM or float WAV files are accepted). Convert it to a normal 16-bit WAV.");
        if (channels is < 1 or > 2) throw Bad("it must be mono or stereo.");
        if (rate < MinRate || rate > MaxRate) throw Bad($"its sample rate ({rate} Hz) must be between {MinRate} and {MaxRate} Hz.");
        if (isFloat ? bits != 32 : bits is not (8 or 16 or 24 or 32)) throw Bad($"its sample size ({bits} bits) is not supported.");
        if (blockAlign != channels * bits / 8) throw Bad("its format chunk contradicts itself.");

        long frames = dataLen / blockAlign;
        if (frames == 0) throw Bad("it contains no audio.");
        var sourceLength = TimeSpan.FromSeconds((double)frames / rate);
        long maxFrames = (long)(maxLength.TotalSeconds * rate);
        bool trimmed = frames > maxFrames;
        if (trimmed) frames = maxFrames;

        long outBytes = frames * channels * 2;       // at most 60 s x 96,000 Hz x 2 channels x 2 bytes = 23 MB, normally under 3 MB
        var output = new byte[44 + outBytes];
        WriteHeader(output, channels, rate, outBytes);
        var src = input.AsSpan((int)dataStart);
        var dst = output.AsSpan(44);
        long samples = frames * channels;
        int bytesPer = bits / 8;
        for (long i = 0; i < samples; i++)
        {
            var s = src.Slice((int)(i * bytesPer), bytesPer);
            short v;
            if (isFloat)
            {
                float f = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s));
                v = float.IsNaN(f) ? (short)0 : (short)Math.Round(Math.Clamp(f, -1f, 1f) * 32767f);
            }
            else v = bits switch
            {
                8 => (short)((s[0] - 128) << 8),
                16 => BinaryPrimitives.ReadInt16LittleEndian(s),
                24 => BinaryPrimitives.ReadInt16LittleEndian(s[1..]),
                _ => BinaryPrimitives.ReadInt16LittleEndian(s[2..])
            };
            BinaryPrimitives.WriteInt16LittleEndian(dst[(int)(i * 2)..], v);
        }
        info = new Info(channels, rate, bits, isFloat, sourceLength, trimmed);
        return output;
    }

    private static void WriteHeader(byte[] o, int channels, int rate, long dataBytes)
    {
        var h = o.AsSpan();
        "RIFF"u8.CopyTo(h);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], (uint)(36 + dataBytes));
        "WAVEfmt "u8.CopyTo(h[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(h[20..], 1);                       // PCM
        BinaryPrimitives.WriteUInt16LittleEndian(h[22..], (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..], (uint)rate);
        BinaryPrimitives.WriteUInt32LittleEndian(h[28..], (uint)(rate * channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(h[32..], (ushort)(channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(h[34..], 16);
        "data"u8.CopyTo(h[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[40..], (uint)dataBytes);
    }

    private static bool Is(byte[] b, int at, string tag) =>
        at + 4 <= b.Length && b[at] == tag[0] && b[at + 1] == tag[1] && b[at + 2] == tag[2] && b[at + 3] == tag[3];
}
