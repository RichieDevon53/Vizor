// The trophy cabinet: a wall of walnut furniture. Bundled with three.js (MIT) by scripts/make_trophy.py into trophy.js.
import * as THREE from 'three';
import INKY from './inky.json';

/* ---------------- data ---------------- */
let HONORS = [], EARNED = [];           // sent by Trophy.cs: trophies.json and the achievements with their real progress
const say = m => window.chrome && chrome.webview && chrome.webview.postMessage(m);
const DECOR = [
  { id: 'd-planet', decor: 'planet', title: 'Little planet', room: 'ORBIT' },
  { id: 'd-inky', decor: 'inky', title: 'Inky figurine', room: 'PET' },
  { id: 'd-vinyl', decor: 'vinyl', title: 'Record', room: 'MUSIC' },
  { id: 'd-tv', decor: 'tv', title: 'Tiny TV', room: 'TV' },
  { id: 'd-knight', decor: 'pawn', title: 'Chess pawn', room: 'GAMES' }
];
const SKINS = {
  oblivion: { fg: 0xeef4fb, fg2: 0xaebed0, border: 0x192330, bg: 0x06090e, surface: 0x0b1017, strong: 0x2d3f56, fg3: 0x7c8da3, accent: 0x38e8ff },
  elite: { fg: 0xf6f0e6, fg2: 0xc9bca7, border: 0x282016, bg: 0x080705, surface: 0x120f0b, strong: 0x4d3d28, fg3: 0x988971, accent: 0xff9e1b },
  nasa: { fg: 0xf7f7f3, fg2: 0xb7bdc6, border: 0x252932, bg: 0x0b0c0f, surface: 0x14161b, strong: 0x444b59, fg3: 0x8a919b, accent: 0xff4f1f }
};
const S = { skin: 'oblivion', still: false };
const $ = q => document.querySelector(q);
const clamp = (v, a, b) => Math.min(b, Math.max(a, v));

/* ---------------- renderer ---------------- */
const stage = $('#stage'), canvas = $('#c');
const renderer = new THREE.WebGLRenderer({ canvas, antialias: true });
renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap;
renderer.toneMapping = THREE.ACESFilmicToneMapping; renderer.toneMappingExposure = 1.12;
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(26, 2, 0.1, 80); scene.add(camera);
const world = new THREE.Group(); scene.add(world);

const studio = () => { // a dark studio with softboxes: this is what the metal reflects
  const env = new THREE.Scene(), box = (w, h, x, y, z, c, k) => {
    const m = new THREE.Mesh(new THREE.PlaneGeometry(w, h), new THREE.MeshBasicMaterial({ color: new THREE.Color(c).multiplyScalar(k), side: THREE.DoubleSide }));
    m.position.set(x, y, z); m.lookAt(0, 0, 0); env.add(m);
  };
  env.background = new THREE.Color(0x4a4640);
  box(5, 3, 0, 7, 3, 0xfff1dc, 9); box(1.6, 7, -7, 1, 4, 0xe8f2ff, 7); box(1.2, 7, 7, 1, 3, 0xffe2b8, 6);
  box(9, 2.4, 0, 2.2, 8, 0xfff3e0, 2.6); box(7, 1.6, 1, -2.2, 8, 0xffe9cc, 1.1); box(12, 12, 0, -7, 0, 0x2a2018, 1);
  const p = new THREE.PMREMGenerator(renderer); return p.fromScene(env, 0.03).texture;
};
scene.environment = studio();
scene.environmentIntensity = .8;
const key = new THREE.SpotLight(0xfff0da, 260, 40, .5, .7, 2);
key.castShadow = true; key.shadow.mapSize.set(2048, 2048); key.shadow.bias = -.0004; key.shadow.normalBias = .02; key.shadow.radius = 5;
const hemi = new THREE.HemisphereLight(0xcfe0ff, 0x1a120a, .35); scene.add(key, key.target, hemi);

/* ---------------- materials ---------------- */
const metal = (c, r) => new THREE.MeshStandardMaterial({ color: c, metalness: 1, roughness: r });
const TIER = { legend: metal(0xffcf6e, .15), gold: metal(0xe9ab3c, .22), silver: metal(0xd3dae2, .2), bronze: metal(0xb86a38, .28) };
const mat = {
  marble: new THREE.MeshPhysicalMaterial({ color: 0x0d0f13, roughness: .18, clearcoat: 1, clearcoatRoughness: .1 }),
  ghost: new THREE.MeshStandardMaterial({ color: 0x232b37, metalness: .35, roughness: .62 }),
  black: new THREE.MeshStandardMaterial({ color: 0x14171c, roughness: .5, metalness: .4 }),
  cream: new THREE.MeshStandardMaterial({ color: 0xe9e2d3, roughness: .7 }),
  navy: new THREE.MeshStandardMaterial({ color: 0x1d3a6b, roughness: .8, side: THREE.DoubleSide }),
  red: new THREE.MeshStandardMaterial({ color: 0x8c2430, roughness: .8, side: THREE.DoubleSide }),
  brass: metal(0xb98d45, .35)
};
const glow = c => new THREE.MeshBasicMaterial({ color: c, toneMapped: false });
const accent = glow(0x38e8ff), led = glow(0xffe3b6), wood = new THREE.MeshStandardMaterial(), woodIn = new THREE.MeshStandardMaterial();
const wallMat = new THREE.MeshStandardMaterial({ roughness: .95 }), floorMat = new THREE.MeshStandardMaterial({ roughness: .45, metalness: .2 });

const tex = (w, h, draw) => {
  const c = document.createElement('canvas'); c.width = w; c.height = h; draw(c.getContext('2d'), w, h);
  const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 8; return t;
};
let seed = 7; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
const grain = tex(1024, 256, (g, w, h) => {
  seed = 7; g.fillStyle = '#6a4229'; g.fillRect(0, 0, w, h);
  for (let i = 0; i < 260; i++) {
    const y = rnd() * h, a = 1 + rnd() * 5, f = .002 + rnd() * .006, ph = rnd() * 7;
    g.strokeStyle = `rgba(${rnd() > .45 ? '30,15,7' : '150,98,60'},${.05 + rnd() * .2})`; g.lineWidth = .5 + rnd() * 2.2;
    g.beginPath(); for (let x = 0; x <= w; x += 16) g.lineTo(x, y + Math.sin(x * f + ph) * a); g.stroke();
  }
});
grain.wrapS = grain.wrapT = THREE.RepeatWrapping;
const pool = tex(256, 256, (g, w, h) => { // light falling down the back of a compartment
  const r = g.createRadialGradient(w / 2, 6, 4, w / 2, 0, h * 1.05);
  r.addColorStop(0, 'rgba(255,226,180,.95)'); r.addColorStop(.3, 'rgba(255,205,145,.42)'); r.addColorStop(1, 'rgba(255,190,120,0)');
  g.fillStyle = r; g.fillRect(0, 0, w, h);
});
const blob = tex(128, 128, (g, w) => {
  const r = g.createRadialGradient(w / 2, w / 2, 4, w / 2, w / 2, w / 2);
  r.addColorStop(0, 'rgba(0,0,0,.75)'); r.addColorStop(1, 'rgba(0,0,0,0)'); g.fillStyle = r; g.fillRect(0, 0, w, w);
});
const poolMat = new THREE.MeshBasicMaterial({ map: pool, transparent: true, blending: THREE.AdditiveBlending, depthWrite: false, opacity: .55 });
const blobMat = new THREE.MeshBasicMaterial({ map: blob, transparent: true, depthWrite: false });

