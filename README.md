# KM Portal

Gebruik **één toetsenbord en muis** voor je **Windows-PC** én je **Steam Deck**.
Druk op **Scroll Lock** (of **Ctrl+Alt+S**) en je toetsenbord en muis besturen meteen de Steam Deck. Druk nog een keer en je zit weer op je PC.

- ⚡ **Vrijwel geen vertraging.** Elke toetsaanslag en muisbeweging gaat direct over je netwerk (meestal 1 ms of minder).
- 🎮 **Werkt in Game Mode én Desktop Mode.** De Deck ziet een gewoon toetsenbord en een gewone muis, net alsof je ze via USB hebt aangesloten.
- 🖱️ **Dezelfde muissnelheid als op je PC.** Windows rekent de beweging uit met jouw instellingen, zoals muissnelheid en "Verbeterde aanwijsprecisie". De Deck neemt die beweging 1-op-1 over.
- 🔌 **Altijd aan.** Het programma start vanzelf op de Deck (ook in Game Mode) en op Windows (bij het inloggen).
- 🔎 **Geen IP-adressen nodig.** De PC zoekt de Deck zelf op je netwerk. Je hoeft maar één keer een koppelcode in te vullen.
- 🔒 **Versleuteld.** Alleen jouw PC kan de Deck besturen. Je wachtwoorden gaan niet leesbaar over het netwerk.

---

## Installeren in 2 stappen

> Doe **eerst de Steam Deck**. Daar krijg je de koppelcode die je daarna op de PC invult.

### Stap 1 – Steam Deck (± 2 minuten)

1. Houd de **aan/uit-knop** ingedrukt en kies **Switch to Desktop** (Desktop Mode).
2. Open **Konsole**. Klik linksonder op het Steam Deck-menu en ga naar **System → Konsole**.
3. Typ (of plak) dit commando en druk op **Enter**:

   ```bash
   bash <(curl -fsSL https://raw.githubusercontent.com/stoin3/km-portal/main/steamdeck/install.sh)
   ```

4. Heb je nog nooit een wachtwoord ingesteld op je Deck? Dan vraagt het script je om er nu een te kiezen. Je ziet tijdens het typen niets op het scherm, dat is normaal. Daarna vraagt het nog een keer om dat wachtwoord.
5. Aan het eind zie je je **koppelcode**, bijvoorbeeld `K7QM-2XPA-9RTF`. Die staat ook in **KM-Portal-koppelcode.txt** op je bureaublad.

Klaar. Je kunt gewoon terug naar Game Mode. KM Portal blijft altijd draaien, ook na een herstart.

<details>
<summary>Werkt het commando niet? Zo installeer je het zonder commando</summary>

1. Open op de Deck een browser en download
   <https://github.com/stoin3/km-portal/archive/refs/heads/main.zip>
2. Pak de zip uit: rechtermuisknop → **Extract → Extract archive here**.
3. Open de map `km-portal-main/steamdeck`, klik met de rechtermuisknop op een lege plek en kies **Open Terminal Here**.
4. Typ `bash install.sh` en druk op **Enter**.
</details>

### Stap 2 – Windows-PC (± 1 minuut)

1. Download <https://github.com/stoin3/km-portal/archive/refs/heads/main.zip>.
2. Klik met de rechtermuisknop op de zip, kies **Alles uitpakken…** en dan **Uitpakken**.
3. Open de map `km-portal-main\windows` en dubbelklik op **`Installeren.bat`**.
   - Ziet u "Windows heeft uw pc beschermd"? Klik op **Meer info** en dan op **Toch uitvoeren**.
   - Klik op **Ja** als Windows om beheerdersrechten vraagt.
4. Vul de **koppelcode** van je Steam Deck in en klik op **OK**.

Rechtsonder bij de klok verschijnt een rond icoon. Wordt het **groen (PC)**, dan zijn de PC en de Deck met elkaar verbonden.

---

## Gebruiken

| Wat | Hoe |
|---|---|
| Wisselen tussen PC en Steam Deck | **Scroll Lock** of **Ctrl+Alt+S**. Dubbelklikken op het icoon kan ook. |
| Grijs icoon **…** | De PC zoekt de Steam Deck. Staat de Deck aan en zit hij op hetzelfde netwerk? |
| Groen icoon **PC** | Verbonden. Je toetsenbord en muis besturen de PC. |
| Blauw icoon **SD** | Je toetsenbord en muis besturen de Steam Deck. |
| Rood icoon **!** | De koppelcode ontbreekt of klopt niet. Klik met de rechtermuisknop op het icoon en kies **Koppelcode invoeren…**. |
| Vertraging bekijken | Klik met de rechtermuisknop op het icoon. Bovenaan zie je bijvoorbeeld "Verbonden met steamdeck (0.8 ms)". |

Valt de verbinding weg terwijl je de Deck bestuurt? Dan gaat de besturing **automatisch terug naar je PC**. Je raakt je toetsenbord dus nooit kwijt.

### Je middelste scherm automatisch laten omschakelen (optioneel, aanrader)

De meeste monitoren kunnen door de PC van ingang worden gewisseld (DDC/CI). Dan schakelt je middelste scherm vanzelf naar HDMI (de Deck) als je op Scroll Lock drukt, en weer terug als je nog een keer drukt.

1. Klik met de rechtermuisknop op het KM Portal-icoon en kies **Monitor automatisch omschakelen instellen…**.
2. Volg de 2 stappen op het scherm.

Gebeurt er niets? Zet dan **DDC/CI** aan in het menu van je monitor (met de knoppen op de monitor zelf). Bij een paar monitoren werkt het helaas helemaal niet.

### Instellingen aanpassen

