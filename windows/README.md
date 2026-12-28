# Wingmate untuk Windows

> **Status: eksperimental.** Membaca jendela, klik, ketik, menu, menyeret, dan rutinitas diuji otomatis di Windows sungguhan (mesin uji GitHub). Mikrofon, dan Codex, Qwen, atau Gemini di Windows belum pernah dicoba, dan belum ada orang yang memakainya sehari-hari. Jangan mulai dari akun atau data penting.

## Pasang

Butuh Windows 10 versi 2004 ke atas atau Windows 11, dan .NET 8 SDK. Dari folder ini, di PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

Ini memasang ke `%LOCALAPPDATA%\Wingmate`, menambah **Wingmate** di menu Start, dan mendaftarkannya ke Claude Code kalau ada. AI lain memakai perintah `%LOCALAPPDATA%\Wingmate\wingmate.exe mcp` (tulis jalur lengkapnya).

Cek dengan `wingmate.exe doctor`. Folder itu tidak ditambahkan ke PATH, jadi tulis jalur lengkapnya.

## Jendela kecil

Buka **Wingmate** dari menu Start. Jendelanya mulai di kanan atas dan bisa diseret. Isinya empat tab: **Chat** (percakapan dan kotak ketik), **Routines** (rutinitas sekali klik), **Activity** (300 tindakan terakhir; teks yang diketik hanya dicatat panjangnya), dan **Setup**.

**Start adalah sakelar utama.** Sebelum ditekan, tidak ada AI yang bisa melihat atau mengerjakan apa pun. AI yang mencoba akan ditolak, dan jendela kecil muncul supaya kamu bisa memilih. **Stop**, Esc dua kali, atau menutup jendela mematikannya lagi, juga di tengah pekerjaan.

**Tombol mikrofon** mati dari awal dan pilihanmu diingat. Kalau mati, AI boleh bekerja dan kamu bisa mengetik, tetapi tidak ada yang didengarkan. Kalau nyala, kamu bisa ngobrol. Setelah 3 menit hening atau kalau ada masalah, hanya mikrofonnya yang mati.

Mengetik permintaan atau menekan **Ctrl+Alt+Space** saat mati menyalakan Wingmate untuk satu permintaan itu saja.

> Batasnya: sakelar ini menahan AI yang memakai Wingmate. Program lain yang punya akses penuh ke akunmu bisa memalsukannya, atau mengendalikan komputer tanpa Wingmate.

Bingkai neon oranye redup selama aktif dan berdenyut saat komputer dikendalikan. Lihat contohnya: `wingmate.exe demo`.

**Jawaban suara** memakai suara bawaan Windows. Kalau suara Indonesia belum ada, jawaban hanya ditulis. Tambahkan di Settings > Time & language > Speech.

**Bicara** butuh [whisper.cpp](https://github.com/ggml-org/whisper.cpp), karena pengenalan suara bawaan Windows umumnya tidak punya bahasa Indonesia. Suaramu diproses di komputer ini. Unduh programnya dan satu model, lalu isi `whisper` di konfigurasi. Tanpa itu, mengetik tetap bisa.

**Tombol –** mengecilkan jendela; klik logonya untuk membuka lagi. Titik merah berarti ada jawaban baru. **Tombol ×** (atau Alt+F4) menghentikan Wingmate dan menutup jendelanya. Programnya tetap ada di dekat jam: klik logo sayap untuk membuka, klik kanan > **Quit Wingmate** untuk keluar. Windows sering menyembunyikan ikon baru di balik tanda ^.

**Siang atau malam:** tombol matahari/bulan membuka penggeser Day, Auto, Night. Di Windows 11 (22H2 ke atas) latarnya kaca buram bawaan Windows, di Windows 10 warna tembus pandang tanpa buram.

## Memilih AI

Buka **Setup > Your AI**. Yang dicari: Claude Code, Codex, Qwen Code, Gemini CLI, dan model di Ollama, LM Studio, Jan, atau llama.cpp yang sedang berjalan. Dari terminal: `wingmate.exe models`, lalu `wingmate.exe ask "..." codex/nama-model` untuk satu permintaan. AI baris perintah hanya mendapat alat Wingmate, tanpa akses shell dan berkas.

Daftar di atas tab hanya berisi AI yang terpasang: hijau berarti tersambung, merah belum. Klik yang merah untuk menyalin petunjuk menyambungkannya.

Codex dicari di PATH, npm, dan pemasang resminya. Codex yang hanya ada di dalam aplikasi dari Microsoft Store belum tentu bisa dipakai untuk menjawab; pasang juga Codex CLI.

## Konfigurasi

Opsional, di `%APPDATA%\wingmate\config.json`. Rutinitas ada di `%APPDATA%\wingmate\routines`. Isinya sama dengan versi macOS, hanya aplikasi ditulis dengan nama prosesnya. Buka ulang Wingmate setelah mengubahnya.

```json
{
  "language": "id-ID",
  "whisper": { "exe": "C:\\whisper\\whisper-cli.exe", "model": "C:\\whisper\\ggml-small.bin" },
  "allowApps": ["code"]
}
```

Pilihan di Setup disimpan sebagai `brain`, misalnya `"codex/nama-model"`. Tanpa `brain`, yang dipakai adalah `api` di bawah ini, lalu Claude Code, lalu Codex. Berkas kunci (`apiKeyFile`) tidak pernah dikirim ke program lokal. Untuk model sendiri:

```json
{ "api": "http://localhost:11434/v1", "model": "qwen3:30b", "vision": false, "context": 40000 }
```

## Yang berbeda dari macOS

- Tidak ada izin sistem yang perlu dinyalakan. Artinya pengaman hanya berasal dari Wingmate sendiri.
- Aplikasi yang berjalan sebagai administrator tidak bisa dioperasikan, karena Esc dua kali tidak terbaca di sana.
- Tombol Windows diblokir, dan Return di File Explorer selalu meminta izin, karena keduanya bisa menjalankan perintah.
- Langkah `menu` membuka menunya di layar sebentar. Di macOS tidak terlihat.
- Tulisan di gambar dibaca dengan OCR bawaan Windows, mengikuti bahasa yang terpasang.
- Belum ada mode tinggal (layar hitam yang mengunci saat disentuh), dan jawaban tidak bisa dipotong dengan suara; pakai tombol potong atau Ctrl+Alt+Space.

## Pengembangan

```sh
dotnet run --project Wingmate.Core.Tests   # jalan di Windows, macOS, dan Linux
dotnet build Wingmate                      # bisa dikompilasi di mana saja, tetapi hanya jalan di Windows
dotnet build Fixture                       # jendela uji untuk e2e.py
```

Di Windows, setelah `Wingmate` dan `Fixture` dikompilasi. Keluar dari Wingmate dulu (Quit Wingmate), karena tes ini memegang sakelar utamanya sendiri:

```powershell
python e2e.py --smoke      # protokol dan perintah; jendela kecil muncul sebentar
python e2e.py --no-voice   # membuka jendela uji, tanpa suara dan jendela kecil
python e2e.py              # semuanya; jangan sentuh mouse dan keyboard
```

## Copot

Keluar dari Wingmate (Quit Wingmate) dan tutup aplikasi AI yang memakainya dulu.

```powershell
claude mcp remove --scope user wingmate
Remove-Item -Recurse "$env:LOCALAPPDATA\Wingmate"
Remove-Item "$([Environment]::GetFolderPath('Programs'))\Wingmate.lnk"
```
