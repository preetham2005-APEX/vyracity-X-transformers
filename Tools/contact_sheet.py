"""Contact sheet of screenshots for review: python Tools/contact_sheet.py OUT.png W COLS IMG [IMG ...]
Each image is scaled to W px wide (keeping its aspect), laid out in COLS columns, and labelled with its file name.
Optional crop: an IMG written as path@x0,y0,x1,y1 (pixels of the source) is cropped first."""
import os
import sys
from PIL import Image, ImageDraw


def load(spec):
    path, _, box = spec.partition("@")
    im = Image.open(path).convert("RGB")
    if box:
        im = im.crop(tuple(int(v) for v in box.split(",")))
    return os.path.basename(path), im


def main():
    out, width, cols, specs = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), sys.argv[4:]
    tiles = []
    for s in specs:
        name, im = load(s)
        h = round(im.height * width / im.width)
        tiles.append((name, im.resize((width, h), Image.LANCZOS)))
    th = max(t[1].height for t in tiles) + 16
    rows = (len(tiles) + cols - 1) // cols
    sheet = Image.new("RGB", (cols * width, rows * th), (20, 20, 20))
    draw = ImageDraw.Draw(sheet)
    for i, (name, im) in enumerate(tiles):
        x, y = (i % cols) * width, (i // cols) * th
        sheet.paste(im, (x, y + 16))
        draw.text((x + 4, y + 2), name, fill=(255, 255, 0))
    sheet.save(out)
    print(f"{out}: {len(tiles)} tiles, {sheet.width}x{sheet.height}")


if __name__ == "__main__":
    main()
