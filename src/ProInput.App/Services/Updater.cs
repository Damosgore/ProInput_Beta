using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
namespace ProInput;

internal enum UpdateStep { None, Checking, UpToDate, CheckFailed, Available, Downloading, Verifying, Installing, Failed }

/// <summary>Finds, downloads and starts the installer of a new published version. Everything goes over HTTPS to the project's GitHub page; the installer only runs when its size and its
/// SHA-256 are those GitHub announces, from a folder that only administrators can write to. That proves the file is the published one, not who published it: ProInput is not code-signed.</summary>
internal sealed class Updater(Func<string> language) : IDisposable
{
    static readonly TimeSpan Every = TimeSpan.FromHours(12), Stall = TimeSpan.FromSeconds(30);
    readonly HttpClient http = Client();
    CancellationTokenSource? download; DateTime lastOk;

    public UpdateStep Step { get; private set; }
    public UpdateInfo? Info { get; private set; }
    /// <summary>0 to 1.</summary>
    public double Progress { get; private set; }
    public string Error { get; private set; } = "";
    public DateTime CheckedAt { get; private set; }
    /// <summary>"Later": the banner stays away until the next start.</summary>
    public bool Postponed { get; set; }
    public bool Working => Step is UpdateStep.Downloading or UpdateStep.Verifying or UpdateStep.Installing;
    /// <summary>Raised on the thread that called (the interface's).</summary>
    public event Action? Changed;

    static HttpClient Client()
    {
        var c = new HttpClient { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 8_000_000 };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ProInput", AppPaths.Version)); return c;
    }

    void Set(UpdateStep step, string error = "") { Step = step; Error = error; Changed?.Invoke(); }

    /// <summary>True when it is time to ask again. A failed check (no network yet when Windows starts) is not counted: it is tried again at the next call.</summary>
    public bool Due => !Working && Step != UpdateStep.Checking && DateTime.UtcNow - lastOk > Every;

    /// <summary>Asks GitHub for the list of versions. Quiet: a failure is not shown, unless the person asked.</summary>
    public async Task CheckAsync(bool quiet)
    {
        if (Working || Step == UpdateStep.Checking) return;
        var before = Step; if (quiet) Step = UpdateStep.Checking; else Set(UpdateStep.Checking);
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var ask = new HttpRequestMessage(HttpMethod.Get, UpdateFeed.Feed); ask.Headers.Accept.Add(new("application/vnd.github+json"));
            using var answer = await http.SendAsync(ask, stop.Token); answer.EnsureSuccessStatusCode();
            Info = UpdateFeed.Newest(await answer.Content.ReadAsStringAsync(stop.Token), AppPaths.Version);
            lastOk = DateTime.UtcNow; CheckedAt = DateTime.Now;
            Log.Info(Info == null ? "Updates: none" : "Updates: " + Info.Version + " is available");
            Set(Info == null ? UpdateStep.UpToDate : UpdateStep.Available);
        }
        catch (Exception e)
        {
            Log.Warn("Update check failed: " + e.Message);
            if (quiet) Set(Info != null ? UpdateStep.Available : before == UpdateStep.UpToDate ? before : UpdateStep.None); else Set(UpdateStep.CheckFailed, Reason(e));
        }
    }

    static string Reason(Exception e) => e is OperationCanceledException ? Loc.T("upd.stalled") : e is HttpRequestException { InnerException: { } inner } ? inner.Message : e.Message;

    /// <summary>Only administrators can write there: nothing can replace the installer between its verification and its start.</summary>
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ProInput.update");

    /// <summary>Removes what an earlier update left.</summary>
    public static void Clean() { try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); } catch (Exception e) { Log.Handled("Removing the update folder", e); } }

    public void Cancel() => download?.Cancel();

    /// <summary>Downloads, verifies and starts the installer. True: it is running and waits for this program to leave. False: cancelled or failed (see Error), nothing was changed.</summary>
    public async Task<bool> InstallAsync()
    {
        if (Info is not { } info || Working || !UpdateFeed.CanInstallOver(AppPaths.Version)) return false;
        using var stop = download = new CancellationTokenSource(); Progress = 0; Set(UpdateStep.Downloading);
        try
        {
            string file = await DownloadAsync(info, stop);
            Set(UpdateStep.Installing); Start(file, language()); return true;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && !stalled) { Clean(); Set(UpdateStep.Available); return false; }
        catch (Exception e) { Log.Error("Update to " + info.Version, e); Clean(); Set(UpdateStep.Failed, Reason(e)); return false; }
        finally { download = null; }
    }
    bool stalled;

    /// <summary>The verified installer, on disk.</summary>
    public async Task<string> DownloadAsync(UpdateInfo info, CancellationTokenSource stop)
    {
        Clean(); Directory.CreateDirectory(Folder); string file = Path.Combine(Folder, info.InstallerName);
        stalled = false; using var watchdog = new Timer(_ => { stalled = true; try { stop.Cancel(); } catch (ObjectDisposedException) { } }, null, Stall, Timeout.InfiniteTimeSpan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); long done = 0; int shown = -1;
        using (var answer = await http.GetAsync(info.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, stop.Token))
        {
            answer.EnsureSuccessStatusCode();
            await using var from = await answer.Content.ReadAsStreamAsync(stop.Token);
            await using var to = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[256 * 1024];
            while (await from.ReadAsync(buffer, stop.Token) is var n and > 0)
            {
                watchdog.Change(Stall, Timeout.InfiniteTimeSpan);
                if ((done += n) > info.Size) break;      // larger than announced: not the published file
                hash.AppendData(buffer, 0, n); await to.WriteAsync(buffer.AsMemory(0, n), stop.Token);
                Progress = (double)done / info.Size; int percent = (int)(Progress * 100); if (percent != shown) { shown = percent; Changed?.Invoke(); }
            }
        }
        Set(UpdateStep.Verifying);
        if (done != info.Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != info.Sha256) { File.Delete(file); throw new InvalidDataException(Loc.T("upd.badfile")); }
        Log.Info($"Updates: {info.InstallerName} downloaded and verified ({done} bytes)");
        return file;
    }

    /// <summary>Runs the installer with a progress window only. It keeps the folder and the choices of the current installation, waits for ProInput to leave, and starts it again.</summary>
    public static void Start(string file, string language)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(file)! };
        foreach (var a in new[] { "/SILENT", "/SP-", "/NORESTART", "/RELAUNCH=1", "/LANG=" + language, "/LOG=" + Path.Combine(AppPaths.Logs, "update.log") }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("The installer did not start");
        Log.Info("Updates: installer started, process " + p.Id);
    }

    public static void OpenPage(string page) { try { Process.Start(new ProcessStartInfo(page) { UseShellExecute = true }); } catch (Exception e) { Log.Handled("Opening the download page", e); } }

    public void Dispose() { download?.Cancel(); http.Dispose(); }
}
