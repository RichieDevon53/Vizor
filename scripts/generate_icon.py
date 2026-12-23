"""Generate Vizor icons: a target frame with a V, the visor locking on.

Rendered large and downsampled per size. Geometry mirrors Theme.DrawMark in src/Theme.cs; keep them in sync.
"""
from pathlib import Path

from PIL import Image, ImageDraw

ASSETS = Path(__file__).resolve().parent.parent / "assets"
SS = 8
CANVAS = (6, 9, 14, 255)
EDGE = (45, 63, 86, 255)  # keeps the tile visible on a black taskbar
FRAME = (174, 190, 208, 255)
ACCENT = (56, 232, 255, 255)


def box(x0, y0, x1, y1):
    return [min(x0, x1), min(y0, y1), max(x0, x1), max(y0, y1)]


def render(size: int) -> Image.Image:
    s = size * SS
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    small = size <= 24
    d.rounded_rectangle([0, 0, s - 1, s - 1], radius=s * 0.09, fill=CANVAS, outline=EDGE, width=max(SS // 2, round(s * 0.012)))
    inset = s * (0.08 if small else 0.17)  # small sizes give the mark more of the tile
    m = s - 2 * inset
    w, leg = m * (0.1 if small else 0.085), m * 0.27
    for sx in (0, 1):
        for sy in (0, 1):
            x, y, dx, dy = inset + sx * m, inset + sy * m, 1 - 2 * sx, 1 - 2 * sy
            d.rectangle(box(x, y, x + dx * leg, y + dy * w), fill=FRAME)
            d.rectangle(box(x, y, x + dx * w, y + dy * leg), fill=FRAME)
    t = 0.085 if small else 0.07  # half the width of a V stroke, measured level
    v = [(0.27 - t, 0.28), (0.27 + t, 0.28), (0.5, 0.60), (0.73 - t, 0.28), (0.73 + t, 0.28), (0.5 + t * 0.72, 0.76), (0.5 - t * 0.72, 0.76)]
    d.polygon([(inset + a * m, inset + b * m) for a, b in v], fill=ACCENT)
    return img.resize((size, size), Image.Resampling.LANCZOS)


if __name__ == "__main__":
    ASSETS.mkdir(exist_ok=True)
    render(512).save(ASSETS / "icon.png")
    render(256).save(ASSETS / "icon@256.png")
    render(64).save(ASSETS / "tray.png")
    render(32).save(ASSETS / "tray@32.png")
    sizes = [16, 20, 24, 32, 48, 64, 128, 256]
    frames = [render(n) for n in sizes]
    frames[-1].save(ASSETS / "icon.ico", sizes=[(n, n) for n in sizes], append_images=frames[:-1])
    print("icons written to", ASSETS)
