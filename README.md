# Inky

Tanya AI dari mana saja di Windows, termasuk soal apa yang ada di layarmu. Jawabannya ditulis dengan tinta di atas sapuan kuas putih di pojok layar, tanpa mengganggu pekerjaanmu.

App tray native (.NET Framework WinForms), satu file exe, tanpa dependency.

## Cara pakai

| Shortcut | Fungsi |
|---|---|
| `Ctrl+Alt+Space` | Tanya apa saja |
| `Ctrl+Alt+M` | Lampirkan layar, lalu ketik pertanyaan soal layar itu |
| `Enter` | Kirim |
| `Esc` di palette | Tutup palette dan jawaban |

- Screenshot baru dikirim setelah kamu menekan Enter. **Lepas layar** membatalkannya.
- Jawaban memudar sendiri setelah beberapa saat. Arahkan mouse ke jawaban untuk menahannya.
- **Tanya lagi** melanjutkan percakapan, dengan layar yang sama kalau pertanyaannya soal layar.
- Klik item riwayat untuk membuka lagi jawabannya.
- Jam, tanggal, hitungan, dan konversi satuan sederhana dijawab langsung tanpa AI.

## Menjalankan

Butuh Windows 10/11 dengan .NET Framework 4.x.

```bat
scripts\build.bat
start.vbs
```

Lalu siapkan model, pilih salah satu:

- **OpenCode Go** (default): login dengan `opencode auth login`, atau isi API key di Pengaturan.
- **Server lain yang kompatibel dengan OpenAI**: isi alamat API, API key, dan model di Pengaturan. Server lokal boleh tanpa key. Jalur ini belum diuji dengan setiap provider.

Login OpenCode hanya dipakai untuk `opencode.ai`, tidak pernah dikirim ke server lain.

## Pengaturan

Shortcut, model jawaban, model layar, lama jawaban tampil, posisi (kanan atau kiri bawah), ukuran teks, animasi, alamat API, dan mulai otomatis saat login.

**Perbesar bagian layar yang ditanyakan** memakai [Jev](https://docs.typesafe.ai/) untuk mencari area yang relevan, lalu mengirim perbesarannya supaya teks kecil lebih terbaca. Hanya aktif di OpenCode dan untuk layar yang lebih lebar dari 1280 px. Fitur gambar Jev masih eksperimental; kalau gagal, Inky memakai screenshot biasa.

## Privasi

- Pertanyaan dan screenshot yang kamu kirim diteruskan ke penyedia model pilihanmu. Kebijakan penyimpanan datanya mengikuti penyedia itu.
- Riwayat teks disimpan lokal di `%APPDATA%\inky`. Screenshot hanya ada di memori.
- API key yang diisi di Pengaturan disimpan sebagai teks biasa di `%APPDATA%\inky\config.json`.

## Pengembangan

```bat
Inky.exe --selftest > hasil.txt
Inky.exe --demo ink --shot C:\path\ink.png
```

State demo: `home`, `screen`, `settings`, `ink`, `inklong`, `inkerror`, `inkfade`, dan `live` (mengirim request sungguhan; pakai `--ask` dan `--image`).

Aturan visual ada di [DESIGN.md](DESIGN.md). Ikon dibuat dengan `uv run --no-project --with pillow python scripts/generate_icon.py`.

Inky adalah project pribadi, tidak berafiliasi dengan OpenCode atau TypeSafe AI.