function paint() {
  const k = SKINS[S.skin]; accent.color.set(k.accent); scene.background = new THREE.Color(k.bg);
  for (const m of [wood, woodIn]) { m.map = grain; m.roughness = .5; m.needsUpdate = true; }
  wood.color.set(0xb9a596); woodIn.color.set(0x6f5e53);
  wallMat.color.set(k.surface).multiplyScalar(1.5); floorMat.color.set(k.surface).multiplyScalar(1.2);
}

/* ---------------- shapes: origin at the foot, about one unit tall ---------------- */
const mesh = (geo, m, x = 0, y = 0, z = 0) => { const o = new THREE.Mesh(geo, m); o.position.set(x, y, z); o.castShadow = o.receiveShadow = true; return o; };
const lathe = pts => new THREE.LatheGeometry(pts.map(p => new THREE.Vector2(p[0], p[1])), 64);
const smooth = pts => new THREE.LatheGeometry(new THREE.CatmullRomCurve3(pts.map(p => new THREE.Vector3(p[0], p[1], 0)), false, 'centripetal').getPoints(90).map(p => new THREE.Vector2(Math.max(0, p.x), p.y)), 72);
const extrude = (shape, d, bevel = .02) => { const g = new THREE.ExtrudeGeometry(shape, { depth: d, bevelEnabled: true, bevelSize: bevel, bevelThickness: bevel, bevelSegments: 4, curveSegments: 24 }); g.translate(0, 0, -d / 2); return g; };
function starShape(R, r, n = 5) { const s = new THREE.Shape(); for (let i = 0; i < n * 2; i++) { const a = Math.PI / 2 + i * Math.PI / n, q = i % 2 ? r : R; s[i ? 'lineTo' : 'moveTo'](Math.cos(a) * q, Math.sin(a) * q); } s.closePath(); return s; }
function facetStar(R, r, d) { // raised to a point in the middle, so every facet catches a different light
  const v = [], P = []; for (let i = 0; i < 10; i++) { const a = Math.PI / 2 + i * Math.PI / 5, q = i % 2 ? r : R; P.push([Math.cos(a) * q, Math.sin(a) * q, 0]); }
  for (let i = 0; i < 10; i++) { const a = P[i], b = P[(i + 1) % 10]; v.push(0, 0, d, ...a, ...b, 0, 0, -d, ...b, ...a); }
  const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute(v, 3)); g.computeVertexNormals(); return g;
}
const base = (g, m, w = .44, h = .16) => { g.add(mesh(new THREE.BoxGeometry(w, h, w * .8), m, 0, h / 2), mesh(new THREE.BoxGeometry(w * .8, .03, w * .62), m, 0, h + .015)); return h + .03; };

