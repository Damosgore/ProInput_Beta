using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
namespace ProInput;

/// <summary>Gives the state of the pad to the page shown in OBS, over a WebSocket on 127.0.0.1 only (never reachable from the network), with a secret in the address. Nothing runs while the option is off.
/// Each page has its own thread, below normal priority, that reads the last state published by the input loop: the loop never waits for it.
/// A WebSocket rather than ordinary requests: OBS lets its local pages open one whatever the version of its browser, and the page finds ProInput again by itself when it starts later.</summary>
internal sealed class OverlayServer : IDisposable
{
    const int MostPages = 4, StepMs = 8, QuietMs = 1000;
    readonly Bridge bridge; readonly object gate = new(); TcpListener? listener; volatile OverlaySettings settings = new(); int pages; volatile int version;
    public OverlayServer(Bridge b) { bridge = b; }

    public static string Folder => Path.Combine(AppContext.BaseDirectory, "overlays");
    /// <summary>The file to choose in OBS. Always the same place, so an update of ProInput changes nothing in OBS.</summary>
    public static string PageFile => Path.Combine(AppPaths.Root, "overlay-obs.html");
    public int Port { get; private set; }
    /// <summary>How many pages are connected now.</summary>
    public int Pages => Volatile.Read(ref pages);
    /// <summary>Why it could not start, "" = no problem.</summary>
    public string Error { get; private set; } = "";
    public string Preview => $"http://127.0.0.1:{Port}/{settings.Token}/";

    /// <summary>Follows the settings: starts, stops, or tells the pages about a new picture or colour.</summary>
    public void Apply(OverlaySettings s)
    {
        lock (gate)
        {
            bool restart = s.Token != settings.Token; settings = s; version++;
            if (!s.Enabled || restart) Stop();
            if (s.Enabled && s.Token != "" && listener == null) Start();
        }
    }

    static string Page()
    {
        using var r = new StreamReader(System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("overlay.html")!); return r.ReadToEnd();
    }
    string PageFor(string token) => Page().Replace("%TOKEN%", token).Replace("%PORTS%", string.Join(", ", Enumerable.Range(OverlayFeed.Port, OverlayFeed.Ports))).Replace("%VERSION%", AppPaths.Version);

    void Start()
    {
        Error = "";
        try { AtomicFile.WriteAllText(PageFile, PageFor(settings.Token)); }
        catch (Exception e) { Error = e.Message; Log.Warn("Overlay page not written: " + e.Message); return; }
        for (int i = 0; i < OverlayFeed.Ports && listener == null; i++)
            try { var l = new TcpListener(IPAddress.Loopback, OverlayFeed.Port + i) { ExclusiveAddressUse = true }; l.Start(8); listener = l; Port = OverlayFeed.Port + i; }
            catch (SocketException e) { Error = e.Message; }
        if (listener is not { } on) { Log.Warn("Overlay: no free port, " + Error); return; }
        Error = ""; Log.Info("Overlay on port " + Port);
        new Thread(() => Listen(on)) { IsBackground = true, Name = "Overlay", Priority = ThreadPriority.BelowNormal }.Start();
    }

    void Stop() { var l = listener; listener = null; if (l == null) return; try { l.Stop(); } catch (SocketException) { } Log.Info("Overlay stopped"); }
    public void Dispose() { lock (gate) { settings = settings with { Enabled = false }; Stop(); } }

    void Listen(TcpListener l)
    {
        try { while (true) { var c = l.AcceptTcpClient(); new Thread(() => Serve(c, l)) { IsBackground = true, Name = "Overlay page", Priority = ThreadPriority.BelowNormal }.Start(); } }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { }      // stopped
    }

    void Serve(TcpClient client, TcpListener owner)
    {
        using (client)
            try
            {
                client.NoDelay = true; client.SendTimeout = 2000; client.ReceiveTimeout = 3000; var net = client.GetStream();
                var buf = new byte[8192]; int n = 0; string head = "";
                while (head == "") { int k = net.Read(buf, n, buf.Length - n); if (k == 0) return; n += k; var t = Encoding.ASCII.GetString(buf, 0, n); int end = t.IndexOf("\r\n\r\n", StringComparison.Ordinal); if (end >= 0) head = t[..end]; else if (n == buf.Length) return; }
                string token = settings.Token; void Answer(string status, string body) { var b = Encoding.UTF8.GetBytes(body); net.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {b.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n")); net.Write(b); }
                if (OverlayFeed.Parse(head, Port) is not { } q || !q.Path.StartsWith("/" + token + "/", StringComparison.Ordinal)) { Answer("404 Not Found", ""); return; }
                if (q.Key == "") { Answer("200 OK", PageFor(token)); return; }
                net.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {OverlayFeed.Accept(q.Key)}\r\n\r\n"));
                if (Interlocked.Increment(ref pages) > MostPages) { Interlocked.Decrement(ref pages); return; }
                bridge.Watch(1); try { Feed(client, net, owner); } finally { bridge.Watch(-1); Interlocked.Decrement(ref pages); }
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { }      // the page was closed
            catch (Exception e) { Log.Handled("Overlay page", e); }
    }

    void Feed(TcpClient client, NetworkStream net, TcpListener owner)
    {
        int seen = version - 1; string last = "", skin = "", folder = Folder; long sentAt = 0; var drop = new byte[512];
        // Windows' ordinary sleep rounds 8 ms up to 16: too coarse for a smooth picture
        using var pacer = new Pacer { SpinTicks = 0, Yielding = true }; long step = Stopwatch.Frequency * StepMs / 1000, next = Stopwatch.GetTimestamp();
        while (ReferenceEquals(listener, owner))
        {
            if (client.Client.Poll(0, SelectMode.SelectRead) && (net.Read(drop, 0, drop.Length) is var k && (k == 0 || (drop[0] & 0xF) == 8))) return;      // closed by the page, which has nothing else to say
            var s = settings;
            if (version != seen)
            {
                seen = version; var one = OverlaySkin.LoadAll(folder, "en") is { Count: > 0 } all ? all.FirstOrDefault(x => x.Id == s.Skin, all[0]) : null;
                if (one != null && one.Id != skin) { skin = one.Id; net.Write(OverlayFeed.Pack("{\"skin\":" + File.ReadAllText(one.File) + "}")); }
                net.Write(OverlayFeed.Pack(Json.Serialize(new { accent = s.Accent, version = AppPaths.Version }))); last = "";
            }
            var (real, sent) = bridge.Watched; var p = !bridge.Snapshot.Connected ? default : s.Real ? real : sent; string f = OverlayFeed.Frame(p.L, p.R, p.LT, p.RT, p.Buttons); long now = Environment.TickCount64;
            if (f != last || now - sentAt >= QuietMs) { net.Write(OverlayFeed.Pack(f)); last = f; sentAt = now; }
            next = Math.Max(next + step, Stopwatch.GetTimestamp()); if (pacer.HighRes) pacer.WaitUntil(next); else Thread.Sleep(StepMs);
        }
    }
}
