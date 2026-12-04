#!/usr/bin/env python3
"""
KM Portal - Steam Deck agent.

Ontvangt toetsenbord- en muisinvoer van de Windows-PC en speelt die af via
/dev/uinput (een virtueel toetsenbord en een virtuele muis op kernelniveau).
Daardoor werkt het overal: Desktop Mode (KDE, X11 of Wayland) en Game Mode
(gamescope) - precies alsof er een USB-toetsenbord en -muis in de Deck zit.

Draait als systemd-service (root). Alleen Python-standaardbibliotheek.
"""

import argparse
import fcntl
import hashlib
import hmac
import logging
import os
import re
import secrets
import socket
import ssl
import struct
import subprocess
import sys
import threading
import time

VERSION = "1.0.0"

DISCOVERY_PORT = int(os.environ.get("KMP_DISCOVERY_PORT", "24850"))
TCP_PORT = int(os.environ.get("KMP_TCP_PORT", "24851"))
CONF_DIR = os.environ.get("KMP_CONF_DIR", "/etc/km-portal")

CODE_FILE = "pairing-code"
CERT_FILE = "server.crt"
KEY_FILE = "server.key"
SETTINGS_FILE = "settings.conf"

PBKDF2_SALT = b"km-portal-pairing-v1"
PBKDF2_ITER = 200000
CODE_ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"  # geen 0/O/1/I

# --- protocol ---------------------------------------------------------------
MSG_MOVE = 1         # <hh  dx, dy
MSG_BUTTON = 2       # <BB  knop (1=L 2=R 3=M 4=X1 5=X2), ingedrukt
MSG_WHEEL = 3        # <hh  verticaal, horizontaal (120 = 1 klik)
MSG_KEY = 4          # <HB  linux keycode, ingedrukt
MSG_RELEASE_ALL = 5  # -
MSG_PING = 6         # <I   volgnummer  (antwoord: PONG met hetzelfde nummer)
MSG_ACTIVE = 7       # <B   1 = PC stuurt nu de Deck aan, 0 = terug naar PC
PAYLOAD_LEN = {MSG_MOVE: 4, MSG_BUTTON: 2, MSG_WHEEL: 4, MSG_KEY: 3,
               MSG_RELEASE_ALL: 0, MSG_PING: 4, MSG_ACTIVE: 1}

# --- linux input constanten ----------------------------------------------------
EV_SYN, EV_KEY, EV_REL = 0x00, 0x01, 0x02
SYN_REPORT = 0
REL_X, REL_Y, REL_HWHEEL, REL_WHEEL = 0x00, 0x01, 0x06, 0x08
REL_WHEEL_HI_RES, REL_HWHEEL_HI_RES = 0x0B, 0x0C
BTN_LEFT, BTN_RIGHT, BTN_MIDDLE, BTN_SIDE, BTN_EXTRA = 0x110, 0x111, 0x112, 0x113, 0x114
BUTTONS = {1: BTN_LEFT, 2: BTN_RIGHT, 3: BTN_MIDDLE, 4: BTN_SIDE, 5: BTN_EXTRA}
BUS_USB = 0x03

UI_DEV_CREATE = 0x5501
UI_DEV_DESTROY = 0x5502
UI_SET_EVBIT = 0x40045564
UI_SET_KEYBIT = 0x40045565
UI_SET_RELBIT = 0x40045566

VENDOR = 0x1209
PRODUCT_KBD = 0x4B4B
PRODUCT_MOUSE = 0x4B4D
KBD_NAME = "KM Portal Keyboard"
MOUSE_NAME = "KM Portal Mouse"

EVENT_FMT = "@llHHi"  # struct input_event (64-bit)

log = logging.getLogger("km-portal")


