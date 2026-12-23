"""Generate Jev Palette icons: monochrome "signal J" mark.

A geometric monoline J (crossbar, stem, squared hook) drawn white on a
near-black tile, followed by a detached underscore caret — "J_", the
palette waiting for input. Rendered at 4x and downsampled so the 16 px
tray size stays crisp. Keep in sync with PaletteForm.DrawMark().
"""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "assets"
ASSETS.mkdir(exist_ok=True)

SS = 4
SIZE = 512
S = SIZE * SS

INK = (10, 10, 10, 255)        # tile
EDGE = (58, 58, 58, 255)       # hairline edge so the tile reads on a black taskbar
WHITE = (245, 245, 245, 255)


def u(v: float) -> int:
    return int(round(v * S))


def draw_mark(d: ImageDraw.ImageDraw) -> None:
    """Glyph geometry in unit space (0..1); shared with the C# header mark."""
    for kind, a, b, c, e in MARK:
        if kind == "rect":
            d.rectangle([u(a), u(b), u(c), u(e)], fill=WHITE)
    cx, cy, r_out, r_in = HOOK
    d.pieslice([u(cx - r_out), u(cy - r_out), u(cx + r_out), u(cy + r_out)], 0, 180, fill=WHITE)
    d.pieslice([u(cx - r_in), u(cy - r_in), u(cx + r_in), u(cy + r_in)], 0, 180, fill=INK)


SW = 0.085  # stroke width
# (kind, x1, y1, x2, y2) in unit space — crossbar, stem, hook terminal, caret
MARK = [
    ("rect", 0.305, 0.22, 0.595, 0.22 + SW),
    ("rect", 0.51, 0.22, 0.51 + SW, 0.56),
    ("rect", 0.165, 0.50, 0.165 + SW, 0.56),
    ("rect", 0.66, 0.775 - 0.06, 0.84, 0.775),
]
HOOK = (0.38, 0.56, 0.215, 0.215 - SW)  # lower half-ring joining stem to terminal


def render(edge: bool) -> Image.Image:
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    pad = u(0.04)
    radius = u(0.22)
    d.rounded_rectangle([pad, pad, S - pad, S - pad], radius=radius, fill=INK,
                        outline=EDGE if edge else None, width=u(0.012) if edge else 0)
    draw_mark(d)
    return img.resize((SIZE, SIZE), Image.Resampling.LANCZOS)


big = render(edge=True)
big.save(ASSETS / "icon.png")
big.resize((256, 256), Image.Resampling.LANCZOS).save(ASSETS / "icon@256.png")
big.resize((64, 64), Image.Resampling.LANCZOS).save(ASSETS / "tray.png")
big.resize((32, 32), Image.Resampling.LANCZOS).save(ASSETS / "tray@32.png")
big.save(ASSETS / "icon.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("icons written to", ASSETS)