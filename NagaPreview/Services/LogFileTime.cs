namespace NagaPreview.Services;

// When an EVE log was started. EVE puts the start time (UTC) in every log's file name
// ("20261218_174500_123456789.txt", "Local_20261218_174500_123456789.txt"). On Linux the file system
// often can't report a real creation time and .NET falls back to the last write time, so an old chat log
// would look brand new and its history would be replayed as fresh intel. The earlier of the name's time
// and the file system's creation time is used. On Windows the two agree, so nothing changes there.
// The name only has whole seconds, so it is read as the end of that second: a log started in the same second as
// Naga Preview still counts as new and is read from its first line.
public static class LogFileTime
{
    public static DateTime Created(ReadOnlySpan<char> fileName, DateTime fileSystemCreatedUtc)
    {
        var fromName = FromName(fileName)?.AddSeconds(1);
        return fromName is { } t && t < fileSystemCreatedUtc ? t : fileSystemCreatedUtc;
    }

    // The last "yyyyMMdd_HHmmss" in the name, as UTC; null when there is none or it isn't a real date.
    public static DateTime? FromName(ReadOnlySpan<char> fileName)
    {
        for (int i = fileName.Length - 15; i >= 0; i--)
        {
            var s = fileName.Slice(i, 15);
            if (s[8] != '_' || !AllDigits(s[..8]) || !AllDigits(s[9..])) continue;
            if (i > 0 && char.IsAsciiDigit(fileName[i - 1])) continue;
            int year = Num(s[..4]), month = Num(s[4..6]), day = Num(s[6..8]);
            int hour = Num(s[9..11]), minute = Num(s[11..13]), second = Num(s[13..15]);
            if (year < 2003 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) ||
                hour > 23 || minute > 59 || second > 59) continue;
            return new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc);
        }
        return null;
    }

    private static bool AllDigits(ReadOnlySpan<char> s)
    {
        foreach (var c in s) if (!char.IsAsciiDigit(c)) return false;
        return true;
    }

    private static int Num(ReadOnlySpan<char> s)
    {
        int n = 0;
        foreach (var c in s) n = n * 10 + (c - '0');
        return n;
    }
}
