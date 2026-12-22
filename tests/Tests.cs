using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sesame;

/// <summary>What stands between the user and the server.</summary>
enum Box
{
    /// <summary>Lets everything through.</summary>
    None,
    /// <summary>Looks at each packet alone.</summary>
    Packet,
    /// <summary>Joins the packets, but expects the whole message in one TLS record.</summary>
    Stream,
    /// <summary>Joins packets and records. Nothing in this program can help against it.</summary>
    Full
}

/// <summary>A pretended provider: it reads along and cuts connections to one site.</summary>
sealed class Provider
{
    private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
    private readonly int target;
    private readonly byte[] name;
    public Box Box;
    public bool Silent;
    public int Cut, Seen;

    public Provider(string blocked, int target)
    {
        name = Encoding.ASCII.GetBytes(blocked);
        this.target = target;
        listener.Start();
        Task.Run(async () => { while (true) { var c = await listener.AcceptTcpClientAsync(); var ignored = Task.Run(() => Serve(c)); } });
    }

    public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }

    private static bool Contains(byte[] d, byte[] what)
    {
        for (int i = 0; i + what.Length <= d.Length; i++)
        {
            int k = 0;
            while (k < what.Length && d[i + k] == what[k]) k++;
            if (k == what.Length) return true;
        }
        return false;
    }

    private static byte[] WithoutRecords(byte[] d)
    {
        var all = new List<byte>();
        for (int p = 0; p + 5 <= d.Length;)
        {
            int n = d[p + 3] << 8 | d[p + 4];
            all.AddRange(d.Skip(p + 5).Take(n));
            p += 5 + n;
        }
        return all.ToArray();
    }

    private void Serve(TcpClient client)
    {
        Interlocked.Increment(ref Seen);
        using (client)
        using (var server = new TcpClient { NoDelay = true })
        {
            try
            {
                server.Connect(IPAddress.Loopback, target);
                var a = client.GetStream();
                var b = server.GetStream();
                Task.Run(() => { try { b.CopyTo(a); client.Client.Shutdown(SocketShutdown.Send); } catch (Exception) { } });
                var all = new List<byte>();
                var buffer = new byte[16384];
                while (true)
                {
                    int n = a.Read(buffer, 0, buffer.Length);
                    if (n == 0) break;
                    var packet = buffer.Take(n).ToArray();
                    if (all.Count < 4000) all.AddRange(packet);
                    var stream = all.ToArray();
                    if (Box == Box.Packet && Contains(packet, name) || Box == Box.Stream && Contains(stream, name) || Box == Box.Full && (Contains(stream, name) || Contains(WithoutRecords(stream), name)))
                    {
                        Interlocked.Increment(ref Cut);
                        if (Silent) { Thread.Sleep(5000); return; }
                        client.LingerState = new LingerOption(true, 0);
                        return;
                    }
                    b.Write(packet, 0, n);
                }
                server.Client.Shutdown(SocketShutdown.Send);
                Thread.Sleep(200);
            }
            catch (IOException) { }
            catch (SocketException) { }
        }
    }
}

/// <summary>Real servers: one with TLS and one without.</summary>
sealed class Servers
{
    public readonly int Tls, Plain;
    public readonly List<string> Requests = new List<string>();

    public Servers()
    {
        X509Certificate2 certificate;
        using (var key = RSA.Create(2048))
        {
            var request = new CertificateRequest("CN=blocked.example", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using (var made = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(2)))
                certificate = new X509Certificate2(made.Export(X509ContentType.Pfx, "x"), "x");
        }
        Tls = Listen(s =>
        {
            var tls = new SslStream(s);
            tls.AuthenticateAsServer(certificate, false, SslProtocols.Tls12, false);
            return tls;
        });
        Plain = Listen(s => s);
    }

    private int Listen(Func<NetworkStream, Stream> open)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Task.Run(async () =>
        {
            while (true)
            {
                var c = await listener.AcceptTcpClientAsync();
                var ignored = Task.Run(() =>
                {
                    using (c)
                        try
                        {
                            var s = open(c.GetStream());
                            var text = new StringBuilder();
                            int b;
                            while (!text.ToString().EndsWith("\r\n\r\n") && (b = s.ReadByte()) >= 0) text.Append((char)b);
                            lock (Requests) Requests.Add(text.ToString());
                            var body = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 300000\r\nConnection: close\r\n\r\n" + new string('x', 300000));
                            s.Write(body, 0, body.Length);
                            s.Flush();
                            c.Client.Shutdown(SocketShutdown.Send);
                            Thread.Sleep(200);
                        }
                        catch (Exception) { }
                });
            }
        });
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

static class Tests
{
    private static int failed, passed;
    private const string Site = "www.blocked.example";

