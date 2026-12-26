"""Builds Inky's sea and bakes it into one file: every voxel that can be seen, with its material and its light.
python scripts/make_tank.py assets/tank/tank.bin      needs numpy
File: "TNK2", N, T, count (int32), then deflated planes: position (delta of z + T * (x + N * y), int32), material, light.
Light is 32 steps per doubling, 160 = the plain colour of the material. The lamps of the station are not in it: the app adds them, because they are switched while it runs."""
import struct, sys, zlib
import numpy as np

N, T, O = 880, 172, 244               # the sea: N x N, T high. O: the station keeps its own square of 392 in the middle
M = np.zeros((T, N, N), np.uint8)     # material, 0 = water; the numbers are those of Mat in Stage.cs
SAND, ROCK, STEEL, DARK, BRASS, CORAL, KELP, GLASSY, SCREEN, LAMP, ARMOR, VISOR, LINE, CORAL2, DECK, RIM = range(1, 17); BONE, WOOD = 19, 20
rng = np.random.default_rng(5); C0 = (N - 1) / 2; LIGHTS = []


def box(x0, x1, y0, y1, z0, z1): return tuple(slice(int(max(0, min(m, a))), int(max(0, min(m, b)))) for a, b, m in ((z0, z1, T), (y0, y1, N), (x0, x1, N)))
def grid(s): return np.meshgrid(np.arange(s[0].start, s[0].stop), np.arange(s[1].start, s[1].stop), np.arange(s[2].start, s[2].stop), indexing="ij", sparse=True)
def put(s, mask, m): v = M[s]; v[np.broadcast_to(mask, v.shape)] = m
def ball(x, y, z, r, m, sz=1.0): s = box(x - r - 1, x + r + 2, y - r - 1, y + r + 2, z - r * sz - 1, z + r * sz + 2); Z, Y, X = grid(s); put(s, (X - x) ** 2 + (Y - y) ** 2 + ((Z - z) / sz) ** 2 <= r * r, m)
def cyl(x, y, z0, z1, r, m, inner=0.0): s = box(x - r - 1, x + r + 2, y - r - 1, y + r + 2, z0, z1); Z, Y, X = grid(s); d = np.hypot(X - x, Y - y); put(s, (d <= r) & (d >= inner), m)
def block(x, y, w, d, z0, z1, m, a=0.0, cut=0.0):
    r = np.hypot(w, d) / 2 + 2; s = box(x - r, x + r, y - r, y + r, z0, z1); Z, Y, X = grid(s); c, n = np.cos(a), np.sin(a); u = (X - x) * c + (Y - y) * n; v = -(X - x) * n + (Y - y) * c
    put(s, (np.abs(u) <= w / 2) & (np.abs(v) <= d / 2) & (np.abs(u) + np.abs(v) <= (w + d) / 2 - cut), m)
def tube(pts, r, m, steps=160, r1=None):
    pts = np.array(pts, float)
    for v in np.linspace(0, len(pts) - 1, steps):
        k = min(len(pts) - 2, int(v)); f = v - k; f = f * f * (3 - 2 * f); p = pts[k] * (1 - f) + pts[k + 1] * f; ball(p[0], p[1], p[2], r if r1 is None else r + (r1 - r) * v / (len(pts) - 1), m)
def curve(pts, n):
    """A smooth line through all points, n steps apart evenly."""
    p = np.array(pts, float); p = np.vstack([2 * p[0] - p[1], p, 2 * p[-1] - p[-2]]); out = []
    for k in range(1, len(p) - 2):
        for t in np.linspace(0, 1, 60, endpoint=False): a, b, c, d = p[k - 1:k + 3]; out.append(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
    out = np.array(out + [p[-2]]); s = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(out[:, :2], axis=0), axis=1))]); q = np.linspace(0, s[-1], n); return np.stack([np.interp(q, s, out[:, i]) for i in range(out.shape[1])], 1)


def ground():
    yy, xx = np.mgrid[0:N, 0:N].astype(np.float32); h = np.zeros((N, N), np.float32)
    for _ in range(90): cx, cy, r, a = rng.uniform(0, N), rng.uniform(0, N), rng.uniform(40, 130), rng.uniform(-3, 5); h += a * np.exp(-((xx - cx) ** 2 + (yy - cy) ** 2) / r ** 2)
    edge = np.minimum.reduce([xx, yy, N - 1 - xx, N - 1 - yy]); d = np.hypot(xx - C0, yy - C0); h += 1.2 * np.sin(xx * 0.16 + 5 * np.sin(yy * 0.028) + yy * 0.05) * np.clip((d - 96) / 40, 0, 1); h += 11 * np.clip((d - 360) / 200, 0, 1); h = np.where(d < 104, np.minimum(h, 1), h)
    top = np.clip(13 + h, 11, 36); Z = np.arange(T)[:, None, None]
    for z in range(40): M[z][(z < top) & (edge >= 7)] = SAND
    M[7:9][:, edge >= 4] = STEEL; M[:7] = DARK; M[5:9][:, edge < 4] = RIM; return top
