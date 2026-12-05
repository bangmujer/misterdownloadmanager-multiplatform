# cloud/

File host / cloud storage, satu file per layanan di `cloud_clients.dart`:

- Dropbox (share → dl=1)
- Google Drive (export-download + token konfirmasi file besar)
- MediaFire (scrape tombol unduhan)
- PixelDrain (API info + direct link)
- GoFile (token tamu + contents API)

Mau tambah layanan sejenis (mis. SendGB, Ufile), tambah fungsinya
di `cloud_clients.dart` + daftarkan di `core/platform_detect.dart`.
