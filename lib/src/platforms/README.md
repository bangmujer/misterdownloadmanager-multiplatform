# platforms/

Satu folder per sumber unduhan. Mau perbaiki / tambah satu layanan,
sentuh foldernya saja — tidak perlu ubek-ubek file lain.

- `youtube/` — YouTube (video + audio)
- `terabox/` — Terabox (butuh cookie `ndus`)
- `mega/` — MEGA (API + dekripsi AES)
- `social/` — Facebook / Instagram / Threads / X / TikTok (via Cobalt)
- `cloud/` — Dropbox / Google Drive / MediaFire / PixelDrain / GoFile

Semua platform mengembalikan `Candidate` (lihat `../core/link_resolver.dart`):
judul, kualitas, ekstensi, URL langsung, ukuran. Cara ambil medianya
boleh beda-beda, tapi bentuk hasilnya selalu sama.

`../core/` berisi mesin yang tidak terikat satu platform pun:
deteksi platform, resolver short link, dan mesin unduh multi-koneksi.
