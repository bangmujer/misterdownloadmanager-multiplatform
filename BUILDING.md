# Building — Mister Download Manager (multiplatform)

## Requirements

- Flutter 3.47.7 (stable) — CI uses exactly this version.
- Dart SDK ^3.13.5 (comes with Flutter).
- Android: JDK 17, Android SDK (platform-tools + android-35/36 + build-tools 35/36 + NDK 28.2).
- Windows: Visual Studio with C++ desktop development.
- Linux: `clang cmake ninja-build pkg-config libgtk-3-dev liblzma-dev libstdc++-12-dev`.

## Build

```sh
flutter pub get
flutter analyze --no-fatal-infos   # plain `flutter analyze` exits 1 on info-only lints in Flutter 3.47.7
flutter test
flutter build apk --release        # Android — build/app/outputs/flutter-apk/app-release.apk
flutter build windows --release    # Windows — build/windows/x64/runner/Release/
flutter build linux --release      # Linux — build/linux/x64/release/bundle/
```

Notes:

- Run **one build at a time**. Parallel Flutter/Gradle builds deadlock on the Gradle journal cache lock. Before a build, kill any lingering Gradle daemon (`pgrep -x java`) and confirm the journal lock is free.
- The Windows installer is built with Inno Setup: `iscc windows/installer.iss` → `windows/installer-out/MisterDownloadManager-Windows-Setup.exe`.
- The Linux `.deb` is packaged by the CI workflow (`dpkg-deb`) from the release bundle.

## Versioning

The version lives in `pubspec.yaml` (`version: X.Y.Z+N`). The CI publish job reads it, creates the `vX.Y.Z` release, and updates `latest`. A version with a hyphen suffix (`0.3.0-beta.1`) is published as a pre-release.

## Release body

Release bodies are generated from `CHANGELOG.md` by `.github/scripts/make-release-body.sh`:

- `## X.Y.Z` section → `### Added` becomes **What's New**, `### Changed` → **Improvements**, `### Fixed` → **Bug Fixes**.
- Downloads list the assets actually attached to the release.
- The Full Changelog link compares the previous version tag with the new one (falls back to the commits page when there is no previous tag).

Keep the changelog section for the new version complete before pushing — the release body comes from it.
