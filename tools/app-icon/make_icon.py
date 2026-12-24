"""Draws the DevOpsDeck app icon (a "D" in three layers) and writes the PNG, ICO and ICNS files.

    python tools/app-icon/make_icon.py
    python tools/app-icon/make_icon.py --preview [--before old.ico]   also writes docs/design/app-icon-sizes.png

Needs Pillow (`pip install pillow`).

One shape, a "D" cut into three layers, drawn from two tables:

- 64 px and up: LARGE, the geometry of tools/app-icon/AppIcon.svg on a 16-unit grid.
- 48 px and below: SMALL, one row per size in that frame's own pixels. Every straight edge, and every gap between two
  layers, sits on whole pixels, so only the curves have in-between pixels.

The ICNS (macOS) has the same drawings. From 128 points up, the square leaves the margin of the macOS icon grid around it,
so that it is no larger than its neighbours in the Dock; the smaller frames fill their pixels, as on Windows.

Each frame is drawn supersampled and reduced with a box filter.
"""
import argparse
import io
import struct
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT / "src" / "DevOpsDeck.App" / "Assets"
HERE = Path(__file__).resolve().parent
PREVIEW = ROOT / "docs" / "design" / "app-icon-sizes.png"
ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]

TILE = (0x7E, 0xD0, 0xE0, 255)  # Accent (dark theme)
INK = (0x07, 0x1B, 0x23, 255)   # Text.OnAccent (dark theme)

# radius: the square's corners. left/top/right/bottom: the D's outer edges. bowl: the radius of its two right corners.
# gaps: (from, to) of the two gaps that cut it into layers, top to bottom.
# The large drawing, in units of a 16-unit square (same numbers as AppIcon.svg).
LARGE = {"radius": 3.5, "left": 3, "top": 2, "right": 13, "bottom": 14, "bowl": 6, "gaps": ((5, 6), (10, 11))}

# The small frames, in pixels of the frame.
SMALL = {
    16: {"radius": 3, "left": 3, "top": 2, "right": 13, "bottom": 14, "bowl": 6, "gaps": ((5, 6), (10, 11))},
    20: {"radius": 4, "left": 4, "top": 3, "right": 16, "bottom": 17, "bowl": 7, "gaps": ((7, 8), (12, 13))},
    24: {"radius": 5, "left": 5, "top": 3, "right": 20, "bottom": 21, "bowl": 9, "gaps": ((8, 9), (15, 16))},
    32: {"radius": 7, "left": 6, "top": 4, "right": 26, "bottom": 28, "bowl": 12, "gaps": ((10, 12), (20, 22))},
    40: {"radius": 9, "left": 8, "top": 5, "right": 33, "bottom": 35, "bowl": 15, "gaps": ((13, 15), (25, 27))},
    48: {"radius": 10, "left": 9, "top": 6, "right": 39, "bottom": 42, "bowl": 18, "gaps": ((15, 18), (30, 33))},
}
# The ICNS entries that hold a PNG: (type, pixels, whether it has the macOS grid's margin). The types named @2x are the
# Retina form of half their pixels.
ICNS_ENTRIES = [
    (b"icp4", 16, False),   # 16
    (b"ic11", 32, False),   # 16 @2x
    (b"icp5", 32, False),   # 32
    (b"ic12", 64, False),   # 32 @2x
    (b"ic07", 128, True),   # 128
    (b"ic13", 256, True),   # 128 @2x
    (b"ic08", 256, True),   # 256
    (b"ic14", 512, True),   # 256 @2x
    (b"ic09", 512, True),   # 512
    (b"ic10", 1024, True),  # 512 @2x
]
MAC_GRID = 824 / 1024  # the share of the canvas the square takes in Apple's icon grid
SS = 16  # drawn at SS times the frame


def render(size: int) -> Image.Image:
    p, units = (SMALL[size], size) if size in SMALL else (LARGE, 16)
    big = size * SS
    k = big / units

    def box(x0, y0, x1, y1):  # edges to the supersampled, inclusive box
        return (x0 * k, y0 * k, x1 * k - 1, y1 * k - 1)

    mark = Image.new("L", (big, big), 0)
    d = ImageDraw.Draw(mark)
    d.rounded_rectangle(box(p["left"], p["top"], p["right"], p["bottom"]), radius=p["bowl"] * k, fill=255,
                        corners=(False, True, True, False))
    for start, end in p["gaps"]:
        d.rectangle(box(p["left"], start, p["right"], end), fill=0)

    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    ImageDraw.Draw(img).rounded_rectangle(box(0, 0, units, units), radius=p["radius"] * k, fill=TILE)
    img.paste(INK, (0, 0), mark)
    return img.resize((size, size), Image.BOX)