def g(x, y): return float(TOP[int(np.clip(y, 0, N - 1)), int(np.clip(x, 0, N - 1))])


# ---- the station, as it was
def deck(x, y):
    cyl(x, y, 8, 17, 98, DARK); s = box(x - 100, x + 100, y - 100, y + 100, 17, 19); Z, Y, X = grid(s); d = np.hypot(X - x, Y - y); a = np.arctan2(Y - y, X - x); put(s, d <= 98, DECK)
    seam = (np.abs(d - 66) < 0.8) | (np.abs(d - 34) < 0.8) | ((np.abs(np.sin(a * 8)) < 0.9 / np.maximum(d, 6) * 8) & (d > 34)); put(s, (d <= 98) & seam & (Z == 18), DARK); put(s, (d > 91) & (d <= 98), STEEL); put(s, (d > 94) & (d <= 95.6) & (np.sin(a * 24) > 0) & (Z == 18), LINE); put(s, (np.abs(d - 50) < 0.8) & (np.abs(np.sin(a * 2)) > 0.38) & (Z == 18), LINE)
def lamp(x, y, z): cyl(x, y, z, z + 3, 7, STEEL); cyl(x, y, z, z + 34, 1.6, STEEL); cyl(x, y, z + 32, z + 34, 5, BRASS); cyl(x, y, z + 34, z + 43, 4.2, GLASSY); cyl(x, y, z + 43, z + 45, 5.5, BRASS); cyl(x, y, z + 45, z + 47, 2.5, BRASS)
def console(x, y, a, z):
    c, n = np.cos(a), np.sin(a); block(x, y, 62, 20, z, z + 15, STEEL, a, 5); block(x, y, 66, 24, z + 14, z + 17, DARK, a, 5)
    for k in range(-3, 4): block(x + c * k * 8 + n * 8, y + n * k * 8 - c * 8, 4, 3, z + 17, z + 18, LINE if k % 2 else SCREEN, a)
    for u, w, h in ((-22, 18, 17), (0, 22, 23), (22, 18, 17)): px, py = x + c * u - n * 7, y + n * u + c * 7; block(px, py, w, 4, z + 18, z + 18 + h, DARK, a); fx, fy = px + n * 2.6, py - c * 2.6; block(fx, fy, w - 4, 1.8, z + 20, z + 16 + h, SCREEN, a); LIGHTS.append((fx + n * 9, fy - c * 9, z + 18 + h / 2, 0.42, 30))
def dome(x, y, z, r):
    cyl(x, y, z, z + 7, r + 5, STEEL); s = box(x - r - 1, x + r + 2, y - r - 1, y + r + 2, z + 7, z + 7 + r * 0.92); Z, Y, X = grid(s); d = np.sqrt((X - x) ** 2 + (Y - y) ** 2 + ((Z - z - 7) / 0.9) ** 2); az = np.arctan2(Y - y, X - x); up = np.arctan2((Z - z - 7) / 0.9, np.hypot(X - x, Y - y))
    shell = d <= r; put(s, shell, ARMOR); put(s, shell & (np.abs(np.sin(az * 6)) < 0.11), STEEL); put(s, shell & (np.abs(up - 0.95) < 0.035), STEEL); put(s, shell & (up > 0.24) & (up < 0.52) & (np.abs(np.sin(az * 6)) > 0.42), SCREEN); q = z + r * 0.9
    cyl(x, y, q + 5, q + 11, 7, BRASS); cyl(x, y, q + 11, q + 26, 1.2, STEEL); ball(x, y, q + 28, 2.4, LAMP)
    for k in range(6): a = k * np.pi / 3 + 0.5; LIGHTS.append((x + np.cos(a) * (r + 12), y + np.sin(a) * (r + 12), z + 16, 0.30, 34))


# ---- what grows and lies around
def coral(x, y, z, size, m, seed):
    r = np.random.default_rng(seed)
    def grow(p, d, l, w, depth):
        q = p + d * l; tube([p, (p + q) / 2 + r.normal(0, l * 0.07, 3), q], w, m, max(6, int(l)))
        if depth: [grow(q, (lambda e: e / np.linalg.norm(e))(d + r.normal(0, 0.55, 3) + np.array([0, 0, 0.35])), l * 0.72, max(0.9, w * 0.72), depth - 1) for _ in range(3)]
        else: ball(q[0], q[1], q[2], w + 1.0, m)
    for _ in range(3): a = r.uniform(0, 6.28); grow(np.array([x, y, z], float), np.array([np.cos(a) * 0.5, np.sin(a) * 0.5, 0.8]), size, size * 0.17, 2)
def rock(x, y, z, r, seed):
    q = np.random.default_rng(seed)
    for _ in range(7): ball(x + q.normal(0, r * 0.5), y + q.normal(0, r * 0.5), z + q.uniform(-0.2, 0.5) * r, r * q.uniform(0.45, 0.8), ROCK, 0.85)
