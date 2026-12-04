#!/bin/bash
# KM Portal - verwijderen van de Steam Deck.   Gebruik: bash uninstall.sh
set -u
echo "KM Portal verwijderen..."
sudo -v || exit 1
sudo systemctl disable --now km-portal.service 2>/dev/null
sudo rm -f /etc/systemd/system/km-portal.service /etc/X11/xorg.conf.d/50-km-portal.conf
sudo systemctl daemon-reload
sudo rm -rf "$HOME/.local/share/km-portal" /etc/km-portal
DESKTOP="$(xdg-user-dir DESKTOP 2>/dev/null || echo "$HOME/Desktop")"
rm -f "$DESKTOP/KM-Portal-koppelcode.txt"
echo "Klaar. KM Portal is verwijderd."
read -rp "Druk op Enter om te sluiten..." _ || true
