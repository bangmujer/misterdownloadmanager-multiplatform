import 'package:flutter_test/flutter_test.dart';
import 'package:misterdownloadmanager/main.dart';
import 'package:misterdownloadmanager/src/core/platform_detect.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  testWidgets('MDM home renders with six tabs', (WidgetTester tester) async {
    // HomePage memuat SharedPreferences di initState; di test harus
    // di-mock supaya tidak MissingPluginException. IndexedStack
    // me-mount semua tab sekaligus, jadi mock ini wajib.
    SharedPreferences.setMockInitialValues({});
    await tester.pumpWidget(const MdmApp());
    await tester.pump();
    expect(find.text('Mister Download Manager'), findsWidgets);
    expect(find.text('Browser'), findsOneWidget);
    expect(find.text('Unduh'), findsOneWidget);
    expect(find.text('Riwayat'), findsOneWidget);
    expect(find.text('Musik'), findsOneWidget);
    expect(find.text('AI'), findsOneWidget);
    expect(find.text('Tools'), findsOneWidget);
  });

  test('platform detection', () {
    expect(
      detectPlatform(Uri.parse('https://youtu.be/dQw4w9WgXcQ')),
      DlPlatform.youtube,
    );
    expect(
      detectPlatform(Uri.parse('https://bit.ly/abc123')),
      DlPlatform.shortlink,
    );
    expect(
      detectPlatform(Uri.parse('https://mega.nz/file/abc#key')),
      DlPlatform.mega,
    );
    expect(
      detectPlatform(Uri.parse('https://www.tiktok.com/@x/video/1')),
      DlPlatform.tiktok,
    );
    expect(
      detectPlatform(Uri.parse('https://example.com/film.mp4')),
      DlPlatform.direct,
    );
    expect(
      detectPlatform(Uri.parse('https://www.dropbox.com/s/abc/film.mp4?dl=0')),
      DlPlatform.dropbox,
    );
    expect(
      detectPlatform(Uri.parse(
        'https://drive.google.com/file/d/1AbC2dEf/view?usp=sharing',
      )),
      DlPlatform.googledrive,
    );
    expect(
      detectPlatform(Uri.parse('https://www.mediafire.com/file/abc/x.zip')),
      DlPlatform.mediafire,
    );
    expect(
      detectPlatform(Uri.parse('https://pixeldrain.com/u/abc123')),
      DlPlatform.pixeldrain,
    );
    expect(
      detectPlatform(Uri.parse('https://gofile.io/d/abc123')),
      DlPlatform.gofile,
    );
    expect(
      detectPlatform(Uri.parse('https://ouo.io/abc123')),
      DlPlatform.shortlink,
    );
  });
}