# =============================================================================
# uinput
# =============================================================================
class UInputDevice:
    def __init__(self, name, product, keys, rels, dry_run=False):
        self.name = name
        self.dry_run = dry_run
        self.fd = None
        if dry_run:
            return
        fd = os.open("/dev/uinput", os.O_WRONLY | os.O_CLOEXEC)
        try:
            fcntl.ioctl(fd, UI_SET_EVBIT, EV_KEY)
            for k in keys:
                fcntl.ioctl(fd, UI_SET_KEYBIT, k)
            if rels:
                fcntl.ioctl(fd, UI_SET_EVBIT, EV_REL)
                for r in rels:
                    fcntl.ioctl(fd, UI_SET_RELBIT, r)
            # struct uinput_user_dev: name[80], input_id (4x u16), ff_effects_max, 4x abs[64]
            dev = struct.pack("<80sHHHHI256i", name.encode()[:79], BUS_USB, VENDOR,
                              product, 1, 0, *([0] * 256))
            os.write(fd, dev)
            fcntl.ioctl(fd, UI_DEV_CREATE)
        except Exception:
            os.close(fd)
            raise
        self.fd = fd

    def write(self, events):
        """events: lijst van (type, code, value); er wordt automatisch SYN_REPORT achter gezet."""
        if not events:
            return
        if self.dry_run:
            log.info("[%s] %s", self.name, events)
            return
        data = b"".join(struct.pack(EVENT_FMT, 0, 0, t, c, v) for t, c, v in events)
        data += struct.pack(EVENT_FMT, 0, 0, EV_SYN, SYN_REPORT, 0)
        os.write(self.fd, data)

    def close(self):
        if self.fd is not None:
            try:
                fcntl.ioctl(self.fd, UI_DEV_DESTROY)
            except OSError:
                pass
            os.close(self.fd)
            self.fd = None


class VirtualInput:
    """Virtueel toetsenbord + virtuele muis, met bijhouden van ingedrukte toetsen."""

    def __init__(self, dry_run=False):
        kbd_keys = [k for k in range(1, 249)]
        self.kbd = UInputDevice(KBD_NAME, PRODUCT_KBD, kbd_keys, [], dry_run)
        self.mouse = UInputDevice(MOUSE_NAME, PRODUCT_MOUSE, list(BUTTONS.values()),
                                  [REL_X, REL_Y, REL_WHEEL, REL_HWHEEL,
                                   REL_WHEEL_HI_RES, REL_HWHEEL_HI_RES], dry_run)
        self.lock = threading.Lock()
        self.keys_down = set()
        self.buttons_down = set()
        self.wheel_acc = [0, 0]

    def move(self, dx, dy):
        ev = []
        if dx:
            ev.append((EV_REL, REL_X, dx))
        if dy:
            ev.append((EV_REL, REL_Y, dy))
        with self.lock:
            self.mouse.write(ev)

    def button(self, btn, down):
        code = BUTTONS.get(btn)
        if code is None:
            return
        with self.lock:
            if down:
                self.buttons_down.add(code)
            else:
                self.buttons_down.discard(code)
            self.mouse.write([(EV_KEY, code, 1 if down else 0)])

    def wheel(self, v, h):
        ev = []
        with self.lock:
            if v:
                ev.append((EV_REL, REL_WHEEL_HI_RES, v))
                self.wheel_acc[0] += v
                notches = int(self.wheel_acc[0] / 120)
                if notches:
                    self.wheel_acc[0] -= notches * 120
                    ev.append((EV_REL, REL_WHEEL, notches))
            if h:
                ev.append((EV_REL, REL_HWHEEL_HI_RES, h))
                self.wheel_acc[1] += h
                notches = int(self.wheel_acc[1] / 120)
                if notches:
                    self.wheel_acc[1] -= notches * 120
                    ev.append((EV_REL, REL_HWHEEL, notches))
            self.mouse.write(ev)

    def key(self, code, down):
        if not 1 <= code <= 248:
            return
        with self.lock:
            if down:
                if code in self.keys_down:
                    return  # Linux regelt zelf de toetsherhaling
                self.keys_down.add(code)
            else:
                if code not in self.keys_down:
                    return
                self.keys_down.discard(code)
            self.kbd.write([(EV_KEY, code, 1 if down else 0)])

    def release_all(self):
        with self.lock:
            if self.keys_down:
                self.kbd.write([(EV_KEY, k, 0) for k in sorted(self.keys_down)])
                self.keys_down.clear()
            if self.buttons_down:
                self.mouse.write([(EV_KEY, b, 0) for b in sorted(self.buttons_down)])
                self.buttons_down.clear()
            self.wheel_acc = [0, 0]

    def close(self):
        self.release_all()
        self.kbd.close()
        self.mouse.close()


# =============================================================================
# configuratie / koppelcode / certificaat
# =============================================================================
def normalize_code(code):
    return re.sub(r"[^A-Z0-9]", "", code.upper())


def format_code(code):
    code = normalize_code(code)
    return "-".join(code[i:i + 4] for i in range(0, len(code), 4))


def derive_key(code):
    return hashlib.pbkdf2_hmac("sha256", normalize_code(code).encode("ascii"),
                               PBKDF2_SALT, PBKDF2_ITER, 32)