def kelp(x, y, z, h, seed):
    q = np.random.default_rng(seed); p, o = q.uniform(0, 6, 2)
    for k in range(int(h)):
        cx, cy = x + 5 * np.sin(k * 0.055 + p) * k / h, y + 5 * np.cos(k * 0.05 + o) * k / h; ball(cx, cy, z + k, 1.1, KELP); a = k * 1.3 + p
        if k % 7 == 3: tube([(cx, cy, z + k), (cx + 7 * np.cos(a), cy + 7 * np.sin(a), z + k + 4), (cx + 11 * np.cos(a), cy + 11 * np.sin(a), z + k + 2)], 1.3, KELP, 14)


# ---- the leviathan: a skull as big as the station's dome twice over, and a spine that lies half around the sea
def skull(x, y, z, a, S):
    c, n = np.cos(a), np.sin(a); R = 118 * S; s = box(x - R, x + R, y - R, y + R, z - 6, z + 116 * S); Z, Y, X = grid(s); dx, dy = X - x, Y - y; U = ((dx * c + dy * n) / S).astype(np.float32); V = ((-dx * n + dy * c) / S).astype(np.float32); A = np.abs(V); W = ((Z - z) / S).astype(np.float32)
    def ell(u, v, w, ru, rv, rw): return ((U - u) / ru) ** 2 + ((A - v) / rv) ** 2 + ((W - w) / rw) ** 2 < 1
    hw = np.clip(35 - 0.20 * (U - 8), 6, 40); top = 74 - 0.32 * (U - 8); mid = (top + 34) / 2; hh = (top - 34) / 2
    snout = (U > 4) & (U < 100) & ((A / hw) ** 2.6 + (np.abs(W - mid) / np.maximum(hh, 4)) ** 2.6 < np.clip((100 - U) / 14, 0, 1) ** 0.5)
    b = ell(-24, 0, 62, 56, 46, 42) | snout | ell(-6, 41, 45, 34, 8, 9) | ell(17, 25, 82, 22, 15, 9) | ell(-62, 0, 78, 24, 7, 22)
    b &= ~ell(-24, 0, 58, 47, 37, 33); b &= ~((U > 8) & (U < 88) & (A < hw - 9) & (W < top - 9) & (W > 30)); b &= ~ell(26, 34, 66, 22, 21, 17); b &= ~ell(86, 9, 53, 9, 5, 8); b &= ~ell(-34, 46, 62, 15, 14, 13)
    j = np.clip(41 - 0.26 * (U + 30), 9, 41); b |= (U > -32) & (U < 94) & (A < j) & (A > j - 9 - 9 * (U > 80)) & (W > -4) & (W < 14 + 0.05 * np.abs(U - 20)); b |= ell(-34, 41, 24, 11, 6, 26)
    for k, u in enumerate(np.arange(20, 97, 9.5)):
        big = 1.45 if k in (5, 6) else 1.0; e = np.clip(35 - 0.20 * (u - 8), 6, 40) - 5; low = 36 - 17 * big; r = 3.9 * np.clip((W - low) / (36 - low), 0, 1) * (W < 38); b |= (U - u) ** 2 + (A - e) ** 2 < r * r
        u2 = u - 4.7; e2 = np.clip(41 - 0.26 * (u2 + 30), 9, 41) - 4.5; r = 3.5 * np.clip((27 - W) / 15, 0, 1) * (W > 10); b |= (U - u2) ** 2 + (A - e2) ** 2 < r * r
    put(s, b, BONE); v = M[s]; own = v == BONE; v[own & (np.abs(V + 2.6 * np.sin(U * 0.21) + 1.4 * np.sin(U * 0.63)) < 0.75) & (W > 66)] = DARK; v[own & (np.abs(U + 20 + 3 * np.sin(V * 0.3)) < 0.7) & (W > 72)] = DARK
    moss = np.sin(U * 0.13 + 2 * np.sin(V * 0.09)) + np.sin(V * 0.16 + 1.7 * np.sin(U * 0.07)) + rng.uniform(-0.75, 0.75, np.broadcast_shapes(U.shape, V.shape)) > 1.45; up = np.zeros_like(own); up[:-1] = v[1:] == 0; v[own & up & moss & (W > 50)] = KELP
    for d in (-1, 1):
        at = lambda u, w, h: (x + (c * u - n * d * w) * S, y + (n * u + c * d * w) * S, z + h * S); tube(curve([at(-42, 30, 92), at(-74, 44, 106), at(-104, 40, 100), at(-124, 26, 84)], 60), 8.5 * S, BONE, 110, 1.6); q = at(15, 21, 62); ball(*q, 5.5 * S, SCREEN); ball(*at(19, 24, 62), 2.6 * S, LAMP); q = at(40, 36, 62); LIGHTS.append((*q, 0.35, 26 * S)); LIGHTS.append((*at(10, 14, 58), 0.45, 30 * S))
    LIGHTS.append((x + c * 40 * S, y + n * 40 * S, z + 24 * S, 0.7, 42 * S))
