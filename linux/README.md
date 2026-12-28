# Wingmate untuk Linux

> **Status: eksperimental.** Diuji otomatis di layar virtual Ubuntu 24.04 (X11, Openbox), termasuk dengan kalkulator GNOME dan gedit. Belum pernah dipakai di desktop sungguhan, dan mikrofon serta suara baru diuji dengan tiruan. Jangan mulai dari akun atau data penting.

## Pasang

Butuh Python 3.10 ke atas. Dari folder ini:

```sh
./install.sh
```

Kalau ada paket yang kurang, ia menyebutkan perintah untuk memasangnya lalu berhenti. Semuanya dipasang di folder rumahmu, tanpa sudo. Hasilnya perintah `~/.local/bin/wingmate`, menu **Wingmate**, dan pendaftaran ke Claude Code kalau ada. AI lain memakai `/home/NAMA/.local/bin/wingmate mcp`.

Cek dengan `wingmate doctor`.

## X11 atau Wayland

| | X11 | Wayland |
|---|---|---|
| Membaca jendela, menekan tombol, mengisi kolom | Ya | Ya, belum diuji |
| Mouse, tombol, seret, gambar, screenshot | Ya | Tidak |
| Esc dua kali, dan berhenti saat kamu mengetik | Ya | **Tidak** |

Banyak distro memakai Wayland secara bawaan. Kalau bisa, pilih sesi **X11** atau **Xorg** di layar masuk. Ubuntu dan Fedora versi baru mungkin sudah tidak menyediakannya untuk GNOME; desktop seperti Xfce masih memakainya.

Peramban dan aplikasi Electron mungkin perlu dibuka ulang supaya isinya terbaca.

## Jendela kecil

Jalankan `wingmate`. Jendelanya mulai di kanan atas dan bisa diseret. **Sebelum kamu menekan Start, AI mana pun tidak bisa melihat atau mengerjakan apa-apa.** Permintaan yang kamu ketik sendiri menyalakannya hanya untuk permintaan itu. Untuk ngobrol, nyalakan mikrofon lalu tekan **Start**. Program yang bebas berjalan di akunmu bisa memalsukan tanda "Start". Contoh tampilannya: `wingmate demo`.

- **Chat** berisi percakapan dan kolom ketik; panah di kanan melipatnya. **Routines** menjalankan pekerjaan tersimpan, **Activity** mencatat apa yang dikerjakan AI (teks ketikan hanya dicatat panjangnya), **Setup** mengatur AI, bahasa, dan tampilan.
- **Tombol matahari/bulan** membuka geseran Day, Auto, Night.
- **–** mengecilkan jendela, klik sayapnya untuk membuka lagi. **×** menghentikan Wingmate dan menyembunyikan jendela; jalankan `wingmate` lagi untuk membukanya. Klik kanan pada jendela untuk keluar sepenuhnya.
- **AI yang terpasang** muncul dengan titik hijau (tersambung atau sedang dipilih) atau merah. Klik yang merah untuk menyalin perintah sambungnya.
- Jendela tembus pandang kalau desktopmu punya compositor. Latarnya hanya diburamkan di KDE, dan itu belum diuji.
- **Jawaban suara** memakai `spd-say` atau `espeak-ng`.
- **Bicara** butuh [whisper.cpp](https://github.com/ggml-org/whisper.cpp) dan satu model. Suaramu diproses di komputer ini. Tanpa itu, mengetik tetap bisa.

## Konfigurasi

Opsional, di `~/.config/wingmate/config.json`. Isinya sama dengan versi macOS, hanya aplikasi ditulis dengan nama prosesnya.

```json
{
  "language": "id-ID",
  "whisper": { "exe": "/home/NAMA/whisper/whisper-cli", "model": "/home/NAMA/whisper/ggml-small.bin" },
  "api": "http://localhost:11434/v1", "model": "qwen3:30b", "context": 40000
}
```

AI yang menjawab dipilih di **Setup**, atau lewat `"brain"`: `claude/sonnet`, `codex/…`, `qwen/…`, `gemini/…`, `ollama/…`, `lmstudio/…`, `jan/…`, `llamacpp/…`. `wingmate models` menampilkan yang ada di komputer ini, dan `wingmate ask "…" codex/…` memakainya sekali saja. Tanpa `brain`, `api` di atas yang dipakai; tanpa keduanya, Claude Code. Kunci di `apiKeyFile` hanya dikirim ke `api` milikmu.

## Pengembangan

```sh
python3 tests/test_core.py                              # aturan inti, jalan di mana saja
python3 e2e.py --smoke                                  # protokol saja
tests/headless.sh python3 e2e.py --headless             # semua langkah, di layar virtual
tests/headless.sh python3 tests/app_check.py            # jendela kecil, dengan model dan mikrofon tiruan
```

`headless.sh` butuh `xvfb openbox picom dbus-x11 xdotool`.

## Copot

```sh
claude mcp remove --scope user wingmate
rm -r ~/.local/bin/wingmate ~/.local/share/wingmate ~/.local/share/applications/wingmate.desktop
```
