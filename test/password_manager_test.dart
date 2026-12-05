import 'package:flutter_test/flutter_test.dart';
import 'package:misterdownloadmanager/src/passwords/password_manager.dart';

void main() {
  test('generatePassword returns the requested length with mixed chars', () {
    final p = generatePassword(length: 16);
    expect(p.length, 16);
    expect(p.contains(RegExp(r'[a-z]')), isTrue);
    expect(p.contains(RegExp(r'[A-Z]')), isTrue);
    expect(p.contains(RegExp(r'[0-9]')), isTrue);
    // Dua kali generate harus beda (acak).
    expect(generatePassword(), isNot(generatePassword()));
  });

  test('buildAutofillScript fills password + username fields', () {
    final entry = PasswordEntry(
      id: '1',
      site: 'example.com',
      username: 'ruslim@mail.com',
      password: 'rahasia"123',
    );
    final script = buildAutofillScript(entry);
    // Selector kolom kata sandi + kolom pengguna.
    expect(script.contains('input[type="password"]'), isTrue);
    expect(script.contains('input[type="email"]'), isTrue);
    // Nilai disisipkan sebagai JSON (kutip di password tidak merusak JS).
    expect(script.contains(r'"ruslim@mail.com"'), isTrue);
    expect(script.contains(r'"rahasia\"123"'), isTrue);
    // Event input/change dipicu supaya framework web membaca nilai.
    expect(script.contains("new Event('input'"), isTrue);
    expect(script.contains("new Event('change'"), isTrue);
  });

  test('PasswordEntry round-trips through JSON', () {
    final e = PasswordEntry(
      id: '7',
      site: 'github.com',
      username: 'bangmujer',
      password: 's3cret',
    );
    final back = PasswordEntry.fromJson(e.toJson());
    expect(back.id, '7');
    expect(back.site, 'github.com');
    expect(back.username, 'bangmujer');
    expect(back.password, 's3cret');
  });
}
