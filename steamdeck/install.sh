#!/bin/bash
# KM Portal - installatie voor de Steam Deck (SteamOS)
# Gebruik (in Desktop Mode, in Konsole):   bash install.sh
set -euo pipefail

REPO_RAW="https://raw.githubusercontent.com/stoin3/km-portal/${KMP_BRANCH:-main}/steamdeck"
DEST="$HOME/.local/share/km-portal"
UNIT=/etc/systemd/system/km-portal.service
GREEN=$'\e[1;32m'; YELLOW=$'\e[1;33m'; RED=$'\e[1;31m'; BOLD=$'\e[1m'; RESET=$'\e[0m'

say()  { echo "${GREEN}==>${RESET} ${BOLD}$*${RESET}"; }
warn() { echo "${YELLOW}!!${RESET} $*"; }
die()  { echo "${RED}FOUT:${RESET} $*"; read -rp "Druk op Enter om te sluiten..." _ || true; exit 1; }

[ "$(id -u)" -ne 0 ] || die "Start dit script als gewone gebruiker (deck), niet met sudo."
command -v python3 >/dev/null || die "python3 niet gevonden."
command -v openssl >/dev/null || die "openssl niet gevonden."

echo
echo "${BOLD}KM Portal installeren op de Steam Deck${RESET}"
echo

# --- 1. sudo-wachtwoord -------------------------------------------------------
if ! sudo -n true 2>/dev/null; then
    if [ "$(passwd -S "$USER" 2>/dev/null | awk '{print $2}')" = "NP" ]; then
        say "Je hebt nog geen wachtwoord. Kies er nu een (je typt blind, dat is normaal)."
        passwd || die "Wachtwoord instellen mislukt."
    fi
    say "Typ je wachtwoord (sudo):"
    sudo -v || die "sudo mislukt. Heb je een wachtwoord ingesteld? (typ: passwd)"
fi

# --- 2. bestanden ------------------------------------------------------------------
SRC_DIR="$(cd "$(dirname "${BASH_SOURCE[0]:-$0}")" 2>/dev/null && pwd || echo "")"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
if [ -n "$SRC_DIR" ] && [ -f "$SRC_DIR/kmportal_deck.py" ]; then
    cp "$SRC_DIR/kmportal_deck.py" "$TMP/"
else
    say "Bestanden downloaden..."
    curl -fsSL "$REPO_RAW/kmportal_deck.py" -o "$TMP/kmportal_deck.py" || die "Downloaden mislukt. Heb je internet?"
fi
python3 -m py_compile "$TMP/kmportal_deck.py" || die "kmportal_deck.py is beschadigd."

say "Installeren in $DEST"
sudo systemctl stop km-portal.service 2>/dev/null || true
sudo install -d -m 755 -o root -g root "$DEST"
sudo install -m 644 -o root -g root "$TMP/kmportal_deck.py" "$DEST/kmportal_deck.py"

# --- 3. koppelcode + certificaat (bestaande code blijft behouden) ---------------------------
say "Koppelcode en versleuteling voorbereiden..."
CODE="$(sudo /usr/bin/python3 "$DEST/kmportal_deck.py" --init)" || die "Initialiseren mislukt."

# --- 4. muis 1-op-1 (geen extra Linux-acceleratie: Windows rekent de snelheid al uit) ---
say "Muisacceleratie voor de KM Portal-muis uitzetten (snelheid = exact je PC)..."
sudo install -d -m 755 /etc/X11/xorg.conf.d
sudo tee /etc/X11/xorg.conf.d/50-km-portal.conf >/dev/null <<'EOF'
# KM Portal: de PC stuurt al de juiste (Windows-)muisbeweging; niets extra versnellen.
Section "InputClass"
    Identifier "KM Portal Mouse flat"
    MatchProduct "KM Portal Mouse"
    MatchIsPointer "on"
    Option "AccelProfile" "flat"
    Option "AccelSpeed" "0"
EndSection
EOF
# KDE Plasma (Wayland) per-apparaat instelling
KWC="$(command -v kwriteconfig6 || command -v kwriteconfig5 || true)"
if [ -n "$KWC" ]; then
    "$KWC" --file kcminputrc --group Libinput --group 4617 --group 19277 --group "KM Portal Mouse" \
        --key PointerAccelerationProfile 1 || true
    "$KWC" --file kcminputrc --group Libinput --group 4617 --group 19277 --group "KM Portal Mouse" \
        --key PointerAcceleration 0 || true
fi

# --- 5. systemd-service: start altijd automatisch (ook in Game Mode) -------------------
say "Service installeren (start automatisch bij elke opstart)..."
sudo tee "$UNIT" >/dev/null <<EOF
[Unit]
Description=KM Portal - toetsenbord en muis van je Windows-PC
After=network.target

[Service]
Type=simple
ExecStartPre=-/usr/bin/modprobe uinput
ExecStart=/usr/bin/python3 -u $DEST/kmportal_deck.py
Restart=always
RestartSec=2
# Voorrang op de CPU zodat invoer nooit hapert, ook niet als een game alles opeist
CPUSchedulingPolicy=rr
CPUSchedulingPriority=20
Nice=-10

[Install]
WantedBy=multi-user.target
EOF
sudo systemctl daemon-reload
sudo systemctl enable km-portal.service >/dev/null 2>&1
sudo systemctl restart km-portal.service
sleep 2
if ! systemctl is-active --quiet km-portal.service; then
    sudo journalctl -u km-portal.service -n 20 --no-pager || true
    die "De service start niet. Zie de foutmelding hierboven."
fi

# --- 6. koppelcode op het bureaublad -------------------------------------------------
DESKTOP="$(xdg-user-dir DESKTOP 2>/dev/null || echo "$HOME/Desktop")"
mkdir -p "$DESKTOP"
cat > "$DESKTOP/KM-Portal-koppelcode.txt" <<EOF
KM Portal koppelcode:  $CODE

Vul deze code in op je Windows-PC als KM Portal erom vraagt
(of via rechtermuisknop op het KM Portal-icoon > Koppelcode invoeren).
EOF

echo
echo "${GREEN}============================================================${RESET}"
echo "${GREEN}  KM Portal draait op je Steam Deck!${RESET}"
echo
echo "  Jouw koppelcode:   ${BOLD}${CODE}${RESET}"
echo
echo "  (staat ook in KM-Portal-koppelcode.txt op je bureaublad)"
echo "  Installeer nu KM Portal op je Windows-PC en vul deze code in."
echo "${GREEN}============================================================${RESET}"
echo
read -rp "Druk op Enter om te sluiten..." _ || true
