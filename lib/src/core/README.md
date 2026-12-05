# core/

Mesin yang tidak terikat satu platform pun:

- `platform_detect.dart` — deteksi platform dari link + daftar shortener
- `link_resolver.dart` — resolve short link sampai final, lalu dispatch
  ke platform yang cocok; semua platform mengembalikan `Candidate`
- `download_engine.dart` — unduhan multi-koneksi (probe Range 1 byte,
  pecah segmen, retry segmen kosong) + riwayat unduhan

Platform-platformnya ada di `../platforms/`, satu folder per layanan.