const SHAPES = {
  cup(M, B, item) {
    const g = new THREE.Group(), y = base(g, B);
    const b = smooth([[0, 0], [.165, 0], [.17, .005], [.17, .025], [.06, .06], [.035, .12], [.055, .16], [.035, .2], [.05, .25], [.17, .32], [.25, .43], [.285, .58], [.3, .72], [.315, .73], [.3, .74], [.28, .72], [.262, .58], [.22, .44], [.1, .34], [0, .32]]);
    g.add(mesh(b, M, 0, y));
    for (const s of [-1, 1]) {
      const c = new THREE.CatmullRomCurve3([[.285, .67], [.4, .7], [.46, .6], [.41, .46], [.3, .38], [.2, .36]].map(p => new THREE.Vector3(p[0] * s, p[1] + y, 0)));
      g.add(mesh(new THREE.TubeGeometry(c, 40, .021, 12), M));
    }
    g.add(mesh(new THREE.TorusGeometry(.288, .009, 8, 64).rotateX(Math.PI / 2), M, 0, y + .6));
    if (item && item.tier === 'legend') {
      const st = mesh(facetStar(.13, .055, .05), M, 0, y + .55, .3); st.rotation.x = -.12; g.add(st);
      g.add(mesh(smooth([[0, 0], [.265, 0], [.27, .008], [.24, .05], [.1, .1], [.03, .13], [.05, .17], [0, .21]]), M, 0, y + .73));
      const top = mesh(facetStar(.12, .05, .045), M, 0, y + .98); g.add(top);
      for (const s of [-1, 1]) for (let i = 0; i < 6; i++) { // laurel around the star
        const a = -1.35 + i * .42, leaf = mesh(new THREE.SphereGeometry(.036, 12, 8), M, s * Math.cos(a) * .19, y + .55 + Math.sin(a) * .17, .24);
        leaf.scale.set(.5, 1.15, .3); leaf.rotation.z = s * (a + .3); g.add(leaf);
      }
    }
    return g;
  },
  star(M, B) {
    const g = new THREE.Group(), y = base(g, B, .4);
    g.add(mesh(new THREE.CylinderGeometry(.018, .035, .26, 20), M, 0, y + .12));
    const s = mesh(facetStar(.36, .15, .1), M, 0, y + .53); g.add(s); return g;
  },
  shield(M, B) {
    const g = new THREE.Group(), sh = k => { const s = new THREE.Shape(); s.moveTo(0, .47 * k); s.quadraticCurveTo(.2 * k, .4 * k, .37 * k, .4 * k); s.lineTo(.37 * k, .02 * k); s.quadraticCurveTo(.34 * k, -.3 * k, 0, -.49 * k); s.quadraticCurveTo(-.34 * k, -.3 * k, -.37 * k, .02 * k); s.lineTo(-.37 * k, .4 * k); s.quadraticCurveTo(-.2 * k, .4 * k, 0, .47 * k); return s; };
    const t = new THREE.Group(); t.position.set(0, .53, 0); t.rotation.x = -.14;
    t.add(mesh(extrude(sh(1), .05, .015), B === mat.ghost ? B : wood), mesh(extrude(sh(.78), .03, .02), M, 0, 0, .05));
    const v = new THREE.Shape(); [[-.17, .17], [-.09, .17], [0, -.05], [.09, .17], [.17, .17], [.04, -.17], [-.04, -.17]].forEach((p, i) => v[i ? 'lineTo' : 'moveTo'](...p)); v.closePath();
    t.add(mesh(extrude(v, .02, .01), M, 0, .02, .095)); g.add(t);
    g.add(mesh(new THREE.BoxGeometry(.42, .05, .3), B, 0, .025, .02), mesh(new THREE.BoxGeometry(.03, .5, .03), B, 0, .26, -.13)); return g;
  },
  medal(M, B, item) {
    const g = new THREE.Group(), ghost = B === mat.ghost, cloth = ghost ? B : item.tier === 'silver' ? mat.navy : mat.red, y = base(g, B, .5, .08);
    for (const s of [-1, 1]) g.add(mesh(new THREE.CylinderGeometry(.014, .014, .92, 12), ghost ? B : mat.brass, s * .2, y + .46, -.05));
    g.add(mesh(new THREE.CylinderGeometry(.016, .016, .46, 12).rotateZ(Math.PI / 2), ghost ? B : mat.brass, 0, y + .92, -.05));
    for (const s of [-1, 1]) { const r = mesh(new THREE.BoxGeometry(.09, .46, .012), cloth, s * .068, y + .71, -.015 + s * .006); r.rotation.z = -s * .27; g.add(r); if (!ghost) { const l = mesh(new THREE.BoxGeometry(.022, .46, .014), mat.cream, s * .068, y + .71, -.013 + s * .006); l.rotation.z = -s * .27; g.add(l); } }
    const d = new THREE.Group(); d.position.set(0, y + .3, .02);
    d.add(mesh(lathe([[0, -.02], [.2, -.02], [.232, -.03], [.245, 0], [.232, .03], [.2, .02], [0, .02]]).rotateX(Math.PI / 2), M), mesh(facetStar(.14, .06, .045), M, 0, 0, .015), mesh(new THREE.TorusGeometry(.045, .012, 10, 24), M, 0, .27, 0));
    g.add(d); return g;
  },
  ribbon(M, B, item) {
    const g = new THREE.Group(), ghost = B === mat.ghost, cloth = ghost ? B : item.tier === 'silver' ? mat.navy : mat.red, y = base(g, B, .4, .08);
    g.add(mesh(new THREE.CylinderGeometry(.014, .014, .6, 12), ghost ? B : mat.brass, 0, y + .3, -.07));
    for (const s of [-1, 1]) { const t = new THREE.Shape(); t.moveTo(-.075, 0); t.lineTo(.075, 0); t.lineTo(.075, -.44); t.lineTo(0, -.36); t.lineTo(-.075, -.44); t.closePath(); const m = mesh(extrude(t, .008, .003), cloth, s * .07, y + .56, -.03); m.rotation.z = s * .2; g.add(m); }
    const pl = new THREE.Shape(), n = 28; for (let i = 0; i <= n * 6; i++) { const a = i / (n * 6) * Math.PI * 2, r = .27 + .018 * Math.cos(a * n); pl[i ? 'lineTo' : 'moveTo'](Math.cos(a) * r, Math.sin(a) * r); }
    g.add(mesh(extrude(pl, .02, .012), cloth, 0, y + .64, .0));
    for (let i = 0; i < n; i++) { const f = mesh(new THREE.BoxGeometry(.012, .1, .02), ghost ? B : cloth, 0, 0, .025), h = new THREE.Group(); f.position.y = .2; h.add(f); h.position.set(0, y + .64, .01); h.rotation.z = i / n * Math.PI * 2; g.add(h); }
    g.add(mesh(lathe([[0, -.02], [.15, -.02], [.165, 0], [.15, .025], [0, .025]]).rotateX(Math.PI / 2), M, 0, y + .64, .045), mesh(facetStar(.09, .04, .03), M, 0, y + .64, .068)); return g;
  }
};
const THINGS = {
  planet() {
    const g = new THREE.Group(); g.add(mesh(new THREE.CylinderGeometry(.2, .24, .07, 40), mat.marble, 0, .035), mesh(new THREE.CylinderGeometry(.012, .012, .22, 10), mat.brass, 0, .16));
    const map = tex(256, 128, (c, w, h) => { seed = 21; c.fillStyle = '#2d5f7c'; c.fillRect(0, 0, w, h); for (let i = 0; i < 26; i++) { c.fillStyle = ['#3f7f97', '#244c68', '#6fa3a8', '#1c3a55'][i % 4]; c.globalAlpha = .5; c.fillRect(0, rnd() * h, w, 2 + rnd() * 9); } });
    const p = mesh(new THREE.SphereGeometry(.25, 48, 32), new THREE.MeshStandardMaterial({ map, roughness: .55 }), 0, .5); p.rotation.z = .35; g.add(p);
    const r = mesh(new THREE.RingGeometry(.32, .43, 64), new THREE.MeshStandardMaterial({ color: 0xc9a878, roughness: .5, side: THREE.DoubleSide }), 0, .5); r.rotation.set(-1.25, .3, 0); g.add(r); return g;
  },
  inky() { // the real figure: the balls his body is made of in the PET room, see inky.json
    const g = new THREE.Group(), geo = new THREE.SphereGeometry(1, 20, 14), skin = [new THREE.MeshPhysicalMaterial({ color: 0x3f6076, roughness: .35, clearcoat: .7 }), mat.black, mat.brass], m = new THREE.Matrix4();
    skin.forEach((k, n) => { const l = INKY.balls.filter(b => b[4] === n); if (!l.length) return; const o = new THREE.InstancedMesh(geo, k, l.length); l.forEach((b, i) => o.setMatrixAt(i, m.makeScale(b[3], b[3], b[3]).setPosition(b[0], b[1], b[2]))); o.castShadow = o.receiveShadow = true; g.add(o); });
    const h = INKY.head; g.add(mesh(new THREE.TorusGeometry(h[3] * .985, h[3] * .13, 12, 48, Math.PI * .62).rotateZ(Math.PI * .19).rotateX(Math.PI / 2), accent, h[0], h[1] + h[3] * .04, h[2])); return g;
  },
  vinyl() {
    const g = new THREE.Group(), t = new THREE.Group(); t.position.set(0, .42, 0); t.rotation.x = -.16;
    const cover = mesh(new THREE.BoxGeometry(.66, .66, .025), new THREE.MeshStandardMaterial({ roughness: .7, map: tex(256, 256, (c, w) => { c.fillStyle = '#d8c9a8'; c.fillRect(0, 0, w, w); ['#c0563b', '#24445c', '#e0a13f'].forEach((q, i) => { c.fillStyle = q; c.beginPath(); c.arc(w * (.36 + i * .14), w * (.6 - i * .1), w * .24, 0, 7); c.globalAlpha = .88; c.fill(); }); }) }), -.06, 0, 0);
    const disc = mesh(new THREE.CylinderGeometry(.3, .3, .012, 64).rotateX(Math.PI / 2), new THREE.MeshPhysicalMaterial({ color: 0x0b0b0d, roughness: .28, clearcoat: 1 }), .15, 0, -.03);
    t.add(cover, disc); g.add(t, mesh(new THREE.BoxGeometry(.5, .06, .26), wood, 0, .03, .02)); return g;
  },
  tv() {
    const g = new THREE.Group(), shell = new THREE.MeshStandardMaterial({ color: 0xb5503c, roughness: .45 });
    g.add(mesh(new THREE.BoxGeometry(.74, .52, .36), shell, 0, .4), mesh(new THREE.BoxGeometry(.5, .4, .03), mat.black, -.07, .41, .18));
    g.add(mesh(new THREE.PlaneGeometry(.44, .34), new THREE.MeshBasicMaterial({ toneMapped: false, map: tex(128, 96, (c, w, h) => { ['#c8ccd2', '#c9b34a', '#4aa8b0', '#4e9a57', '#9a4f92', '#a8433d', '#3a4f9b'].forEach((q, i) => { c.fillStyle = q; c.fillRect(i * w / 7, 0, w / 7 + 1, h); }); c.fillStyle = 'rgba(0,0,0,.4)'; c.fillRect(0, 0, w, h); for (let y = 0; y < h; y += 3) { c.fillStyle = 'rgba(0,0,0,.25)'; c.fillRect(0, y, w, 1); } }) }), -.07, .41, .2));
    for (const y of [.52, .4]) g.add(mesh(new THREE.CylinderGeometry(.034, .034, .03, 20).rotateX(Math.PI / 2), mat.brass, .28, y, .19));
    for (const s of [-1, 1]) { g.add(mesh(new THREE.CylinderGeometry(.018, .012, .15, 10), mat.brass, s * .26, .07, .06)); const a = mesh(new THREE.CylinderGeometry(.007, .007, .36, 8), mat.brass, s * .1, .82); a.rotation.z = -s * .5; g.add(a); }
    return g;
  },
  pawn() {
    const g = new THREE.Group(); g.add(mesh(new THREE.BoxGeometry(.56, .05, .56), wood, 0, .025));
    g.add(mesh(smooth([[0, 0], [.21, 0], [.22, .05], [.18, .09], [.13, .13], [.075, .3], [.065, .42], [.13, .46], [.13, .49], [.07, .51], [.12, .56], [.14, .63], [.12, .71], [.06, .765], [0, .775]]), new THREE.MeshPhysicalMaterial({ color: 0xe6dcc4, roughness: .32, clearcoat: .5 }), 0, .05)); return g;
  }
};

