"""Bundles the trophy cabinet: assets/trophy/main.js + three.js -> assets/trophy/trophy.js, and Inky's figurine -> inky.json.
python scripts/make_trophy.py <esbuild.exe> <folder of the npm package three 0.180>"""
import json, math, shutil, subprocess, sys
from pathlib import Path

here = Path(__file__).resolve().parent.parent / "assets" / "trophy"; esbuild, three = Path(sys.argv[1]), Path(sys.argv[2])
# The same balls as Visor in src/lounge/Stage.cs, standing still: x to his left, y up, z to the front.
KNOTS = [(0, 13, 12), (-3, 22, 16), (-3, 32, 18), (6, 43, 18.5), (20, 53, 17), (36, 61, 13), (51, 66, 7), (63, 69, 1)]
ROOT = [22, 64, 108, 152, -152, -108, -64, -22]; REACH = [66, 74, 68, 58, 58, 68, 74, 66]; CURL = [.5, -.7, .8, -.5, .6, -.8, .7, -.5]; K = 1 / 92; balls = []
def put(side, up, front, r, m): balls.append([round(side * K, 4), round(up * K, 4), round((front + 12) * K, 4), round(max(.6, r) * K, 4), m])
for n in range(35):
    v = n * 7 / 34; j = min(6, int(v)); v -= j; b, h, r = (KNOTS[j][i] + (KNOTS[j + 1][i] - KNOTS[j][i]) * v for i in range(3)); put(0, h, -b, r, 0)
for i in range(8):
    a = math.radians(ROOT[i]); x, y = math.cos(a) * 9, math.sin(a) * 9; step = REACH[i] * .66 / 40
    for n in range(41):
        u = n / 40; an = a + CURL[i] * 2.1 * u * u; x += math.cos(an) * step; y += math.sin(an) * step; r = 6.6 * (1 - u) ** .8 + .9; foot = math.exp(-((u - .02) / .22) ** 2)
        put(y, r * .8 + 20 * foot + 3 * math.sin(u * math.pi) + 5 * u ** 3, x, r, 2 if .1 < u < .97 and n // 2 % 6 == 0 else 0)
(here / "inky.json").write_text(json.dumps({"head": [0, round(32 * K, 4), round(15 * K, 4), round(18.4 * K, 4)], "balls": balls}, separators=(",", ":")))
subprocess.run([str(esbuild), str(here / "main.js"), "--bundle", "--minify", "--format=iife", "--target=chrome110", "--alias:three=" + (three / "build" / "three.module.js").as_posix(), "--outfile=" + str(here / "trophy.js"), "--log-level=warning"], check=True)
shutil.copy(three / "LICENSE", here / "THREE-LICENSE.txt"); print("trophy.js", (here / "trophy.js").stat().st_size // 1024, "KB,", len(balls), "balls")
