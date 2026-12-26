"""Draws the subagent ships of ORBIT as sprite stacks: assets/stacks/ship.png and ship-s.png (the small one for a crowd).
A strip holds square slices, ground first, front pointing down. Pixels hold a light (red) and role * 40 (green), see src/lounge/Stack.cs.
Run: python scripts/make_ship.py"""
import os
from PIL import Image

ACCENT, NEUTRAL, TENSION, INFLOW, DARK = range(5)
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "assets", "stacks")


def strip(name, size, slices):
    """slices: rows of text, one letter per pixel; the left half is mirrored to the right."""
    img = Image.new("RGBA", (size * len(slices), size), (0, 0, 0, 0))
    ink = {"w": (INFLOW, 120), "W": (INFLOW, 170), "h": (NEUTRAL, 150), "H": (NEUTRAL, 215), "c": (ACCENT, 150), "C": (ACCENT, 235), "d": (DARK, 110), "g": (ACCENT, 255), "t": (ACCENT, 128)}
    for z, rows in enumerate(slices):
        assert len(rows) == size and all(len(r) * 2 == size for r in rows), (name, z, [len(r) for r in rows])
        for y, row in enumerate(rows):
            for x, ch in enumerate(row + row[::-1]):
                if ch != ".":
                    role, light = ink[ch]
                    img.putpixel((z * size + x, y), (light, role * 40, 0, 255))
    os.makedirs(OUT, exist_ok=True)
    img.save(os.path.join(OUT, name + ".png"), optimize=True)


# A courier: two engines at the back, swept wings with lit tips, a glass cockpit near the nose.
strip("ship", 16, [
    ["........", ".....dd.", ".....dd.", ".....ddd", "......dd", "......dd", "......dd", "......dd", ".......d", ".......d", "........", "........", "........", "........", "........", "........"],
    ["........", ".....gg.", ".....ddd", "..wwwddd", ".wwwwwhh", ".wwwwwhh", "..wwwwhh", "...wwwhh", "....wwhh", "......hh", "......hh", "......hh", ".......h", ".......h", "........", "........"],
    ["........", ".....gg.", ".t...hhh", ".tWWWhhh", ".tWWWhhh", ".tWWWWhh", "..WWWWhh", "...WWWhh", "....WWhh", "......hh", "......hh", "......hh", "......hh", ".......H", ".......H", "........"],
    ["........", "........", "......hh", ".t....HH", ".t....HH", "......HH", "......HH", "......HH", "......HH", "......HH", "......cc", "......cc", ".......H", ".......H", "........", "........"],
    ["........", "........", ".......H", ".......H", ".......H", ".......H", ".......H", ".......H", "......CC", "......CC", ".......C", "........", "........", "........", "........", "........"],
])
strip("ship-s", 10, [
    [".....", "...g.", ".wwdd", ".wwwh", "..wwh", "...wh", "....h", "....h", ".....", "....."],
    [".....", "...g.", "tWWhh", "tWWWh", ".WWWh", "..WWh", "....h", "....h", "....H", "....."],
    [".....", ".....", "....H", "....H", "....H", "....C", "....C", ".....", ".....", "....."],
])
print("ship.png, ship-s.png")
