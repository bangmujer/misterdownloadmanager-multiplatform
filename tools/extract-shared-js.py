#!/usr/bin/env python3
"""Extract the shared browser JS from the Flutter Dart sources into
native/shared-js/*.js (verbatim, placeholders kept).

Source of truth: lib/src/browser/*.dart — every script lives in a Dart
raw string r'''...''' (no escaping, so the content is already plain JS).
Composed scripts (adblock, terabox-cleanup) are _hideGuard + body, exactly
as the Dart consts compose them. Placeholders (__CHROME_HEIGHT__,
__COMPRESS__, __TIMER_MODE__, __AUTO_GET_LINK__) are kept; the native
bridges replace them the same way buildLiftScript/buildTimerBypassScript
do in Dart.
"""
import re
from pathlib import Path

ROOT = Path.home() / "workspace" / "mdm-multiplatform" / "lib" / "src" / "browser"
OUT = Path.home() / "workspace" / "mdm-multiplatform" / "native" / "shared-js"
OUT.mkdir(parents=True, exist_ok=True)

# file -> ordered list of (output_name, compose_with) for each r''' block
PLAN = {
    "lift_script.dart": [
        ("lift.js", None),
        ("gallery-unlock.js", None),
        ("media-detector.js", None),
    ],
    "userscripts.dart": [
        ("hide-guard.js", None),
        ("_adblock-body.js", None),
        ("timer-bypass.js", None),
        ("_terabox-cleanup-body.js", None),
        ("terabox-share-button.js", None),
        ("terabox-stream.js", None),
        ("generic-stream.js", None),
    ],
    "forensic_recorder.dart": [
        ("forensic-recorder.js", None),
        ("storage-snapshot.js", None),
    ],
    "save_source.dart": [
        ("collect-offline-page.js", None),
    ],
}

BLOCK_RE = re.compile(r"r'''(.*?)'''", re.DOTALL)


def extract(fname):
    text = (ROOT / fname).read_text(encoding="utf-8")
    blocks = BLOCK_RE.findall(text)
    want = PLAN[fname]
    assert len(blocks) == len(want), (
        f"{fname}: found {len(blocks)} raw-string blocks, plan expects "
        f"{len(want)} — Dart source changed, update PLAN"
    )
    return {name: js for (name, _), js in zip(want, blocks)}


all_js = {}
for fname in PLAN:
    all_js.update(extract(fname))

# Composed scripts, exactly as the Dart consts do it.
all_js["adblock.js"] = all_js["hide-guard.js"] + all_js.pop("_adblock-body.js")
all_js["terabox-cleanup.js"] = all_js["hide-guard.js"] + all_js.pop(
    "_terabox-cleanup-body.js"
)

for name, js in sorted(all_js.items()):
    # Raw strings in Dart end with a newline before the closing '''; the
    # extracted JS keeps its own trailing newline. Normalise: exactly one.
    js = js.rstrip("\n") + "\n"
    (OUT / name).write_text(js, encoding="utf-8")
    print(f"{name}: {len(js)} bytes")

print("OK — shared JS extracted to", OUT)
