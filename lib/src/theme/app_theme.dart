import 'package:flutter/material.dart';

/// Tema per platform — tampilan tiap platform HARUS beda (aturan Ruslim
/// 2026-12-05 10:52 WIT), jangan satu UI iOS dipakai di mana-mana.
///
/// - Android: Material 3 (dark teal, tampilan dasar v0.1.0).
/// - iOS: Cupertino — light, aksen biru sistem #007AFF, tab bar Cupertino.
/// - macOS: gaya Mac — light, aksen #007AFF, latar terang khas macOS.
/// - Windows: Fluent/WinUI — light, aksen #0067B8, font Segoe UI.
/// - Linux: GTK/Adwaita — light, aksen #3584E4, font Cantarell.
///
/// Batas jujur: gaya Fluent/Adwaita diwujudkan lewat tema Material
/// (warna, radius, tipografi), bukan paket fluent_ui / libadwaita asli.
/// Shell desktop beneran (sidebar macOS, NavigationView Windows,
/// master-detail ala iPad) adalah batch desain berikutnya (v1.1.9).
class AppTheme {
  static ThemeData forPlatform(TargetPlatform platform) {
    return switch (platform) {
      TargetPlatform.android => _android,
      TargetPlatform.iOS => _ios,
      TargetPlatform.macOS => _macos,
      TargetPlatform.windows => _windows,
      TargetPlatform.linux => _linux,
      TargetPlatform.fuchsia => _android,
    };
  }

  /// Android — Material 3, dark teal (tampilan dasar v0.1.0).
  static final ThemeData _android = ThemeData.dark().copyWith(
    colorScheme: ColorScheme.fromSeed(
      seedColor: Colors.teal,
      brightness: Brightness.dark,
    ),
    useMaterial3: true,
  );

  /// iOS — Cupertino: light, biru sistem, AppBar rata tanpa elevasi.
  static final ThemeData _ios = ThemeData.light().copyWith(
    colorScheme: ColorScheme.fromSeed(
      seedColor: const Color(0xFF007AFF),
      brightness: Brightness.light,
    ),
    scaffoldBackgroundColor: const Color(0xFFF2F2F7),
    appBarTheme: const AppBarTheme(
      backgroundColor: Color(0xFFF2F2F7),
      elevation: 0,
      scrolledUnderElevation: 0,
      centerTitle: false,
      titleTextStyle: TextStyle(
        color: Colors.black,
        fontSize: 20,
        fontWeight: FontWeight.w700,
      ),
    ),
    cardTheme: const CardThemeData(
      color: Colors.white,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.all(Radius.circular(12)),
      ),
    ),
    bottomNavigationBarTheme: const BottomNavigationBarThemeData(
      backgroundColor: Color(0xFFF2F2F7),
      selectedItemColor: Color(0xFF007AFF),
      unselectedItemColor: Colors.grey,
    ),
    useMaterial3: true,
  );

  /// macOS — gaya Mac: light, biru sistem, latar terang.
  static final ThemeData _macos = ThemeData.light().copyWith(
    colorScheme: ColorScheme.fromSeed(
      seedColor: const Color(0xFF007AFF),
      brightness: Brightness.light,
    ),
    scaffoldBackgroundColor: const Color(0xFFF5F5F7),
    appBarTheme: const AppBarTheme(
      backgroundColor: Color(0xFFF5F5F7),
      elevation: 0,
      scrolledUnderElevation: 0,
      centerTitle: true,
      titleTextStyle: TextStyle(
        color: Colors.black,
        fontSize: 17,
        fontWeight: FontWeight.w600,
      ),
    ),
    cardTheme: const CardThemeData(
      color: Colors.white,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.all(Radius.circular(10)),
      ),
    ),
    useMaterial3: true,
  );

  /// Windows — Fluent/WinUI: light, biru Fluent, font Segoe UI,
  /// sudut kecil khas Fluent (4px kontrol, 8px kartu).
  static final ThemeData _windows = ThemeData.light().copyWith(
    colorScheme: ColorScheme.fromSeed(
      seedColor: const Color(0xFF0067B8),
      brightness: Brightness.light,
    ),
    textTheme: ThemeData.light().textTheme.apply(fontFamily: 'Segoe UI'),
    scaffoldBackgroundColor: const Color(0xFFF3F3F3),
    appBarTheme: const AppBarTheme(
      backgroundColor: Color(0xFFF3F3F3),
      elevation: 0,
      scrolledUnderElevation: 0,
      centerTitle: false,
      titleTextStyle: TextStyle(
        color: Colors.black,
        fontSize: 18,
        fontWeight: FontWeight.w600,
      ),
    ),
    cardTheme: const CardThemeData(
      color: Colors.white,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.all(Radius.circular(8)),
      ),
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(4),
        ),
      ),
    ),
    useMaterial3: true,
  );

  /// Linux — GTK/Adwaita: light, biru Adwaita, font Cantarell,
  /// headerbar rata (AppBar tanpa elevasi, judul di tengah).
  static final ThemeData _linux = ThemeData.light().copyWith(
    colorScheme: ColorScheme.fromSeed(
      seedColor: const Color(0xFF3584E4),
      brightness: Brightness.light,
    ),
    textTheme: ThemeData.light().textTheme.apply(fontFamily: 'Cantarell'),
    scaffoldBackgroundColor: const Color(0xFFF6F5F4),
    appBarTheme: const AppBarTheme(
      backgroundColor: Color(0xFFF6F5F4),
      elevation: 0,
      scrolledUnderElevation: 0,
      centerTitle: true,
      titleTextStyle: TextStyle(
        color: Colors.black,
        fontSize: 17,
        fontWeight: FontWeight.w600,
      ),
    ),
    cardTheme: const CardThemeData(
      color: Colors.white,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.all(Radius.circular(6)),
      ),
    ),
    useMaterial3: true,
  );
}