def conf_path(name):
    return os.path.join(CONF_DIR, name)


def read_settings():
    settings = {"disable_wifi_powersave": "true"}
    try:
        with open(conf_path(SETTINGS_FILE)) as f:
            for line in f:
                line = line.strip()
                if not line or line.startswith("#") or "=" not in line:
                    continue
                k, v = line.split("=", 1)
                settings[k.strip().lower()] = v.strip()
    except FileNotFoundError:
        pass
    return settings


def init_config(new_code=False):
    """Maakt (indien nodig) de koppelcode en het TLS-certificaat aan. Geeft de code terug."""
    os.makedirs(CONF_DIR, mode=0o700, exist_ok=True)
    code_path = conf_path(CODE_FILE)
    if new_code or not os.path.exists(code_path):
        code = "".join(secrets.choice(CODE_ALPHABET) for _ in range(12))
        fd = os.open(code_path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(fd, "w") as f:
            f.write(format_code(code) + "\n")
    with open(code_path) as f:
        code = f.read().strip()

    crt, key = conf_path(CERT_FILE), conf_path(KEY_FILE)
    if not (os.path.exists(crt) and os.path.exists(key)):
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes",
                        "-keyout", key, "-out", crt, "-days", "36500",
                        "-subj", "/CN=km-portal"],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        os.chmod(key, 0o600)

    settings_path = conf_path(SETTINGS_FILE)
    if not os.path.exists(settings_path):
        with open(settings_path, "w") as f:
            f.write("# KM Portal instellingen (Steam Deck)\n"
                    "# Zet wifi-energiebesparing uit zodra de PC verbindt.\n"
                    "# Dat voorkomt haperingen/vertraging over wifi.\n"
                    "disable_wifi_powersave = true\n")
    return format_code(code)


def wifi_powersave_off():
    try:
        for iface in os.listdir("/sys/class/net"):
            if os.path.isdir(os.path.join("/sys/class/net", iface, "wireless")):
                subprocess.run(["iw", "dev", iface, "set", "power_save", "off"],
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=5)
    except Exception as e:  # iw ontbreekt o.i.d. - niet fataal
        log.debug("wifi power save uitzetten mislukt: %s", e)


# =============================================================================
# server
# =============================================================================
class ProtocolError(Exception):
    pass


def recv_exact(sock, n):
    buf = b""
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            raise ConnectionError("verbinding gesloten")
        buf += chunk
    return buf