const cloth = c => new THREE.MeshStandardMaterial({ color: c, roughness: .75 });
const BOOK = [0x6b2b2b, 0x24405a, 0x3f5a45, 0xb08a4a, 0x2b2b33, 0x7a5a3c].map(cloth), leafMat = new THREE.MeshStandardMaterial({ color: 0x4c7a4a, roughness: .6, side: THREE.DoubleSide }), clay = cloth(0xb7aa98);
Object.assign(THINGS, {
  books() {
    const g = new THREE.Group(); let x = -.4;
    [[.12, .74], [.09, .66], [.14, .8], [.1, .7], [.12, .62]].forEach(([w, h], i) => { g.add(mesh(new THREE.BoxGeometry(w - .008, h, .5), BOOK[i], x + w / 2, h / 2)); g.add(mesh(new THREE.BoxGeometry(w - .006, .02, .502), mat.brass, x + w / 2, h * .8)); x += w; });
    const l = mesh(new THREE.BoxGeometry(.1, .68, .48), BOOK[5], x + .15, .345); l.rotation.z = .27; g.add(l); return g;
  },
  stack() {
    const g = new THREE.Group(); let y = 0;
    [[.8, .11, 1], [.72, .09, 3], [.62, .12, 0]].forEach(([w, h, c], i) => { const b = mesh(new THREE.BoxGeometry(w, h - .006, .5), BOOK[c], (i - 1) * .02, y + h / 2); b.rotation.y = [.05, -.12, .1][i]; g.add(b); y += h; });
    g.add(mesh(new THREE.SphereGeometry(.12, 32, 20), mat.brass, .02, y + .12)); return g;
  },
  plant() {
    const g = new THREE.Group(); g.add(mesh(smooth([[0, 0], [.17, 0], [.18, .01], [.23, .3], [.235, .31], [.2, .31], [.19, .26], [0, .26]]), clay));
    for (let i = 0; i < 13; i++) { const a = i * 2.4, r = .1 + (i % 4) * .055, h = .42 + ((i * 5) % 7) * .06, c = new THREE.QuadraticBezierCurve3(new THREE.Vector3(0, .26, 0), new THREE.Vector3(Math.cos(a) * r * .5, .26 + h * .8, Math.sin(a) * r * .5), new THREE.Vector3(Math.cos(a) * r * 2.1, .26 + h * .82, Math.sin(a) * r * 1.6));
      const v = [], n = 10; for (let j = 0; j < n; j++) { const s = j / n, e = (j + 1) / n, p = c.getPoint(s), q = c.getPoint(e), wd = u => .05 * Math.sin(Math.PI * Math.min(1, u * .93 + .07)), dx = -Math.sin(a), dz = Math.cos(a), P = (o, u, k) => [o.x + dx * wd(u) * k, o.y, o.z + dz * wd(u) * k]; v.push(...P(p, s, -1), ...P(q, e, -1), ...P(q, e, 1), ...P(p, s, -1), ...P(q, e, 1), ...P(p, s, 1)); }
      const f = new THREE.BufferGeometry(); f.setAttribute('position', new THREE.Float32BufferAttribute(v, 3)); f.computeVertexNormals(); g.add(mesh(f, leafMat)); }
    return g;
  },
  clock() { // tells the real time
    const g = new THREE.Group(), y = .42, now = new Date(), hand = (len, w, turn) => { const h = new THREE.Group(); h.add(mesh(new THREE.BoxGeometry(w, len, .01), mat.black, 0, len / 2 - .02)); h.position.set(0, y, .1); h.rotation.z = -turn * Math.PI * 2; g.add(h); };
    g.add(mesh(new THREE.CylinderGeometry(.36, .36, .16, 64).rotateX(Math.PI / 2), wood, 0, y), mesh(new THREE.TorusGeometry(.33, .022, 12, 64), mat.brass, 0, y, .08), mesh(new THREE.CircleGeometry(.32, 64), mat.cream, 0, y, .083));
    for (let i = 0; i < 12; i++) { const a = i / 12 * Math.PI * 2, m = mesh(new THREE.BoxGeometry(.014, i % 3 ? .03 : .06, .006), mat.black, Math.sin(a) * .27, y + Math.cos(a) * .27, .087); m.rotation.z = -a; g.add(m); }
    hand(.17, .022, (now.getHours() % 12 + now.getMinutes() / 60) / 12); hand(.25, .014, now.getMinutes() / 60);
    g.add(mesh(new THREE.BoxGeometry(.5, .07, .24), wood, 0, .035)); return g;
  },
  vase() { const g = new THREE.Group(); g.add(mesh(smooth([[0, 0], [.12, 0], [.13, .01], [.24, .22], [.22, .42], [.09, .6], [.075, .68], [.12, .76], [.1, .76], [.06, .68], [.07, .6], [0, .55]]), new THREE.MeshPhysicalMaterial({ color: 0x2f5a66, roughness: .3, clearcoat: .8, side: THREE.DoubleSide }))); return g; }
});
const QUIET = [['q-plant', 'plant', 'Plant'], ['q-books', 'books', 'Books'], ['q-clock', 'clock', 'Clock'], ['q-vase', 'vase', 'Vase'], ['q-stack', 'stack', 'More books']].map(a => ({ id: a[0], decor: a[1], title: a[2] }));

/* ---------------- the cabinet ---------------- */
/* Every piece of furniture is a list of compartments that fill it without gaps: [x, y, width, height, kind], from its
   top left corner. kind: a number is how many stand inside, 'hero' the centerpiece, 'drawer' a closed front.
   `top` puts things on the roof of a low one. A new shape is one more entry here. */