def write_ico(path: Path, images: dict[int, Image.Image]) -> None:
    """An ICO with one 32-bit frame per size: BGRA with an AND mask up to 48 px, PNG from 64 px (smaller file)."""
    blobs = []
    for size, im in sorted(images.items()):
        if size >= 64:
            buf = io.BytesIO()
            im.save(buf, "PNG")
            blobs.append((size, buf.getvalue()))
            continue
        rgba = im.convert("RGBA")
        xor = b"".join(rgba.crop((0, y, size, y + 1)).tobytes("raw", "BGRA") for y in range(size - 1, -1, -1))
        mask_stride = ((size + 31) // 32) * 4
        alpha = rgba.getchannel("A")
        mask = bytearray()
        for y in range(size - 1, -1, -1):
            row = bytearray(mask_stride)
            for x in range(size):
                if alpha.getpixel((x, y)) == 0:
                    row[x // 8] |= 0x80 >> (x % 8)
            mask += row
        header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, len(xor) + len(mask), 0, 0, 0, 0)
        blobs.append((size, header + xor + bytes(mask)))
    out = struct.pack("<HHH", 0, 1, len(blobs))
    offset = 6 + 16 * len(blobs)
    for size, data in blobs:
        dim = 0 if size >= 256 else size
        out += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    path.write_bytes(out + b"".join(data for _, data in blobs))


def render_mac(size: int, margin: bool) -> Image.Image:
    if not margin:
        return render(size)
    art = round(size * MAC_GRID)
    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    offset = (size - art) // 2
    canvas.paste(render(art), (offset, offset))
    return canvas


def write_icns(path: Path) -> None:
    """An ICNS: "icns", the file's length, then per entry its type, its length and a PNG. Lengths are big-endian and count
    their own 8 bytes of header. Written here so that it needs neither a Mac nor its iconutil."""
    frames: dict[tuple[int, bool], bytes] = {}
    body = b""
    for kind, size, margin in ICNS_ENTRIES:
        if (size, margin) not in frames:
            buf = io.BytesIO()
            render_mac(size, margin).save(buf, "PNG")
            frames[size, margin] = buf.getvalue()
        data = frames[size, margin]
        body += kind + struct.pack(">I", len(data) + 8) + data
    path.write_bytes(b"icns" + struct.pack(">I", len(body) + 8) + body)


def ico_frames(path: Path) -> dict[int, Image.Image]:
    ico = Image.open(path)
    return {w: ico.ico.getimage((w, h)).convert("RGBA") for w, h in sorted(ico.info["sizes"])}


def write_preview(path: Path, new: dict[int, Image.Image], before: dict[int, Image.Image] | None) -> None:
    """Each frame at its true size and enlarged 8x with nearest neighbour, on a dark and a light title bar."""
    from PIL import ImageFont
    zoom, gap, label_h = 8, 24, 28
    sizes = [16, 20, 24, 32, 40, 48]
    bars = [("dark title bar #1B1D23", (0x1B, 0x1D, 0x23), (0xD0, 0xD0, 0xD0)),
            ("light title bar #F3F3F3", (0xF3, 0xF3, 0xF3), (0x40, 0x40, 0x40))]
    rows = ([("before", before)] if before else []) + [("after", new)]
    width = gap + sum(s * zoom + gap for s in sizes) + 200
    band_h = label_h + 48 + 12 + 48 * zoom + gap
    sheet = Image.new("RGB", (width, band_h * len(rows) * len(bars)))
    font = ImageFont.load_default(size=16)
    y = 0
    for bar_name, bg, fg in bars:
        for row_name, frames in rows:
            d = ImageDraw.Draw(sheet)
            d.rectangle((0, y, width, y + band_h), fill=bg)
            d.text((gap, y + 6), f"{row_name}, {bar_name}", fill=fg, font=font)
            x = gap
            for s in sizes:
                im = frames[s]
                d.text((x, y + label_h), f"{s}", fill=fg, font=font)
                sheet.paste(im, (x + 30, y + label_h + 2), im)
                big = im.resize((s * zoom, s * zoom), Image.NEAREST)
                sheet.paste(big, (x, y + label_h + 60), big)
                x += s * zoom + gap
            # the 16 px frame next to a title, as in the window's title bar
            im = frames[16]
            sheet.paste(im, (x, y + label_h + 60), im)
            d.text((x + 24, y + label_h + 58), "DevOpsDeck", fill=fg, font=font)
            y += band_h
    path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(path)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--preview", action="store_true", help=f"also write {PREVIEW.relative_to(ROOT)}")
    parser.add_argument("--before", type=Path, help="with --preview: an older AppIcon.ico to show above the new one")
    args = parser.parse_args()

    ASSETS.mkdir(parents=True, exist_ok=True)
    images = {s: render(s) for s in ICO_SIZES}
    render(1024).save(HERE / "AppIcon.png")  # for store listings later; not shipped
    write_ico(ASSETS / "AppIcon.ico", images)
    write_icns(ASSETS / "AppIcon.icns")  # the icon of the macOS app bundle (tools/macos/make-app.sh)
    print(f"wrote {ASSETS / 'AppIcon.ico'} ({', '.join(map(str, ICO_SIZES))}), {ASSETS / 'AppIcon.icns'} "
          f"and {HERE / 'AppIcon.png'} (1024)")
    if args.preview:
        write_preview(PREVIEW, ico_frames(ASSETS / "AppIcon.ico"), ico_frames(args.before) if args.before else None)
        print(f"wrote {PREVIEW}")


if __name__ == "__main__":
    main()