def spine(pts):
    P = curve(pts, 46); D = np.gradient(P[:, :2], axis=0); D /= np.linalg.norm(D, axis=1, keepdims=True); L = len(P) - 1
    for i, (x, y, h, w) in enumerate(P):
        k = max(0.22, w / 52); z = g(x, y) + h; u, v = D[i]; ball(x, y, z, 8.5 * k + 1, BONE); block(x, y, 7 * k + 2, 26 * k + 3, z - 2 * k, z + 2.5 * k + 1, BONE, np.arctan2(v, u)); tube([(x, y, z), (x - u * 6 * k, y - v * 6 * k, z + 23 * k)], 3.2 * k + 0.6, BONE, 14, 1.0)
        if i % 2 == 0 and 2 < i < L - 9:
            for d in (-1, 1):
                if (i, d) in ((12, 1), (24, -1), (26, -1)): tube([(x, y, z), (x - v * d * w * 0.8, y + u * d * w * 0.8, z - h * 0.18)], 3.4 * k + 0.5, BONE, 40, 2.0); fx, fy = x - v * d * w * 1.2, y + u * d * w * 1.2; tube([(fx - u * 24, fy - v * 24, g(fx, fy) + 1), (fx, fy, g(fx, fy) + 4), (fx + u * 22, fy + v * 22, g(fx, fy) + 1)], 3, BONE, 50, 1.6); continue   # broken, its end lies beside it
                e = [(0, 0), (0.62, -0.10), (1.0, -0.42), (0.98, -0.74), (0.72, -1.05)]; tube(curve([(x - v * d * w * a, y + u * d * w * a, z + h * b) for a, b in e], 50), 3.6 * k + 0.7, BONE, 90, 2.0 * k + 0.6)


# ---- a ship that broke in two
def hull(x, y, z, a, u0, u1, list_):
    c, n = np.cos(a), np.sin(a); R = 112; s = box(x - R, x + R, y - R, y + R, z - 8, z + 66); Z, Y, X = grid(s); dx, dy = X - x, Y - y; U = (dx * c + dy * n).astype(np.float32); V0 = (-dx * n + dy * c).astype(np.float32); W0 = (Z - z).astype(np.float32); V = V0 * np.cos(list_) + (W0 - 10) * np.sin(list_); W = -V0 * np.sin(list_) + (W0 - 10) * np.cos(list_) + 14
    beam = 30 * np.clip(1 - np.abs(U / 104) ** 2.4, 0, 1) ** 0.6; wide = beam * (0.40 + 0.60 * np.sqrt(np.clip(W / 40, 0, 1))); torn = 5 * np.sin(W * 0.55) + 4 * np.sin(V * 0.5 + 1); part = (U > u0 + torn * (u0 > -100)) & (U < u1 + torn * (u1 < 100)); rail = 44 + 9 * (U / 100) ** 2
    skin = part & (W > 0) & (W < rail) & (np.abs(V) < wide) & ((np.abs(V) > wide - 3.4) | (W < 3)); gone = (np.sin(U * 0.24 + 1) + np.sin(W * 0.34 + U * 0.07) > 1.62) & (W > 12) & (W < 36); skin &= ~gone; put(s, skin, WOOD); rib = part & (W > 0) & (W < rail - 3) & (np.abs(V) < wide - 2) & (np.abs(V) > wide - 6.5) & (np.abs((U + 200) % 15 - 7.5) < 1.6); put(s, rib, WOOD)
    floor_ = part & (W > 33) & (W < 36) & (np.abs(V) < wide - 2) & ~((np.abs(U - (u0 + u1) / 2) < 14) & (np.abs(V) < 11)); put(s, floor_ & (np.abs((V + 100) % 6 - 3) > 0.5), WOOD); v = M[s]; w = v == WOOD; v[w & (np.abs((W + 100) % 8 - 4) < 0.55)] = DARK; v[w & (np.abs(W - rail + 2) < 1.4)] = BRASS
    return lambda u, v_, w_: (x + c * u - n * (v_ * np.cos(list_) - (w_ - 14) * np.sin(list_)), y + n * u + c * (v_ * np.cos(list_) - (w_ - 14) * np.sin(list_)), z + 10 + v_ * np.sin(list_) + (w_ - 14) * np.cos(list_))