const PLANS = {
  honors: { w: 7.2, h: 3.72, c: [[0, 0, 1.45, 1.15, 1], [1.45, 0, 1.05, 1.65, 1], [0, 1.15, 1.45, 1.3, 1], [1.45, 1.65, 1.05, .8, 1], [0, 2.45, 2.5, 1.27, 2], [2.5, 0, 2.3, 3.12, 'hero'], [2.5, 3.12, 2.3, .6, 'drawer'], [4.8, 0, 2.4, 1.2, 2], [4.8, 1.2, 1, 1.5, 1], [5.8, 1.2, 1.4, 1.65, 1], [4.8, 2.7, 1, 1.02, 1], [5.8, 2.85, 1.4, .87, 1]] },
  earned: { w: 5.4, h: 3.5, c: [[0, 0, 1.25, 2, 1], [1.25, 0, 1.9, 1.15, 1], [3.15, 0, 1.1, 1.15, 1], [4.25, 0, 1.15, 1.75, 1], [1.25, 1.15, 1.35, .85, 'drawer'], [2.6, 1.15, 1.65, 1.35, 1], [0, 2, 1.45, 1.5, 1], [1.45, 2, 1.15, 1.5, 1], [2.6, 2.5, 1.65, 1, 'drawer'], [4.25, 1.75, 1.15, 1.75, 1]] },
  low: { w: 5, h: 1.9, top: [-1.45, 1.35], c: [[0, 0, 1.35, 1.9, 1], [1.35, 0, 2.05, 1.2, 1], [1.35, 1.2, 1, .7, 'drawer'], [2.35, 1.2, 1.05, .7, 'drawer'], [3.4, 0, 1.6, 1.25, 1], [3.4, 1.25, 1.6, .65, 'drawer']] },
  tower: { w: 2.9, h: 3.72, c: [[0, 0, 1.7, 1.45, 1], [1.7, 0, 1.2, 1, 1], [1.7, 1, 1.2, 1.3, 1], [0, 1.45, 1.7, .85, 1], [0, 2.3, 1.1, 1.42, 1], [1.1, 2.3, 1.8, 1.42, 1]] },
  wheel: { w: 4.5, h: 3.3, c: [[0, 0, 2.7, 1.2, 2], [2.7, 0, 1.8, 2.05, 1], [0, 1.2, 1.5, 2.1, 1], [1.5, 1.2, 1.2, .85, 1], [1.5, 2.05, 3, 1.25, 2]] },
  bench: { w: 6.4, h: 2.15, top: [-2.2, -.3, 2], c: [[0, 0, 1.1, 1.1, 1], [0, 1.1, 1.1, 1.05, 1], [1.1, 0, 1.5, 2.15, 1], [2.6, 0, 2.5, .8, 'drawer'], [2.6, .8, 1.15, 1.35, 1], [3.75, .8, 1.35, 1.35, 1], [5.1, 0, 1.3, 1.3, 1], [5.1, 1.3, 1.3, .85, 1]] },
  mosaic: { w: 5.8, h: 3.72, c: [[0, 0, 1.1, 1.1, 1], [1.1, 0, 2.2, 1.6, 1], [3.3, 0, 1.2, 1, 1], [4.5, 0, 1.3, 2.1, 1], [0, 1.1, 1.1, 1.55, 1], [3.3, 1, 1.2, 1.1, 1], [1.1, 1.6, 1.1, 1.05, 1], [2.2, 1.6, 1.1, 2.12, 1], [0, 2.65, 2.2, 1.07, 2], [3.3, 2.1, 2.5, .75, 'drawer'], [3.3, 2.85, 1.25, .87, 1], [4.55, 2.85, 1.25, .87, 1]] }
};
const GROW = ['tower', 'wheel', 'bench', 'mosaic'];   // the order in which new honors cabinets arrive
const room = p => PLANS[p].c.reduce((n, c) => n + (+c[4] || 0), 0) + (PLANS[p].top || []).length;
const D = 1.25, T = .08, GAP = .85;
const wbox = (g, m, w, h, d, x, y, z) => {
  const geo = new THREE.BoxGeometry(w, h, d), uv = geo.attributes.uv, long = Math.max(w, h, d); // keep the grain at one scale, along the board
  for (let i = 0; i < uv.count; i++) { const u = uv.getX(i), v = uv.getY(i); h > w ? uv.setXY(i, v * long / 5 + x, u * .25 + x) : uv.setXY(i, u * long / 5 + y, v * Math.max(.1, h / 2.4) + y * .37); }
  const o = mesh(geo, m, x, y, z); g.add(o); return o;
};
const sign = text => tex(1024, 128, (g, w, h) => { g.clearRect(0, 0, w, h); g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillStyle = '#f1d6a2'; g.font = '600 54px "IBM Plex Mono"'; try { g.letterSpacing = '14px'; } catch (e) { } g.fillText(text, w / 2, h / 2 + 4); });
const pull = (g, x, y, z) => g.add(mesh(new THREE.CapsuleGeometry(.018, .26, 6, 12).rotateZ(Math.PI / 2), mat.brass, x, y, z));
function cabinet(plan, label) {
  const { w: W, h: H, c: cells, top } = PLANS[plan], g = new THREE.Group(), slots = [];
  for (const s of [-1, 1]) wbox(g, wood, .16, H + .3, D + .06, s * (W / 2 + .08), H / 2, -D / 2 + .03);
  wbox(g, woodIn, W + .2, H + .2, .06, 0, H / 2, -D - .03);
  wbox(g, wood, W + .5, .12, D + .22, 0, H + .3, -D / 2 + .08); wbox(g, wood, W + .32, .24, D + .08, 0, H + .12, -D / 2 + .03);
  wbox(g, wood, W + .32, .34, D + .06, 0, -.17, -D / 2 + .03); wbox(g, mat.black, W + .1, .1, D - .1, 0, -.39, -D / 2);
  const n = Math.round(W / 2.2), dw = W / n; for (let i = 0; i < n; i++) { const x = -W / 2 + dw * (i + .5); wbox(g, wood, dw - .12, .24, .03, x, -.17, .07); pull(g, x, -.17, .11); }
  const s = new THREE.Mesh(new THREE.PlaneGeometry(2.4, .3), new THREE.MeshBasicMaterial({ map: sign(label), transparent: true })); s.position.set(0, H + .12, .08); g.add(s);
  for (const [cx, cy, cw, ch, kind] of cells) {
    const right = cx + cw < W - .01, below = cy + ch < H - .01, x0 = -W / 2 + cx + (cx > .01 ? T / 2 : 0), x1 = -W / 2 + cx + cw - (right ? T / 2 : 0), y1 = H - cy - (cy > .01 ? T / 2 : 0), y0 = H - cy - ch + (below ? T / 2 : 0), w = x1 - x0, h = y1 - y0, x = (x0 + x1) / 2;
    if (right) wbox(g, wood, T, ch, D, -W / 2 + cx + cw, H - cy - ch / 2, -D / 2);
    if (below) wbox(g, wood, cw, T, D - .04, -W / 2 + cx + cw / 2, H - cy - ch, -D / 2);
    if (kind === 'drawer') { const two = w > 1.9 ? 2 : 1, q = w / two; for (let i = 0; i < two; i++) { const dx = x0 + q * (i + .5); wbox(g, wood, q - .05, h - .05, .05, dx, y0 + h / 2, -.07); pull(g, dx, y0 + h / 2, -.03); } continue; }
    const p = new THREE.Mesh(new THREE.PlaneGeometry(w, h), poolMat); p.position.set(x, y0 + h / 2, -D + .012); g.add(p);
    const l = new THREE.Mesh(new THREE.BoxGeometry(w - .14, .018, .03), led); l.position.set(x, y1 - .015, -.12); g.add(l);
    if (kind === 'hero') { wbox(g, mat.marble, 1.5, .2, .95, x, y0 + .1, -.6); wbox(g, mat.marble, 1.18, .44, .75, x, y0 + .42, -.6); slots.hero = { x, y: y0 + .64, z: -.6, k: Math.min((w - .3) / .95, (h - .84) / 1.38), hero: true, plate: y0 + .42 }; continue; }
    for (let i = 0; i < kind; i++) {
      const q = w / kind, sx = x0 + q * (i + .5), k = Math.min((q - .14) / .95, (h - .14) / 1.06, 1.5), spare = h - .16 - k * 1.06, lift = spare > .3 ? Math.min(.6, spare * .62) : 0;
      if (lift) wbox(g, wood, .72 * k, lift, .66 * Math.min(1, k), sx, y0 + lift / 2, -.58); // a tall place gets a plinth
      slots.push({ x: sx, y: y0 + lift, z: -.58, k, floor: y0, face: below });
    }
  }
  for (const x of top || []) slots.push({ x, y: H + .36, z: -.52, k: 1.25, floor: H + .36, face: false, roof: true });
  slots.sort((a, b) => b.k - a.k); return { g, slots, W };
}

