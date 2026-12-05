import 'package:flutter_test/flutter_test.dart';

import 'package:misterdownloadmanager/src/media/media_service.dart';

void main() {
  group('MediaPlayerService shuffle/repeat (tanpa player)', () {
    test('toggleShuffle membalik saklar', () {
      final s = MediaPlayerService();
      expect(s.shuffle, isFalse);
      s.toggleShuffle();
      expect(s.shuffle, isTrue);
      s.toggleShuffle();
      expect(s.shuffle, isFalse);
      s.dispose();
    });

    test('toggleRepeat berputar mati -> semua -> satu -> mati', () {
      final s = MediaPlayerService();
      expect(s.repeat, MdmRepeatMode.off);
      s.toggleRepeat();
      expect(s.repeat, MdmRepeatMode.all);
      s.toggleRepeat();
      expect(s.repeat, MdmRepeatMode.one);
      s.toggleRepeat();
      expect(s.repeat, MdmRepeatMode.off);
      s.dispose();
    });

    test('antrean kosong: next/prev aman, canPrev/canNext mati', () async {
      final s = MediaPlayerService();
      expect(s.canPrev, isFalse);
      expect(s.canNext, isFalse);
      await s.next();
      await s.prev();
      expect(s.current, isNull);
      s.dispose();
    });
  });
}