def ship(x, y, a):
    z = g(x, y) - 5; p = hull(x, y, z, a, -101, 8, 0.30); tube([p(-34, 0, 34), p(-37, 0, 90), p(-46, -4, 148)], 3.4, WOOD, 120, 2.0); tube([p(-39, -36, 104), p(-41, 34, 96)], 1.9, WOOD, 70); tube([p(-38, -26, 72), p(-37, 27, 66)], 1.9, WOOD, 60); q = p(-42, -2, 122); cyl(q[0], q[1], q[2], q[2] + 7, 8, WOOD, 6); cyl(q[0], q[1], q[2], q[2] + 2, 8, WOOD)
    for v in (-26, 26): tube([p(-39, 0, 104), p(-70, v, 44)], 0.8, BRASS, 90)
    q = p(-88, 0, 58); ball(*q, 4.2, LAMP); LIGHTS.append((*q, 0.8, 40)); LIGHTS.append((*p(-45, 0, 22), 0.6, 34)); c, n = np.cos(a), np.sin(a); x2, y2 = x + c * 34 - n * 34, y + n * 34 + c * 34; p = hull(x2, y2, g(x2, y2) - 7, a + 0.45, 22, 101, -0.42); tube([p(96, 0, 50), p(140, 0, 66)], 2.4, WOOD, 60, 1.4); tube([p(60, 0, 34), p(62, -8, 66)], 3.2, WOOD, 50, 2.6)
    ax, ay = x - n * 78, y + c * 78; az = g(ax, ay) + 3; tube([(ax, ay, az), (ax + 26, ay + 10, az + 14)], 2.6, STEEL, 40); tube(curve([(ax - 14, ay + 17, az + 7), (ax - 5, ay + 6, az), (ax, ay, az), (ax + 5, ay - 10, az), (ax + 1, ay - 24, az + 7)], 40), 2.8, STEEL, 60); tube([(ax + 21, ay - 1, az + 12), (ax + 18, ay + 17, az + 12)], 2, STEEL, 30)
    for k in range(13): b = k / 12; ball(ax + 26 + 44 * b + 4 * np.sin(k), ay + 10 - 34 * b, max(g(ax + 26 + 44 * b, ay + 10 - 34 * b) + 1.5, az + 14 - 60 * b), 2.6, STEEL)


# ---- pillars of a place nobody remembers
def pillar(x, y, z, h, whole):
    block(x, y, 20, 20, z, z + 4, ROCK, 0.3); s = box(x - 9, x + 10, y - 9, y + 10, z + 4, z + 4 + h); Z, Y, X = grid(s); d = np.hypot(X - x, Y - y); a = np.arctan2(Y - y, X - x); r = 7.2 - 0.9 * np.abs(np.sin(a * 5)); cap = z + 4 + h - (0 if whole else 1) * (3 + 3 * np.sin(a * 2 + x)); put(s, (d < r) & (Z < cap), ROCK); put(s, (d < 7.6) & (np.abs((Z - z) % 26 - 13) < 1), STEEL)
    if whole: cyl(x, y, z + 4 + h, z + 7 + h, 9.5, ROCK); block(x, y, 21, 21, z + 7 + h, z + 11 + h, ROCK, 0.3)
def ruins(x, y):
    z = int(g(x, y)); cyl(x, y, 8, z + 3, 74, ROCK); cyl(x, y, 8, z + 6, 66, ROCK); cyl(x, y, z + 6, z + 7, 64, DECK); s = box(x - 66, x + 67, y - 66, y + 67, z + 6, z + 7); Z, Y, X = grid(s); d = np.hypot(X - x, Y - y); a = np.arctan2(Y - y, X - x); put(s, (np.abs(d - 30) < 1) | ((np.abs(d - 38) < 1) & (np.sin(a * 7) > -0.2)) | ((d > 30) & (d < 38) & (np.abs(np.sin(a * 6)) < 0.06)), LINE)
    P = [(x + 52 * np.cos(k * np.pi / 4.5), y + 52 * np.sin(k * np.pi / 4.5)) for k in range(9)]; H = [78, 78, 34, 60, 18, 78, 78, 46, 70]
    for k, (px, py) in enumerate(P): pillar(px, py, z + 7, H[k], H[k] == 78)
    for i, j in ((0, 1), (5, 6)): (ax, ay), (bx, by) = P[i], P[j]; block((ax + bx) / 2, (ay + by) / 2, np.hypot(bx - ax, by - ay) + 20, 13, z + 96, z + 106, ROCK, np.arctan2(by - ay, bx - ax)); block((ax + bx) / 2, (ay + by) / 2, np.hypot(bx - ax, by - ay) + 24, 16, z + 106, z + 109, STEEL, np.arctan2(by - ay, bx - ax))
    cyl(x, y, z + 7, z + 11, 17, STEEL); cyl(x, y, z + 11, z + 22, 9, ROCK); cyl(x, y, z + 22, z + 25, 13, STEEL); ball(x, y, z + 36, 8, SCREEN); ball(x, y, z + 36, 8.6, LAMP, 0.16); LIGHTS.append((x, y, z + 38, 1.0, 58)); fx, fy = x + 84, y + 50; tube([(fx - 24, fy + 22, g(fx, fy) + 5), (fx + 22, fy - 20, g(fx, fy) + 6)], 7, ROCK, 90)


# ---- hot springs and crystals
VENTS = []
def vents(x, y):
    for k, (dx, dy, h, r) in enumerate(((0, 0, 74, 17), (34, 14, 52, 13), (-26, 24, 44, 12), (12, -34, 38, 11), (48, -22, 28, 9), (-40, -14, 24, 9))):
        q = np.random.default_rng(40 + k); px, py, z = x + dx, y + dy, g(x + dx, y + dy) - 3
        for t in np.linspace(0, 1, int(h / 2)): ball(px + 4 * np.sin(t * 5 + k) + q.normal(0, 0.8), py + 4 * np.cos(t * 4 + k) + q.normal(0, 0.8), z + h * t, r * (1 - 0.62 * t) * q.uniform(0.86, 1.14) + 1, ROCK)
        tx, ty = px + 4 * np.sin(5 + k), py + 4 * np.cos(4 + k); m = r * 0.38 + 1; cyl(tx, ty, z + h - 2, z + h + 6, m + 2.2, ROCK, m); cyl(tx, ty, z + h - 2, z + h + 5, m, LINE); LIGHTS.append((tx, ty, z + h + 9, 0.6, 26)); VENTS.append((round(tx), round(ty), round(z + h + 6)))
    for k in range(9): a = k * 0.7; ball(x + 60 * np.cos(a), y + 52 * np.sin(a), g(x + 60 * np.cos(a), y + 52 * np.sin(a)), 7 + k % 3 * 2, ROCK, 0.6)
