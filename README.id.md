<p align="center"><img src="assets/icon.png" width="128" alt="Logo Wingmate"></p>
<h1 align="center">Wingmate</h1>
<p align="center"><b>Teman ngobrol berbahasa Indonesia yang bisa menjalankan komputermu.</b><br>
Bicara santai, AI pilihanmu melihat layar lalu mengerjakannya. Gratis dan terbuka.<br>
<i><a href="README.md">English</a></i></p>

<p align="center"><img src="assets/panels.png" width="820" alt="Jendela Wingmate: obrolan dengan geseran siang dan malam, rutinitas, bentuk kecil, dan Setup"></p>

- **Ngobrol dua arah.** Mikrofon terbuka, jawabannya dibacakan, dan kamu boleh menyela kapan saja, juga saat ia sedang bekerja.
- **Bahasa sehari-hari.** "Buka Google Drive dong, cari file yang kemarin."
- **Suara Indonesia yang alami**, diunduh dengan satu tombol kalau kamu mau.
- **Rutinitas.** Ajari sekali, ulangi dengan satu klik tanpa AI.
- **Mode tinggal.** Layar hitam, AI tetap bekerja, dan Mac terkunci begitu disentuh atau setelah 30 menit tanpa pekerjaan (bisa diubah sampai 12 jam).
- **Mati sampai kamu menekan Start**, dan semua yang dikerjakan AI tercatat di **Activity**.
- **AI bebas pilih.** Wingmate mencari yang sudah ada di komputermu: Claude Code, Codex, Qwen Code, Gemini CLI, atau model lokal. AI lain yang mendukung MCP juga bisa tersambung.

