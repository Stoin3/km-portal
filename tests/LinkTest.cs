using System; using System.Threading; using KMPortal;
static class KMTest {
  static int Main(string[] a) {
    var cfg = new Config(); cfg.PairingCode = a[0];
    var link = new Link(cfg);
    link.SetPairingCode(a[0]);
    for (int i = 0; i < 100 && !link.Connected; i++) Thread.Sleep(100);
    Console.WriteLine("connected=" + link.Connected + " authFailed=" + link.AuthFailed + " peer=" + link.PeerName + "@" + link.PeerAddress);
    if (!link.Connected) return 1;
    link.Active(true);
    for (int i = 0; i < 50; i++) link.Move(3, -2);
    link.Key(30, true); link.Key(30, false);   // 'a'
    link.Button(1, true); link.Button(1, false);
    link.Wheel(120, 0); link.Wheel(60, 0); link.Wheel(60, -120);
    Thread.Sleep(2500);
    Console.WriteLine("rtt_us=" + link.RttMicros);
    link.Active(false);
    Thread.Sleep(300);
    return 0;
  }
}
