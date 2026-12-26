// Cuts five animations of ascii-magic-art (MIT) down to their pictures and packs them into assets/ascii/ascii.bin.
// The invented words of the originals are left out; Vizor writes its own, real ones beside the picture.
// node scripts/bake_ascii.mjs <folder with pieces/ and lib/> <out file>
import { deflateRawSync } from "node:zlib";
import { writeFileSync } from "node:fs";
import { pathToFileURL } from "node:url";
const [src, out] = process.argv.slice(2);
const range = (from, to, step) => { const l = []; for (let t = from; t < to - 1e-9; t += step) l.push(t); return l; };
// x, y, w, h: the picture inside the piece. blank: a box whose content is dropped. times: the moments that are kept.
const jobs = [
  { name: "folder", slug: "empty-cobweb-folder", x: 14, y: 1, w: 40, h: 12, times: range(0, 12, 0.1), loop: true, blank: [23, 9, 9, 1] },
  // 30 seconds of sand in 60 steps, each with four frames for the falling grain.
  { name: "sand", slug: "empty-rate-limited", x: 6, y: 2, w: 15, h: 13, times: range(0, 29.5, 0.5).flatMap((t) => [0, 0.1, 0.2, 0.3].map((d) => t + d)) },
  { name: "smoke", slug: "empty-smoking-server", x: 17, y: 1, w: 30, h: 13, times: range(0, 9, 0.1), loop: true, blank: [26, 11, 6, 1] },
  { name: "bars", slug: "empty-reconnecting", x: 15, y: 2, w: 23, h: 10, times: range(0, 20, 0.12), until: /back|online|connected/i },
  { name: "done", slug: "empty-task-confetti", x: 1, y: 1, w: 54, h: 9, times: range(2, 7, 0.1), blank: [14, 3, 28, 5] },
];
const lum = (h) => { const [r, g, b] = [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16)); return (0.3 * r + 0.59 * g + 0.11 * b) / 255; };
const chunks = []; const u16 = (v) => { const b = Buffer.alloc(2); b.writeUInt16LE(v); chunks.push(b); };
const str = (s) => { const b = Buffer.from(s, "utf8"); u16(b.length); chunks.push(b); };
u16(jobs.length);
for (const j of jobs) {
  const m = await import(pathToFileURL(src + "/pieces/" + j.slug + ".js")); const frame = m.default(); const { cols, palette } = m.meta;
  const text = (f) => (typeof f === "string" ? f : f.text ?? f.chars ?? f.ch), tint = (f) => f.colors ?? f.color ?? f.co ?? "";
  const flat = (s) => (Array.isArray(s) ? s.join("") : s).replace(/\n/g, "");
  const shots = [];
  for (const t of j.times) {
    const f = frame(t), a = [...flat(text(f))], c = [...flat(tint(f))]; if (j.until && shots.length > 20 && j.until.test(a.join(""))) break;
    const ch = [], lv = [];
    for (let y = 0; y < j.h; y++) for (let x = 0; x < j.w; x++) {
      const X = x + j.x, Y = y + j.y, i = Y * cols + X, off = j.blank && X >= j.blank[0] && Y >= j.blank[1] && X < j.blank[0] + j.blank[2] && Y < j.blank[1] + j.blank[3];
      ch.push(off ? " " : a[i] ?? " "); const p = palette[c[i]]; lv.push(p ? Math.max(1, Math.round(lum(p) * 15)) : 9);
    }
    shots.push({ ch, lv });
  }
  let n = shots.length;
  if (j.loop) { // end where the picture is closest to the start
    let best = 1e9; for (let k = Math.floor(shots.length / 3); k < shots.length; k++) { const d = shots[k].ch.reduce((s, v, i) => s + (v !== shots[0].ch[i]), 0); if (d < best) { best = d; n = k; } }
    console.log(j.name, "loop differs in", best, "cells");
  }
  const table = [...new Set(shots.slice(0, n).flatMap((s) => s.ch))]; str(j.name); u16(j.w); u16(j.h); u16(n); str(table.join(""));
  for (const s of shots.slice(0, n)) chunks.push(Buffer.from(s.ch.map((v) => table.indexOf(v))), Buffer.from(s.lv));
  console.log(j.name, j.w + "x" + j.h, n, "frames,", table.length, "characters"); console.log(Array.from({ length: j.h }, (_, y) => shots[Math.min(n - 1, 12)].ch.slice(y * j.w, (y + 1) * j.w).join("")).join("\n"));
}
const z = deflateRawSync(Buffer.concat(chunks), { level: 9 }); writeFileSync(out, z); console.log(z.length, "bytes");
