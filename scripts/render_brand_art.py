"""Rebuild the opening artwork from the approved seal and the two local typefaces."""

import os
import xml.etree.ElementTree as ET
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFont

RESOURCES = Path(__file__).resolve().parents[1] / "unity/Assets/Hyperway/Resources"
FONTS = Path(os.environ["WINDIR"]) / "Fonts"
SCALE = 4


def wordmark(name, text, font_file, size, axes, tracking, canvas_size):
    face = ImageFont.truetype(str(FONTS / font_file), round(size * SCALE))
    face.set_variation_by_axes(axes)
    mask = Image.new("L", (1024, 512))
    draw = ImageDraw.Draw(mask)
    x = 16.0
    for letter in text:
        draw.text((round(x), 268), letter, font=face, fill=255, anchor="ls")
        x += face.getlength(letter) + tracking * SCALE
    ink = mask.crop(mask.getbbox())
    width, height = (v * SCALE for v in canvas_size)
    if ink.width > width or ink.height > height:
        raise ValueError(f"{name} does not fit its display area")
    alpha = Image.new("L", (width, height))
    alpha.paste(ink, ((width - ink.width) // 2, (height - ink.height) // 2))
    texture = Image.new("RGBA", alpha.size, "white")
    texture.putalpha(alpha)
    texture.save(RESOURCES / f"{name}.png")


def impression_layers():
    source = RESOURCES.parents[3] / "assets/source/HyperwayMark.svg"
    geometry = ET.parse(source).getroot()
    paper = geometry.find(".//*[@id='cover-paper']")
    footprint = geometry.find(".//*[@id='seal-footprint']")
    if paper is None or footprint is None:
        raise ValueError("The mark needs its cover colour and seal contour")
    with Image.open(RESOURCES / "HyperwayMark.png") as image:
        mark = image.convert("RGBA")
    unit = mark.width / float(geometry.attrib["viewBox"].split()[2])
    contour = [
        tuple(round(float(v) * unit) for v in pair.split(","))
        for pair in footprint.attrib["points"].split()
    ]
    mask = Image.new("L", mark.size)
    draw = ImageDraw.Draw(mask)
    draw.polygon(contour, fill=255)
    # Include the antialiased outside edge while preserving the nearby binding.
    draw.line(contour + contour[:1], fill=255, width=round(7 * unit), joint="curve")
    blank = mark.copy()
    blank.paste(paper.attrib["fill"], (0, 0, *mark.size), mask)
    blank.save(RESOURCES / "HyperwayBookCover.png")
    gold = mark.getchannel("R").point(lambda r: min(255, max(0, (r - 56) * 1.4)))
    foil = Image.new("RGBA", mark.size, "white")
    foil.putalpha(ImageChops.multiply(mask, gold))
    foil.save(RESOURCES / "HyperwayFoil.png")


if __name__ == "__main__":
    impression_layers()
    wordmark("HyperwayTitleZh", "维途", "NotoSansSC-VF.ttf", 49, [530], 8, (128, 64))
    wordmark(
        "HyperwayTitleEn",
        "HYPERWAY",
        "bahnschrift.ttf",
        18,
        [460, 87.5],
        2.2,
        (128, 32),
    )
