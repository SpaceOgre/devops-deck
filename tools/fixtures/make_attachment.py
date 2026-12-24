"""Draws fixtures/default/pullrequests/attachments/retry-pipeline.png: the invented diagram attached to the
description of pull request !4809 in the default fixtures (a pull request attachment served by fixture mode), and
fixtures/default/uploads/ledger-import.png: the invented picture that is added to a comment (--action add-image:...).

    python tools/fixtures/make_attachment.py
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "fixtures/default/pullrequests/attachments/retry-pipeline.png"
UPLOAD = ROOT / "fixtures/default/uploads/ledger-import.png"
W, H = 720, 220
BG, BOX, EDGE, TEXT, ARROW, OK = "#f4f6fb", "#ffffff", "#5b6b8c", "#1f2633", "#5b6b8c", "#1f8a4c"


def font(size):
    for name in ("segoeui.ttf", "arial.ttf", "DejaVuSans.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default()


def main():
    image = Image.new("RGB", (W, H), BG)
    draw = ImageDraw.Draw(image)
    title, label = font(18), font(15)
    draw.text((24, 16), "Export request: retry pipeline (after this change)", fill=TEXT, font=title)
    boxes = [("HttpClient", "export-worker"), ("Resilience pipeline", "5 tries, 2 s doubling"), ("Storage queue", "throttled: 503")]
    x, y, bw, bh, gap = 24, 80, 200, 90, 36
    for i, (name, note) in enumerate(boxes):
        left = x + i * (bw + gap)
        draw.rounded_rectangle((left, y, left + bw, y + bh), radius=10, fill=BOX, outline=EDGE, width=2)
        draw.text((left + 16, y + 20), name, fill=TEXT, font=title)
        draw.text((left + 16, y + 52), note, fill=OK if i == 1 else EDGE, font=label)
        if i < len(boxes) - 1:
            ax = left + bw + 4
            draw.line((ax, y + bh / 2, ax + gap - 8, y + bh / 2), fill=ARROW, width=3)
            draw.polygon([(ax + gap - 8, y + bh / 2 - 6), (ax + gap - 2, y + bh / 2), (ax + gap - 8, y + bh / 2 + 6)], fill=ARROW)
    OUT.parent.mkdir(parents=True, exist_ok=True)
    image.save(OUT, optimize=True)
    print(OUT)


def upload():
    """A table of an import, with the third row stopped."""
    image = Image.new("RGB", (900, 420), BG)
    draw = ImageDraw.Draw(image)
    title, label = font(22), font(18)
    draw.text((28, 20), "Ledger import", fill=TEXT, font=title)
    rows = [("Row", "Invoice", "Amount", "Status"), ("1", "INV-2041", "1 250.00", "Imported"), ("2", "INV-2042", "310.50", "Imported"),
            ("3", "INV-2043", "1.024,00", "Stopped: not a number"), ("4", "INV-2044", "87.00", "Waiting")]
    for i, row in enumerate(rows):
        top = 70 + i * 62
        draw.rectangle((28, top, 872, top + 62), fill="#fde8e8" if i == 3 else BOX, outline="#c9d1e3")
        for left, text in zip((48, 130, 340, 540), row):
            draw.text((left, top + 19), text, fill="#b3261e" if i == 3 else EDGE if i == 0 else TEXT, font=label)
    UPLOAD.parent.mkdir(parents=True, exist_ok=True)
    image.save(UPLOAD, optimize=True)
    print(UPLOAD)


if __name__ == "__main__":
    main()
    upload()