    private static void Check(string what, bool ok)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
    }

    /// <summary>A real first message, taken from the TLS of Windows.</summary>
    private static byte[] RealHello(string host)
    {
        var memory = new Catch();
        try { new SslStream(memory).AuthenticateAsClient(host, null, SslProtocols.Tls12, false); }
        catch (Exception) { }
        return memory.Written.ToArray();
    }

    private sealed class Catch : MemoryStream
    {
        public readonly List<byte> Written = new List<byte>();
        public override void Write(byte[] d, int offset, int count) { Written.AddRange(d.Skip(offset).Take(count)); }
        public override int Read(byte[] d, int offset, int count) { return 0; }
    }

    private static Stream Socks(int proxy, string host, int port)
    {
        var c = new TcpClient();
        c.Connect(IPAddress.Loopback, proxy);
        c.ReceiveTimeout = 30000;
        var s = c.GetStream();
        s.Write(new byte[] { 5, 1, 0 }, 0, 3);
        if (s.ReadByte() != 5 || s.ReadByte() != 0) throw new IOException("socks greeting");
        var ask = new List<byte> { 5, 1, 0, 3, (byte)host.Length };
        ask.AddRange(Encoding.ASCII.GetBytes(host));
        ask.Add((byte)(port >> 8));
        ask.Add((byte)port);
        s.Write(ask.ToArray(), 0, ask.Count);
        var answer = new byte[10];
        for (int n = 0; n < 10;) { int got = s.Read(answer, n, 10 - n); if (got == 0) throw new IOException("socks answer"); n += got; }
        if (answer[1] != 0) throw new IOException("socks refused " + answer[1]);
        return s;
    }

    private static Stream Connect(int proxy, string host, int port)
    {
        var c = new TcpClient();
        c.Connect(IPAddress.Loopback, proxy);
        c.ReceiveTimeout = 30000;
        var s = c.GetStream();
        var ask = Encoding.ASCII.GetBytes("CONNECT " + host + ":" + port + " HTTP/1.1\r\nHost: " + host + "\r\n\r\n");
        s.Write(ask, 0, ask.Length);
        var text = new StringBuilder();
        while (!text.ToString().EndsWith("\r\n\r\n")) { int b = s.ReadByte(); if (b < 0) throw new IOException("connect"); text.Append((char)b); }
        if (!text.ToString().StartsWith("HTTP/1.1 200")) throw new IOException(text.ToString());
        return s;
    }

    /// <summary>The number of bytes of the page, or -1.</summary>
    private static int Get(Stream s, string host)
    {
        try
        {
            using (var tls = new SslStream(s, false, (a, b, c, d) => true))
            {
                tls.AuthenticateAsClient(host, null, SslProtocols.Tls12, false);
                return Page(tls, host);
            }
        }
        catch (IOException) { return -1; }
        catch (AuthenticationException) { return -1; }
    }

    private static int Page(Stream s, string host)
    {
        var ask = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: " + host + "\r\n\r\n");
        s.Write(ask, 0, ask.Length);
        var memory = new MemoryStream();
        s.CopyTo(memory);
        string text = Encoding.ASCII.GetString(memory.ToArray());
        return text.Length - text.IndexOf("\r\n\r\n", StringComparison.Ordinal) - 4;
    }

    private static Settings Fresh()
    {
        return new Settings(Path.Combine(Path.GetTempPath(), "sesame-test-" + Guid.NewGuid().ToString("N"))) { PatienceMs = 1200 };
    }

