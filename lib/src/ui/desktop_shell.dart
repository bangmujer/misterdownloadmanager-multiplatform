import 'dart:io';

import 'package:flutter/material.dart';

/// True di Windows / Linux — platform yang memakai shell desktop.
bool get isDesktopShell => Platform.isWindows || Platform.isLinux;

/// Shell desktop Windows/Linux (port v1.1.9 MDM iOS): sidebar
/// berseksi (NavigationRail) + badge jumlah unduhan aktif di "Unduh".
class DesktopShell extends StatelessWidget {
  const DesktopShell({
    super.key,
    required this.selectedIndex,
    required this.onSelect,
    required this.activeDownloads,
    required this.child,
    required this.miniPlayer,
  });
  final int selectedIndex;
  final ValueChanged<int> onSelect;
  final int activeDownloads;
  final Widget child;
  final Widget miniPlayer;

  static const _items = <(IconData, String)>[
    (Icons.public, 'Browser'),
    (Icons.download, 'Unduh'),
    (Icons.history, 'Riwayat'),
    (Icons.music_note, 'Musik'),
    (Icons.smart_toy, 'AI'),
    (Icons.build, 'Tools'),
  ];

  @override
  Widget build(BuildContext context) {
    return Row(
      children: [
        NavigationRail(
          selectedIndex: selectedIndex,
          onDestinationSelected: onSelect,
          labelType: NavigationRailLabelType.all,
          destinations: [
            for (var i = 0; i < _items.length; i++)
              NavigationRailDestination(
                icon: Badge(
                  isLabelVisible: i == 1 && activeDownloads > 0,
                  label: Text('$activeDownloads'),
                  child: Icon(_items[i].$1),
                ),
                label: Text(_items[i].$2),
              ),
          ],
        ),
        const VerticalDivider(width: 1),
        Expanded(
          child: Column(
            children: [
              Expanded(child: child),
              miniPlayer,
            ],
          ),
        ),
      ],
    );
  }
}
