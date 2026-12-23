# Jev Palette

Tray quick-ask palette native untuk Windows (.NET WinForms, satu exe kecil). Tetap hidup di system tray, muncul lewat shortcut global, dan memakai OpenCode Go untuk menjawab.

- **Ringan**: 1 proses, ~30–50 MB RAM, exe ~145 KB, tanpa Electron/Node.
- **Cepat**: window native muncul instan; jawaban streaming.
- **Dua shortcut global**:
  - `Ctrl+Alt+Space` — tanya teks biasa. Jev (`jev-1.14`, System One) memilih: jawab langsung, tawarkan multiple-choice, atau lempar ke model pilihanmu (`deepseek-v4.1-flash` default).
  - `Ctrl+Alt+M` — screenshot monitor saat ini dilampirkan, lalu langsung tanya model vision (`muse-ember-1.1-free` default, ~5–8 dtk) tentang apa yang ada di layar.

```
Ctrl+Alt+Space ──► Jev 1.14 (~0.4s) ──► direct  → skill lokal (instan)
                                     ├─► clarify → multiple-choice
                                     └─► model   → deepseek-v4.1-flash (streaming)

Ctrl+Alt+M ──► screenshot monitor ──► model vision (muse-ember-1.1-free)
```

## Peran Jev

`jev-1.14` lewat OpenCode Go adalah model *decision* (System One): outputnya `choice`, `noul` (ya/tidak), atau `score`, bukan teks bebas. Jadi Jev dipakai sebagai **router + penilai**:

| Mode Jev | Artinya | Dikerjakan oleh |
|---|---|---|
| `direct` | Bisa dijawab skill lokal: sapaan, jam, tanggal WIB, aritmetika, persen, konversi satuan | App (tanpa model, ~0.4s) |
| `clarify` | Pertanyaan ambigu → tampil 2–4 opsi klarifikasi | Jev menandai; opsi di-generate model pilihan |
| `model` | Butuh jawaban model AI | Model chat pilihan (streaming) |

Jika Jev memilih `direct` tapi tidak ada skill lokal yang cocok, app fallback ke model. Jika API Jev gagal/timeout (15 dtk), app lanjut ke model dengan catatan.

Untuk shortcut monitor, routing Jev dilewati: screenshot langsung dikirim ke model vision dengan `reasoning_effort: low`.

## Menjalankan

Prasyarat: sudah login OpenCode Go (`opencode auth login`) atau isi API key di Pengaturan. Urutan sumber key:

1. `apiKey` di config app
2. `~/.local/share/opencode/auth.json` → `opencode-go.key` (default, ikut login CLI)
3. environment `OPENCODE_API_KEY`

> `OPENCODE_API_KEY` di shell bisa kedaluwarsa; app sengaja memprioritaskan key dari `auth.json`.

Klik dua kali **`start.vbs`** (menjalankan `JevPalette.exe --hidden` tanpa jendela terminal). App hanya ada di tray sampai shortcut ditekan.

Aktifkan **Pengaturan → Mulai otomatis saat login** kalau mau selalu jalan setelah login (menulis `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\JevPalette`).

## Shortcut & interaksi

- `Ctrl+Alt+Space` — buka/tutup palette (bisa diganti di Pengaturan, format Electron/akselerator: `CommandOrControl+Alt+Space`).
- `Ctrl+Alt+M` — tanya tentang isi monitor sekarang (screenshot otomatis; bisa diganti).
- `Enter` — kirim pertanyaan; `Esc` — batal saat menunggu / tutup palette.
- `Alt+1…4` — pilih opsi klarifikasi.
- Klik item riwayat untuk mengulang pertanyaan.
- `Salin` menyalin jawaban; `Ulangi` mengirim ulang pertanyaan terakhir.
- Klik kiri tray = buka/tutup palette; klik kanan = menu (Buka, Tanya tentang Monitor, Pengaturan, Model jawaban, Router Jev, Autostart, Keluar).
- Palette otomatis sembunyi saat kehilangan fokus.

## Pengaturan

- Shortcut teks & shortcut monitor
- Model jawaban (chat) dan model monitor (vision) — daftar dari `GET /models` OpenCode Go, ada tombol muat ulang
- Router Jev on/off, multiple-choice saat ambigu on/off, mulai otomatis saat login
- API key OpenCode Go opsional (ditulis ke config lokal) + hapus key tersimpan

