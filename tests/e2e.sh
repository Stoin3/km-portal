#!/bin/bash
# End-to-end test (Linux + Mono): Deck-agent in dry-run + de echte C# netwerkcode van de Windows-client.
# Test discovery (UDP broadcast), TLS, koppelcode-authenticatie (goed en fout) en het doorsturen van events.
# Vereist: python3, openssl, mono (mcs).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
W="$(mktemp -d)"; trap 'pkill -f "kmportal_deck.py --dry-run" 2>/dev/null; rm -rf "$W"' EXIT
export KMP_CONF_DIR="$W/conf" HOME="$W/home"; mkdir -p "$HOME"
mcs -langversion:5 -codepage:65001 -nowarn:618 -r:System.Windows.Forms.dll -r:System.Drawing.dll \
    -main:KMTest -out:"$W/test.exe" "$ROOT/tests/LinkTest.cs" "$ROOT/windows/KMPortal.cs"
CODE="$(python3 "$ROOT/steamdeck/kmportal_deck.py" --init)"
python3 -u "$ROOT/steamdeck/kmportal_deck.py" --dry-run > "$W/agent.log" 2>&1 &
sleep 1.5
mono "$W/test.exe" "$CODE" | tee "$W/good.txt"
mono "$W/test.exe" "AAAA-BBBB-CCCC" | tee "$W/bad.txt" || true
sleep 0.3
grep -q "connected=True" "$W/good.txt"
grep -q "authFailed=True" "$W/bad.txt"
grep -q "verkeerde koppelcode" "$W/agent.log"
grep -q "\[KM Portal Keyboard\] \[(1, 30, 1)\]" "$W/agent.log"
grep -q "\[KM Portal Mouse\] \[(1, 272, 1)\]" "$W/agent.log"
python3 - "$W/agent.log" <<'PY'
import ast, sys
sx = sy = 0
for l in open(sys.argv[1]):
    if "[KM Portal Mouse] [(2, 0," in l or "[KM Portal Mouse] [(2, 1," in l:
        for t, c, v in ast.literal_eval(l.split("] ", 1)[1]):
            sx += v if c == 0 else 0
            sy += v if c == 1 else 0
assert (sx, sy) == (150, -100), (sx, sy)
PY
echo "ALLE TESTS GESLAAGD"
