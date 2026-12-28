# Ikut mengembangkan Wingmate

Terima kasih sudah mampir. Bahasa Indonesia dan Inggris sama-sama boleh, dan pertanyaan pemula diterima.
*English is welcome too; see the end.*

## Yang paling dibutuhkan

1. **Coba di Windows dan Linux sungguhan.** Keduanya baru diuji otomatis, belum dipakai orang sehari-hari. Laporan "di komputer saya begini" sudah sangat membantu.
2. **Samakan fiturnya.** Mode tinggal dan menyela dengan suara baru ada di Mac.
3. **Obrolan bahasa Indonesia.** Kirim contoh kalimat yang salah didengar atau salah dimengerti.
4. **Suara yang boleh dipakai komersial**, sebagai pilihan lain dari model yang sekarang.
5. **Rutinitas** yang berguna untuk dibagikan.

## Mulai

```sh
swift build && swift test          # Mac
python3 scripts/e2e.py --smoke     # protokolnya saja, tanpa izin
python3 linux/tests/test_core.py   # Linux
dotnet run --project windows/Wingmate.Core.Tests   # Windows
```

| Folder | Isi |
|---|---|
| `Sources/WingmateCore` | Aturan tanpa tampilan, semuanya bisa diuji |
| `Sources/wingmate` | Aplikasi Mac dan server MCP |
| `voice` | Suara alami yang diunduh terpisah |
| `linux`, `windows` | Versi sistem lain |

## Kirim perubahan

- Untuk perubahan besar, buka issue dulu supaya tidak dikerjakan dua kali.
- Satu pull request untuk satu hal, dengan cara kamu mengujinya. Tulis juga yang belum diuji.
- Kode bantuan AI boleh, asal kamu sudah menjalankan dan memahaminya.
- Jangan melonggarkan pengaman: tombol Start, Esc dua kali, dialog sebelum kirim/hapus/bayar, dan kolom sandi yang disembunyikan.
- Jangan kirim rekaman suara orang tanpa izinnya, atau tangkapan layar berisi data pribadi.

Kiriman kode mengikuti lisensi MIT. Suara yang diunduh punya aturan sendiri, lihat `voice/LICENSES.md`.

## Masalah keamanan

Jangan tulis di issue terbuka. Pakai **Security > Report a vulnerability** di halaman GitHub ini.

## English

Most wanted: trying Wingmate on real Windows and Linux machines, bringing away mode and cutting in by voice there, and the natural voices on Windows and Linux. Open an issue before large changes, keep one topic per pull request, say how you tested it, and never weaken the safety checks. Report security problems privately through **Security > Report a vulnerability**.