def crystals(x, y, seed, many, size):
    q = np.random.default_rng(seed); ball(x, y, g(x, y) - 2, size * 0.55, ROCK, 0.5)
    for k in range(many):
        a, lean = q.uniform(0, 6.28), q.uniform(0.05, 0.75); l = size * q.uniform(0.6, 1.5) * (1 - 0.5 * lean); r = l * 0.13 + 1.5; bx, by = x + np.cos(a) * size * 0.35 * lean, y + np.sin(a) * size * 0.35 * lean; z = g(bx, by) - 3; d = np.array([np.cos(a) * lean, np.sin(a) * lean, 1]); d /= np.linalg.norm(d); m = SCREEN if k % 3 == 0 else GLASSY if k % 3 == 1 else CORAL2; p = np.array([bx, by, z])
        s = box(bx - l - 6, bx + l + 6, by - l - 6, by + l + 6, z, z + l + 8); Z, Y, X = grid(s); t = (X - p[0]) * d[0] + (Y - p[1]) * d[1] + (Z - p[2]) * d[2]; ex, ey, ez = X - p[0] - t * d[0], Y - p[1] - t * d[1], Z - p[2] - t * d[2]; e1 = np.array([-np.sin(a), np.cos(a), 0]); e2 = np.cross(d, e1); u, v = ex * e1[0] + ey * e1[1], ex * e2[0] + ey * e2[1] + ez * e2[2]; hexa = np.maximum(np.abs(v), np.abs(u) * 0.866 + np.abs(v) * 0.5); put(s, (t > 0) & (t < l) & (hexa < r * np.clip((l - t) / (l * 0.28), 0, 1)), m)
    LIGHTS.append((x, y, g(x, y) + size * 0.7, 0.9, size * 2.2))


# ---- light, in tiles, so that the whole sea fits into memory
BASE = {SAND: ("33505c", 0), ROCK: ("2c414e", 0), STEEL: ("567c8d", 0), DARK: ("16242e", 0), BRASS: ("9db6b8", 0), CORAL: ("e07a4a", 0.10), CORAL2: ("2fb5c4", 0.12), KELP: ("2f8f86", 0.03), GLASSY: ("7fa6b4", 0), SCREEN: ("37d5ea", 0.85), LAMP: ("d9fbff", 1.5), ARMOR: ("2a5468", 0), VISOR: ("6ff4ff", 1.6), LINE: ("2fd8ee", 0.95), DECK: ("22363f", 0), RIM: ("7fb0c0", 0.05), BONE: ("b9cbc9", 0), WOOD: ("4a5f68", 0)}
def blur(a, r):
    for ax in range(3): c = np.cumsum(np.pad(a, [(r + 1, r) if k == ax else (0, 0) for k in range(3)], mode="edge"), ax); a = (np.take(c, np.arange(2 * r + 1, c.shape[ax]), ax) - np.take(c, np.arange(0, c.shape[ax] - 2 * r - 1), ax)) / (2 * r + 1)
    return a
KEY = np.array([-0.600, -0.120, 0.791]); KEY /= np.linalg.norm(KEY)      # the sun; the same as Kx, Ky, Kz in Stage.cs
def reach_of(z, y, x, dirs):
    """How many of the directions are free, per point. Each one is a sweep from the surface down: what is above a layer, slid along the ray, hides it."""
    order = np.argsort(z, kind="stable"); zs, ys, xs = z[order], y[order], x[order]; cut = np.searchsorted(zs, np.arange(T + 2)); free = np.zeros((len(dirs), 1), np.float32); out = np.zeros((len(z), len(dirs)), bool)
    for k, (dx, dy, dz) in enumerate(dirs):
        sx, sy = -np.round(np.arange(T + 1) * dx / dz).astype(int), -np.round(np.arange(T + 1) * dy / dz).astype(int); ox, oy = -sx.min(), -sy.min(); hid = np.zeros((N + sy.max() + oy, N + sx.max() + ox), bool)
        for h in range(T - 1, 0, -1):
            a, b = cut[h], cut[h + 1]
            if b > a: out[order[a:b], k] = ~hid[ys[a:b] + sy[h] + oy, xs[a:b] + sx[h] + ox]
            hid[sy[h] + oy:sy[h] + oy + N, sx[h] + ox:sx[h] + ox + N] |= M[h] > 0
    return out
