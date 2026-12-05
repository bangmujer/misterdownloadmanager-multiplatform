import 'package:flutter/material.dart';

/// Tab Tools: pengaturan unduhan, catatan per layanan, dan info aplikasi.
class ToolsView extends StatelessWidget {
  const ToolsView({
    super.key,
    required this.ndusCtrl,
    required this.cobaltCtrl,
    required this.connections,
    required this.onConnectionsChanged,
    required this.onSavePrefs,
    required this.onClearHistory,
    required this.historyCount,
    this.onOpenPasswords,
    this.onOpenQrScanner,
    this.onOpenUserscripts,
  });

  final TextEditingController ndusCtrl;
  final TextEditingController cobaltCtrl;
  final int connections;
  final ValueChanged<int> onConnectionsChanged;
  final VoidCallback onSavePrefs;
  final VoidCallback onClearHistory;
  final int historyCount;
  final VoidCallback? onOpenPasswords;
  final VoidCallback? onOpenQrScanner;
  final VoidCallback? onOpenUserscripts;

  static const _platformNotes = <(String, String)>[
    (
      'Terabox',
      'Daftar file butuh login. Isi cookie ndus sekali di bawah ini; '
          'tanpa login, unduhan video masih bisa lewat segmen HLS.',
    ),
    (
      'MEGA',
      'Link publik saja (tanpa akun). File dan folder di-resolve lalu '
          'diunduh dengan dekripsi AES-128-CTR; kuota gratis 509 '
          'menghentikan unduhan dengan pesan jelas.',
    ),
    (
      'YouTube',
      'Video + audio diunduh lalu digabung jadi satu .mp4 (H.264). '
          'Baris made-for-kids tidak bisa diambil tanpa login.',
    ),
    (
      'Facebook / Instagram / Threads / X / TikTok',
      'Diambil lewat server Cobalt. Kalau server bawaan mati, ganti '
          'instansinya di bawah ini.',
    ),
    (
      'Dropbox / Google Drive / MediaFire / PixelDrain / GoFile',
      'Link file langsung di-resolve ke URL unduhan final, termasuk '
          'token konfirmasi Google Drive.',
    ),
    (
      'Short link',
      'bit.ly, ouo.io, linkvertise, dan pemendek lain di-follow sampai '
          'ke link final sebelum diunduh.',
    ),
  ];

  @override
  Widget build(BuildContext context) {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        const Text(
          'Kecepatan unduhan',
          style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
        ),
        const SizedBox(height: 6),
        const Text(
          'Jumlah koneksi paralel per file. File dipecah jadi segmen dan '
          'semua segmen diunduh bareng. Kalau server tidak mendukung Range, '
          'otomatis balik ke 1 koneksi.',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 8),
        SegmentedButton<int>(
          segments: const [
            ButtonSegment(value: 8, label: Text('8')),
            ButtonSegment(value: 16, label: Text('16')),
            ButtonSegment(value: 32, label: Text('32')),
            ButtonSegment(value: 48, label: Text('48')),
            ButtonSegment(value: 60, label: Text('60')),
          ],
          selected: {connections},
          onSelectionChanged: (s) => onConnectionsChanged(s.first),
        ),
        const SizedBox(height: 16),
        const Text(
          'Terabox',
          style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
        ),
        const SizedBox(height: 6),
        const Text(
          'Terabox menolak daftar file tanpa login. Isi cookie ndus dari '
          'browser yang sudah login Terabox (sekali saja, tersimpan di perangkat).',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 8),
        TextField(
          controller: ndusCtrl,
          decoration: const InputDecoration(
            hintText: 'Cookie ndus…',
            border: OutlineInputBorder(),
          ),
          obscureText: true,
        ),
        const SizedBox(height: 16),
        const Text(
          'Cobalt (Facebook / Instagram / Threads / X / TikTok)',
          style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
        ),
        const SizedBox(height: 6),
        const Text(
          'Server pengambil media. Biarkan bawaan kecuali server itu mati.',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 8),
        TextField(
          controller: cobaltCtrl,
          decoration: const InputDecoration(
            hintText: 'api.cobalt.tools',
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: 16),
        FilledButton.icon(
          onPressed: onSavePrefs,
          icon: const Icon(Icons.save),
          label: const Text('Simpan pengaturan'),
        ),
        const SizedBox(height: 24),
        const Text(
          'Layanan yang didukung',
          style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
        ),
        const SizedBox(height: 8),
        for (final (name, note) in _platformNotes)
          Card(
            child: ListTile(
              title: Text(name),
              subtitle: Text(note),
            ),
          ),
        const SizedBox(height: 24),
        const Text(
          'Riwayat',
          style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
        ),
        const SizedBox(height: 8),
        OutlinedButton.icon(
          onPressed: historyCount > 0 ? onClearHistory : null,
          icon: const Icon(Icons.delete_sweep),
          label: Text('Hapus semua riwayat ($historyCount)'),
        ),
        const SizedBox(height: 24),
        const Text(
          'Alat',
          style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
        ),
        const SizedBox(height: 8),
        Card(
          child: ListTile(
            leading: const Icon(Icons.key),
            title: const Text('Kata Sandi'),
            subtitle: const Text('Simpan + isi otomatis di browser.'),
            trailing: const Icon(Icons.chevron_right),
            onTap: onOpenPasswords,
          ),
        ),
        Card(
          child: ListTile(
            leading: const Icon(Icons.qr_code_scanner),
            title: const Text('Pindai QR'),
            subtitle: const Text('Kamera atau gambar — buka link-nya.'),
            trailing: const Icon(Icons.chevron_right),
            onTap: onOpenQrScanner,
          ),
        ),
        Card(
          child: ListTile(
            leading: const Icon(Icons.code),
            title: const Text('Userscript'),
            subtitle: const Text('Saklar script + impor file .js.'),
            trailing: const Icon(Icons.chevron_right),
            onTap: onOpenUserscripts,
          ),
        ),
        const SizedBox(height: 24),
        const Text(
          'Tentang',
          style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
        ),
        const SizedBox(height: 6),
        const Text(
          'Mister Download Manager v0.1.1 — port multiplatform (Android, '
          'Linux, Windows, iOS, macOS) dari MDM iOS (Swift/SwiftUI).\n\n'
          'Yang sudah ada: browser + downloader (YouTube, MEGA, Terabox, '
          'sosial via Cobalt, cloud, short-link resolver) + riwayat unduhan.\n\n'
          'Yang belum di-port: forensik web, log DRM, lewati timer, '
          'perekam layar, dan AdBlock Ghostery — menyusul per arahan Ruslim.\n\n'
          'WebView di Linux / Windows menyusul (Flutter belum membundel '
          'WebView desktop); di sana tab Browser sementara jadi bilah alamat.',
          style: TextStyle(color: Colors.white70),
        ),
      ],
    );
  }
}