/* ---------------- fill the room ---------------- */
const NUM = ['', ' II', ' III', ' IV', ' V', ' VI', ' VII', ' VIII', ' IX', ' X', ' XI', ' XII'];
let items = [], cabinets = [], sel = null, hover = null, open = null, openT = 0, spin = 0, spinV = 0;
function place(item, slot, ci) {
  const M = item.locked ? mat.ghost : TIER[item.tier], B = item.locked ? mat.ghost : mat.marble;
  const o = item.decor ? THINGS[item.decor]() : SHAPES[item.shape](M, B, item), g = new THREE.Group(); g.add(o);
  const home = new THREE.Vector3(cabinets[ci].x + slot.x, slot.y, slot.z); g.position.copy(home); g.scale.setScalar(slot.k * (item.decor ? .92 : 1)); world.add(g);
  const sh = new THREE.Mesh(new THREE.PlaneGeometry(.9 * slot.k, .7 * slot.k), blobMat); sh.rotation.x = -Math.PI / 2; sh.position.set(home.x, home.y + .004, home.z); world.add(sh);
  const hit = new THREE.Mesh(new THREE.BoxGeometry(1.0, 1.12, .8), new THREE.MeshBasicMaterial({ visible: false })); hit.position.y = .53; g.add(hit);
  const it = { item, g, home, k: g.scale.x, cab: ci, hero: !!slot.hero, hit, lift: 0, turn: 0, h: item.tier === 'legend' ? 1.38 : 1 }; hit.userData.it = it;
  if (!item.decor && !slot.hero) { // the name plate; on a locked one it fills up with real progress
    const w = .5 * slot.k, y = slot.face ? slot.floor - T / 2 : slot.floor + .03, z = slot.face ? -.008 : slot.roof ? .06 : -.16, plate = mesh(new THREE.BoxGeometry(w, .045, .012), item.locked ? mat.black : mat.brass, home.x, y, z); world.add(plate); it.plate = plate; it.plateMat = plate.material;
    if (item.locked && item.have) { const f = item.have / item.need, b = mesh(new THREE.BoxGeometry(w * f, .024, .016), accent, home.x - w * (1 - f) / 2, y, z + .003); b.castShadow = false; world.add(b); }
  }
  items.push(it); return it;
}
function add(plan, name, title, note) { // the next piece of furniture along the wall
  const c = cabinet(plan, title), last = cabinets[cabinets.length - 1], x = last ? last.x + last.w / 2 + c.W / 2 + GAP : 0;
  c.g.position.x = x; world.add(c.g); cabinets.push({ name, note, x, w: c.W }); return c;
}
function build() {
  const keep = sel && sel.item.id; world.traverse(o => o.geometry && o.geometry.dispose()); world.clear(); items = []; cabinets = []; sel = hover = open = null; openT = 0; paint();
  const all = HONORS;
  const hero = all.find(x => x.centerpiece); let rest = all.filter(x => x !== hero);
  const first = add('honors', 'HONORS', 'HONORS', String(Math.min(room('honors'), rest.length) + (hero ? 1 : 0)));
  if (hero) place(hero, first.slots.hero, 0);
  const plate = new THREE.Mesh(new THREE.PlaneGeometry(1.1, .37), new THREE.MeshBasicMaterial({ transparent: true, map: tex(880, 296, (g, w, h) => {
    g.textAlign = 'center'; g.fillStyle = hero ? '#f4d9a4' : '#8f9aa8'; g.font = '700 78px "Space Grotesk"';
    const a = hero ? hero.title.split(' ') : ['Your', 'first', 'honor', 'stands', 'here'], cut = Math.ceil(a.length / 2); g.fillText(a.slice(0, cut).join(' '), w / 2, 92); g.fillText(a.slice(cut).join(' '), w / 2, 176);
    if (hero) { g.font = '600 62px "IBM Plex Mono"'; g.fillText(hero.when, w / 2, 262); } }) })); plate.position.set(first.slots.hero.x, first.slots.hero.plate, -.215); world.add(plate);
  // the largest places go to honors; ornaments keep the small ones until they are needed
  first.slots.forEach((s, i) => { const x = rest[i] || QUIET[first.slots.length - 1 - i]; if (x) place(x, s, 0); });
  rest = rest.slice(first.slots.length);
  for (let p = 0; rest.length; p++) { const plan = GROW[p % GROW.length], n = room(plan), c = add(plan, (NUM[p + 1] || ' ' + (p + 2)).trim(), 'HONORS' + (NUM[p + 1] || ' ' + (p + 2)), String(Math.min(n, rest.length))); rest.slice(0, n).forEach((x, i) => place(x, c.slots[i], cabinets.length - 1)); rest = rest.slice(n); }
  const ach = EARNED;
  const e = add('earned', 'EARNED', 'EARNED IN VIZOR', ach.filter(x => !x.locked).length + ' / ' + ach.length); ach.forEach((x, i) => place(x, e.slots[i], cabinets.length - 1));
  const l = add('low', 'SOUVENIRS', 'SOUVENIRS', ''), roof = l.slots.filter(s => s.roof), inside = l.slots.filter(s => !s.roof).sort((a, b) => a.x - b.x);
  [[0, roof[0]], [1, roof[1]], [4, inside[0]], [3, inside[1]], [2, inside[2]]].forEach(([i, s]) => place(DECOR[i], s, cabinets.length - 1));
  const end = cabinets[cabinets.length - 1].x, L = end + 50, wall = new THREE.Mesh(new THREE.PlaneGeometry(L, 24), wallMat), floor = new THREE.Mesh(new THREE.PlaneGeometry(L, 14), floorMat);
  wall.position.set(end / 2, 4, -D - .1); floor.rotation.x = -Math.PI / 2; floor.position.set(end / 2, -.44, 4); wall.receiveShadow = floor.receiveShadow = true; world.add(wall, floor);
  sel = items.find(i => i.item.id === keep) || items.find(i => i.hero) || items[0];
  tabs(); layout(); info();
}