Data lokal: `%APPDATA%\jev-palette\config.json`, `history.json`, `models.json`, `debug.log` (hanya event hotkey, bukan isi pertanyaan).

## Integrasi OpenCode Go

Base URL default: `https://opencode.ai/zen/go/v1`.

**Jev (System One)** — `POST /systemone`, model `jev-1.14`:

```json
{
  "model": "jev-1.14",
  "state": { "query": "...", "now": { "...": "..." }, "recent": [] },
  "questions": {
    "mode": { "type": "choice", "instructions": "...", "criteria": { "direct": "...", "clarify": "...", "model": "..." } },
    "local_intent": { "type": "choice", "instructions": "...", "criteria": { "none": "...", "greeting": "...", "time": "...", "date": "...", "math": "...", "unit": "..." } }
  }
}
```

**Chat streaming** — `POST /chat/completions`, header wajib `x-opencode-session: <uuid>`:

```json
{ "model": "deepseek-v4.1-flash", "messages": [...], "stream": true }
```

`reasoning_content` dari SSE diabaikan; hanya `delta.content` yang ditampilkan dan ditampung.

**Tanya monitor** — pesan `user` multimodal OpenAI-compatible:

```json
{"role":"user","content":[
  {"type":"text","text":"Jelaskan apa yang sedang terlihat di monitor saya..."},
  {"type":"image_url","image_url":{"url":"data:image/jpeg;base64,..."}}
]}
```

Screenshot monitor diambil dengan `Graphics.CopyFromScreen` (monitor tempat kursor berada), diskalakan maks 1280 px, JPEG q75, lalu dikirim dengan `reasoning_effort: "low"`.

## Build

Butuh `.NET Framework 4.x` (sudah ada di Windows 10/11). Tanpa dependency eksternal.

```bat
scripts\build.bat
```

Isinya: compile `src\*.cs` dengan `csc.exe` (`/target:winexe`, `/win32icon:assets\icon.ico`) menghasilkan `JevPalette.exe`, lalu jalankan `JevPalette.exe --selftest` (21 assertion: skill lokal, parser klarifikasi, shortcut, payload).

Ikon (mark `J_` monokrom) di-generate oleh `scripts/generate_icon.py`: `uv run --no-project --with pillow python scripts/generate_icon.py`.

Preview UI tanpa network/tray (dev-only, tidak ganggu instance yang jalan):

```bat
JevPalette.exe --demo home|answer|direct|clarify|error|busy|settings --shot C:\path\out.png
JevPalette.exe --demo motion   :: catat frame pacing animasi ke debug.log ("bench ...")
```

## Desain

Tema minimalis hitam-putih ("Ink & Caret"); token, komponen, dan aturan motion ada di `DESIGN.md` (+ `.impeccable/design.json`). Tidak ada warna selain skala abu ink→paper; state dibedakan lewat bentuk dan teks. Semua animasi time-based (~60 fps) dan otomatis mati kalau Windows "Animation effects" dimatikan.

## Struktur

```
jev-palette/
├── JevPalette.exe           hasil build (native, ~145 KB)
├── start.vbs                launcher tanpa konsol
├── src/
│   ├── Program.cs           entry point, single-instance mutex, DPI aware
│   ├── PaletteForm.cs       UI WinForms custom-painted + tray + hotkey + orkestrasi
│   ├── ApiClient.cs         OpenCode Go: /models, /systemone, /chat/completions SSE, multimodal
│   ├── QuickAnswers.cs      skill lokal deterministik + parser aritmetika aman
│   ├── Config.cs            config/history/model cache, resolusi API key
│   ├── SelfTest.cs          self-test (`--selftest`)
│   └── build.rsp            argumen csc
├── assets/                  ikon (icon.ico, icon.png, tray.png)
├── scripts/                 generate_icon.py, build.bat
├── DESIGN.md                design system (token, komponen, motion)
└── README.md
```

## Batasan

- Jev tidak bisa menulis jawaban bebas; jawaban faktual tetap dari model chat.
- Model monitor default `muse-ember-1.1-free` dipilih karena cepat (~5–8 dtk) dan gratis; bisa diganti di Pengaturan.
- Konteks percakapan (`recent`) hanya in-memory selama app jalan; riwayat jawaban disimpan lokal.
- Semua pertanyaan + screenshot dikirim ke OpenCode Go.