Klik met de rechtermuisknop op het icoon en kies **Instellingen openen**. Kladblok opent dan. Sla het bestand op en sluit Kladblok, dan gaan de wijzigingen meteen in.

- `hotkeys = ScrollLock, Ctrl+Alt+S` – je eigen sneltoets(en), bijvoorbeeld `Pause` of `Ctrl+Shift+F12`.
- `mouse_speed = 1.0` – laat dit op 1.0 staan, dan is de muis exact even snel als op je PC.
- `deck_address =` – laat dit leeg. Vul het alleen in als automatisch zoeken niet lukt (zie Problemen oplossen).

---

## Tips voor de laagste vertraging

- **Het beste:** sluit de Deck met een **netwerkkabel** aan, via een dock of een USB-C-hub met netwerkpoort.
- Via wifi: gebruik **5 GHz**. KM Portal zet de energiebesparing van de wifi op de Deck automatisch uit zodra je PC verbindt, want die zorgt voor haperingen.
- KM Portal krijgt op beide apparaten voorrang op de processor. Ook als een game alles opeist, blijft je invoer vloeiend.

## Goed om te weten

- **Toetsenbordindeling:** de Deck gebruikt zijn eigen indeling.
  - Desktop Mode: stel die in via **Systeeminstellingen → Toetsenbord**.
  - Game Mode: de Deck gebruikt standaard de Amerikaanse indeling (US). Voor een Nederlands toetsenbord met US-International is dat precies goed.
- **Muissnelheid op de Deck:** KM Portal zet de Linux-muisversnelling uit voor zijn eigen virtuele muis. Zo telt alleen de snelheid die Windows uitrekent. In games is de beweging dus exact gelijk aan je PC, en in Desktop Mode ook.
- **Noodgeval:** **Ctrl+Alt+Del** werkt altijd op je PC. Via Taakbeheer kun je `KMPortal.exe` stoppen.
- **Na een grote SteamOS-update** werkt KM Portal normaal gewoon door. Doet het niets meer? Voer dan het installatiecommando van stap 1 nog een keer uit. Je koppelcode blijft hetzelfde.

## Problemen oplossen

**Het icoon blijft grijs (…)**
- Staan de PC en de Deck op **hetzelfde netwerk**? Een "gastnetwerk" of "AP-isolatie" op de router blokkeert het zoeken.
- Controleer op de Deck in Konsole of KM Portal draait:
  ```bash
  systemctl status km-portal
  ```
- Lukt het automatisch zoeken niet? Vul dan in de instellingen `deck_address = steamdeck` in. Werkt dat ook niet, gebruik dan het IP-adres van de Deck. Dat vind je onder **Instellingen → Internet → je netwerk**.

**De koppelcode kwijt?** Open Konsole op de Deck en typ:
```bash
sudo cat /etc/km-portal/pairing-code
```

**Een nieuwe koppelcode maken** (bijvoorbeeld als iemand anders de code kent):
```bash
sudo python3 ~/.local/share/km-portal/kmportal_deck.py --new-code
```
```bash
sudo systemctl restart km-portal
```
Vul daarna de nieuwe code in op de PC.

**Logboek van de Deck bekijken:**
```bash
journalctl -u km-portal -f
```

---

## Verwijderen

- **Windows:** dubbelklik op `windows\Verwijderen.bat`.
- **Steam Deck:** open Konsole en typ:
  ```bash
  bash <(curl -fsSL https://raw.githubusercontent.com/stoin3/km-portal/main/steamdeck/uninstall.sh)
  ```

---

## Hoe het werkt (technisch)

```
 Windows-PC                                         Steam Deck
 ┌──────────────────────────┐   TLS over TCP     ┌──────────────────────────────┐
 │ KMPortal.exe (tray)       │ ─────────────────▶ │ kmportal_deck.py (systemd)   │
 │ • low-level keyboard/mouse │   poort 24851     │ • /dev/uinput:                │
 │   hooks, sneltoets         │                   │   "KM Portal Keyboard"        │
 │ • muisdelta = wat Windows  │ ◀──── UDP ─────── │   "KM Portal Mouse"           │
 │   zelf zou bewegen         │  ontdekken 24850  │ • werkt onder gamescope én KDE│
 └──────────────────────────┘                    └──────────────────────────────┘
```

- **Windows:** `windows/KMPortal.cs` wordt tijdens de installatie gecompileerd met de .NET-compiler die al in Windows zit. Er wordt dus geen kant-en-klare .exe gedownload. Het programma start via Taakplanner bij het inloggen, met hoogste rechten. Daardoor werkt de sneltoets ook als een programma met beheerdersrechten op de voorgrond staat.
- **Steam Deck:** `steamdeck/kmportal_deck.py` gebruikt alleen de standaardbibliotheek van Python. Het maakt via `/dev/uinput` een virtueel toetsenbord en een virtuele muis op kernelniveau. Daarom werkt het in elke modus, onafhankelijk van gamescope, X11 of Wayland. Het draait als systemd-service met realtime-prioriteit.
- **Koppelen en beveiliging:** de Deck maakt een willekeurige koppelcode van 12 tekens (60 bits) en een eigen TLS-certificaat. Bij elke verbinding bewijzen beide kanten dat ze de code kennen (HMAC-SHA256 over PBKDF2). Dat bewijs is gekoppeld aan de vingerafdruk van het certificaat, zodat iemand anders zich niet tussen de PC en de Deck kan zetten.
- **Wisselen zonder vastzittende toetsen:** houd je tijdens het wisselen een toets ingedrukt? Dan krijgt de kant waar je die toets indrukte ook het loslaten. Bij teruggaan naar de PC laat de Deck automatisch alle toetsen los.
