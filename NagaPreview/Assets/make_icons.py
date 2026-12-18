# Builds Naga Preview's icons from the logo artwork: rounded tiles at every size, a Windows .ico, Linux PNGs.
import struct, io, sys, os
from PIL import Image, ImageDraw, ImageFilter
src, out = sys.argv[1], sys.argv[2]
os.makedirs(out, exist_ok=True)
art = Image.open(src).convert('RGB')
cx, cy = 1023, 1029                      # centre of the emblem in the 2048 artwork

def tile(size, side):
    """Square crop of the artwork (side px around the emblem), scaled to size, with rounded transparent corners."""
    box = (cx - side // 2, cy - side // 2, cx + side // 2, cy + side // 2)
    big = art.crop(box).resize((1024, 1024), Image.LANCZOS).convert('RGBA')
    r = int(1024 * 0.19)
    mask = Image.new('L', (4096, 4096), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, 4095, 4095), radius=r * 4, fill=255)
    big.putalpha(mask.resize((1024, 1024), Image.LANCZOS))
    img = big.resize((size, size), Image.LANCZOS)
    if size <= 48:                        # small sizes: crisper edges
        rgb = img.convert('RGB').filter(ImageFilter.UnsharpMask(radius=0.6, percent=60, threshold=2))
        rgb.putalpha(img.getchannel('A'))
        img = rgb
    return img

def side_for(size):
    return 1520 if size <= 32 else 1600 if size <= 64 else 1660

sizes_ico = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
entries = []
for s in sizes_ico:
    img = tile(s, side_for(s))
    buf = io.BytesIO(); img.save(buf, 'PNG'); entries.append((s, buf.getvalue()))
    img.save(os.path.join(out, f'naga-{s}.png'))
# ICO with PNG-compressed entries (Windows Vista and later)
with open(os.path.join(out, 'naga.ico'), 'wb') as f:
    f.write(struct.pack('<HHH', 0, 1, len(entries)))
    offset = 6 + 16 * len(entries)
    for s, data in entries:
        f.write(struct.pack('<BBBBHHII', s if s < 256 else 0, s if s < 256 else 0, 0, 0, 1, 32, len(data), offset))
        offset += len(data)
    for _, data in entries: f.write(data)
for s in [22, 512, 1024]:
    tile(s, side_for(s)).save(os.path.join(out, f'naga-{s}.png'))
print('ok', sorted(os.listdir(out)))