Dibuat oleh The Hushed Nest. Idenya terinspirasi Skydive dari OpenAI; proyek ini independen dan tidak berafiliasi dengan perusahaan AI mana pun. Kalau kamu butuh yang lebih ramai dan mendukung lebih banyak penyedia model, lihat juga [Freefall](https://github.com/walidboulanouar/freefall).

> **Status: 0.7.0, eksperimental.** Awasi layar saat dipakai, dan jangan mulai dari akun atau data penting.

| Sistem | Keadaan |
|---|---|
| macOS 14+ | Versi utama, paling banyak diuji. Panduan di halaman ini |
| [Linux](linux/README.md) | Diuji otomatis di layar virtual, belum di desktop sungguhan. Butuh sesi X11 untuk semua fitur |
| [Windows](windows/README.md) | Membaca, klik, dan ketik diuji otomatis di Windows sungguhan. Belum dipakai orang sehari-hari |

Jendelanya sama di semua sistem: pilihan AI, Chat, Routines, Activity, Setup, dan mode siang atau malam. Mode tinggal dan menyela dengan suara baru ada di Mac.

## Pasang di Mac

Butuh macOS 14 ke atas, Xcode Command Line Tools, dan salah satu AI: Claude Code atau Codex yang sudah login, atau AI lain (lihat di bawah).

```sh
git clone https://github.com/thehushednest/wingmate
cd wingmate
./install.sh
```

**Ambil hanya dari [github.com/thehushednest/wingmate](https://github.com/thehushednest/wingmate).** Wingmate bisa menjalankan komputermu, jadi salinan dari tempat lain yang sudah diubah bisa berbahaya. Wingmate tidak membuka port jaringan, tidak mengirim data pemakaian, dan tidak memperbarui dirinya sendiri.

Saat pertama dibuka, **Setup** di jendela kecilnya memandu izin, AI, bahasa, dan suara.

Perintah tadi memasang `~/Applications/Wingmate.app`, perintah `wingmate`, dan mendaftarkannya ke Claude Code kalau terpasang. Di **System Settings > Privacy & Security**, izinkan **Wingmate** di **Accessibility**. Tombol **Start** di jendela kecilnya meminta izin yang kurang satu per satu. Screen Recording opsional, hanya untuk screenshot; buka ulang Wingmate setelahnya. Izin Mikrofon dan Speech Recognition baru diminta kalau tombol mikrofon dinyalakan.

Dipakai dari aplikasi AI lain pun yang dicek tetap izin Wingmate, karena perintah `wingmate` menjalankannya lewat peluncur kecil (`wingmate-launch`). Artinya, program lain di Mac-mu yang memanggil `wingmate` juga memakai izin itu. Aplikasi ini belum ditandatangani dengan sertifikat developer, jadi izin mungkin perlu diberikan ulang setelah memasang versi baru.

## Tekan Start dulu

Jendela kecil Wingmate ada di kanan atas dan bisa diseret ke mana saja. **Sebelum kamu menekan Start, AI mana pun tidak bisa melihat atau mengerjakan apa-apa lewat Wingmate.** Kalau ada AI yang mencoba, jendela kecil itu muncul dan memberi tahu. **Stop**, Esc dua kali, atau menutup jendelanya mematikan semuanya lagi.

Tombol **–** mengecilkan jendela; klik logo sayapnya untuk membuka lagi. Tombol **×** menghentikan Wingmate dan menutup jendela; ikon sayap di menu bar memunculkannya lagi.

## Suara

Bawaannya suara komputermu sendiri. Di **Setup**, tombol **Download** memasang sepuluh suara yang lebih alami untuk bahasa Indonesia dan Inggris, lima perempuan dan lima laki-laki. Pilih salah satu di sana untuk mendengarnya.

- Butuh Mac dengan Apple silicon, unduhan sekitar 0,5 GB, dan 1,5 GB ruang kosong saat memasang. Hasilnya sekitar 0,6 GB di `~/Library/Application Support/Wingmate/voice`. Hapus folder itu untuk membuangnya.
- Setelah terpasang, suaranya dibuat di Mac-mu tanpa internet, biasanya lebih cepat dari waktu mendengarnya. Bahasa lain tetap memakai suara Mac.
- Buatan [Supertone](https://huggingface.co/Supertone/supertonic-3), gratis, juga untuk pemakaian komersial. Tapi lisensinya melarang beberapa hal, misalnya berpura-pura menjadi orang lain. Lihat [`voice/LICENSES.md`](voice/LICENSES.md).

### Suara buatan sendiri

Kalau punya mesin suara lain (Piper, F5-TTS, dan sebagainya), sambungkan lewat `config.json`:

```json
{ "voice": { "command": ["/jalur/ke/python", "/jalur/ke/suara.py"], "language": "id" } }
```

Dengan `language`, suara itu hanya dipakai untuk jawaban berbahasa tersebut (boleh lebih dari satu, misalnya `"id,en"`); bahasa lain dibacakan suara komputer. Tanpa `language`, dipakai untuk semua.

Wingmate menjalankan program itu sendiri saat mikrofon dinyalakan, tanpa jaringan. Aturannya sederhana:

1. Setelah siap, program menulis satu baris `{"ready": true, "rate": 24000, "bytes": 0}`.
2. Untuk tiap kalimat, Wingmate mengirim satu baris `{"id": 1, "text": "Halo.", "language": "id"}`.
3. Kalau kamu menyela, Wingmate mengirim `{"cancel": 5}`: kalimat nomor 5 ke bawah tidak perlu dibuat lagi.
4. Program membalas satu baris `{"id": 1, "bytes": 48000}`, langsung diikuti suara mentah 16-bit mono sebanyak itu.

Kalau programnya mati, salah, atau lebih lama dari 15 detik per kalimat, kalimat itu dibacakan suara komputer. Pakai hanya suara milikmu sendiri atau suara orang yang sudah mengizinkan, dan periksa lisensi modelnya.

## AI yang terhubung

Di jendela kecil ada nama AI dengan titik warna: **hijau** berarti AI itu yang menjawabmu atau sedang membuka Wingmate, **merah** berarti belum. Hanya AI yang terpasang yang muncul. Kalau AI-mu belum terhubung, klik namanya yang merah: satu kalimat perintah tersalin, tempel di AI itu, lalu buka ulang AI-nya. Ini hanya bisa untuk AI yang boleh mengubah pengaturannya sendiri; untuk yang lain, lihat bagian *AI lain dan model lokal*.

## Mode tinggal

Wingmate tidak bisa bekerja di balik layar kunci. Kalau AI perlu bekerja saat kamu pergi sebentar, tekan tombol **gembok**. Setelah lima detik layar menjadi hitam dan Mac dijaga tetap bangun. Begitu ada yang menyentuh mouse atau keyboard, AI berhenti dan Mac terkunci. Mac juga terkunci kalau 30 menit tidak ada permintaan dari AI (bisa diubah sampai 12 jam di Setup), atau kalau kursor masuk ke kolom sandi.

Ini **tidak seaman layar kunci**, karena akunmu tetap terbuka di baliknya. Pakai di rumah, bukan di tempat umum. Dialog izin untuk kirim, hapus, atau bayar tidak akan ada yang menjawab, jadi dianggap tidak. Menutup layar laptop tetap menidurkan Mac.

## Bicara

Nyalakan tombol **mikrofon** di jendela kecil, lalu tekan **Start**. Tulisan di jendela memakai bahasa Inggris, tetapi Wingmate mendengar dan menjawab dalam bahasa yang kamu atur (`language`). Satu baris berwarna menunjukkan giliran siapa:

- **Hijau, Your turn**: silakan bicara. Ada bunyi pendek saat giliranmu mulai.
- **Oranye, Wingmate is speaking**: jawabannya dibacakan. Kamu boleh menyela: begitu kamu bicara, ia diam dan mendengarkan.
- **Abu-abu, Working**: Wingmate sedang bekerja. Kalau mikrofon menyala, kamu boleh langsung bicara untuk mengubah arah ("eh, yang satunya aja") atau bilang "stop". Pekerjaannya berhenti dan ia mendengarkan.

Bilang "stop" saat ia bicara untuk menyuruhnya diam, atau "selesai" saat giliranmu untuk mengakhiri. Kalau sunyi tiga menit, mikrofonnya mati sendiri, tetapi AI tetap boleh bekerja sampai kamu menekan **Stop**.

Bingkai neon oranye mengelilingi layar selama Wingmate aktif, dan berdenyut lebih terang saat Mac sedang dikendalikan. Lihat contohnya tanpa izin apa pun: `wingmate demo`.

Selama ngobrol, semua ucapan yang terdengar mikrofon bisa terkirim sebagai permintaan, termasuk suara TV atau orang lain. Pakai di tempat tenang. Selama mode ini mikrofon tetap terbuka, juga saat Wingmate bekerja, jadi obrolan di dekatmu bisa menghentikan pekerjaannya. Matikan mikrofonnya kalau tidak ingin begitu.

Obrolan terakhir tampil di jendela dan bisa digulir. Tombol panah melipatnya. Isinya hanya di memori dan hilang saat kamu memilih **Quit Wingmate**.

Untuk satu permintaan saja, tekan **Control+Option+Space**, lalu bicara. Wingmate mengirim setelah kamu diam sebentar, dan jawabannya dibacakan. Tekan lagi saat AI bekerja untuk memotong dan memberi arahan baru; percakapannya tetap diingat. Lebih suka mengetik? Tulis di kotak bawah tab **Chat**.

AI di mode ini hanya mendapat alat Wingmate, tanpa akses shell atau berkas. Pemakaiannya dihitung ke akun AI-mu. Suara diproses di Mac kalau bahasanya mendukung; kalau tidak, dikirim ke server pengenalan suara Apple.

Dari terminal: `wingmate ask "tunjukkan tombol share di Safari"`.

## AI lain dan model lokal

Wingmate memakai MCP, standar terbuka, jadi tidak terikat pada satu AI. Perintahnya selalu sama: `~/.local/bin/wingmate mcp`. Tulis jalur lengkapnya, ganti `NAMA` dengan nama pengguna Mac-mu.

**Hermes Agent**, di `~/.hermes/config.yaml`, lalu ketik `/reload-mcp`:

```yaml
mcp_servers:
  wingmate:
    command: /Users/NAMA/.local/bin/wingmate
    args: [mcp]
```

**Qwen Code**, di `~/.qwen/settings.json`, dan **LM Studio**, di `~/.lmstudio/mcp.json`:

```json
{ "mcpServers": { "wingmate": { "command": "/Users/NAMA/.local/bin/wingmate", "args": ["mcp"] } } }
```

**AI yang hanya punya terminal**: `wingmate call look '{"app":"Safari"}'`.

**Mode suara dengan model lokal**: isi `~/.config/wingmate/config.json`, lalu buka ulang Wingmate. Bisa untuk Ollama, LM Studio, llama.cpp, vLLM, atau layanan lain dengan API bergaya OpenAI. Modelnya harus mendukung *tools*.

```json
{ "api": "http://localhost:11434/v1", "model": "qwen3:30b", "vision": false, "context": 40000 }
```

`context` dalam karakter dan harus muat di jendela konteks modelnya. Set `vision` ke `true` kalau modelnya bisa melihat gambar. Kunci API, kalau perlu, ditaruh di berkas terpisah lewat `apiKeyFile`. Tanpa `api`, mode suara memakai Claude Code. Model kecil lebih sering salah langkah, jadi awasi lebih ketat.

**Panduan untuk AI-nya** ada di [`skills/wingmate/SKILL.md`](skills/wingmate/SKILL.md), atau lewat `wingmate guide`. Salin folder `skills/wingmate` ke folder skill AI-mu, misalnya `~/.hermes/skills/`, atau tempelkan isinya ke instruksi AI lain.

## Contoh

- "Lihat jendela Finder saya, lalu tunjukkan tombol untuk mengubah tampilan."
- "Buka TextEdit, buat dokumen baru, tulis daftar belanja."
- "Jelaskan apa yang sedang terbuka di Safari."

## Cara kerja

| Alat | Fungsi |
|---|---|
| `look` | Membaca jendela sebagai teks lewat Accessibility API, tiap elemen punya nomor |
| `act` | Menjalankan sampai 40 langkah dalam satu panggilan, lalu mengembalikan perubahannya saja |
| `screenshot` | Gambar jendela, untuk aplikasi yang strukturnya tidak terbaca |
| `save_routine`, `run_routine`, `routines` | Menyimpan dan mengulang rangkaian langkah |
| `show` | Menandai sesuatu di layar tanpa mengklik |
| `apps` | Daftar aplikasi yang berjalan |

Langkah `act` mencakup klik, ketik, tombol (juga ditahan), menu bertingkat (`View > Developer > ...`), gulir, seret, gambar bebas, dan menunggu. Untuk aplikasi yang isinya tidak terbaca, tulisan di gambar jendelanya dibaca di Mac ini lalu bisa dipakai sebagai target; ini butuh izin Screen Recording. `screenshot` bisa mengambil 2 sampai 8 gambar berurutan untuk mengikuti gerakan. Untuk kata sandi, kode, dan captcha, Wingmate menunggu kamu mengetik sendiri (`handover`) dan tidak membacanya.

Waktu paling banyak habis saat menunggu model, jadi wingmate mengurangi jumlah giliran: banyak langkah per panggilan, dan tidak perlu screenshot setelah setiap klik.

## Reaksi langsung

AI bisa memasang aturan "kalau teks ini muncul, lakukan itu" (langkah `watch`). Aturannya dijalankan di Mac-mu dengan pengecekan sekitar sepuluh kali per detik, tanpa menunggu model. Contoh: "Tunggu ekspornya selesai, lalu klik Tutup."

## Rutinitas

Setelah AI mengerjakan sesuatu, bilang "simpan itu jadi rutinitas". Namanya muncul di tombol **Routines** dan bisa dijalankan dengan satu klik. Bisa juga dari terminal, dan dua-duanya tanpa AI, jadi tidak menunggu model dan tidak memakai kuota:

```sh
wingmate routines
wingmate run catatan-harian judul="Rapat Senin"
```

Rutinitas menargetkan label tombol, bukan koordinat. Kalau labelnya tidak ada atau ada lebih dari satu, ia berhenti dan tidak menebak. Semua pengaman tetap berlaku. Berkasnya berupa JSON di `~/.config/wingmate/routines`, jadi bisa dibagikan. Baca dulu isi rutinitas dari orang lain sebelum menjalankannya.

## Bedanya dengan Skydive

| | Skydive | Wingmate |
|---|---|---|
| Melihat layar | Video langsung ke model | Struktur UI dan screenshot, per giliran |
| Perubahan yang bisa diduga | Model bereaksi | Aturan lokal, tanpa model |
| Perubahan visual yang tak terduga | **Lebih unggul** | Beberapa gambar berurutan, atau tulisan yang dipantau lokal |
| Suara | Masuk | Masuk dan keluar |
| Mengulang tugas tanpa model | Tidak disebut di halaman resminya | Ya |
| Kode | Tertutup | Terbuka |

Kolom Skydive berdasarkan halaman OpenAI dan Zapier per Desember 2026. Belum ada tolok ukur langsung antara keduanya. Wingmate tidak cocok untuk gim cepat atau video yang harus diikuti terus-menerus, dan tidak bisa bekerja saat layar terkunci.

## Keamanan

- **Mati sampai kamu menekan Start.** Tidak ada pengaturan untuk melewatinya.
- **Esc dua kali** menghentikan AI dan mematikan Wingmate. Untuk lanjut, tekan Start lagi.
- **Kamu selalu didahulukan.** Begitu kamu mengetik atau mengklik, sisa langkah dibatalkan.
- **Tombol berisiko** (kirim, hapus, bayar, dan sejenisnya) memunculkan dialog. Tidak dijawab berarti tidak.
- **Pengelola kata sandi** tidak bisa dibaca, dan isi kolom sandi disembunyikan.
- **Semuanya tercatat.** Tombol **Activity** menampilkan 300 tindakan terakhir. Catatannya hanya di Mac-mu, berisi nama aplikasi dan tombol. Teks yang diketik tidak disimpan, hanya jumlah hurufnya.
- **Terminal, editor kode, System Settings, dan aplikasi AI desktop** hanya bisa dilihat.

Batasnya: deteksi risiko mengandalkan label tombol berbahasa Indonesia dan Inggris, jadi bisa meleset. Isi layar yang dibaca dikirim ke model. Teks jahat di layar tetap bisa mencoba memengaruhi AI. Agen yang punya akses shell juga bisa mengubah berkas konfigurasi di bawah, dan program yang bebas berjalan di akunmu bisa memalsukan tanda "Mulai".

## Konfigurasi

Opsional, di `~/.config/wingmate/config.json`. Mulai ulang AI-mu setelah mengubahnya.

```json
{
  "confirm": "always",
  "model": "sonnet",
  "language": "id-ID",
  "speak": true,
  "blockReading": ["com.example.bank"],
  "blockActions": ["com.apple.mail"],
  "allowApps": ["com.microsoft.VSCode"]
}
```

`model`, `language`, dan `speak` berlaku untuk mode suara. `confirm` bernilai `risky` (bawaan) atau `always`. `allowApps` membuka aplikasi yang diblokir secara bawaan.

## Ikut mengembangkan

Siapa pun boleh ikut, termasuk yang baru belajar. Mulai dari [`CONTRIBUTING.md`](CONTRIBUTING.md). Yang paling dibutuhkan sekarang: orang yang mencoba versi Windows dan Linux di komputer sungguhan.

```sh
swift build && swift test
python3 scripts/e2e.py --smoke   # protokol saja, tanpa izin
python3 scripts/e2e.py           # membuka jendela uji, butuh kedua izin (--no-screen: cukup Accessibility)
```

## Copot

```sh
claude mcp remove --scope user wingmate
rm -r ~/.local/bin/wingmate ~/Applications/Wingmate.app
```

## Lisensi

Kode Wingmate: [MIT](LICENSE). Suara alaminya diunduh terpisah dan punya lisensi sendiri: [`voice/LICENSES.md`](voice/LICENSES.md).
