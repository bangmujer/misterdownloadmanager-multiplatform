import 'package:shared_preferences/shared_preferences.dart';

/// Pengaturan tab Browser MDM multiplatform (port panel pengaturan
/// Browser MDM iOS — saklar yang sama, nama yang sama).
///
/// Disimpan lokal di SharedPreferences; tidak ada yang dikirim ke mana pun.
class BrowserSettings {
  const BrowserSettings({
    this.galleryUnlock = true,
    this.compressPhotos = true,
    this.adBlock = true,
    this.timerBypass = true,
    this.liftEnabled = true,
    this.devTools = false,
    this.diagnosticLog = false,
    this.browserAi = true,
  });

  /// "Buka galeri saat pilih foto" — input file dibuka sebagai galeri,
  /// bukan kamera (userscript Gallery Unlock).
  final bool galleryUnlock;

  /// "Kompres foto sebelum dikirim" — foto dikecilkan ke JPEG ±1600px,
  /// lokasi/EXIF dibuang (diterapkan di jalur MDM yang memegang file).
  final bool compressPhotos;

  /// AdBlock — sembunyikan elemen iklan (mode WebView: sembunyikan
  /// elemen, bukan blokir jaringan — lihat userscripts.dart).
  final bool adBlock;

  /// Lewati timer — lewati hitung mundur / tombol lanjut di halaman
  /// pemendek link (userscript timer bypass).
  final bool timerBypass;

  /// Lift chrome — angkat bilah/dialog bawah di atas chrome browser
  /// (skrip lift + guard; mati = halaman tampil apa adanya).
  final bool liftEnabled;

  /// Panel DevTools mengambang (tombol `</>` di tab Browser).
  final bool devTools;

  /// Log diagnostik — catat kejadian skrip + navigasi ke panel DevTools.
  final bool diagnosticLog;

  /// AI di browser — ringkas / tanya soal halaman aktif.
  final bool browserAi;

  static const _kGalleryUnlock = 'mdm_browser_gallery_unlock';
  static const _kCompressPhotos = 'mdm_browser_compress_photos';
  static const _kAdBlock = 'mdm_browser_adblock';
  static const _kTimerBypass = 'mdm_browser_timer_bypass';
  static const _kLiftEnabled = 'mdm_browser_lift_enabled';
  static const _kDevTools = 'mdm_browser_devtools';
  static const _kDiagnosticLog = 'mdm_browser_diag_log';
  static const _kBrowserAi = 'mdm_browser_ai';

  static Future<BrowserSettings> load() async {
    final prefs = await SharedPreferences.getInstance();
    return BrowserSettings(
      galleryUnlock: prefs.getBool(_kGalleryUnlock) ?? true,
      compressPhotos: prefs.getBool(_kCompressPhotos) ?? true,
      adBlock: prefs.getBool(_kAdBlock) ?? true,
      timerBypass: prefs.getBool(_kTimerBypass) ?? true,
      liftEnabled: prefs.getBool(_kLiftEnabled) ?? true,
      devTools: prefs.getBool(_kDevTools) ?? false,
      diagnosticLog: prefs.getBool(_kDiagnosticLog) ?? false,
      browserAi: prefs.getBool(_kBrowserAi) ?? true,
    );
  }

  Future<void> save() async {
    final prefs = await SharedPreferences.getInstance();
    await prefs.setBool(_kGalleryUnlock, galleryUnlock);
    await prefs.setBool(_kCompressPhotos, compressPhotos);
    await prefs.setBool(_kAdBlock, adBlock);
    await prefs.setBool(_kTimerBypass, timerBypass);
    await prefs.setBool(_kLiftEnabled, liftEnabled);
    await prefs.setBool(_kDevTools, devTools);
    await prefs.setBool(_kDiagnosticLog, diagnosticLog);
    await prefs.setBool(_kBrowserAi, browserAi);
  }

  BrowserSettings copyWith({
    bool? galleryUnlock,
    bool? compressPhotos,
    bool? adBlock,
    bool? timerBypass,
    bool? liftEnabled,
    bool? devTools,
    bool? diagnosticLog,
    bool? browserAi,
  }) {
    return BrowserSettings(
      galleryUnlock: galleryUnlock ?? this.galleryUnlock,
      compressPhotos: compressPhotos ?? this.compressPhotos,
      adBlock: adBlock ?? this.adBlock,
      timerBypass: timerBypass ?? this.timerBypass,
      liftEnabled: liftEnabled ?? this.liftEnabled,
      devTools: devTools ?? this.devTools,
      diagnosticLog: diagnosticLog ?? this.diagnosticLog,
      browserAi: browserAi ?? this.browserAi,
    );
  }
}
