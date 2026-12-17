"""Draws calepin.ico, docs/icon.png and the installer images: a notebook page, blue ruling, red margin line, and a caret."""
from pathlib import Path
from PIL import Image, ImageDraw

INK, DEEP, PAGE, RULE, MARGIN = (43, 80, 200), (28, 52, 140), (255, 255, 255), (168, 186, 240), (226, 84, 104)


def draw(size: int) -> Image.Image:
    k = 8  # supersampling
    s = size * k
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    u = s / 32
    small = size <= 24
    d.rounded_rectangle((1 * u, 1 * u, 31 * u, 31 * u), 7 * u, fill=INK)
    d.rounded_rectangle((6.5 * u, 5 * u, 26.5 * u, 27 * u), 2.4 * u, fill=PAGE)
    for y in ((12, 18, 24) if small else (11, 14.5, 18, 21.5)):
        d.rectangle((7.5 * u, (y - 0.35) * u, 25.5 * u, (y + (0.65 if small else 0.2)) * u), fill=RULE)
    w = 1.6 if small else 1.0
    d.rectangle((11.2 * u, 5 * u, (11.2 + w) * u, 27 * u), fill=MARGIN)
    d.rounded_rectangle((16 * u, 8.5 * u, (18.6 if small else 18) * u, 19 * u), 0.6 * u, fill=DEEP)
    return im.resize((size, size), Image.LANCZOS)


root = Path(__file__).resolve().parent.parent
sizes = [16, 20, 24, 32, 40, 48, 64, 256]
images = [draw(n) for n in sizes]
images[-1].save(root / "src/Calepin/calepin.ico", sizes=[(n, n) for n in sizes], append_images=images[:-1], bitmap_format="bmp")
draw(256).save(root / "docs/icon.png", optimize=True)

# Installer artwork: a ruled page for the last screen, the icon for the others.
page = Image.new("RGB", (328, 628), PAGE)
d = ImageDraw.Draw(page)
for y in range(40, 628, 28):
    d.line((0, y, 328, y), fill=(206, 216, 246), width=2)
d.line((64, 0, 64, 628), fill=MARGIN, width=3)
big = draw(168)
page.paste(big, (104, 216), big)
page.resize((164, 314), Image.LANCZOS).save(root / "installer/wizard.bmp")
small = Image.new("RGB", (110, 110), PAGE)
logo = draw(94)
small.paste(logo, (8, 8), logo)
small.save(root / "installer/wizard-small.bmp")