    private static int Main(string[] args)
    {
        // The pretended provider and servers block their threads. The program itself does not
        ThreadPool.SetMinThreads(400, 400);
        if (args.Contains("--online")) return Online();
        Parsing();
        Pieces();
        DnsMessages();
        Keeping();
        WindowsSetting();
        Through();
        Console.WriteLine("\n" + passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Parsing()
    {
        var d = RealHello(Site);
        Hello h;
        Check("the message is complete", Hello.Parse(d, d.Length, out h) == HelloState.Ok && h.RecordLength == d.Length);
        Check("the site is found", h.Host == Site && Encoding.ASCII.GetString(d, h.NameOffset, h.NameLength) == Site);
        Hello other;
        Check("every part of it asks for more", Enumerable.Range(1, d.Length - 1).All(n => Hello.Parse(d, n, out other) == HelloState.NeedMore));
        Check("a web request is not TLS", Hello.Parse(Encoding.ASCII.GetBytes("GET / HTTP/1.1"), 14, out other) == HelloState.NotTls);
        var random = new Random(7);
        bool calm = true;
        for (int i = 0; i < 40000; i++)
        {
            var broken = (byte[])d.Clone();
            for (int k = 0; k < 1 + i % 5; k++) broken[random.Next(3, broken.Length)] = (byte)random.Next(256);
            try
            {
                if (Hello.Parse(broken, broken.Length, out other) == HelloState.Ok && other.Host != null)
                    foreach (var m in Methods.Order) Methods.Build(m, broken, broken.Length, other);
            }
            catch (Exception) { calm = false; }
        }
        Check("40,000 broken messages do no harm", calm);
    }

    private static void Pieces()
    {
        var d = RealHello(Site).Concat(new byte[] { 1, 2, 3 }).ToArray();
        Hello h;
        Hello.Parse(d, d.Length, out h);
        foreach (var m in new[] { Method.None }.Concat(Methods.Order))
        {
            var pieces = Methods.Build(m, d, d.Length, h);
            var all = pieces.SelectMany(p => p.Data).ToArray();
            // Take the records apart again: the message inside must be the same
            var message = new List<byte>();
            int at = 0;
            while (message.Count < h.RecordLength - 5)
            {
                int n = all[at + 3] << 8 | all[at + 4];
                message.AddRange(all.Skip(at + 5).Take(n));
                at += 5 + n;
            }
            Check(m + " keeps the message (" + pieces.Count + " pieces)", message.SequenceEqual(d.Skip(5).Take(h.RecordLength - 5)) && all.Skip(at).SequenceEqual(new byte[] { 1, 2, 3 }));
            if (m != Method.None && m != Method.Record) Check(m + " never has the whole name in one piece", pieces.All(p => !Encoding.ASCII.GetString(p.Data).Contains(Site)));
            Check(m + " marks the right piece as lost", pieces.Count(p => p.Lost) == (m == Method.Disorder || m == Method.RecordDisorder ? 1 : 0));
        }
    }

    private static void DnsMessages()
    {
        var q = Resolver.Question("example.com", 1);
        Check("a DNS question", BitConverter.ToString(q) == "00-00-01-00-00-01-00-00-00-00-00-00-07-65-78-61-6D-70-6C-65-03-63-6F-6D-00-00-01-00-01");
        var a = (byte[])q.Clone();
        a[2] = 0x81; a[3] = 0x80; a[7] = 2;
        // A CNAME that has to be skipped, then an address
        var answer = a.Concat(new byte[] { 0xC0, 12, 0, 5, 0, 1, 0, 0, 0, 200, 0, 2, 0xC0, 12, 0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 100, 0, 4, 93, 184, 216, 34 }).ToArray();
        int ttl = 300;
        var found = Resolver.Read(answer, 1, ref ttl);
        Check("a DNS answer", found.Count == 1 && found[0].ToString() == "93.184.216.34" && ttl == 100);
        int bad = 0;
        for (int n = 0; n < answer.Length; n++)
            try { ttl = 300; Resolver.Read(answer.Take(n).ToArray(), 1, ref ttl); }
            catch (FormatException) { bad++; }
        Check("a DNS answer that is cut off is not used", bad == answer.Length);
    }

    private static void Keeping()
    {
        var s = Fresh();
        s.Sites.Add("example.com");
        s.Excluded.Add("bank.example");
        s.OnlyListed = true;
        s.Apps.Add("game");
        s.ExcludedApps.Add("banking");
        s.Always = Method.Chunks;
        s.Port = 9000;
        s.Learned["a.example"] = Method.Chunks;
        s.Save();
        s.Save();
        var again = Settings.Load(s.Folder);
        Check("settings are kept", again.OnlyListed && again.Port == 9000 && again.Sites.Single() == "example.com" && again.Excluded.Single() == "bank.example" && again.Learned["a.example"] == Method.Chunks);
        Check("only the listed sites", again.Applies("www.example.com", "") && !again.Applies("notexample.com", "x") && !again.Applies("other.org", ""));
        Check("only the listed programs", again.Applies("other.org", "game") && !again.Applies("other.org", "gam"));
        again.OnlyListed = false;
        Check("excluded programs are left alone", !again.Applies("other.org", "banking"));
        Check("one method for everything is kept", again.Always == Method.Chunks);
        Check("names of programs are cleaned", Apps.Clean("\"C:\\Some Folder\\Game.EXE\"") == "game" && Apps.Clean("a|b") == null && Apps.Clean("") == null);
        Check("excluded sites are left alone", !again.Applies("www.bank.example", "game") && again.Applies("other.org", ""));
        Check("addresses are cleaned", Settings.Clean(" https://www.Example.com:443/a?b ") == "example.com" && Settings.Clean("*.example.com") == "example.com" && Settings.Clean("nonsense") == null && Settings.Clean("a b.com") == null);
        File.WriteAllText(Path.Combine(s.Folder, "settings.txt"), "port=99999999\npatience=-1\ndns=evil.example\nsite=\n=\nx");
        again = Settings.Load(s.Folder);
        Check("nonsense in the settings is ignored", again.Port == 8881 && again.PatienceMs == 3500 && again.Dns == "1.1.1.1" && again.Sites.Count == 0);
        Directory.Delete(s.Folder, true);
    }

    /// <summary>With a key of its own, so that the real setting is not touched.</summary>
    private static void WindowsSetting()
    {
        const string key = @"Software\SesameDPI-test";
        string folder = Fresh().Folder;
        var registry = Microsoft.Win32.Registry.CurrentUser;
        try
        {
            using (var k = registry.CreateSubKey(key))
            {
                k.SetValue("ProxyEnable", 0, Microsoft.Win32.RegistryValueKind.DWord);
                k.SetValue("ProxyServer", "old.example:3128");
                k.SetValue("AutoConfigURL", "http://old.example/a=b.pac");
                Func<string> all = () => k.GetValue("ProxyEnable") + "|" + k.GetValue("ProxyServer") + "|" + k.GetValue("ProxyOverride") + "|" + k.GetValue("AutoConfigURL");
                string before = all();
                var s = new SystemProxy(folder, key);
                Check("nothing to put back at first", !s.Restore() && all() == before);
                s.Set(8881);
                s.Set(8882);
                Check("the setting of Windows is made", all().StartsWith("1|127.0.0.1:8882|localhost;") && all().EndsWith("|"));
                Check("another start puts back the first setting", new SystemProxy(folder, key).Restore() && all() == before && !s.IsSet);
                s.Set(8881);
                k.SetValue("ProxyServer", "vpn.example:80");
                s.Restore();
                Check("a proxy that somebody else has set stays", k.GetValue("ProxyServer").ToString() == "vpn.example:80" && (int)k.GetValue("ProxyEnable") == 1);
            }
        }
        finally { registry.DeleteSubKeyTree(key, false); }
        Directory.Delete(folder, true);
        Check("all texts are there in both languages", Texts.Keys.All(x => { Texts.Language = "tr"; bool ok = Texts.Get(x).Length > 0; Texts.Language = "en"; return ok && Texts.Get(x).Length > 0; }));
    }

    private static void Through()
    {
        var servers = new Servers();
        var provider = new Provider(Site, servers.Tls);
        var resolver = new Resolver("1.1.1.1", false);
        foreach (string name in new[] { Site, "free.example", "plain.example" }) resolver.Fixed[name] = IPAddress.Loopback;

        Func<Settings, Proxy> start = s =>
        {
            // Longer than normal, so that the pieces surely arrive one after the other
            var p = new Proxy(s, resolver) { PauseMs = 25 };
            p.Start(0);
            return p;
        };

        foreach (Box box in new[] { Box.Packet, Box.Stream, Box.Full })
        {
            provider.Box = box;
            var direct = new TcpClient();
            direct.Connect(IPAddress.Loopback, provider.Port);
            Check("without the program, " + box + " blocks the site", Get(direct.GetStream(), Site) == -1);
        }

        var settings = Fresh();
        var proxy = start(settings);
        var seen = new List<Connection>();
        proxy.Changed = c => { lock (seen) if (c.State != Outcome.Open && !seen.Contains(c)) seen.Add(c); };
        Func<Connection> last = () => { Thread.Sleep(400); lock (seen) return seen.Last(); };

        provider.Box = Box.None;
        Check("a free site through SOCKS5", Get(Socks(proxy.Port, Site, provider.Port), Site) == 300000);
        Check("a free site through HTTP", Get(Connect(proxy.Port, Site, provider.Port), Site) == 300000);
        Check("  the traffic is counted", last().Down > 300000 && proxy.Up > 500 && last().State == Outcome.Done);

        provider.Box = Box.Packet;
        Check("Packet is passed", Get(Connect(proxy.Port, Site, provider.Port), Site) == 300000);
        Check("  with the first method", last().Method == Method.Split && last().Tries == 1);

        provider.Box = Box.Stream;
        Check("Stream is passed", Get(Connect(proxy.Port, Site, provider.Port), Site) == 300000);
        Check("  with TLS records, at the second try", last().Method == Method.Record && last().Tries == 2);
        Check("  and that is remembered", settings.Learned[Site] == Method.Record);
        Check("Stream is passed again", Get(Connect(proxy.Port, Site, provider.Port), Site) == 300000);
        Check("  now at once", last().Tries == 1);

        settings.Learned.Clear();
        provider.Silent = true;
        Check("a provider that only stays silent is passed too", Get(Connect(proxy.Port, Site, provider.Port), Site) == 300000 && last().Method == Method.Record);
        provider.Silent = false;

        provider.Box = Box.Full;
        Check("Full is not passed", Get(Connect(proxy.Port, Site, provider.Port), Site) == -1);
        Check("  after all methods, and it is said so", last().State == Outcome.Blocked && last().Tries == Methods.Order.Length);
        Check("  and nothing wrong is remembered", !settings.Learned.ContainsKey(Site));
        Check("  other sites still work", Get(Connect(proxy.Port, "free.example", provider.Port), "free.example") == 300000);

        provider.Box = Box.None;
        foreach (var m in Methods.Order)
        {
            settings.Learned[Site] = m;
            Check("the TLS of Windows accepts " + m, Get(Connect(proxy.Port, Site, provider.Port), Site) == 300000 && last().Method == m && last().Tries == 1);
        }
        settings.Learned.Clear();

        settings.Excluded.Add("blocked.example");
        provider.Box = Box.Packet;
        Check("an excluded site is not touched", Get(Connect(proxy.Port, Site, provider.Port), Site) == -1 && last().Direct);
        settings.Excluded.Clear();

        string me = Process.GetCurrentProcess().ProcessName.ToLowerInvariant();
        Check("the program behind a connection is known: " + last().App, last().App == me);
        settings.OnlyListed = true;
        Check("only chosen things: this program is not chosen", Get(Connect(proxy.Port, Site, provider.Port), Site) == -1 && last().Direct);
        settings.Apps.Add(me);
        Check("  now it is", Get(Connect(proxy.Port, Site, provider.Port), Site) == 300000 && !last().Direct);
        settings.OnlyListed = false;
        settings.Apps.Clear();
        settings.ExcludedApps.Add(me);
        Check("  and as an exception it is left alone", Get(Connect(proxy.Port, Site, provider.Port), Site) == -1 && last().Direct);
        settings.ExcludedApps.Clear();
        provider.Box = Box.Stream;
        settings.Always = Method.Split;
        Check("one method for everything does not try others", Get(Connect(proxy.Port, Site, provider.Port), Site) == -1 && last().Tries == 1);
        settings.Always = null;
        provider.Box = Box.None;

        // Plain web pages
        var client = new TcpClient();
        client.Connect(IPAddress.Loopback, proxy.Port);
        var ask = Encoding.ASCII.GetBytes("GET http://plain.example:" + servers.Plain + "/page?x=1 HTTP/1.1\r\nHost: plain.example\r\nProxy-Connection: keep-alive\r\nX-Test: \u0001ok\r\n\r\n");
        client.GetStream().Write(ask, 0, ask.Length);
        var page = new MemoryStream();
        client.GetStream().CopyTo(page);
        string request;
        lock (servers.Requests) request = servers.Requests.Last();
        Check("a page without TLS", page.Length > 300000);
        Check("  with the request that a server expects", request == "GET /page?x=1 HTTP/1.1\r\nX-Test: \u0001ok\r\nhoSt: plain.example:" + servers.Plain + "\r\nConnection: close\r\n\r\n");

        // Strange visitors
        foreach (string text in new[] { "GET / HTTP/1.1\r\n\r\n", "NONSENSE\r\n\r\n", "CONNECT :99999 HTTP/1.1\r\n\r\n", "CONNECT 127.0.0.1:" + proxy.Port + " HTTP/1.1\r\n\r\n", "\u0004\u0001", "A" + new string('b', 70000) })
        {
            var strange = new TcpClient { ReceiveTimeout = 5000 };
            strange.Connect(IPAddress.Loopback, proxy.Port);
            string answer = "";
            try
            {
                var bytes = Encoding.ASCII.GetBytes(text);
                var talk = strange.GetStream();
                talk.Write(bytes, 0, bytes.Length);
                strange.Client.Shutdown(SocketShutdown.Send);
                answer = new StreamReader(talk).ReadToEnd();
            }
            catch (IOException) { answer = "cut off"; }
            catch (InvalidOperationException) { answer = "cut off"; }
            Check("refused: " + text.Trim().Substring(0, Math.Min(24, text.Trim().Length)).Replace("\r\n", " ") + " -> " + answer.Split('\r')[0], !answer.Contains(" 200 "));
        }
        Check("it still works after that", Get(Socks(proxy.Port, Site, provider.Port), Site) == 300000);

        var clock = Stopwatch.StartNew();
        var many = Enumerable.Range(0, 60).Select(i => Task.Factory.StartNew(() => Get(Connect(proxy.Port, Site, provider.Port), Site), TaskCreationOptions.LongRunning)).ToArray();
        Task.WaitAll(many);
        Check("60 connections at the same time (" + clock.ElapsedMilliseconds + " ms)", many.All(t => t.Result == 300000));

        bool onlyHere = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(e => e.Port == proxy.Port).All(e => IPAddress.IsLoopback(e.Address));
        Check("only this computer can reach it", onlyHere);

        provider.Box = Box.Stream;
        var list = Probe.Run(Site, resolver, 1500, f => { }, provider.Port, (a, b, c, d) => true).Result;
        Console.WriteLine("      " + string.Join(", ", list.Select(f => f.Method + " " + f.Verdict)));
        Check("the test of a site finds what works", list.Where(f => f.Verdict == Verdict.Works).Select(f => f.Method).SequenceEqual(new[] { Method.Record, Method.RecordDisorder, Method.RecordChunks }));
        provider.Box = Box.None;
        list = Probe.Run(Site, resolver, 1500, f => { }, provider.Port).Result;
        Check("  and does not trust a wrong certificate", list.Skip(1).All(f => f.Verdict == Verdict.WrongCertificate));

        proxy.Stop();
        try { Connect(proxy.Port, Site, provider.Port); Check("it is off after stopping", false); }
        catch (Exception) { Check("it is off after stopping", true); }
    }

    /// <summary>Over the real internet: whether the methods harm anything.</summary>
    private static int Online()
    {
        var resolver = new Resolver("1.1.1.1", false) { Log = Console.WriteLine };
        foreach (string server in Resolver.Servers)
        {
            var only = new Resolver(server, false);
            string problem = "";
            only.Log = s => problem += s;
            var a = only.Resolve("example.com").Result;
            Check("encrypted DNS of " + server + ": " + a[0] + problem, a.Length > 0 && problem == "");
        }
        string[] sites = { "www.wikipedia.org", "github.com", "www.cloudflare.com", "www.google.com", "discord.com" };
        var tasks = sites.Select(s => Probe.Run(s, resolver, 6000, f => { })).ToArray();
        for (int i = 0; i < sites.Length; i++)
        {
            foreach (var f in tasks[i].Result) Console.WriteLine("      " + sites[i] + " " + (f.SystemDns ? "as it is" : f.Method.ToString()) + ": " + f.Verdict + " " + f.Milliseconds + " ms");
            Check(sites[i] + " accepts the first method", tasks[i].Result.Any(f => f.Method == Method.Split && f.Verdict == Verdict.Works));
        }
        return failed == 0 ? 0 : 1;
    }
}