/* ---------------- camera ---------------- */
let X = 0, goal = 0, dist = 9, viewW = 8, lo = 0, hi = 0, mx = 0, my = 0, tx = 0, ty = 0, dirty = true, running = false, asleep = true;
function kick() { dirty = true; if (running || asleep) return; running = true; last = performance.now(); requestAnimationFrame(loop); }
const target = i => clamp(cabinets[i].x, lo, hi), near = x => cabinets.reduce((b, c, i) => Math.abs(target(i) - x) < Math.abs(target(b) - x) - .01 ? i : b, 0);
function layout() {
  const w = stage.clientWidth, h = stage.clientHeight; if (!w || !h || !cabinets.length) return; renderer.setPixelRatio(Math.min(2, devicePixelRatio || 1)); renderer.setSize(w, h, false);
  camera.aspect = w / h; const t = Math.tan(camera.fov * Math.PI / 360), need = Math.max(4.95, 8.0 / camera.aspect); dist = need / 2 / t; viewW = need * camera.aspect; camera.updateProjectionMatrix();
  const a = cabinets[0], z = cabinets[cabinets.length - 1]; lo = Math.max(a.x, a.x - a.w / 2 - .55 + viewW / 2); hi = Math.min(z.x, z.x + z.w / 2 + .55 - viewW / 2); if (lo > hi) lo = hi = (lo + hi) / 2;
  goal = target(near(goal)); X = clamp(X, lo, hi); kick(); nav();
}
function go(i) {
  i = clamp(i, 0, cabinets.length - 1); goal = target(i); if (S.still) X = goal; kick(); nav();
  if (sel && sel.cab !== i) { sel = items.find(x => x.cab === i && x.hero) || items.find(x => x.cab === i && !x.item.decor) || items.find(x => x.cab === i) || sel; info(); }
}
function step(d) { const o = cabinets.map((c, i) => i); if (d < 0) o.reverse(); const i = o.find(i => (target(i) - goal) * d > .02); if (i !== undefined) go(i); }

/* ---------------- words around it ---------------- */
function tabs() { $('#cabs').innerHTML = cabinets.map((c, i) => `<button data-i="${i}">${c.name}${c.note ? ` <i>${c.note}</i>` : ''}</button>`).join(''); }
function nav() {
  document.querySelectorAll('#cabs button').forEach((b, i) => b.classList.toggle('on', Math.abs(cabinets[i].x - goal) + cabinets[i].w * .3 < viewW / 2));
  $('#prev').hidden = open || goal <= lo + .01; $('#next').hidden = open || goal >= hi - .01;
}
const meta = x => x.decor ? (x.room ? 'SOUVENIR' : 'ORNAMENT') : x.earned ? (x.locked ? `LOCKED ${x.have} / ${x.need}` : 'UNLOCKED') + ' \u00b7 ' + x.tier.toUpperCase() : x.tier.toUpperCase() + ' HONOR';
function info() {
  const it = hover || sel; if (!it) return; const x = it.item;
  $('#title').textContent = x.title; $('#line').textContent = x.room ? `Click to visit ${x.room}.` : x.line || 'Makes way for the next honor.'; $('#when').textContent = x.when || ''; $('#meta').textContent = meta(x);
  $('#card').hidden = !open; $('#strip').classList.toggle('dim', !!open);
  if (open) { const o = open.item; $('#ct').textContent = o.title; $('#cl').textContent = o.line; $('#cw').textContent = o.locked ? '' : o.when || ''; $('#cm').textContent = meta(o); $('#bar').hidden = !o.locked; $('#bar i').style.width = o.locked ? o.have / o.need * 100 + '%' : 0; }
}
function choose(it) { if (!it) return; const cab = it.cab; const l = goal - viewW / 2 + .8, r = goal + viewW / 2 - .8; if (it.home.x < l || it.home.x > r) go(cab); sel = it; kick(); info(); }
function take(it) {
  if (it.item.decor) { choose(it); if (it.item.room) say('room:' + it.item.room); return; }
  choose(it); hover = null; open = it; spin = -.35; spinV = 0; tag.hidden = true; info(); nav(); kick();
}
function back() { if (!open) return; closing = open; open = null; info(); nav(); kick(); }
let closing = null;

/* ---------------- input ---------------- */
const ray = new THREE.Raycaster(), P = new THREE.Vector2(), tag = $('#tag');
function pick(e) { const r = canvas.getBoundingClientRect(); P.set((e.clientX - r.left) / r.width * 2 - 1, 1 - (e.clientY - r.top) / r.height * 2); ray.setFromCamera(P, camera); const h = ray.intersectObjects(items.map(i => i.hit), false)[0]; return h ? h.object.userData.it : null; }
let down = null;
canvas.addEventListener('pointerdown', e => { down = { x: e.clientX, y: e.clientY, X: goal, last: e.clientX, moved: false }; canvas.setPointerCapture(e.pointerId); stage.focus({ preventScroll: true }); });
canvas.addEventListener('pointermove', e => {
  const r = canvas.getBoundingClientRect(); tx = clamp((e.clientX - r.left) / r.width * 2 - 1, -1, 1); ty = clamp((e.clientY - r.top) / r.height * 2 - 1, -1, 1); kick();
  if (down) {
    const dx = e.clientX - down.x; if (Math.abs(dx) > 5) down.moved = true;
    if (down.moved && open) { spin += (e.clientX - down.last) * .012; spinV = (e.clientX - down.last) * .012; }
    else if (down.moved) { X = goal = clamp(down.X - dx * viewW / r.width, lo - .8, hi + .8); tag.hidden = true; }
    down.last = e.clientX; return;
  }
  if (open) return; const h = pick(e); if (h !== hover) { hover = h; info(); } canvas.style.cursor = h ? 'pointer' : 'grab';
});
const up = e => { if (!down) return; const d = down; down = null; if (d.moved) { if (!open) { const dx = goal - d.X, n = near(goal); if (Math.abs(target(n) - d.X) > .05 || Math.abs(dx) < .9) go(n); else { goal = d.X; step(Math.sign(dx)); } } return; } if (open) return back(); const h = pick(e); if (h) take(h); };
canvas.addEventListener('pointerup', up); canvas.addEventListener('pointercancel', () => { if (down) { down = null; go(near(goal)); } });
canvas.addEventListener('pointerleave', () => { if (down) return; tx = ty = 0; hover = null; tag.hidden = true; info(); kick(); });
let wheelAt = 0; stage.addEventListener('wheel', e => { e.preventDefault(); if (open) return; const d = Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : e.deltaY, n = performance.now(); if (Math.abs(d) < 4 || n - wheelAt < 380) return; wheelAt = n; step(Math.sign(d)); }, { passive: false });
addEventListener('keydown', e => {
  const k = e.key; if (e.ctrlKey && k === 'Tab') { e.preventDefault(); say('tab'); return; } if (e.ctrlKey || e.altKey || e.metaKey) return; if (k === 'Escape') { open ? back() : say('leave'); return; } if ((k === 'Enter' || k === ' ') && e.target.closest && e.target.closest('button')) return; if (k === 'Enter' || k === ' ') { e.preventDefault(); open ? back() : sel && take(sel); return; }
  if (k === 'PageDown' || k === 'PageUp') { e.preventDefault(); back(); step(k === 'PageDown' ? 1 : -1); return; }
  const v = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, 1], ArrowDown: [0, -1] }[k]; if (!v || !sel) return; e.preventDefault();
  if (open) { if (v[0]) { spin += v[0] * .3; kick(); } return; }
  let best = null, bs = 1e9; for (const i of items) { if (i === sel) continue; const dx = i.home.x - sel.home.x, dy = i.home.y - sel.home.y, a = dx * v[0] + dy * v[1], b = Math.abs(v[0] ? dy : dx); if (a < .2) continue; const c = a + b * 2.2; if (c < bs) { bs = c; best = i; } } hover = null; choose(best);
});
$('#prev').onclick = () => step(-1); $('#next').onclick = () => step(1); $('#put').onclick = back;
$('#cabs').onclick = e => { const b = e.target.closest('button'); if (b) { back(); go(+b.dataset.i); } };

