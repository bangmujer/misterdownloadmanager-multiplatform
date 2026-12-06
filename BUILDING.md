# Building — Mister Download Manager (multiplatform, native v0.4.0)

Flutter was removed in v0.4.0 (slice 6). The three apps are native now:

- **Windows** — C# WPF (.NET 8) + Chromium via CefSharp (`native/src/Mdm.Windows/`)
- **Linux** — C# GtkSharp (GTK 3) + CEF via CefGlue (`native/src/Mdm.Linux/`), sharing `native/src/Mdm.Core/` with Windows
- **Android** — Kotlin + system WebView (`android-native/`)

## Requirements

- .NET SDK 8.0.x (`dotnet --version`).
- JDK 17 + Android SDK (platform-tools + android-35/36 + build-tools 35/36). In this sandbox the system JDK lives at `/usr/local/jdk-17` — Java binaries under `$HOME` have their network blocked; before any Android build, `source ~/development/flutter-env.sh` (sets the JDK path, unsets proxies for Java, and forces IPv6 loopback for the Gradle daemon).
- Linux runtime (to run the GTK app locally): `libgtk-3-dev` and the CEF system libraries (see the `Depends:` line in `native/installer/linux/build-deb.sh`).

## Build

```sh
# Windows + Linux (one solution; 0 warnings, 0 errors is the bar)
dotnet build native/Mdm.sln -c Release

# Windows publish (self-contained win-x64) + installer
dotnet publish native/src/Mdm.Windows/Mdm.Windows.csproj -c Release -r win-x64 --self-contained true -o publish-windows-native
iscc native/installer/windows/installer.iss   # needs Inno Setup; CI installs it via choco

# Linux publish (self-contained linux-x64) + .deb
dotnet publish native/src/Mdm.Linux/Mdm.Linux.csproj -c Release -r linux-x64 --self-contained true -o publish-linux-native
bash native/installer/linux/build-deb.sh publish-linux-native "$(cat VERSION | tr -d '[:space:]')"

# Android (run ONE Gradle build at a time — parallel builds deadlock on the journal cache lock)
cd android-native
bash gradlew testDebugUnitTest --tests "com.bangmujer.misterdownloadmanager.PlatformClientsTest" --tests "com.bangmujer.misterdownloadmanager.Slice5Test"   # pure-JVM tests; TorrentDownloadTest needs a live seeder rig on [::1], local only
bash gradlew assembleDebug   # app/build/outputs/apk/debug/app-debug.apk
```

Notes:

- `./gradlew` has no +x bit after a GitHub web-UI upload — always invoke it as `bash gradlew`, in CI and locally.
- Gradle memory caps live in `/root/.gradle/gradle.properties` (the JVM's user home is `/root`, not `$HOME`) — and `/root` is ephemeral across VM replacements, so re-create the file before the next Android build if it is gone.
- The shared userscripts live in `native/shared-js/` (13 `.js` files, plain JavaScript — they used to be extracted from the Flutter Dart sources by `tools/extract-shared-js.py`, which is gone with Flutter; the `.js` files are the source of truth now).

## Versioning

The version lives in the `VERSION` file at the repo root (`0.4.0`). The CI publish job reads it, creates the `vX.Y.Z` release, and updates `latest`. A version with a hyphen suffix (`0.4.0-beta.1`) is published as a pre-release. The Android `versionName` in `android-native/app/build.gradle.kts` must match.

## Release body

Release bodies are generated from `CHANGELOG.md` by `.github/scripts/make-release-body.sh`:

- `## X.Y.Z` section → `### Added` becomes **What's New**, `### Changed` → **Improvements**, `### Fixed` → **Bug Fixes**.
- Downloads list the assets actually attached to the release.
- The Full Changelog link compares the previous version tag with the new one (falls back to the commits page when there is no previous tag).

Keep the changelog section for the new version complete before pushing — the release body comes from it.

## CI

Every push to `main` builds all three native apps and publishes `v<version>` + `latest` releases (version from the `VERSION` file at the repo root). See `.github/workflows/build.yml`.