class Agent:
    def __init__(self, dry_run=False):
        code = init_config()
        self.key = derive_key(code)
        self.settings = read_settings()
        crt = conf_path(CERT_FILE)
        with open(crt) as f:
            self.fingerprint = hashlib.sha256(ssl.PEM_cert_to_DER_cert(f.read())).digest()
        self.ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        self.ctx.minimum_version = ssl.TLSVersion.TLSv1_2
        self.ctx.load_cert_chain(crt, conf_path(KEY_FILE))
        self.input = VirtualInput(dry_run)
        self.hostname = socket.gethostname()
        self.active_lock = threading.Lock()
        self.active_sock = None
        log.info("KM Portal %s gestart (%s), virtueel toetsenbord + muis aangemaakt",
                 VERSION, "dry-run" if dry_run else "uinput")

    # --- ontdekking: de PC roept via broadcast "KMP-DISCOVER", wij antwoorden ---
    def discovery_loop(self):
        while True:
            try:
                s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
                s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
                s.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
                s.bind(("", DISCOVERY_PORT))
                reply = ("KMP-HERE 1 %d %s" % (TCP_PORT, self.hostname)).encode()
                while True:
                    data, addr = s.recvfrom(512)
                    if data.startswith(b"KMP-DISCOVER 1"):
                        s.sendto(reply, addr)
            except Exception as e:
                log.warning("discovery fout: %s (opnieuw over 2s)", e)
                time.sleep(2)

    def serve(self):
        threading.Thread(target=self.discovery_loop, daemon=True).start()
        while True:
            try:
                srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
                srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
                srv.bind(("", TCP_PORT))
                srv.listen(4)
                log.info("luistert op TCP %d, discovery op UDP %d", TCP_PORT, DISCOVERY_PORT)
                while True:
                    conn, addr = srv.accept()
                    threading.Thread(target=self.handle, args=(conn, addr), daemon=True).start()
            except Exception as e:
                log.warning("server fout: %s (opnieuw over 2s)", e)
                time.sleep(2)

    def handle(self, raw, addr):
        ip = addr[0]
        tls = None
        try:
            raw.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            raw.setsockopt(socket.SOL_SOCKET, socket.SO_KEEPALIVE, 1)
            raw.settimeout(10)
            tls = self.ctx.wrap_socket(raw, server_side=True)

            # wederzijdse authenticatie met de koppelcode, gebonden aan ons certificaat
            sn = secrets.token_bytes(32)
            tls.sendall(b"KMP1" + sn)
            msg = recv_exact(tls, 64)
            cn, cmac = msg[:32], msg[32:]
            expect = hmac.new(self.key, b"client" + sn + cn + self.fingerprint, hashlib.sha256).digest()
            if not hmac.compare_digest(cmac, expect):
                log.warning("verbinding van %s geweigerd: verkeerde koppelcode", ip)
                time.sleep(1)
                return
            tls.sendall(hmac.new(self.key, b"server" + sn + cn + self.fingerprint, hashlib.sha256).digest())

            with self.active_lock:
                old = self.active_sock
                self.active_sock = tls
            if old is not None:
                try:
                    old.close()
                except Exception:
                    pass
            self.input.release_all()
            log.info("PC verbonden: %s", ip)
            if self.settings.get("disable_wifi_powersave", "true").lower() in ("1", "true", "yes", "ja"):
                threading.Thread(target=wifi_powersave_off, daemon=True).start()

            tls.settimeout(5)  # de PC pingt elke seconde
            self.pump(tls)
        except (ConnectionError, socket.timeout, ssl.SSLError, OSError, ProtocolError) as e:
            log.info("verbinding met %s beëindigd: %s", ip, e)
        except Exception:
            log.exception("onverwachte fout in verbinding met %s", ip)
        finally:
            was_active = False
            with self.active_lock:
                if self.active_sock is tls and tls is not None:
                    self.active_sock = None
                    was_active = True
            if was_active:
                self.input.release_all()
            try:
                (tls or raw).close()
            except Exception:
                pass

    def pump(self, tls):
        vi = self.input
        buf = b""
        unpack_hh = struct.Struct("<hh").unpack_from
        while True:
            data = tls.recv(65536)
            if not data:
                raise ConnectionError("PC heeft de verbinding gesloten")
            if self.active_sock is not tls:
                raise ConnectionError("vervangen door nieuwere verbinding")
            buf += data
            i, n = 0, len(buf)
            while i < n:
                t = buf[i]
                plen = PAYLOAD_LEN.get(t)
                if plen is None:
                    raise ProtocolError("onbekend berichttype %d" % t)
                if i + 1 + plen > n:
                    break
                p = i + 1
                if t == MSG_MOVE:
                    dx, dy = unpack_hh(buf, p)
                    vi.move(dx, dy)
                elif t == MSG_KEY:
                    code, down = struct.unpack_from("<HB", buf, p)
                    vi.key(code, bool(down))
                elif t == MSG_BUTTON:
                    vi.button(buf[p], bool(buf[p + 1]))
                elif t == MSG_WHEEL:
                    v, h = unpack_hh(buf, p)
                    vi.wheel(v, h)
                elif t == MSG_PING:
                    tls.sendall(bytes([MSG_PING]) + buf[p:p + 4])
                elif t == MSG_RELEASE_ALL:
                    vi.release_all()
                elif t == MSG_ACTIVE:
                    if not buf[p]:
                        vi.release_all()
                    log.info("besturing: %s", "Steam Deck" if buf[p] else "PC")
                i = p + plen
            buf = buf[i:]


def main():
    ap = argparse.ArgumentParser(description="KM Portal Steam Deck agent")
    ap.add_argument("--init", action="store_true", help="maak koppelcode + certificaat aan en toon de code")
    ap.add_argument("--show-code", action="store_true", help="toon de koppelcode")
    ap.add_argument("--new-code", action="store_true", help="maak een nieuwe koppelcode")
    ap.add_argument("--dry-run", action="store_true", help="geen uinput; log de events (voor testen)")
    args = ap.parse_args()

    logging.basicConfig(level=logging.INFO, format="%(levelname)s %(message)s", stream=sys.stdout)

    if args.init or args.show_code or args.new_code:
        print(init_config(new_code=args.new_code))
        return

    agent = Agent(dry_run=args.dry_run)
    try:
        agent.serve()
    finally:
        agent.input.close()


if __name__ == "__main__":
    main()
