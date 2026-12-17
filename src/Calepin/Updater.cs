using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace Calepin;

/// <summary>Finds, downloads and verifies a new version. Same flow as Notepad++: periodic check, ask, download, close, install, restart.</summary>
public static class Updater
{
    /// <summary>CALEPIN_FEED lets the tests serve a release from this computer; any other address is ignored.</summary>
    static readonly string Feed = Uri.TryCreate(Environment.GetEnvironmentVariable("CALEPIN_FEED"), UriKind.Absolute, out var test) && test.IsLoopback
        ? test.ToString() : "https://api.github.com/repos/SunlayGGX/calepin/releases/latest";

    public sealed record Release(Version Version, string Notes, string Url, long Size, string Sha256);

    static HttpClient Client()
    {
        var handler = new HttpClientHandler();
        if (Settings.Current.UpdateProxy is { Length: > 0 } p) handler.Proxy = new WebProxy(p.Contains("://") ? p : "http://" + p) { UseDefaultCredentials = true };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Calepin-updater");
        return c;
    }

    public static async Task<Release> Latest()
    {
        using var c = Client();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        return Parse(await c.GetStringAsync(Feed, stop.Token));
    }

    /// <summary>Reads GitHub's release description. A release without an installer or without its checksum is refused.</summary>
    public static Release Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var version = Version.Parse(r.GetProperty("tag_name").GetString()!.TrimStart('v'));
        foreach (var a in r.GetProperty("assets").EnumerateArray())
        {
            if (!a.GetProperty("name").GetString()!.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase)) continue;
            var digest = a.TryGetProperty("digest", out var d) ? d.GetString() : null;
            if (digest is not { Length: 71 } || !digest.StartsWith("sha256:")) throw new InvalidDataException("The release has no checksum.");
            return new(version, r.GetProperty("body").GetString() ?? "", a.GetProperty("browser_download_url").GetString()!, a.GetProperty("size").GetInt64(), digest[7..]);
        }
        throw new InvalidDataException("The release has no installer.");
    }

    public static async Task<string> Download(Release r, IProgress<double> progress, CancellationToken stop)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Calepin-update");
        if (Directory.Exists(folder)) try { Directory.Delete(folder, true); } catch (Exception e) when (Files.IsFileError(e)) { }
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"Calepin-{r.Version.ToString(3)}-setup.exe");
        using var c = Client();
        using var answer = await c.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, stop);
        answer.EnsureSuccessStatusCode();
        using (var from = await answer.Content.ReadAsStreamAsync(stop))
        using (var to = File.Create(file))
        {
            var buffer = new byte[81920];
            long done = 0;
            for (int n; (n = await from.ReadAsync(buffer, stop)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, n), stop);
                done += n;
                progress.Report((double)done / r.Size);
            }
        }
        try { using (OpenVerified(file, r)) return file; }
        catch (InvalidDataException) { File.Delete(file); throw; }
    }

    /// <summary>The file, checked and locked against changes for as long as the stream is open.</summary>
    static FileStream OpenVerified(string file, Release r)
    {
        var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexStringLower(SHA256.HashData(f)) == r.Sha256.ToLowerInvariant()) return f;
        f.Dispose();
        throw new InvalidDataException("The downloaded file does not match its checksum. Nothing was installed.");
    }

    public static void Run(string file, Release r)
    {
        // Checked again at the last moment: minutes can pass between the download and the click on Install.
        using var locked = OpenVerified(file, r);
        // /RELAUNCH is ours: the installer starts Calepin again when it ran silently.
        Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH") { UseShellExecute = true });
    }

    /// <summary>GitHub notes are Markdown: keep what reads well as plain text.</summary>
    public static string PlainNotes(string md)
    {
        md = Regex.Replace(md, @"^#+\s*", "", RegexOptions.Multiline);
        md = Regex.Replace(md, @"\[([^\]]+)\]\([^)]+\)", "$1").Replace("**", "").Replace("`", "");
        md = Regex.Replace(md, @"^\s*[-*]\s+", "\u2022 ", RegexOptions.Multiline).Trim();
        return md.Length > 1500 ? md[..1500] + "..." : md;
    }
}

public partial class MainWindow
{
    Updater.Release? _update;
    bool _updating;

    /// <param name="quiet">Automatic check: no window unless there is something new, no error when offline.</param>
    public async Task CheckForUpdate(bool quiet)
    {
        if (_updating) return;
        _updating = true;
        try
        {
            if (_update == null)
            {
                try { _update = await Updater.Latest(); }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or KeyNotFoundException or FormatException or ArgumentException or InvalidOperationException)
                {
                    if (!quiet) Dialog.Tell(ActiveDialog, "Could not check for updates", e is HttpRequestException or OperationCanceledException ? "The update server did not answer. Check your connection, or the proxy in Preferences > Updates." : e.Message);
                    return;
                }
                S.LastUpdateCheck = DateTime.UtcNow;
                S.Save();
            }
            if (_update.Version <= Version.Parse(About.Version))
            {
                _update = null;
                if (!quiet) Dialog.Tell(ActiveDialog, "No update", $"Calepin {About.Version} is the latest version.");
                return;
            }
            var v = _update.Version.ToString(3);
            if (quiet && S.SkipVersion == v) return;
            _cellUpdate.Content = $"Calepin {v} is available";
            _cellUpdate.Visibility = Visibility.Visible;
            switch (Dialog.Ask(ActiveDialog, $"Calepin {v} is available", $"You have {About.Version}.\n\n{Updater.PlainNotes(_update.Notes)}", "Download and install", "Later", "Skip this version", "Never check"))
            {
                case 0: await InstallUpdate(_update); break;
                case 2: S.SkipVersion = v; S.Save(); _cellUpdate.Visibility = Visibility.Collapsed; break;
                case 3: S.AutoUpdate = false; S.Save(); _cellUpdate.Visibility = Visibility.Collapsed; break;
            }
        }
        finally { _updating = false; }
    }

    Window ActiveDialog => OwnedWindows.OfType<Dialog>().FirstOrDefault(w => w.IsActive) is { } d ? d : this;

    async Task InstallUpdate(Updater.Release r)
    {
        var d = new Dialog(this, "Downloading Calepin " + r.Version.ToString(3), 400);
        var bar = new ProgressBar { Height = 6, Maximum = 1 };
        d.Text($"{r.Size / 1048576.0:N0} MB from GitHub");
        ((StackPanel)((DockPanel)d.Content).Children[1]).Children.Add(bar);
        using var stop = new CancellationTokenSource();
        bool finished = false;
        d.Button("Cancel", d.Close);
        d.Closed += (_, _) => { if (!finished) stop.Cancel(); };
        d.Show();
        try
        {
            var file = await Updater.Download(r, new Progress<double>(p => bar.Value = p), stop.Token);
            finished = true;
            d.Close();
            if (Dialog.Ask(this, "Ready to install", "Calepin will close, update itself and start again with the same tabs.", "Install", "Not now") != 0) return;
            Close(); // saves the session; may be refused by the user
            if (!_closing) return;
            Updater.Run(file, r);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            finished = true;
            d.Close();
            if (!_closing) Dialog.Tell(this, "Update failed", e.Message);
        }
    }
}
