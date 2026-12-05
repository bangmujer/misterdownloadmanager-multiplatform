import 'package:shared_preferences/shared_preferences.dart';

/// Mode timer bypass (port v1.0.75 MDM iOS — `TimerBypassMode`).
enum TimerBypassMode {
  /// Jam virtual 50x — paling aman untuk halaman biasa.
  virtualClock,

  /// Pemetaan agresif ala "Universal JS:Void & Timer Link Resolver
  /// v1.1.0": interval 400–5000 ms jadi 25 ms, timeout 800–20000 ms
  /// jadi 20 ms.
  resolver,

  /// Virtual Clock 50x + Aggressive Resolver. Paling cepat, paling
  /// berisiko (timer halaman bisa kacau / situs lambat).
  both;

  String get label => switch (this) {
    TimerBypassMode.virtualClock => 'Virtual Clock 50x',
    TimerBypassMode.resolver => 'Aggressive Resolver',
    TimerBypassMode.both => 'Keduanya (50x + Resolver)',
  };

  static TimerBypassMode fromName(String? name) => switch (name) {
    'resolver' => TimerBypassMode.resolver,
    'both' => TimerBypassMode.both,
    _ => TimerBypassMode.virtualClock,
  };
}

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
    this.timerBypassMode = TimerBypassMode.virtualClock,
    this.autoClickGetLink = false,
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

  /// Mode timer bypass (v1.0.75): jam virtual 50x / resolver agresif /
  /// keduanya.
  final TimerBypassMode timerBypassMode;

  /// Otomatis klik tombol Get Link setelah timer selesai (default
  /// MATI — Ruslim mengetuknya sendiri; sekali per episode, jeda
  /// 1,5 detik, jendela 60 detik).
  final bool autoClickGetLink;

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
  static const _kTimerBypassMode = 'mdm_browser_timer_mode';
  static const _kAutoClickGetLink = 'mdm_browser_auto_get_link';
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
      timerBypassMode:
          TimerBypassMode.fromName(prefs.getString(_kTimerBypassMode)),
      autoClickGetLink: prefs.getBool(_kAutoClickGetLink) ?? false,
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
    await prefs.setString(_kTimerBypassMode, timerBypassMode.name);
    await prefs.setBool(_kAutoClickGetLink, autoClickGetLink);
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
    TimerBypassMode? timerBypassMode,
    bool? autoClickGetLink,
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
      timerBypassMode: timerBypassMode ?? this.timerBypassMode,
      autoClickGetLink: autoClickGetLink ?? this.autoClickGetLink,
      liftEnabled: liftEnabled ?? this.liftEnabled,
      devTools: devTools ?? this.devTools,
      diagnosticLog: diagnosticLog ?? this.diagnosticLog,
      browserAi: browserAi ?? this.browserAi,
    );
  }
}
