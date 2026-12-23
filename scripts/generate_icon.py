"""Generate Inky icons: an ink drop on a white brush stroke, the way answers are written.

Rendered at 4x and downsampled per size. Geometry
mirrors Theme.DropPath and Theme.DrawMark in src/Ui.cs; keep them in sync.
"""
from pathlib import Path

from PIL import Image, ImageDraw

ASSETS = Path(__file__).resolve().parent.parent / "assets"
SS = 8
INK = (10, 10, 10, 255)
EDGE = (62, 62, 62, 255)  # keeps the tile visible on a black taskbar
PAPER = (245, 245, 245, 255)

# Cubic segments in the drop's own box: start, control, control, end
DROP = [
    ((0.66, 0.00), (0.70, 0.24), (1.00, 0.40), (1.00, 0.66)),
    ((1.00, 0.66), (1.00, 0.86), (0.78, 1.00), (0.50, 1.00)),
    ((0.50, 1.00), (0.22, 1.00), (0.00, 0.86), (0.00, 0.65)),
    ((0.00, 0.65), (0.00, 0.40), (0.52, 0.34), (0.66, 0.00)),
]
DROP_BOX = (0.31, 0.25, 0.34, 0.50)  # x, y, w, h within the mark
STROKE = [(0.04, 0.25), (0.88, 0.15), (0.97, 0.2), (0.87, 0.32), (1.0, 0.4), (0.9, 0.51), (0.98, 0.62), (0.83, 0.71), (0.91, 0.81), (0.09, 0.88), (0.02, 0.76), (0.06, 0.61), (0.0, 0.46), (0.07, 0.35)]


def drop_points(steps: int = 40):
    x, y, w, h = DROP_BOX
    for a, b, c, d in DROP:
        for i in range(steps):
            t = i / steps
            k = ((1 - t) ** 3, 3 * (1 - t) ** 2 * t, 3 * (1 - t) * t * t, t ** 3)
            px, py = (sum(m * p[n] for m, p in zip(k, (a, b, c, d))) for n in (0, 1))
            yield x + px * w, y + py * h


def render(size: int) -> Image.Image:
    s = size * SS
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([0, 0, s - 1, s - 1], radius=s * 0.22, fill=INK, outline=EDGE, width=max(SS // 2, round(s * 0.012)))
    # Small sizes give the mark more of the tile so the drop stays readable.
    inset = s * (0.07 if size <= 24 else 0.13)
    m = s - 2 * inset
    for shape, fill in ((STROKE, PAPER), (list(drop_points()), INK)):
        d.polygon([(inset + px * m, inset + py * m) for px, py in shape], fill=fill)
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
