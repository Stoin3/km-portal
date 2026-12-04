// KM Portal - Windows client
//
// Vangt toetsenbord en muis af met low-level hooks. Met een sneltoets schakel je
// tussen "PC" en "Steam Deck". In Steam Deck-stand wordt alle invoer geblokkeerd
// op de PC en via een versleutelde, direct-verzonden TCP-verbinding naar de Deck
// gestuurd. De muisbeweging die we doorsturen is de beweging die Windows zelf
// berekent (inclusief je muissnelheid en "Verbeterde aanwijsprecisie"), zodat de
// muis op de Deck exact even snel aanvoelt als op je PC.
//
// Geschreven in C# 5 zodat het met de csc.exe die in elke Windows-installatie zit
// gecompileerd kan worden (zie install.ps1).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KMPortal
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            using (var mutex = new Mutex(true, "Local\\KMPortal-SingleInstance", out created))
            {
                if (!created) return;
                Native.MakeDpiAware();
                try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High; } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new PortalApp());
                GC.KeepAlive(mutex);
            }
        }
    }

    // =====================================================================
    // Instellingen  (%APPDATA%\KMPortal\config.ini)
    // =====================================================================
    class Config
    {
        public string FilePath;
        public string PairingCode = "";
        public string Hotkeys = "ScrollLock, Ctrl+Alt+S";
        public string DeckAddress = "";
        public string LastAddress = "";
        public double MouseSpeed = 1.0;
        public bool MonitorSwitch = false;
        public string Monitor = "middle";
        public int MonitorInputPc = -1;
        public int MonitorInputDeck = -1;
        readonly object fileLock = new object();

        public Config()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KMPortal");
            Directory.CreateDirectory(dir);
            FilePath = Path.Combine(dir, "config.ini");
        }

        public void Load()
        {
            lock (fileLock)
            {
                if (!File.Exists(FilePath)) { Save(); return; }
                foreach (string rawLine in File.ReadAllLines(FilePath))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "pairing_code": PairingCode = v; break;
                        case "hotkeys": if (v.Length > 0) Hotkeys = v; break;
                        case "deck_address": DeckAddress = v; break;
                        case "last_address": LastAddress = v; break;
                        case "mouse_speed":
                            double d;
                            if (double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0)
                                MouseSpeed = d;
                            break;
                        case "monitor_switch": MonitorSwitch = ParseBool(v); break;
                        case "monitor": if (v.Length > 0) Monitor = v; break;
                        case "monitor_input_pc": MonitorInputPc = ParseInt(v); break;
                        case "monitor_input_deck": MonitorInputDeck = ParseInt(v); break;
                    }
                }
            }
        }

        public void Save()
        {
            lock (fileLock)
            {
                var sb = new StringBuilder();
                sb.AppendLine("# KM Portal instellingen");
                sb.AppendLine("# Na het wijzigen: rechtermuisknop op het tray-icoon > Instellingen herladen.");
                sb.AppendLine();
                sb.AppendLine("# Koppelcode van je Steam Deck (staat in KM-Portal-koppelcode.txt op het bureaublad van de Deck)");
                sb.AppendLine("pairing_code = " + PairingCode);
                sb.AppendLine();
                sb.AppendLine("# Sneltoets(en) om te wisselen tussen PC en Steam Deck, gescheiden door komma's.");
                sb.AppendLine("# Voorbeelden: ScrollLock   Pause   Ctrl+Alt+S   Ctrl+Shift+F12   Win+Alt+D");
                sb.AppendLine("hotkeys = " + Hotkeys);
                sb.AppendLine();
                sb.AppendLine("# Leeg laten = de Steam Deck wordt automatisch gevonden op je netwerk.");
                sb.AppendLine("# Alleen invullen als automatisch zoeken niet werkt (bv. steamdeck of 192.168.1.50).");
                sb.AppendLine("deck_address = " + DeckAddress);
                sb.AppendLine();
                sb.AppendLine("# Extra vermenigvuldiger voor de muis op de Deck. 1.0 = exact gelijk aan je PC.");
                sb.AppendLine("mouse_speed = " + MouseSpeed.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine();
                sb.AppendLine("# Middelste monitor automatisch van ingang wisselen (DDC/CI).");
                sb.AppendLine("# Stel dit in via het tray-menu: 'Monitor automatisch omschakelen instellen...'");
                sb.AppendLine("monitor_switch = " + (MonitorSwitch ? "true" : "false"));
                sb.AppendLine("# middle, left, right, primary of een nummer (1 = meest linkse)");
                sb.AppendLine("monitor = " + Monitor);
                sb.AppendLine("monitor_input_pc = " + (MonitorInputPc >= 0 ? "0x" + MonitorInputPc.ToString("X2") : ""));
                sb.AppendLine("monitor_input_deck = " + (MonitorInputDeck >= 0 ? "0x" + MonitorInputDeck.ToString("X2") : ""));
                sb.AppendLine();
                sb.AppendLine("# Automatisch bijgehouden, niet aanpassen:");
                sb.AppendLine("last_address = " + LastAddress);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
        }

        static bool ParseBool(string v)
        {
            v = v.ToLowerInvariant();
            return v == "true" || v == "1" || v == "yes" || v == "ja" || v == "on" || v == "aan";
        }

        static int ParseInt(string v)
        {
            v = v.Trim();
            if (v.Length == 0) return -1;
            int r;
            if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(v.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) ? r : -1;
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : -1;
        }

        public static string NormalizeCode(string code)
        {
            var sb = new StringBuilder();
            foreach (char ch in (code ?? "").ToUpperInvariant())
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')) sb.Append(ch);
            return sb.ToString();
        }
    }

    // =====================================================================
    // Sneltoetsen
    // =====================================================================
    class Hotkey
    {
        public int Vk;
        public bool Ctrl, Alt, Shift, Win;
        public string Text;

        public static List<Hotkey> ParseList(string s)
        {
            var list = new List<Hotkey>();
            foreach (string part in (s ?? "").Split(','))
            {
                string p = part.Trim();
                if (p.Length == 0) continue;
                Hotkey h = Parse(p);
                if (h != null) list.Add(h);
            }
            if (list.Count == 0) list.Add(Parse("ScrollLock"));
            return list;
        }

        static Hotkey Parse(string text)
        {
            var h = new Hotkey();
            h.Text = text;
            foreach (string rawTok in text.Split('+'))
            {
                string t = rawTok.Trim().ToLowerInvariant().Replace(" ", "");
                if (t.Length == 0) continue;
                if (t == "ctrl" || t == "control" || t == "ctl") h.Ctrl = true;
                else if (t == "alt") h.Alt = true;
                else if (t == "shift") h.Shift = true;
                else if (t == "win" || t == "windows" || t == "super" || t == "meta") h.Win = true;
                else
                {
                    int vk = KeyNameToVk(t);
                    if (vk == 0) return null;
                    h.Vk = vk;
                }
            }
            return h.Vk == 0 ? null : h;
        }

        static int KeyNameToVk(string t)
        {
            switch (t)
            {
                case "scrolllock": case "scroll": case "scrlk": case "scrolllk": return 0x91;
                case "pause": case "break": case "pausebreak": return 0x13;
                case "capslock": case "caps": return 0x14;
                case "numlock": return 0x90;
                case "space": case "spatie": return 0x20;
                case "enter": case "return": return 0x0D;
                case "tab": return 0x09;
                case "esc": case "escape": return 0x1B;
                case "insert": case "ins": return 0x2D;
                case "delete": case "del": return 0x2E;
                case "home": return 0x24;
                case "end": return 0x23;
                case "pageup": case "pgup": return 0x21;
                case "pagedown": case "pgdn": return 0x22;
                case "left": return 0x25;
                case "up": return 0x26;
                case "right": return 0x27;
                case "down": return 0x28;
                case "printscreen": case "prtsc": case "print": return 0x2C;
                case "`": case "backquote": case "tilde": case "~": return 0xC0;
                case "menu": case "apps": return 0x5D;
            }
            if (t.Length >= 2 && t[0] == 'f')
            {
                int n;
                if (int.TryParse(t.Substring(1), out n) && n >= 1 && n <= 24) return 0x70 + n - 1;
            }
            if (t.Length == 1)
            {
                char c = char.ToUpperInvariant(t[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return c;
            }
            Keys k;
            if (Enum.TryParse<Keys>(t, true, out k)) return (int)k & 0xFF;
            return 0;
        }
    }

    // =====================================================================
    // Windows scancode -> Linux keycode
    // =====================================================================
    static class KeyMap
    {
        public static int ToLinux(int vk, int scan, bool ext)
        {
            // Toetsen die beter op virtual-key herkend worden
            switch (vk)
            {
                case 0x13: return 119; // Pause
                case 0x90: return 69;  // NumLock (LL-hook meldt die als 'extended')
                case 0x2C: return 99;  // PrintScreen
                case 0xAD: return 113; // Volume mute
                case 0xAE: return 114; // Volume omlaag
                case 0xAF: return 115; // Volume omhoog
                case 0xB0: return 163; // Volgende track
                case 0xB1: return 165; // Vorige track
                case 0xB2: return 166; // Stop
                case 0xB3: return 164; // Play/pauze
            }
            if (scan == 0x36) return 54; // Rechter Shift (soms foutief 'extended')
            if (!ext)
            {
                if (scan >= 0x01 && scan <= 0x53) return scan; // identiek aan set-1 scancodes
                switch (scan)
                {
                    case 0x54: return 99;  // Alt+SysRq
                    case 0x56: return 86;  // \| naast linker shift (ISO)
                    case 0x57: return 87;  // F11
                    case 0x58: return 88;  // F12
                    case 0x64: return 183; case 0x65: return 184; case 0x66: return 185; // F13-F15
                    case 0x67: return 186; case 0x68: return 187; case 0x69: return 188; // F16-F18
                    case 0x6A: return 189; case 0x6B: return 190; case 0x6C: return 191; // F19-F21
                    case 0x6D: return 192; case 0x6E: return 193; case 0x76: return 194; // F22-F24
                    case 0x70: return 93;  // Katakana/Hiragana
                    case 0x73: return 89;  // Ro
                    case 0x79: return 92;  // Henkan
                    case 0x7B: return 94;  // Muhenkan
                    case 0x7D: return 124; // Yen
                }
                return 0;
            }
            switch (scan)
            {
                case 0x1C: return 96;  // Numpad Enter
                case 0x1D: return 97;  // Rechter Ctrl
                case 0x35: return 98;  // Numpad /
                case 0x37: return 99;  // PrintScreen
                case 0x38: return 100; // Rechter Alt / AltGr
                case 0x47: return 102; // Home
                case 0x48: return 103; // Omhoog
                case 0x49: return 104; // Page Up
                case 0x4B: return 105; // Links
                case 0x4D: return 106; // Rechts
                case 0x4F: return 107; // End
                case 0x50: return 108; // Omlaag
                case 0x51: return 109; // Page Down
                case 0x52: return 110; // Insert
                case 0x53: return 111; // Delete
                case 0x5B: return 125; // Linker Windows
                case 0x5C: return 126; // Rechter Windows
                case 0x5D: return 127; // Menu
                case 0x5E: return 116; // Power
                case 0x5F: return 142; // Sleep
                case 0x10: return 165; // Vorige track
                case 0x19: return 163; // Volgende track
                case 0x20: return 113; // Mute
                case 0x21: return 140; // Calculator
                case 0x22: return 164; // Play/pauze
                case 0x24: return 166; // Stop
                case 0x2E: return 114; // Volume omlaag
                case 0x30: return 115; // Volume omhoog
                case 0x32: return 172; // Browser home
                case 0x65: return 217; // Zoeken
                case 0x66: return 156; // Favorieten
                case 0x67: return 173; // Vernieuwen
                case 0x68: return 128; // Stop
                case 0x69: return 159; // Vooruit
                case 0x6A: return 158; // Terug
                case 0x6B: return 157; // Deze computer
                case 0x6C: return 155; // Mail
                case 0x6D: return 226; // Media
            }
            return 0;
        }
    }

    // =====================================================================
    // Netwerkverbinding met de Steam Deck
    // =====================================================================
    class Link
    {
        public const int DiscoveryPort = 24850;
        public const int DefaultTcpPort = 24851;
        const byte MSG_MOVE = 1, MSG_BUTTON = 2, MSG_WHEEL = 3, MSG_KEY = 4, MSG_RELEASE_ALL = 5, MSG_PING = 6, MSG_ACTIVE = 7;
        static readonly byte[] Salt = Encoding.ASCII.GetBytes("km-portal-pairing-v1");
        const int Pbkdf2Iterations = 200000;

        public volatile bool Connected;
        public volatile bool AuthFailed;
        public volatile string PeerName = "";
        public volatile string PeerAddress = "";
        public volatile int RttMicros = -1;
        public event Action StateChanged;

        readonly Config cfg;
        volatile byte[] key;
        readonly object qlock = new object();
        readonly MemoryStream pending = new MemoryStream();
        int moveX, moveY;
        bool hasMove;
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile bool sessionDead;
        volatile TcpClient currentTcp;

        public Link(Config cfg)
        {
            this.cfg = cfg;
            var t = new Thread(Run);
            t.IsBackground = true;
            t.Name = "KMPortal-Link";
            t.Priority = ThreadPriority.Highest;
            t.Start();
        }

        // ---------- sleutel ----------
        public void SetPairingCode(string code)
        {
            string norm = Config.NormalizeCode(code);
            key = norm.Length == 0 ? null : Pbkdf2Sha256(Encoding.ASCII.GetBytes(norm), Salt, Pbkdf2Iterations);
            AuthFailed = false;
            Reconnect();
        }

        public void Reconnect()
        {
            sessionDead = true;
            var tcp = currentTcp;
            if (tcp != null) { try { tcp.Close(); } catch { } }
            signal.Set();
            wake.Set();
        }

        static byte[] Pbkdf2Sha256(byte[] password, byte[] salt, int iterations)
        {
            using (var h = new HMACSHA256(password))
            {
                byte[] block = new byte[salt.Length + 4];
                Buffer.BlockCopy(salt, 0, block, 0, salt.Length);
                block[block.Length - 1] = 1;
                byte[] u = h.ComputeHash(block);
                byte[] t = (byte[])u.Clone();
                for (int i = 1; i < iterations; i++)
                {
                    u = h.ComputeHash(u);
                    for (int j = 0; j < t.Length; j++) t[j] ^= u[j];
                }
                return t;
            }
        }

        // ---------- versturen (wordt aangeroepen vanuit de hooks: moet razendsnel zijn) ----------
        public void Move(int dx, int dy)
        {
            if (!Connected) return;
            lock (qlock) { moveX += dx; moveY += dy; hasMove = true; }
            signal.Set();
        }

        public void Key(int code, bool down)
        {
            Enqueue(MSG_KEY, (byte)(code & 0xFF), (byte)(code >> 8), (byte)(down ? 1 : 0));
        }

        public void Button(int btn, bool down) { Enqueue(MSG_BUTTON, (byte)btn, (byte)(down ? 1 : 0)); }

        public void Wheel(int v, int h)
        {
            v = Math.Max(-32768, Math.Min(32767, v));
            h = Math.Max(-32768, Math.Min(32767, h));
            Enqueue(MSG_WHEEL, (byte)(v & 0xFF), (byte)((v >> 8) & 0xFF), (byte)(h & 0xFF), (byte)((h >> 8) & 0xFF));
        }

        public void ReleaseAll() { Enqueue(MSG_RELEASE_ALL); }
        public void Active(bool on) { Enqueue(MSG_ACTIVE, (byte)(on ? 1 : 0)); }

        void Enqueue(params byte[] msg)
        {
            if (!Connected) return;
            lock (qlock)
            {
                FlushMoveLocked();
                pending.Write(msg, 0, msg.Length);
            }
            signal.Set();
        }

        void FlushMoveLocked()
        {
            if (!hasMove) return;
            while (moveX != 0 || moveY != 0)
            {
                int x = Math.Max(-32768, Math.Min(32767, moveX));
                int y = Math.Max(-32768, Math.Min(32767, moveY));
                pending.WriteByte(MSG_MOVE);
                pending.WriteByte((byte)(x & 0xFF)); pending.WriteByte((byte)((x >> 8) & 0xFF));
                pending.WriteByte((byte)(y & 0xFF)); pending.WriteByte((byte)((y >> 8) & 0xFF));
                moveX -= x; moveY -= y;
            }
            hasMove = false;
        }

        void RaiseState()
        {
            var h = StateChanged;
            if (h != null) { try { h(); } catch { } }
        }

        // ---------- verbindingslus ----------
        void Run()
        {
            while (true)
            {
                if (key == null) { wake.WaitOne(1000); continue; }
                bool authProblem = false;
                try
                {
                    foreach (IPEndPoint ep in FindDeck())
                    {
                        try
                        {
                            Session(ep);
                        }
                        catch (AuthenticationFailed)
                        {
                            authProblem = true;
                        }
                        catch (Exception)
                        {
                        }
                        if (key == null) break;
                    }
                }
                catch (Exception) { }
                if (authProblem && !AuthFailed) { AuthFailed = true; RaiseState(); }
                wake.WaitOne(authProblem ? 5000 : 1000);
            }
        }

        class AuthenticationFailed : Exception { }

        List<IPEndPoint> FindDeck()
        {
            var result = new List<IPEndPoint>();
            if (!string.IsNullOrEmpty(cfg.DeckAddress))
            {
                string host = cfg.DeckAddress;
                int port = DefaultTcpPort;
                int colon = host.LastIndexOf(':');
                if (colon > 0 && host.IndexOf(':') == colon) { int.TryParse(host.Substring(colon + 1), out port); host = host.Substring(0, colon); }
                foreach (IPAddress a in Dns.GetHostAddresses(host))
                    if (a.AddressFamily == AddressFamily.InterNetwork) result.Add(new IPEndPoint(a, port));
                return result;
            }

            using (var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)))
            {
                udp.EnableBroadcast = true;
                byte[] msg = Encoding.ASCII.GetBytes("KMP-DISCOVER 1");
                foreach (IPAddress b in BroadcastAddresses())
                {
                    try { udp.Send(msg, msg.Length, new IPEndPoint(b, DiscoveryPort)); } catch { }
                }
                if (!string.IsNullOrEmpty(cfg.LastAddress))
                {
                    IPAddress last;
                    if (IPAddress.TryParse(cfg.LastAddress, out last))
                        try { udp.Send(msg, msg.Length, new IPEndPoint(last, DiscoveryPort)); } catch { }
                }
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 800)
                {
                    int left = (int)(800 - sw.ElapsedMilliseconds);
                    if (left <= 0) break;
                    udp.Client.ReceiveTimeout = left;
                    IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data;
                    try { data = udp.Receive(ref from); }
                    catch (SocketException) { break; }
                    string s = Encoding.ASCII.GetString(data);
                    string[] parts = s.Split(' ');
                    int port;
                    if (parts.Length >= 3 && parts[0] == "KMP-HERE" && parts[1] == "1" && int.TryParse(parts[2], out port))
                    {
                        if (parts.Length >= 4) discoveredNames[from.Address.ToString()] = parts[3].Trim();
                        var ep = new IPEndPoint(from.Address, port);
                        bool dup = false;
                        foreach (var e in result) if (e.Equals(ep)) dup = true;
                        if (!dup)
                        {
                            // vorige Deck eerst proberen
                            if (from.Address.ToString() == cfg.LastAddress) result.Insert(0, ep); else result.Add(ep);
                        }
                        if (result.Count > 0 && from.Address.ToString() == cfg.LastAddress) break;
                    }
                }
            }
            if (result.Count == 0 && !string.IsNullOrEmpty(cfg.LastAddress))
            {
                IPAddress last;
                if (IPAddress.TryParse(cfg.LastAddress, out last)) result.Add(new IPEndPoint(last, DefaultTcpPort));
            }
            return result;
        }

        static List<IPAddress> BroadcastAddresses()
        {
            var list = new List<IPAddress>();
            list.Add(IPAddress.Broadcast);
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        byte[] ip = ua.Address.GetAddressBytes();
                        byte[] mask = ua.IPv4Mask.GetAddressBytes();
                        if (mask.Length != 4 || (mask[0] | mask[1] | mask[2] | mask[3]) == 0) continue;
                        byte[] b = new byte[4];
                        for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | ~mask[i]);
                        var addr = new IPAddress(b);
                        if (!list.Contains(addr)) list.Add(addr);
                    }
                }
            }
            catch { }
            return list;
        }

        static byte[] ReadExact(Stream s, int n)
        {
            byte[] buf = new byte[n];
            int got = 0;
            while (got < n)
            {
                int r = s.Read(buf, got, n - got);
                if (r <= 0) throw new IOException("verbinding gesloten");
                got += r;
            }
            return buf;
        }

        static byte[] Concat(params byte[][] parts)
        {
            int len = 0;
            foreach (var p in parts) len += p.Length;
            byte[] r = new byte[len];
            int o = 0;
            foreach (var p in parts) { Buffer.BlockCopy(p, 0, r, o, p.Length); o += p.Length; }
            return r;
        }

        void Session(IPEndPoint ep)
        {
            byte[] k = key;
            if (k == null) return;
            sessionDead = false;
            var tcp = new TcpClient(AddressFamily.InterNetwork);
            currentTcp = tcp;
            try
            {
                IAsyncResult ar = tcp.BeginConnect(ep.Address, ep.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(2000)) throw new IOException("timeout");
                tcp.EndConnect(ar);
                tcp.NoDelay = true;
                tcp.ReceiveTimeout = 5000;
                tcp.SendTimeout = 5000;

                // Het certificaat wordt niet via een CA gecontroleerd, maar via de koppelcode:
                // beide kanten bewijzen de code te kennen, gebonden aan de vingerafdruk van dit certificaat.
                var ssl = new SslStream(tcp.GetStream(), false, delegate { return true; });
                ssl.AuthenticateAsClient("km-portal", null, SslProtocols.Tls12, false);
                byte[] fp;
                using (var sha = SHA256.Create()) fp = sha.ComputeHash(ssl.RemoteCertificate.GetRawCertData());

                byte[] hello = ReadExact(ssl, 36);
                if (Encoding.ASCII.GetString(hello, 0, 4) != "KMP1") throw new IOException("geen KM Portal");
                byte[] sn = new byte[32];
                Buffer.BlockCopy(hello, 4, sn, 0, 32);
                byte[] cn = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(cn);
                byte[] cmac, smacExpected;
                using (var h = new HMACSHA256(k))
                {
                    cmac = h.ComputeHash(Concat(Encoding.ASCII.GetBytes("client"), sn, cn, fp));
                    smacExpected = h.ComputeHash(Concat(Encoding.ASCII.GetBytes("server"), sn, cn, fp));
                }
                ssl.Write(Concat(cn, cmac));
                ssl.Flush();
                byte[] smac;
                try { smac = ReadExact(ssl, 32); }
                catch (IOException) { throw new AuthenticationFailed(); }
                bool ok = true;
                for (int i = 0; i < 32; i++) if (smac[i] != smacExpected[i]) ok = false;
                if (!ok) throw new AuthenticationFailed();

                // verbonden
                tcp.ReceiveTimeout = 0;
                lock (qlock) { pending.SetLength(0); hasMove = false; moveX = moveY = 0; }
                PeerAddress = ep.Address.ToString();
                string nm;
                PeerName = discoveredNames.TryGetValue(PeerAddress, out nm) ? nm : PeerAddress;
                if (cfg.LastAddress != PeerAddress) { cfg.LastAddress = PeerAddress; try { cfg.Save(); } catch { } }
                AuthFailed = false;
                Connected = true;
                RttMicros = -1;
                RaiseState();

                var clock = Stopwatch.StartNew();
                long lastPong = clock.ElapsedMilliseconds;
                long lastPing = -10000;
                uint pingSeq = 0;

                var reader = new Thread(delegate ()
                {
                    try
                    {
                        while (!sessionDead)
                        {
                            byte[] m = ReadExact(ssl, 5);
                            if (m[0] != MSG_PING) throw new IOException("protocol");
                            uint seq = BitConverter.ToUInt32(m, 1);
                            if (seq == (uint)Thread.VolatileRead(ref expectSeqBox[0]))
                                RttMicros = (int)((clock.ElapsedTicks - Interlocked.Read(ref pingSentTicksBox[0])) * 1000000L / Stopwatch.Frequency);
                            Interlocked.Exchange(ref lastPongBox[0], clock.ElapsedMilliseconds);
                        }
                    }
                    catch { }
                    sessionDead = true;
                    signal.Set();
                });
                expectSeqBox[0] = 0; pingSentTicksBox[0] = 0; lastPongBox[0] = lastPong;
                reader.IsBackground = true;
                reader.Start();

                while (!sessionDead)
                {
                    signal.WaitOne(250);
                    if (sessionDead) break;
                    long now = clock.ElapsedMilliseconds;
                    if (now - Interlocked.Read(ref lastPongBox[0]) > 4000) break;
                    if (now - lastPing >= 1000)
                    {
                        lastPing = now;
                        pingSeq++;
                        Thread.VolatileWrite(ref expectSeqBox[0], (int)pingSeq);
                        Interlocked.Exchange(ref pingSentTicksBox[0], clock.ElapsedTicks);
                        byte[] seqBytes = BitConverter.GetBytes(pingSeq);
                        lock (qlock)
                        {
                            FlushMoveLocked();
                            pending.WriteByte(MSG_PING);
                            pending.Write(seqBytes, 0, 4);
                        }
                    }
                    byte[] data = null;
                    lock (qlock)
                    {
                        FlushMoveLocked();
                        if (pending.Length > 0) { data = pending.ToArray(); pending.SetLength(0); }
                    }
                    if (data != null) { ssl.Write(data); ssl.Flush(); }
                }
            }
            finally
            {
                sessionDead = true;
                bool was = Connected;
                Connected = false;
                currentTcp = null;
                try { tcp.Close(); } catch { }
                if (was) RaiseState();
            }
        }

        readonly Dictionary<string, string> discoveredNames = new Dictionary<string, string>();

        // gedeelde waarden tussen schrijf- en leesthread
        readonly int[] expectSeqBox = new int[1];
        readonly long[] pingSentTicksBox = new long[1];
        readonly long[] lastPongBox = new long[1];
    }

    // =====================================================================
    // Monitor-ingang wisselen via DDC/CI
    // =====================================================================
    static class Ddc
    {
        public const byte VcpInputSource = 0x60;
        static readonly object ddcLock = new object();

        public static Screen Pick(string sel)
        {
            Screen[] all = Screen.AllScreens;
            if (all.Length == 0) return null;
            var sorted = new List<Screen>(all);
            sorted.Sort(delegate (Screen a, Screen b) { return a.Bounds.Left.CompareTo(b.Bounds.Left); });
            string s = (sel ?? "middle").Trim().ToLowerInvariant();
            if (s == "primary") return Screen.PrimaryScreen;
            if (s == "left" || s == "links") return sorted[0];
            if (s == "right" || s == "rechts") return sorted[sorted.Count - 1];
            int n;
            if (int.TryParse(s, out n) && n >= 1 && n <= sorted.Count) return sorted[n - 1];
            if (s.StartsWith("\\\\.\\"))
                foreach (Screen sc in all) if (string.Equals(sc.DeviceName, sel.Trim(), StringComparison.OrdinalIgnoreCase)) return sc;
            return sorted[sorted.Count / 2]; // "middle": bij 3 schermen het middelste
        }

        static IntPtr HMonitorOf(Screen sc)
        {
            var c = new Native.POINT();
            c.X = sc.Bounds.Left + sc.Bounds.Width / 2;
            c.Y = sc.Bounds.Top + sc.Bounds.Height / 2;
            return Native.MonitorFromPoint(c, 0 /*MONITOR_DEFAULTTONULL*/);
        }

        static T WithPhysical<T>(Screen sc, Func<IntPtr, T> f, T fail)
        {
            lock (ddcLock)
            {
                IntPtr hmon = HMonitorOf(sc);
                if (hmon == IntPtr.Zero) return fail;
                uint count;
                if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hmon, out count) || count == 0) return fail;
                var arr = new Native.PHYSICAL_MONITOR[count];
                if (!Native.GetPhysicalMonitorsFromHMONITOR(hmon, count, arr)) return fail;
                try
                {
                    // meerdere pogingen: DDC is soms traag/onbetrouwbaar
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        T r = f(arr[0].hPhysicalMonitor);
                        if (!Equals(r, fail)) return r;
                        Thread.Sleep(60);
                    }
                    return fail;
                }
                finally { Native.DestroyPhysicalMonitors(count, arr); }
            }
        }

        public static int GetInput(Screen sc)
        {
            if (sc == null) return -1;
            return WithPhysical(sc, delegate (IntPtr h)
            {
                uint type, cur, max;
                if (!Native.GetVCPFeatureAndVCPFeatureReply(h, VcpInputSource, out type, out cur, out max)) return -1;
                return (int)cur;
            }, -1);
        }

        public static bool SetInput(Screen sc, int value)
        {
            if (sc == null || value < 0) return false;
            return WithPhysical(sc, delegate (IntPtr h) { return Native.SetVCPFeature(h, VcpInputSource, (uint)value); }, false);
        }
    }

    // =====================================================================
    // De tray-applicatie + hooks
    // =====================================================================
    class PortalApp : ApplicationContext
    {
        readonly Config cfg = new Config();
        readonly Link link;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Control ui = new Control();
        readonly System.Windows.Forms.Timer remoteTimer = new System.Windows.Forms.Timer();
        ToolStripMenuItem statusItem, toggleItem;
        List<Hotkey> hotkeys;

        Native.HookProc kbProc, msProc;
        IntPtr kbHook, msHook;

        bool remote;
        Native.POINT savedCursor, park;
        double accX, accY;
        Screen ddcScreen;

        // toetsstatus
        readonly Dictionary<int, int> lastDownTick = new Dictionary<int, int>(); // vk -> tijd laatste keydown (herhaling herkennen)
        readonly HashSet<int> physDown = new HashSet<int>();       // vk's die fysiek ingedrukt zijn
        readonly HashSet<int> passedDown = new HashSet<int>();     // vk's die Windows ingedrukt heeft gekregen
        readonly HashSet<int> swallow = new HashSet<int>();        // vk's waarvan we de rest moeten opslokken
        readonly Dictionary<int, int> remoteDown = new Dictionary<int, int>(); // vk -> linux code (naar Deck)
        readonly HashSet<int> passedButtons = new HashSet<int>();
        readonly HashSet<int> swallowButtons = new HashSet<int>();
        readonly HashSet<int> remoteButtons = new HashSet<int>();

        Icon iconSearching, iconPc, iconDeck, iconError;

        public PortalApp()
        {
            cfg.Load();
            hotkeys = Hotkey.ParseList(cfg.Hotkeys);
            var dummy = ui.Handle; // maakt de UI-thread marshaller aan

            iconSearching = MakeIcon(Color.FromArgb(120, 120, 120), "…");
            iconPc = MakeIcon(Color.FromArgb(34, 160, 80), "PC");
            iconDeck = MakeIcon(Color.FromArgb(26, 110, 230), "SD");
            iconError = MakeIcon(Color.FromArgb(200, 50, 50), "!");

            BuildMenu();
            SetIcon(iconSearching);
            tray.Visible = true;
            tray.MouseDoubleClick += delegate (object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Toggle(); };

            link = new Link(cfg);
            link.StateChanged += delegate { try { ui.BeginInvoke((MethodInvoker)OnLinkState); } catch { } };

            kbProc = KeyboardProc;
            msProc = MouseProc;
            IntPtr mod = Native.GetModuleHandle(null);
            kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, kbProc, mod, 0);
            msHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, msProc, mod, 0);
            if (kbHook == IntPtr.Zero || msHook == IntPtr.Zero)
                MessageBox.Show("KM Portal kon toetsenbord/muis niet koppelen (hook mislukt).", "KM Portal", MessageBoxButtons.OK, MessageBoxIcon.Error);

            remoteTimer.Interval = 250;
            remoteTimer.Tick += delegate { RemoteHousekeeping(); };

            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerMode;

            UpdateUi();

            if (Config.NormalizeCode(cfg.PairingCode).Length == 0)
                ui.BeginInvoke((MethodInvoker)delegate { AskPairingCode(); });
            else
                ThreadPool.QueueUserWorkItem(delegate { link.SetPairingCode(cfg.PairingCode); });
        }

        // ---------------------------------------------------------------- menu
        void BuildMenu()
        {
            var menu = new ContextMenuStrip();
            statusItem = new ToolStripMenuItem("Zoeken naar Steam Deck…");
            statusItem.Enabled = false;
            menu.Items.Add(statusItem);
            toggleItem = new ToolStripMenuItem("Wissel naar Steam Deck", null, delegate { Toggle(); });
            menu.Items.Add(toggleItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Koppelcode invoeren…", null, delegate { AskPairingCode(); }));
            menu.Items.Add(new ToolStripMenuItem("Monitor automatisch omschakelen instellen…", null, delegate { SetupMonitor(); }));
            menu.Items.Add(new ToolStripMenuItem("Instellingen openen", null, delegate { OpenSettings(); }));
            menu.Items.Add(new ToolStripMenuItem("Instellingen herladen", null, delegate { ReloadSettings(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Afsluiten", null, delegate { ExitApp(); }));
            menu.Opening += delegate { UpdateUi(); };
            tray.ContextMenuStrip = menu;
        }

        void UpdateUi()
        {
            string hk = hotkeys.Count > 0 ? hotkeys[0].Text : "";
            string status;
            if (Config.NormalizeCode(cfg.PairingCode).Length == 0) { SetIcon(iconError); status = "Koppelcode nodig"; }
            else if (link != null && link.AuthFailed && !link.Connected) { SetIcon(iconError); status = "Koppelcode onjuist"; }
            else if (link == null || !link.Connected) { SetIcon(iconSearching); status = "Zoeken naar Steam Deck…"; }
            else
            {
                SetIcon(remote ? iconDeck : iconPc);
                int rtt = link.RttMicros;
                status = "Verbonden met " + link.PeerName + (rtt >= 0 ? string.Format(CultureInfo.InvariantCulture, " ({0:0.0} ms)", rtt / 1000.0) : "");
            }
            statusItem.Text = status;
            toggleItem.Text = (remote ? "Terug naar PC" : "Wissel naar Steam Deck") + "   (" + hk + ")";
            toggleItem.Enabled = remote || (link != null && link.Connected);
            string tip = "KM Portal – " + (remote ? "Steam Deck actief" : "PC actief") + "\n" + status;
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        void SetIcon(Icon ic)
        {
            if (tray.Icon != ic) tray.Icon = ic;
        }

        void OnLinkState()
        {
            if (!link.Connected && remote)
            {
                LeaveRemote();
                tray.ShowBalloonTip(3000, "KM Portal", "Verbinding met de Steam Deck verbroken – terug naar PC.", ToolTipIcon.Warning);
            }
            UpdateUi();
        }

        static Icon MakeIcon(Color color, string text)
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    using (var b = new SolidBrush(color)) g.FillEllipse(b, 0, 0, 31, 31);
                    using (var f = new Font("Segoe UI", text.Length > 1 ? 13f : 18f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString(text, f, Brushes.White, new RectangleF(0, 1, 32, 32), sf);
                    }
                }
                IntPtr h = bmp.GetHicon();
                Icon ic = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return ic;
            }
        }

        // ---------------------------------------------------------------- wisselen
        void Toggle()
        {
            if (remote) { LeaveRemote(); return; }
            if (!link.Connected)
            {
                tray.ShowBalloonTip(2500, "KM Portal",
                    link.AuthFailed ? "Koppelcode onjuist – kies 'Koppelcode invoeren…' in het menu."
                                    : "Steam Deck niet gevonden. Staat hij aan en op hetzelfde netwerk?", ToolTipIcon.Info);
                return;
            }
            EnterRemote();
        }

        void EnterRemote()
        {
            remote = true;
            accX = accY = 0;
            Native.GetCursorPos(out savedCursor);
            ddcScreen = cfg.MonitorSwitch ? Ddc.Pick(cfg.Monitor) : null;
            Rectangle b = (ddcScreen ?? Screen.PrimaryScreen).Bounds;
            park.X = b.Left + b.Width / 2;
            park.Y = b.Top + b.Height / 2;
            Native.ClipCursor(IntPtr.Zero);
            Native.SetCursorPos(park.X, park.Y);
            link.ReleaseAll();
            link.Active(true);
            remoteTimer.Start();
            if (ddcScreen != null && cfg.MonitorInputDeck >= 0)
            {
                Screen sc = ddcScreen; int v = cfg.MonitorInputDeck;
                ThreadPool.QueueUserWorkItem(delegate { Ddc.SetInput(sc, v); });
            }
            UpdateUi();
        }

        void LeaveRemote()
        {
            if (!remote) return;
            remote = false;
            foreach (int vk in remoteDown.Keys) swallow.Add(vk);
            remoteDown.Clear();
            foreach (int b in remoteButtons) swallowButtons.Add(b);
            remoteButtons.Clear();
            link.ReleaseAll();
            link.Active(false);
            remoteTimer.Stop();
            Native.SetCursorPos(savedCursor.X, savedCursor.Y);
            if (ddcScreen != null && cfg.MonitorInputPc >= 0)
            {
                Screen sc = ddcScreen; int v = cfg.MonitorInputPc;
                ThreadPool.QueueUserWorkItem(delegate { Ddc.SetInput(sc, v); });
            }
            UpdateUi();
        }

        void RemoteHousekeeping()
        {
            if (!remote) return;
            // Een spel op de PC kan de cursor 'vastzetten' (ClipCursor); dat zou de beweging blokkeren.
            Native.RECT clip;
            if (Native.GetClipCursor(out clip))
            {
                int vx = Native.GetSystemMetrics(76), vy = Native.GetSystemMetrics(77);
                int vw = Native.GetSystemMetrics(78), vh = Native.GetSystemMetrics(79);
                if (clip.Left > vx || clip.Top > vy || clip.Right < vx + vw || clip.Bottom < vy + vh)
                    Native.ClipCursor(IntPtr.Zero);
            }
            Native.POINT cur;
            if (Native.GetCursorPos(out cur) && (Math.Abs(cur.X - park.X) > 50 || Math.Abs(cur.Y - park.Y) > 50))
                Native.SetCursorPos(park.X, park.Y);
        }

        void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.ConsoleDisconnect ||
                e.Reason == SessionSwitchReason.RemoteConnect || e.Reason == SessionSwitchReason.SessionLogoff)
            {
                ui.BeginInvoke((MethodInvoker)delegate { LeaveRemote(); ResetKeyState(); });
            }
            else if (e.Reason == SessionSwitchReason.SessionUnlock)
            {
                ui.BeginInvoke((MethodInvoker)ResetKeyState);
            }
        }

        void OnPowerMode(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend) ui.BeginInvoke((MethodInvoker)delegate { LeaveRemote(); ResetKeyState(); });
            if (e.Mode == PowerModes.Resume) link.Reconnect();
        }

        void ResetKeyState()
        {
            lastDownTick.Clear(); physDown.Clear(); passedDown.Clear(); swallow.Clear(); remoteDown.Clear();
            passedButtons.Clear(); swallowButtons.Clear(); remoteButtons.Clear();
        }

        // ---------------------------------------------------------------- hooks
        // true als deze keydown een automatische herhaling is (toets wordt al vastgehouden)
        bool IsRepeat(int vk)
        {
            int t;
            return lastDownTick.TryGetValue(vk, out t) && unchecked(Environment.TickCount - t) < 1500;
        }

        bool IsHeld(int vk) { return physDown.Contains(vk); }

        bool MatchesHotkey(int vk)
        {
            foreach (Hotkey h in hotkeys)
            {
                if (h.Vk != vk) continue;
                if (h.Ctrl && !IsHeld(0xA2) && !IsHeld(0xA3)) continue;
                if (h.Alt && !IsHeld(0xA4) && !IsHeld(0xA5)) continue;
                if (h.Shift && !IsHeld(0xA0) && !IsHeld(0xA1)) continue;
                if (h.Win && !IsHeld(0x5B) && !IsHeld(0x5C)) continue;
                return true;
            }
            return false;
        }

        IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
            int vk = Marshal.ReadInt32(lParam, 0);
            int scan = Marshal.ReadInt32(lParam, 4);
            int flags = Marshal.ReadInt32(lParam, 8);
            if ((flags & 0x10) != 0) // door software ingevoerd -> niet aankomen
                return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
            bool up = (flags & 0x80) != 0;
            bool ext = (flags & 0x01) != 0;

            bool wasHeld = IsRepeat(vk);
            if (up) { lastDownTick.Remove(vk); physDown.Remove(vk); }
            else { lastDownTick[vk] = Environment.TickCount; physDown.Add(vk); }

            if (!up && !wasHeld && MatchesHotkey(vk))
            {
                swallow.Add(vk);
                Toggle();
                return (IntPtr)1;
            }
            if (swallow.Contains(vk))
            {
                if (up) swallow.Remove(vk);
                return (IntPtr)1;
            }
            if (!remote)
            {
                if (up) passedDown.Remove(vk); else passedDown.Add(vk);
                return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
            }
            // Steam Deck-stand
            if (passedDown.Contains(vk))
            {
                // toets was al ingedrukt vóór het wisselen: loslaten mag Windows nog krijgen
                if (up) { passedDown.Remove(vk); return Native.CallNextHookEx(kbHook, nCode, wParam, lParam); }
                return (IntPtr)1;
            }
            if (!up)
            {
                if (!remoteDown.ContainsKey(vk))
                {
                    int code = KeyMap.ToLinux(vk, scan, ext);
                    remoteDown[vk] = code;
                    if (code > 0) link.Key(code, true);
                }
            }
            else
            {
                int code;
                if (remoteDown.TryGetValue(vk, out code))
                {
                    remoteDown.Remove(vk);
                    if (code > 0) link.Key(code, false);
                }
            }
            return (IntPtr)1;
        }

        IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
            int flags = Marshal.ReadInt32(lParam, 12);
            if ((flags & 0x03) != 0) // door software ingevoerd
                return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
            int msg = wParam.ToInt32();
            int mouseData = Marshal.ReadInt32(lParam, 8);

            int btn = 0; bool down = false;
            switch (msg)
            {
                case 0x201: btn = 1; down = true; break;
                case 0x202: btn = 1; break;
                case 0x204: btn = 2; down = true; break;
                case 0x205: btn = 2; break;
                case 0x207: btn = 3; down = true; break;
                case 0x208: btn = 3; break;
                case 0x20B: btn = ((mouseData >> 16) & 0xFFFF) == 1 ? 4 : 5; down = true; break;
                case 0x20C: btn = ((mouseData >> 16) & 0xFFFF) == 1 ? 4 : 5; break;
            }

            if (btn != 0)
            {
                if (swallowButtons.Contains(btn))
                {
                    if (!down) swallowButtons.Remove(btn);
                    return (IntPtr)1;
                }
                if (!remote)
                {
                    if (down) passedButtons.Add(btn); else passedButtons.Remove(btn);
                    return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
                }
                if (passedButtons.Contains(btn))
                {
                    if (!down) { passedButtons.Remove(btn); return Native.CallNextHookEx(msHook, nCode, wParam, lParam); }
                    return (IntPtr)1;
                }
                if (down) { if (remoteButtons.Add(btn)) link.Button(btn, true); }
                else if (remoteButtons.Remove(btn)) link.Button(btn, false);
                return (IntPtr)1;
            }

            if (!remote) return Native.CallNextHookEx(msHook, nCode, wParam, lParam);

            if (msg == 0x200)
            {
                // pt = waar Windows de cursor naartoe zou zetten (met jouw snelheid/acceleratie).
                // Wij blokkeren de beweging en sturen het verschil naar de Deck.
                Native.POINT cur;
                Native.GetCursorPos(out cur);
                int dx = Marshal.ReadInt32(lParam, 0) - cur.X;
                int dy = Marshal.ReadInt32(lParam, 4) - cur.Y;
                if (dx != 0 || dy != 0)
                {
                    double sp = cfg.MouseSpeed;
                    if (sp == 1.0) link.Move(dx, dy);
                    else
                    {
                        accX += dx * sp; accY += dy * sp;
                        int ix = (int)accX, iy = (int)accY;
                        accX -= ix; accY -= iy;
                        if (ix != 0 || iy != 0) link.Move(ix, iy);
                    }
                }
                return (IntPtr)1;
            }
            if (msg == 0x20A) { link.Wheel((short)((mouseData >> 16) & 0xFFFF), 0); return (IntPtr)1; }
            if (msg == 0x20E) { link.Wheel(0, (short)((mouseData >> 16) & 0xFFFF)); return (IntPtr)1; }
            return (IntPtr)1;
        }

        // ---------------------------------------------------------------- dialogen
        void AskPairingCode()
        {
            bool wasRemote = remote;
            if (wasRemote) LeaveRemote();
            using (var f = new Form())
            {
                f.Text = "KM Portal – koppelcode";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false; f.MinimizeBox = false;
                f.StartPosition = FormStartPosition.CenterScreen;
                f.TopMost = true;
                f.ClientSize = new Size(420, 170);
                f.Font = new Font("Segoe UI", 10f);
                var lbl = new Label();
                lbl.Text = "Vul de koppelcode van je Steam Deck in.\nJe vindt hem in 'KM-Portal-koppelcode.txt' op het bureaublad van de Deck\n(of in Konsole: sudo cat /etc/km-portal/pairing-code).";
                lbl.SetBounds(12, 10, 400, 64);
                var tb = new TextBox();
                tb.SetBounds(12, 80, 396, 30);
                tb.Font = new Font("Consolas", 14f);
                tb.CharacterCasing = CharacterCasing.Upper;
                tb.Text = cfg.PairingCode;
                var ok = new Button(); ok.Text = "OK"; ok.SetBounds(232, 126, 85, 32); ok.DialogResult = DialogResult.OK;
                var cancel = new Button(); cancel.Text = "Annuleren"; cancel.SetBounds(323, 126, 85, 32); cancel.DialogResult = DialogResult.Cancel;
                f.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                while (true)
                {
                    if (f.ShowDialog() != DialogResult.OK) break;
                    string norm = Config.NormalizeCode(tb.Text);
                    if (norm.Length != 12)
                    {
                        MessageBox.Show("Een koppelcode bestaat uit 12 tekens, bv. K7QM-2XPA-9RTF.", "KM Portal");
                        continue;
                    }
                    cfg.PairingCode = norm.Substring(0, 4) + "-" + norm.Substring(4, 4) + "-" + norm.Substring(8, 4);
                    cfg.Save();
                    UpdateUi();
                    string code = cfg.PairingCode;
                    ThreadPool.QueueUserWorkItem(delegate { link.SetPairingCode(code); });
                    tray.ShowBalloonTip(2500, "KM Portal", "Koppelcode opgeslagen. Verbinden met de Steam Deck…", ToolTipIcon.Info);
                    break;
                }
            }
            UpdateUi();
        }

        void OpenSettings()
        {
            try
            {
                var p = Process.Start("notepad.exe", "\"" + cfg.FilePath + "\"");
                if (p != null)
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        p.WaitForExit();
                        try { ui.BeginInvoke((MethodInvoker)ReloadSettings); } catch { }
                    });
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "KM Portal"); }
        }

        void ReloadSettings()
        {
            string oldCode = Config.NormalizeCode(cfg.PairingCode);
            string oldAddr = cfg.DeckAddress;
            cfg.Load();
            hotkeys = Hotkey.ParseList(cfg.Hotkeys);
            if (Config.NormalizeCode(cfg.PairingCode) != oldCode)
            {
                string code = cfg.PairingCode;
                ThreadPool.QueueUserWorkItem(delegate { link.SetPairingCode(code); });
            }
            else if (cfg.DeckAddress != oldAddr) link.Reconnect();
            UpdateUi();
        }

        // Klein venster op een ander scherm dan 'avoid' (dat scherm toont straks misschien de Deck)
        bool Ask(string text, Screen avoid, bool cancelButton)
        {
            using (var f = new Form())
            {
                f.Text = "KM Portal – monitor instellen";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false; f.MinimizeBox = false;
                f.TopMost = true;
                f.ClientSize = new Size(460, 190);
                f.Font = new Font("Segoe UI", 10f);
                f.StartPosition = FormStartPosition.Manual;
                Screen target = Screen.PrimaryScreen;
                foreach (Screen s in Screen.AllScreens)
                    if (avoid == null || s.DeviceName != avoid.DeviceName) { target = s; if (s.Primary) break; }
                Rectangle wa = target.WorkingArea;
                f.Location = new Point(wa.Left + (wa.Width - 480) / 2, wa.Top + (wa.Height - 230) / 2);
                var lbl = new Label(); lbl.Text = text; lbl.SetBounds(12, 10, 436, 130);
                var ok = new Button(); ok.Text = "OK"; ok.SetBounds(cancelButton ? 272 : 363, 148, 85, 32); ok.DialogResult = DialogResult.OK;
                f.Controls.Add(lbl); f.Controls.Add(ok);
                f.AcceptButton = ok;
                if (cancelButton)
                {
                    var c = new Button(); c.Text = "Annuleren"; c.SetBounds(363, 148, 85, 32); c.DialogResult = DialogResult.Cancel;
                    f.Controls.Add(c); f.CancelButton = c;
                }
                return f.ShowDialog() == DialogResult.OK;
            }
        }

        void SetupMonitor()
        {
            if (remote) LeaveRemote();
            Screen sc = Ddc.Pick(cfg.Monitor);
            if (sc == null) return;
            string which = "het scherm " + sc.DeviceName.Replace("\\\\.\\", "") + " (" + sc.Bounds.Width + "x" + sc.Bounds.Height + ", " +
                           (cfg.Monitor == "middle" ? "middelste" : cfg.Monitor) + ")";
            if (!Ask("Met deze functie schakelt KM Portal je monitor automatisch naar de Steam Deck-ingang (en terug) als je wisselt.\n\n" +
                     "Stap 1: zorg dat " + which + " nu je PC laat zien. Klik dan op OK.", null, true)) return;
            int pcInput = -1;
            Cursor.Current = Cursors.WaitCursor;
            pcInput = Ddc.GetInput(sc);
            Cursor.Current = Cursors.Default;
            if (pcInput < 0)
            {
                Ask("Je monitor reageert niet op DDC/CI.\n\nZet 'DDC/CI' aan in het menu van de monitor (met de knoppen op de monitor) en probeer het opnieuw.\n" +
                    "Werkt het daarna nog niet, dan ondersteunt deze monitor het helaas niet.", null, false);
                return;
            }
            if (!Ask("Stap 2: zet " + which + " nu met de knoppen op de monitor op de ingang van de Steam Deck (HDMI).\n\n" +
                     "Klik daarna hier op OK (dit venster staat op een ander scherm).", sc, true)) return;
            int deckInput = Ddc.GetInput(sc);
            if (deckInput < 0 || deckInput == pcInput)
            {
                deckInput = ChooseInput(sc);
                if (deckInput < 0) return;
            }
            Ddc.SetInput(sc, pcInput);
            cfg.MonitorSwitch = true;
            cfg.MonitorInputPc = pcInput;
            cfg.MonitorInputDeck = deckInput;
            cfg.Save();
            Ask(string.Format("Klaar! PC-ingang = 0x{0:X2}, Steam Deck-ingang = 0x{1:X2}.\n\nBij het wisselen schakelt de monitor nu automatisch mee. " +
                              "Uitzetten kan in de instellingen (monitor_switch = false).", pcInput, deckInput), sc, false);
        }

        int ChooseInput(Screen avoid)
        {
            string[] names = { "HDMI 1 (0x11)", "HDMI 2 (0x12)", "HDMI 3 (0x13)", "DisplayPort 1 (0x0F)", "DisplayPort 2 (0x10)", "USB-C (0x1B)", "DVI 1 (0x03)" };
            int[] values = { 0x11, 0x12, 0x13, 0x0F, 0x10, 0x1B, 0x03 };
            using (var f = new Form())
            {
                f.Text = "KM Portal – ingang kiezen";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false; f.MinimizeBox = false; f.TopMost = true;
                f.ClientSize = new Size(420, 160);
                f.Font = new Font("Segoe UI", 10f);
                f.StartPosition = FormStartPosition.Manual;
                Screen target = Screen.PrimaryScreen;
                foreach (Screen s in Screen.AllScreens) if (avoid == null || s.DeviceName != avoid.DeviceName) { target = s; if (s.Primary) break; }
                f.Location = new Point(target.WorkingArea.Left + 100, target.WorkingArea.Top + 100);
                var lbl = new Label(); lbl.Text = "De monitor kon de Steam Deck-ingang niet zelf melden.\nOp welke ingang zit de Steam Deck?"; lbl.SetBounds(12, 10, 396, 44);
                var cb = new ComboBox(); cb.DropDownStyle = ComboBoxStyle.DropDownList; cb.SetBounds(12, 62, 396, 30);
                cb.Items.AddRange(names); cb.SelectedIndex = 0;
                var ok = new Button(); ok.Text = "OK"; ok.SetBounds(232, 116, 85, 32); ok.DialogResult = DialogResult.OK;
                var c = new Button(); c.Text = "Annuleren"; c.SetBounds(323, 116, 85, 32); c.DialogResult = DialogResult.Cancel;
                f.Controls.AddRange(new Control[] { lbl, cb, ok, c });
                f.AcceptButton = ok; f.CancelButton = c;
                if (f.ShowDialog() != DialogResult.OK) return -1;
                return values[cb.SelectedIndex];
            }
        }

        void ExitApp()
        {
            LeaveRemote();
            if (kbHook != IntPtr.Zero) Native.UnhookWindowsHookEx(kbHook);
            if (msHook != IntPtr.Zero) Native.UnhookWindowsHookEx(msHook);
            kbHook = msHook = IntPtr.Zero;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerMode;
            tray.Visible = false;
            tray.Dispose();
            ExitThread();
        }
    }

    // =====================================================================
    // Win32
    // =====================================================================
    static class Native
    {
        public const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
        }

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern bool ClipCursor(IntPtr rect);
        [DllImport("user32.dll")] public static extern bool GetClipCursor(out RECT rect);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

        [DllImport("dxva2.dll", SetLastError = true)] public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
        [DllImport("dxva2.dll", SetLastError = true)] public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint size, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll", SetLastError = true)] public static extern bool DestroyPhysicalMonitors(uint size, PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll", SetLastError = true)] public static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, out uint type, out uint current, out uint max);
        [DllImport("dxva2.dll", SetLastError = true)] public static extern bool SetVCPFeature(IntPtr h, byte code, uint value);

        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        public static void MakeDpiAware()
        {
            // Per-monitor v2: cursorcoördinaten in echte pixels, nodig voor correcte muisdelta's.
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch { }
            try { SetProcessDPIAware(); } catch { }
        }
    }
}