def bake():
    base = np.zeros((32, 3)); own = np.zeros(32); lumw = np.array([0.3, 0.55, 0.15]); parts = []
    for m, (h, gl) in BASE.items(): base[m] = (np.array([int(h[i:i + 2], 16) for i in (0, 2, 4)]) / 255) ** 2.2; own[m] = gl
    S, P = 176, 10; Lg = np.array(LIGHTS)
    for y0 in range(0, N, S):
        for x0 in range(0, N, S):
            ya, yb, xa, xb = max(0, y0 - P), min(N, y0 + S + P), max(0, x0 - P), min(N, x0 + S + P); m3 = M[:, ya:yb, xa:xb]; solid = m3 > 0; air = np.pad(~solid, 1, constant_values=True); seen = solid & (air[2:, 1:-1, 1:-1] | air[1:-1, 2:, 1:-1] | air[1:-1, :-2, 1:-1] | air[1:-1, 1:-1, 2:] | air[1:-1, 1:-1, :-2]); seen[0] = False
            inner = np.zeros_like(seen); inner[:, y0 - ya:y0 - ya + min(S, N - y0), x0 - xa:x0 - xa + min(S, N - x0)] = True; z, y, x = np.nonzero(seen & inner); f = solid.astype(np.float32); b1 = blur(f, 2); gz, gy, gx = np.gradient(b1); n = -np.stack([gx[z, y, x], gy[z, y, x], gz[z, y, x]], -1); n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-6
            near = np.clip(1.30 - 1.0 * blur(f, 4)[np.minimum(z + 3, T - 1), y, x], 0.45, 1); parts.append((z, y + ya, x + xa, n.astype(np.float32), m3[z, y, x], near.astype(np.float32)))
    z, y, x, n, m, near = (np.concatenate(k) for k in zip(*parts)); start = [np.clip(np.round(c + 1.8 * n[:, k]).astype(int), 0, hi - 1) for c, k, hi in ((z, 2, T), (y, 1, N), (x, 0, N))]
    # The sun is a small disc seen through moving water, so its shadows get softer with distance. The sky is everything above.
    q = np.random.default_rng(3); a = np.arange(20) * 2.39996; r = np.sqrt((np.arange(20) + 0.5) / 20) * 0.085; e1 = np.cross(KEY, [0, 1, 0]); e1 /= np.linalg.norm(e1); e2 = np.cross(KEY, e1); sun = KEY + np.outer(np.cos(a) * r, e1) + np.outer(np.sin(a) * r, e2); sun /= np.linalg.norm(sun, axis=1, keepdims=True); lit = reach_of(*start, sun).mean(1)
    k = np.arange(44); up = 1 - 0.72 * (k + 0.5) / 44; flat = np.sqrt(1 - up ** 2); sky = np.stack([np.cos(k * 2.39996) * flat, np.sin(k * 2.39996) * flat, up], 1); face = np.clip(n @ sky.T, 0, 1); open_ = (reach_of(*start, sky) * face).sum(1) / np.clip(sky[:, 2], 0, 1).sum()
    dif = np.clip(n @ KEY, 0, 1) * lit; half = KEY + [0, 0, 1]; half /= np.linalg.norm(half); shine = np.isin(m, (STEEL, BRASS, GLASSY, RIM, DARK, DECK)) * np.where(m == DECK, 0.25, 1.0) * np.clip(n @ half, 0, 1) ** 26 * lit; bounce = np.clip(0.55 - 0.45 * n[:, 2], 0, 1) * np.clip(1 - (z - 18) / 70, 0, 1)
    e = np.array([0.28, 0.42, 0.50]) * ((0.60 * open_ + 0.09 * bounce + 0.025) * near)[:, None] + np.array([0.62, 0.92, 1.0]) * (1.95 * dif * (0.6 + 0.4 * near) + 1.3 * shine)[:, None]; e *= (0.55 + 0.45 * np.clip(1.30 - np.hypot(x - C0, y - C0) / 300, 0, 1))[:, None]; pt = np.stack([x, y, z], -1).astype(np.float32)
    for lx, ly, lz, power, reach in Lg:
        far = reach * 1.9; w = np.nonzero((np.abs(x - lx) < far) & (np.abs(y - ly) < far))[0]; d = np.array([lx, ly, lz], np.float32) - pt[w]; r = np.linalg.norm(d, axis=1); k = np.clip(1 - r / far, 0, 1) ** 2 * power * (0.15 + 0.85 * np.clip((d * n[w]).sum(1) / np.maximum(r, 1), 0, 1)) * (0.4 + 0.6 * near[w]); e[w] += np.array([0.45, 0.95, 1.0]) * (3.4 * k)[:, None]
    grain = np.where(np.isin(m, (SAND, ROCK, DECK, BONE, WOOD)), q.choice([0.93, 1, 1.06], len(m)), 1.0); lum = np.maximum(1e-4, e @ lumw); st = np.exp(np.round(np.log(lum) * 7) / 7) / lum; col = base[m] * (e * st[:, None]) * grain[:, None] + base[m] * own[m][:, None]; ratio = (col @ lumw) / (base[m] @ lumw); l = np.clip(np.round(160 + 32 * np.log2(np.maximum(ratio, 1e-3))), 1, 255).astype(np.uint8)
    print("light: median", int(np.median(l)), "sun on", round(float(lit.mean()), 2)); pos = z + T * (x + N * y.astype(np.int64)); o = np.argsort(pos); return pos[o].astype(np.int32), m[o], l[o]


