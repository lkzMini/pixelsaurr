#!/usr/bin/env python3
"""Draws the app icon from the pixel art below and writes it where the app and the Linux package read it.

    python packaging/icons/make-icons.py [rex | longneck | hatchling]

Without a name it only refreshes the pictures of this folder. Needs Pillow.
"""
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]

COLORS = {
    "k": "#17324a",  # outline
    "g": "#4cc96b",  # skin
    "l": "#a6f08a",  # light skin
    "d": "#2f9d5b",  # shade
    "w": "#ffffff",
    "p": "#ff8fa3",  # cheek
    "r": "#ff5d5d",
    "y": "#ffc93c",
    "b": "#3fa7ff",
}

ART = {
    "rex": """
        .....kkkkkkkk...
        ...kkllllllllk..
        .kkllgggggggggk.
        kykggggggggggggk
        kykggwkggggggkgk
        .kkggkkggggggggk
        kykggkkggggggggk
        kykppggggggggggk
        .kkppggkkkkkkkk.
        kykggggwkwkwk...
        kykgggggggggk...
        .kkdggglllllk...
        kykdgggkkkkk....
        kykdgggk........
        .kkdgggk........
        ..kkkkkk........
    """,
    "longneck": """
        ..........kkkkk.
        .........kllllgk
        .........kggkggk
        .........kggkggk
        .........kgggppk
        .........kggkkk.
        .........kggk...
        .........kggk...
        kk...kkkkkggk...
        kgkkkllllggdk...
        kggglggggggdk...
        .kggggggggddk...
        ..kkgggggggdk...
        ...kggkkkkggk...
        ...kggk..kggk...
        ...kkkk..kkkk...
    """,
    "hatchling": """
        ......kyyk......
        ....kkkyykkk....
        ...kllllllllk...
        ..kggggggggggk..
        ..kgwkggggwkgk..
        ..kgkkggggkkgk..
        ..kppgkggkgppk..
        ..kggggkkggggk..
        .kkkggggggggkkk.
        kwwkkkggggkkkwwk
        kwwwwwkggkwwwwwk
        kwwrwwwkkwwwbwwk
        kwrrrwwwwwwbbbwk
        .kwrwwwyywwwbwk.
        ..kwwwwyywwwwk..
        ...kkkkkkkkkk...
    """,
}


def rows(name):
    art = [line.strip() for line in ART[name].strip().splitlines()]
    assert len(art) == 16 and all(len(row) == 16 for row in art), name
    return art


def draw(name, size):
    """Whole pixels when the size allows it; otherwise averaged from a larger copy, never blurred."""
    small = Image.new("RGBA", (16, 16))
    for y, row in enumerate(rows(name)):
        for x, letter in enumerate(row):
            if letter != ".":
                small.putpixel((x, y), tuple(int(COLORS[letter][i:i + 2], 16) for i in (1, 3, 5)) + (255,))
    if size % 16 == 0:
        return small.resize((size, size), Image.Resampling.NEAREST)
    return small.resize((size * 16, size * 16), Image.Resampling.NEAREST).resize((size, size), Image.Resampling.BOX)


def svg(name):
    parts = ['<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16" width="256" height="256" shape-rendering="crispEdges">']
    for y, row in enumerate(rows(name)):
        x = 0
        while x < 16:
            end = x
            while end < 16 and row[end] == row[x]:
                end += 1
            if row[x] != ".":
                parts.append(f'  <rect x="{x}" y="{y}" width="{end - x}" height="1" fill="{COLORS[row[x]]}"/>')
            x = end
    return "\n".join(parts + ["</svg>", ""])


def options():
    """The three drawings side by side, large and at the sizes of a title bar and a taskbar, on dark and on light."""
    sheet = Image.new("RGB", (1200, 640), "#1e2126")
    pen = ImageDraw.Draw(sheet)
    title, note = ImageFont.load_default(28), ImageFont.load_default(16)
    for column, name in enumerate(ART):
        left = column * 400
        pen.text((left + 200, 24), f"{column + 1}. {name}", font=title, fill="#ffffff", anchor="ma")
        large = draw(name, 256)
        sheet.paste(large, (left + 72, 76), large)
        for band, (color, text) in enumerate((("#1e2126", "#c8ccd2"), ("#f3f3f3", "#333333"))):
            top = 360 + band * 135
            pen.rectangle((left, top, left + 399, top + 134), fill=color)
            x = left + 60
            for size in (16, 24, 32, 48, 64):
                icon = draw(name, size)
                sheet.paste(icon, (x, top + 80 - size), icon)
                pen.text((x + size // 2, top + 92), str(size), font=note, fill=text, anchor="ma")
                x += size + 26
    sheet.save(HERE / "options.png", optimize=True)


def main():
    for name in ART:
        draw(name, 256).save(HERE / f"{name}.png", optimize=True)
        (HERE / f"{name}.svg").write_text(svg(name), encoding="utf-8", newline="\n")
    options()
    if len(sys.argv) < 2:
        return
    name = sys.argv[1]
    images = [draw(name, size) for size in SIZES]
    images[-1].save(ROOT / "src/Pixelsaurr.App/Assets/pixelsaurr.ico", sizes=[(s, s) for s in SIZES], append_images=images[:-1])
    draw(name, 256).save(ROOT / "packaging/linux/pixelsaurr.png", optimize=True)
    (ROOT / "packaging/linux/pixelsaurr.svg").write_text(svg(name), encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
