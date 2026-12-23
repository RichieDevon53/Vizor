using System.Collections.Generic;

namespace Inky
{
    /* Interface language. The code is written in English; other languages are lookup tables,
       and a missing entry simply falls back to English. */
    public static class Lang
    {
        public static bool Indonesian;

        public static string T(string english)
        {
            string s;
            return Indonesian && Id.TryGetValue(english, out s) ? s : english;
        }

        static readonly Dictionary<string, string> Id = new Dictionary<string, string>
        {
            { "Ask about this screen", "Tanya soal layar ini" },
            { "Ask anything", "Tanya apa saja" },
            { "Question", "Pertanyaan" },
            { "Recent", "Riwayat terakhir" },
            { "Clear", "Bersihkan" },
            { "Nothing here yet. Answers are written in the corner of your screen.", "Belum ada riwayat. Jawaban akan ditulis di pojok kanan bawah layar." },
            { "Settings", "Pengaturan" },
            { "Close", "Tutup" },
            { "Ask shortcut", "Shortcut tanya" },
            { "Ask about screen shortcut", "Shortcut tanya soal layar" },
            { "Answer model", "Model jawaban" },
            { "Screen model (must read images)", "Model untuk layar (bisa baca gambar)" },
            { "Answers fade after", "Jawaban hilang setelah" },
            { "Answer position", "Posisi jawaban" },
            { "Answer text size", "Ukuran teks jawaban" },
            { "Animation", "Animasi" },
            { "Language", "Bahasa" },
            { "The model stopped partway through. Try again, or pick another model in Settings.", "Model berhenti di tengah jawaban. Coba lagi, atau ganti model di Pengaturan." },
            { "Zoom in on the part you ask about (Jev)", "Perbesar bagian layar yang ditanyakan (Jev)" },
            { "Circle it on screen when I ask where", "Lingkari di layar kalau ditanya letaknya" },
            { "Start at login", "Mulai otomatis saat login" },
            { "API address (OpenAI-compatible)", "Alamat API (kompatibel OpenAI)" },
            { "Save", "Simpan" },
            { "Reload models", "Muat ulang model" },
            { "Remove saved key", "Hapus key tersimpan" },
            { "This screen is only sent when you press Enter", "Layar ini baru dikirim setelah kamu menekan Enter" },
            { "Remove screen", "Lepas layar" },
            { "Shortcut not recognised: ", "Format shortcut tidak dikenali: " },
            { " could not be registered. Another app may be using it.", " gagal didaftarkan (mungkin dipakai aplikasi lain)." },
            { "Ask   ", "Tanya   " },
            { "Ask about screen   ", "Tanya soal Layar   " },
            { "Settings…", "Pengaturan…" },
            { "No models yet", "Belum ada model" },
            { "Zoom in on screen details (Jev)", "Perbesar bagian layar (Jev)" },
            { "Quit", "Keluar" },
            { "  screen ", "  layar " },
            { "Screen  ", "Layar  " },
            { "Local", "Lokal" },
            { "Automatic, by answer length", "Otomatis, sesuai panjang jawaban" },
            { "10 seconds", "10 detik" },
            { "20 seconds", "20 detik" },
            { "40 seconds", "40 detik" },
            { "1 minute", "1 menit" },
            { "2 minutes", "2 menit" },
            { "Never, keep until closed", "Jangan hilang sendiri" },
            { "Bottom right", "Kanan bawah" },
            { "Bottom left", "Kiri bawah" },
            { "Small", "Kecil" },
            { "Large", "Besar" },
            { "Fast", "Cepat" },
            { "Off", "Mati" },
            { "saved here", "dari pengaturan ini" },
            { "from OpenCode login", "dari login OpenCode CLI" },
            { "from OPENCODE_API_KEY", "dari OPENCODE_API_KEY" },
            { "not set", "belum ada" },
            { "Saved", "Tersimpan" },
            { "Saved API key removed", "API key tersimpan dihapus" },
            { "Loading models…", "Memuat daftar model…" },
            { " models loaded", " model dimuat" },
            { "Could not load models", "Gagal memuat model" },
            { "just now", "baru saja" },
            { " min ago", " mnt lalu" },
            { " h ago", " jam lalu" },
            { "Attached screenshot", "Screenshot layar terlampir" },
            { "Looking at your screen", "Melihat layar" },
            { "Thinking", "Berpikir" },
            { "Reading the details", "Membaca detail" },
            { "local", "lokal" },
            { "Stop", "Berhenti" },
            { "Try again", "Coba lagi" },
            { "Copy", "Salin" },
            { "Follow up", "Tanya lagi" },
            { "Copied", "Tersalin" },
            { "Copy failed", "Gagal menyalin" },
            { "stopped", "dihentikan" },
            { "No OpenCode API key found. Add one in Settings, or sign in with `opencode auth login`.", "API key OpenCode belum ada. Isi di Pengaturan, atau login lewat `opencode auth login`." },
            { "The model sent no answer. Try again, or pick another model in Settings.", "Model tidak mengirim jawaban. Coba lagi, atau ganti model di Pengaturan." },
            { "Could not reach the model server. Check your connection or the API address, then try again.", "Tidak bisa terhubung ke server model. Cek internet atau alamat API, lalu coba lagi." },
            { "The model took too long to respond. Try again, or pick another model in Settings.", "Model terlalu lama merespons. Coba lagi, atau ganti model di Pengaturan." },
            { "**Could not answer**\n", "**Gagal menjawab**\n" },
            { "**Could not capture the screen**\nTry again. Protected apps sometimes block screenshots.", "**Layar tidak bisa diambil**\nCoba lagi. Aplikasi yang dilindungi kadang memblokir screenshot." },
        };
    }
}
