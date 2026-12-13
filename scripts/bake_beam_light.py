"""Bake the offline beam-light field from the 18 uncomposited --space-samples world renders."""

import argparse
from pathlib import Path

from PIL import Image


def bake(source: Path, output: Path) -> None:
    # The GPU atlas uses eight columns and four rows. Six eras in each of the
    # first three rows are populated. PNG rows count from the top, UVs from the bottom.
    size = 32
    atlas = Image.new("RGB", (8 * size, 4 * size))
    for site, name in enumerate(("yongdingmen", "station", "ruin")):
        for age in range(6):
            with Image.open(source / f"{name}-epoch-{age}.png") as image:
                sample = image.convert("RGB").resize((size, size), Image.Resampling.BOX)
            atlas.paste(sample, (age * size, (3 - site) * size))
    atlas.save(output)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    bake(args.capture, args.output)
