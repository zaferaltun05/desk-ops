"""Draws app.ico from the logo geometry (64-unit space). Needs Pillow; run only when the logo changes."""
import pathlib
from PIL import Image, ImageDraw
S = 16  # 1024 px master
def draw():
    im = Image.new("RGBA", (64 * S, 64 * S)); d = ImageDraw.Draw(im)
    box = lambda x, y, w, h, r, c: d.rounded_rectangle([x * S, y * S, (x + w) * S - 1, (y + h) * S - 1], r * S, fill=c)
    box(0, 0, 64, 64, 15, "#0a5563"); box(7, 4, 50, 49, 11, "#dcecee")
    box(14, 11, 19, 35, 3, "#0a5563"); box(37, 11, 13, 16, 3, "#e8a317"); box(37, 31, 13, 15, 3, "#0a5563")
    return im
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = [draw().resize((s, s), Image.LANCZOS) for s in sizes]
images[-1].save(pathlib.Path(__file__).parent.parent / "src/DeskOps.App/app.ico", append_images=images[:-1], sizes=[(s, s) for s in sizes])
