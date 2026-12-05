# Mister Download Manager — Multiplatform

Port multiplatform (Android, Linux, Windows, iOS, macOS) dari [MDM iOS](https://github.com/bangmujer/misterdownloadmanager-ios) (Swift/SwiftUI), ditulis ulang di Flutter — satu codebase, semua platform. Browser + downloader + riwayat unduhan.

> v0.1.0 adalah scaffold + inti downloader. Forensik web, log DRM, lewati timer, dan AdBlock Ghostery dari MDM iOS belum di-port — menyusul per arahan Ruslim.

## Platform

| Platform | Status v0.1.0 |
| --- | --- |
| Android | APK (debug + release via CI) |
| iOS | IPA unsigned (via CI) |
| macOS | DMG Universal — Intel + Apple Silicon (via CI) |
| Windows | Setup .exe — Inno Setup (via CI) |
| Linux | .deb amd64 (via CI) |

## Install

Setiap push hijau ke `main` menerbitkan file yang sama di release `latest`:

- Android: `MisterDownloadManager.apk`
- iOS: `MisterDownloadManager.ipa` (unsigned — AltStore / TrollStore / ESign)
- macOS: `MisterDownloadManager-macos.dmg` (Universal)
- Windows: `MisterDownloadManager-Windows-Setup.exe`
- Linux: `MisterDownloadManager-linux.deb`

```text
https://github.com/bangmujer/misterdownloadmanager-multiplatform/releases/download/latest/MisterDownloadManager.apk
```

## Fitur v0.1.0

- **Browser** — WebView di Android / iOS / macOS (bilah alamat, kembali/maju/muat ulang, tombol "Unduh link ini" yang mengirim URL halaman aktif ke resolver). Di Linux / Windows tab Browser sementara jadi bilah alamat + pengirim link, karena Flutter belum membundel WebView desktop.
- **Unduh** — tempel link apa saja: short link di-follow sampai link final, lalu medianya diunduh. Terabox, MEGA, YouTube (video + audio digabung jadi satu .mp4), Facebook / Instagram / Threads / X / TikTok via Cobalt, Dropbox, Google Drive, MediaFire, PixelDrain, GoFile, dan file langsung. Unduhan multi-koneksi (8–60 koneksi, bawaan 32, segmen kosong diulang sekali) + foreground service Android (notifikasi progres + kecepatan).
- **Riwayat** — semua unduhan tersimpan (judul, layanan, ukuran, tanggal); bagikan atau hapus file dari riwayat.
- **Tools** — pengaturan koneksi, cookie Terabox (`ndus`), instansi Cobalt, catatan per layanan, hapus riwayat.

## Batas yang jujur

- Terabox menolak daftar file tanpa login — isi cookie `ndus` sekali di tab Tools. Tanpa login, unduhan video masih bisa lewat segmen HLS.
- MEGA hanya link publik (tanpa akun); kuota gratis 509 menghentikan unduhan dengan pesan jelas, file sebagian tetap bisa dilanjutkan.
- YouTube: baris made-for-kids tidak bisa diambil tanpa login; URL bertanda tangan bisa kedaluwarsa (403) kalau terlalu lama antara resolve dan unduh.
- Forensik, DRM, lewati timer, AdBlock: belum ada di port ini.

## Struktur kode

Satu folder per layanan, seperti FinalLink:

```text
lib/
  main.dart                 # Shell aplikasi: tab Browser / Unduh / Riwayat / Tools
  src/
    core/                   # platform_detect, link_resolver, download_engine
    platforms/
      youtube/              # YouTube (youtube_explode_dart)
      terabox/              # Terabox (cookie ndus)
      mega/                 # MEGA (dekripsi AES)
      social/               # Cobalt (Facebook/IG/Threads/X/TikTok)
      cloud/                # Dropbox, Drive, MediaFire, PixelDrain, GoFile
    browser/                # Tab Browser (WebView)
    tools/                  # Tab Tools (pengaturan + info)
```

## Build lokal

```sh
flutter pub get
flutter analyze
flutter test
flutter build apk --debug
```

## Lisensi

GPL-3.0 — lihat `LICENSE`.