/* ---------------- frame ---------------- */
const veil = new THREE.Mesh(new THREE.PlaneGeometry(40, 30), new THREE.MeshBasicMaterial({ color: 0x000000, transparent: true, opacity: 0, depthWrite: false })); veil.position.z = -5.6; veil.renderOrder = 5; camera.add(veil);
const v3 = new THREE.Vector3(), q = new THREE.Quaternion(); let last = performance.now();
function loop(now) { frame(now); if (dirty && !asleep) requestAnimationFrame(loop); else running = false; }
function frame(now) {
  const dt = Math.min(.05, (now - last) / 1000); last = now;
  const e = k => S.still ? 1 : 1 - Math.exp(-dt * k); let busy = false; const ease = (a, b, k) => { const n = a + (b - a) * e(k); if (Math.abs(n - b) > .0004) busy = true; return Math.abs(n - b) <= .0004 ? b : n; };
  if (!dirty) return;
  if (!down || open) X = ease(X, goal, 7); const f = S.still || open ? 0 : 1; mx = ease(mx, tx * f, 6); my = ease(my, ty * f, 6);
  const a = mx * .13, b = .035 - my * .055, cy = 1.78; camera.position.set(X + Math.sin(a) * dist, cy + Math.sin(b) * dist, Math.cos(a) * Math.cos(b) * dist - .3); camera.lookAt(X, cy, -.3); camera.updateMatrixWorld();
  key.position.set(X + 1.6 - mx * 1.2, 5.6, 9.2); key.target.position.set(X, 1.5, -.6);
  openT = ease(openT, open ? 1 : 0, 8); if (!open && openT < .001) closing = null; veil.material.opacity = openT * .9;
  if (open && !down && !S.still && Math.abs(spinV) > .0005) { spin += spinV; spinV *= .94; busy = true; }
  const front = open || closing, half = Math.tan(camera.fov * Math.PI / 360) * 4.2;
  for (const i of items) {
    const on = i === hover || (i === sel && !hover && !open); i.lift = ease(i.lift, on ? 1 : 0, 10); i.turn = ease(i.turn, i === hover ? -.45 + mx * .3 : 0, 7);
    if (i.plate) i.plate.material = i === sel && !i.item.locked ? accent : i.plateMat;
    i.g.position.copy(i.home); i.g.position.z += i.lift * .1; i.g.rotation.set(0, i.turn, 0); i.g.scale.setScalar(i.k * (1 + i.lift * .035));
    const lifted = i === front; if (lifted) {
      const k = half * 1.45 / i.h; v3.set(-half * camera.aspect * .42, -half * .73, -4.2).applyMatrix4(camera.matrixWorld);
      i.g.position.lerp(v3, openT); q.copy(camera.quaternion); i.g.quaternion.slerp(q.multiply(new THREE.Quaternion().setFromEuler(new THREE.Euler(.1, spin, 0))), openT); i.g.scale.setScalar(i.k + (k - i.k) * openT);
    }
    if (i.lifted !== lifted) { i.lifted = lifted; i.g.traverse(o => { if (o.isMesh || o.isLine) o.renderOrder = lifted ? 6 : 0; }); }
  }
  renderer.render(scene, camera);
  if (hover && !open && !(down && down.moved)) { v3.copy(hover.home); v3.y += hover.k * hover.h + .1; v3.project(camera); tag.hidden = false; tag.textContent = hover.item.title; const w = stage.clientWidth, tw = tag.offsetWidth / 2 + 6; tag.style.left = clamp((v3.x + 1) / 2 * w, tw, w - tw) + 'px'; tag.style.top = Math.max(4, (1 - v3.y) / 2 * stage.clientHeight - 20) + 'px'; } else tag.hidden = true;
  dirty = busy || !!down;
}

/* ---------------- Vizor ---------------- */
new ResizeObserver(layout).observe(stage);
const fonts = Promise.all(['500 13px "Space Grotesk"', '700 78px "Space Grotesk"', '400 11px "IBM Plex Mono"', '600 54px "IBM Plex Mono"'].map(f => document.fonts.load(f)));
let shown = '';
async function fill(d) { // the whole contents at once; built again only when something in it is different
  await fonts; asleep = false; const now = JSON.stringify(d); if (now === shown) { kick(); return; } shown = now;
  HONORS = d.honors; EARNED = d.earned.map(x => ({ ...x, earned: true })); S.skin = SKINS[d.skin] ? d.skin : 'oblivion'; S.still = !!d.still; document.body.dataset.skin = S.skin; build(); kick(); requestAnimationFrame(() => requestAnimationFrame(() => say('ready')));
}
if (window.chrome && chrome.webview) { chrome.webview.addEventListener('message', e => { const d = e.data; if (d.type === 'fill') fill(d); else if (d.type === 'sleep') { asleep = true; back(); } }); say('hello'); }
canvas.addEventListener('webglcontextlost', e => { e.preventDefault(); say('lost'); });
window.cab = { fill, settle(n = 120) { dirty = true; for (let i = 0; i < n; i++) frame(last + 16); }, tilt(x, y) { tx = x; ty = y; kick(); }, point(it) { hover = it; info(); kick(); }, go, take, back, get items() { return items; }, get cabinets() { return cabinets; }, get open() { return open; }, get running() { return running; } };