# ---- where everything stands
TOP = ground(); f = C0; deck(f, f); G = 19
for i in range(8): a = np.pi / 8 + i * np.pi / 4; lamp(f + 84 * np.cos(a), f + 84 * np.sin(a), G)
console(f + 66, f - 30, np.radians(66 + 180), G); dome(78 + O, 92 + O, 17, 44); tube([(110 + O, 120 + O, 22), (130 + O, 140 + O, 26), (150 + O, 150 + O, 20)], 5, STEEL)
px, py = 322 + O, 96 + O; cyl(px, py, 12, 22, 30, STEEL); cyl(px, py, 22, 24, 24, DARK); cyl(px, py, 24, 25, 20, LINE, 17.5); block(px, py, 34, 3, 24, 26, BRASS, 0.6); block(px, py, 34, 3, 24, 26, BRASS, 0.6 + np.pi / 2); tube([(300 + O, 60 + O, 16), (280 + O, 40 + O, 30), (240 + O, 28 + O, 30), (206 + O, 18 + O, 14)], 3.2, BRASS)
skull(376, 128, g(376, 128) - 2, np.radians(72), 1.12)
spine([(338, 48, 62, 34), (255, 78, 74, 46), (170, 150, 80, 52), (112, 265, 82, 54), (92, 400, 78, 52), (106, 525, 66, 45), (156, 645, 48, 34), (240, 742, 28, 20), (335, 796, 14, 9), (420, 806, 5, 5)])
ship(690, 240, np.radians(2)); ruins(735, 520); vents(650, 735); crystals(150, 790, 3, 16, 46); crystals(805, 90, 4, 12, 38); crystals(228, 560, 7, 7, 22); crystals(560, 88, 8, 6, 20)
AWAY = [(376, 150, 125), (705, 262, 135), (735, 520, 95), (650, 735, 80), (150, 790, 55), (805, 90, 50), (440, 440, 112), (322, 336, 62), (566, 340, 45), (228, 560, 30), (560, 88, 28), (300, 250, 40), (585, 545, 40), (440, 600, 55), (560, 600, 40), (560, 270, 30), (425, 300, 34), (645, 500, 30), (640, 360, 36), (575, 660, 30), (505, 580, 30), (545, 440, 30), (545, 480, 26), (590, 505, 34), (505, 620, 32), (542, 642, 32), (620, 474, 30), (646, 410, 30)]     # kept free: the places and the ways Inky takes
def clear(x, y, r): return all(np.hypot(x - a, y - b) > c + r for a, b, c in AWAY)
for x, y, r, sd in ((52, 262, 24, 1), (84, 318, 17, 2), (330, 300, 26, 3), (300, 344, 15, 4), (206, 360, 15, 8), (352, 190, 17, 6), (190, 34, 16, 7)): rock(x + O, y + O, 18, r, sd)
for x, y, sz, m, sd in ((66, 282, 20, CORAL, 3), (40, 236, 15, CORAL2, 4), (318, 318, 21, CORAL, 5), (346, 282, 15, CORAL2, 6), (212, 352, 13, CORAL, 9), (356, 176, 13, CORAL, 10), (100, 336, 13, CORAL2, 12)): coral(x + O, y + O, 24, sz, m, sd)
q = np.random.default_rng(21); n = 0
while n < 46:
    x, y, r = q.uniform(30, N - 30), q.uniform(30, N - 30), q.uniform(7, 24)
    if clear(x, y, r): rock(x, y, g(x, y), r, 100 + n); n += 1
n = 0
while n < 44:
    x, y, r = q.uniform(26, N - 26), q.uniform(26, N - 26), q.uniform(9, 20)
    if clear(x, y, r): coral(x, y, g(x, y) + 1, r, CORAL if n % 3 else CORAL2, 200 + n); n += 1
n = 0
while n < 46:
    x, y = 430 + q.normal(0, 95), 742 + q.normal(0, 42)
    if 24 < x < N - 24 and 640 < y < N - 24 and clear(x, y, 4): kelp(x, y, g(x, y) - 1, q.uniform(52, 112), 300 + n); n += 1
print("vents", VENTS, "ground", [round(g(*p)) for p in ((440, 560), (300, 250), (600, 560), (560, 290), (560, 640), (440, 640))])
pos, m, l = bake(); d = np.diff(pos, prepend=0).astype("<i4"); raw = np.frombuffer(d.tobytes(), np.uint8).reshape(-1, 4).T.tobytes() + m.tobytes() + l.tobytes(); co = zlib.compressobj(9, zlib.DEFLATED, -15); z_ = co.compress(raw) + co.flush()
open(sys.argv[1], "wb").write(b"TNK2" + struct.pack("<iii", N, T, len(pos)) + z_); print("voxels", len(pos), "KB", len(z_) // 1024)
