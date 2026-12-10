"""Generates src/DiskDoctor.App/Assets/DiskDoctor.ico: the isometric cube logo, drawn at 1024 px and downsampled."""
import sys
from PIL import Image, ImageDraw, ImageFilter

S = 1024


def cube(size: int) -> Image.Image:
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    # Dark rounded tile with a soft orange/violet glow (reads well on light and dark taskbars).
    tile = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(tile)
    d.rounded_rectangle((40, 40, S - 40, S - 40), radius=220, fill=(14, 17, 23, 255), outline=(255, 255, 255, 40), width=10)
    img.alpha_composite(tile)
    glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    g = ImageDraw.Draw(glow)
    g.ellipse((210, 230, 814, 834), fill=(255, 106, 43, 150))
    g.ellipse((360, 120, 900, 560), fill=(177, 92, 255, 90))
    img.alpha_composite(glow.filter(ImageFilter.GaussianBlur(90)))
    # Isometric cube.
    cx, top, w, h = S / 2, 215, 300, 175
    t = [(cx, top), (cx + w, top + h), (cx, top + 2 * h), (cx - w, top + h)]
    left = [(cx - w, top + h), (cx, top + 2 * h), (cx, top + 2 * h + 330), (cx - w, top + h + 330)]
    right = [(cx + w, top + h), (cx, top + 2 * h), (cx, top + 2 * h + 330), (cx + w, top + h + 330)]
    c = ImageDraw.Draw(img)
    c.polygon(left, fill=(199, 70, 26, 255))
    c.polygon(right, fill=(232, 85, 31, 255))
    c.polygon(t, fill=(255, 138, 76, 255))
    # Specular edge on the top face.
    c.line([t[3], t[0], t[1]], fill=(255, 214, 190, 255), width=14, joint="curve")
    # Teal "free space" band on the right face (the app's meaning: what can be recovered).
    band = [(cx + w, top + h + 205), (cx, top + 2 * h + 205), (cx, top + 2 * h + 250), (cx + w, top + h + 250)]
    c.polygon(band, fill=(94, 234, 212, 255))
    return img.resize((size, size), Image.LANCZOS)


def main(out: str) -> None:
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    base = cube(256)
    base.save(out, format="ICO", sizes=[(s, s) for s in sizes])
    cube(512).save("docs/assets/icon-512.png")


if __name__ == "__main__":
    main(sys.argv[1])
