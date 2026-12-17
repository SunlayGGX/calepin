using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Calepin;

static class Files
{
    /// <summary>Overwrites the content and keeps the file itself: its permissions, attributes and links survive.</summary>
    public static void WriteInPlace(string path, byte[] data)
    {
        using var f = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        f.Write(data);
        f.SetLength(data.Length);
        f.Flush(true);
    }

    /// <summary>Reads a file that another program may still be writing.</summary>
    public static byte[] Read(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (f.Length > int.MaxValue - 100_000_000) throw new IOException("Files of 2 GB and more cannot be opened.");
        var b = new byte[f.Length];
        int n = f.ReadAtLeast(b, b.Length, false);
        return n == b.Length ? b : b[..n];
    }

    public static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException;
}

// Opening, saving, closing, the session and the safety net for unsaved text.
public partial class MainWindow
{
    // ---- Open ------------------------------------------------------------------------------------------------

    public void NewDocument()
    {
        var d = new Document(null) { Format = TextFormat.ByName(S.NewEncoding) };
        CreateEditor(d, _activePane);
        d.Editor.Send(SCI_SETEOLMODE, S.NewEol switch { "Unix" => SC_EOL_LF, "Mac" => SC_EOL_CR, _ => SC_EOL_CRLF });
        d.Editor.Send(SCI_SETCHANGEHISTORY, SC_CHANGE_HISTORY_ENABLED | SC_CHANGE_HISTORY_MARKERS);
        AddTab(d, P);
        FocusEditor();
    }

    Editor CreateEditor(Document d, int pane)
    {
        bool second = d.Loaded;
        var e = new Editor(d, second ? d.Editor : null);
        if (second) e.Send(SCI_SETCHANGEHISTORY, SC_CHANGE_HISTORY_ENABLED | SC_CHANGE_HISTORY_MARKERS); // a setting of the view as well as of the text
        e.Notified += OnNotified;
        d.Editors[pane] = e;
        e.Apply(S, d.LargeFile);
        return e;
    }

    void AddTab(Document d, Pane p)
    {
        // The untouched "Untitled" that the window starts with makes room for the first real file.
        var blank = p.Docs.Count == 1 && p.Docs[0].IsBlank && (d.Path != null || d.Pending != null) ? p.Docs[0] : null;
        int at = p.Active == null ? p.Docs.Count : p.Docs.IndexOf(p.Active) + 1;
        while (at < p.Docs.Count && p.Docs[at].Pinned) at++;
        p.Docs.Insert(at, d);
        p.Active = d;
        if (blank != null) RemoveTab(p, blank);
    }

    void OpenDialog()
    {
        var d = new OpenFileDialog { Multiselect = true, Filter = "All files|*.*|Text files|*.txt;*.md;*.log;*.csv;*.ini", InitialDirectory = S.OpenInFileFolder ? Path.GetDirectoryName(Doc?.Path) ?? "" : "" };
        if (d.ShowDialog(this) == true) OpenMany(d.FileNames);
    }

    /// <summary>Opens files, and the files directly inside folders.</summary>
    bool OpenMany(IEnumerable<string> paths)
    {
        var files = new List<string>();
        foreach (var p in paths)
        {
            if (!Directory.Exists(p)) { files.Add(p); continue; }
            try { files.AddRange(Directory.EnumerateFiles(p)); } catch (Exception e) when (Files.IsFileError(e)) { }
        }
        if (files.Count > 50 && Dialog.Ask(this, "Open many files", $"Open {files.Count:N0} files?", "Open", "Cancel") != 0) return false;
        bool any = false;
        foreach (var f in files) any |= Open(f);
        return any;
    }

    public bool Open(string path, bool offerCreate = false)
    {
        path = Path.GetFullPath(path);
        if (AllDocs.FirstOrDefault(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase)) is { } open) { Activate(open); return true; }
        if (!File.Exists(path))
        {
            if (!offerCreate) { Dialog.Tell(this, "File not found", path); return false; }
            if (Dialog.Ask(this, "File not found", $"{path}\n\ndoes not exist. Create it?", "Create", "Cancel") != 0) return false;
            try { File.WriteAllBytes(path, []); } catch (Exception e) when (Files.IsFileError(e)) { Dialog.Tell(this, "Could not create the file", e.Message); return false; }
        }
        var d = new Document(path);
        if (!Load(d, _activePane, null)) return false;
        AddTab(d, P);
        Settings.Remember(S.Recent, path, S.MaxRecent);
        S.Save();
        if (IsActive) FocusEditor();
        return true;
    }

    /// <summary>Reads the file of a document into its editor, creating the editor when needed. Shows the error itself.</summary>
    bool Load(Document d, int pane, TextFormat? format)
    {
        byte[] file;
        var info = new FileInfo(d.Path!);
        try
        {
            if (info.Exists && info.Length > 512L << 20 && Dialog.Ask(this, "Large file", $"{d.Name} is {info.Length / 1048576.0:N0} MB. Opening it needs several times that in memory.", "Open", "Cancel") != 0) return false;
            file = Files.Read(d.Path!);
        }
        catch (Exception e) when (Files.IsFileError(e)) { Dialog.Tell(this, "Could not open the file", $"{d.Path}\n\n{e.Message}"); return false; }
        d.Format = format ?? TextFormat.Detect(file);
        Fill(d, pane, d.Format.ToUtf8(file, out d.Lossy), null);
        NoteDiskState(d);
        d.ApplyReadOnly();
        if (d.Lossy)
            Dialog.Tell(this, "Opened read-only", $"Some bytes of {d.Name} are not valid {d.Format.Name}. They are shown as \uFFFD, and the file is read-only so that saving cannot damage it.\n\nTry another encoding from Encoding > Reopen as.");
        return true;
    }

    /// <summary>Puts text in the document as its clean, freshly loaded state.</summary>
    void Fill(Document d, int pane, byte[] utf8, int? eol)
    {
        d.LargeFile = utf8.Length > (long)S.LargeFileMB << 20;
        if (!d.LanguageChosen) d.Language = d.LargeFile ? null : Languages.Detect(d.Path ?? d.Name, utf8);
        var e = d.Loaded ? d.Editor : CreateEditor(d, pane);
        SetLanguage(d, d.Language, d.LanguageChosen);
        e.ReadOnly = false;
        e.Send(SCI_SETCHANGEHISTORY, SC_CHANGE_HISTORY_DISABLED);
        e.Send(SCI_SETUNDOCOLLECTION, 0);
        e.SetText(utf8);
        e.Send(SCI_SETUNDOCOLLECTION, 1);
        e.Send(SCI_EMPTYUNDOBUFFER);
        e.Send(SCI_SETSAVEPOINT);
        e.Send(SCI_SETCHANGEHISTORY, SC_CHANGE_HISTORY_ENABLED | SC_CHANGE_HISTORY_MARKERS);
        e.Send(SCI_SETEOLMODE, eol ?? TextOps.DetectEol(utf8) ?? (S.NewEol switch { "Unix" => SC_EOL_LF, "Mac" => SC_EOL_CR, _ => SC_EOL_CRLF }));
        _formatDirty.Remove(d);
        d.Dirty = false;
        e.Send(SCI_GOTOPOS, 0);
    }

    static void NoteDiskState(Document d)
    {
        var f = new FileInfo(d.Path!);
        if (!f.Exists) return;
        (d.DiskTime, d.DiskSize, d.FileReadOnly) = (f.LastWriteTimeUtc, f.Length, f.IsReadOnly);
    }

    /// <summary>Reads the file again and comes back to the same place.</summary>
    bool Reload(Document d, TextFormat? format = null, bool toEnd = false)
    {
        if (d.Path == null) return false;
        var views = d.Editors.Select(e => e == null ? default : (Caret: e.Caret, First: e.Send(SCI_GETFIRSTVISIBLELINE))).ToArray();
        var marks = d.Editor.MarkedLines(Editor.MarkBookmark).ToArray();
        if (!Load(d, _activePane, format ?? (d.Format is var f && TextFormat.Main.Contains(f) ? null : f))) return false;
        DropBackup(d);
        foreach (int l in marks) if (l < d.Editor.LineCount) d.Editor.Send(SCI_MARKERADD, l, Editor.MarkBookmark);
        for (int i = 0; i < 2; i++)
        {
            if (d.Editors[i] is not { } e) continue;
            e.Send(SCI_GOTOPOS, toEnd ? e.Length : Math.Min(views[i].Caret, e.Length));
            if (!toEnd) e.Send(SCI_SETFIRSTVISIBLELINE, views[i].First);
        }
        UpdateStatus();
        return true;
    }

    void ReloadCommand()
    {
        if (Doc!.Dirty && Dialog.Ask(this, "Reload from disk", $"Discard your changes to {Doc.Name} and reload the file?", "Reload", "Cancel") != 0) return;
        Reload(Doc);
    }

    void Reinterpret(TextFormat f)
    {
        var d = Doc!;
        if (d.Path == null) { d.Format = f; UpdateStatus(); return; }
        if (d.Dirty && Dialog.Ask(this, "Reopen with another encoding", $"{d.Name} has unsaved changes. Reopening it as {f.Name} discards them.", "Discard and reopen", "Cancel") != 0) return;
        Reload(d, f);
    }

    /// <summary>Same text, other bytes at the next save.</summary>
    void ConvertTo(TextFormat f)
    {
        if (Doc!.Format == f) return;
        Doc.Format = f;
        Doc.Dirty = true;
        _formatDirty.Add(Doc);
        UpdateStatus();
    }

    /// <summary>Documents whose encoding changed: undoing the text changes does not make them clean.</summary>
    readonly HashSet<Document> _formatDirty = [];

    // ---- Save ------------------------------------------------------------------------------------------------

    public bool Save(Document d)
    {
        if (d.Path == null) return SaveAs(d);
        if (!EnsureLoaded(d)) return false;
        return WriteTo(d, d.Path) && Saved(d);
    }

    bool SaveAs(Document d, bool copy = false)
    {
        if (!EnsureLoaded(d)) return false;
        var dialog = new SaveFileDialog
        {
            FileName = d.Path == null && !Path.HasExtension(d.Name) ? Suggest(d) : d.Name, Filter = "Text files|*.txt|All files|*.*", FilterIndex = d.Path == null ? 1 : 2, AddExtension = d.Path == null,
            InitialDirectory = Path.GetDirectoryName(d.Path) ?? "", Title = copy ? "Save a copy as" : "Save as",
        };
        if (dialog.ShowDialog(this) != true) return false;
        var path = dialog.FileName;
        if (AllDocs.Any(o => o != d && string.Equals(o.Path, path, StringComparison.OrdinalIgnoreCase))) { Dialog.Tell(this, "Already open", $"{path}\n\nis open in another tab. Close it first."); return false; }
        if (!WriteTo(d, path)) return false;
        if (copy) return true;
        d.SetPath(path);
        d.UserReadOnly = false;
        Redetect(d);
        Settings.Remember(S.Recent, path, S.MaxRecent);
        S.Save();
        return Saved(d);
    }

    /// <summary>The first line, when it can be a file name.</summary>
    static string Suggest(Document d)
    {
        var line = new string([.. d.Editor.Line(0).Take(50).Where(c => !Path.GetInvalidFileNameChars().Contains(c))]).Trim().TrimEnd('.');
        return line.Length > 2 ? line : d.Name;
    }

    bool Saved(Document d)
    {
        d.Lossy = false;
        _formatDirty.Remove(d);
        NoteDiskState(d);
        d.Editor.Send(SCI_SETSAVEPOINT);
        d.Dirty = false;
        d.ApplyReadOnly();
        DropBackup(d);
        ActiveEditorChanged();
        return true;
    }

    bool WriteTo(Document d, string path)
    {
        if (d.Lossy && Dialog.Ask(this, "Some bytes were unreadable", $"Parts of {d.Name} could not be decoded as {d.Format.Name}. Saving replaces them with \uFFFD for good.", "Cancel", "Save anyway") != 1) return false;
        var utf8 = d.Editor.Bytes(0, d.Editor.Length).ToArray();
        byte[] bytes;
        try { bytes = d.Format.FromUtf8(utf8); }
        catch (EncoderFallbackException e)
        {
            int line = e.Index >= 0 ? d.Editor.LineOf(d.Editor.ToByte(Math.Min(e.Index, d.Editor.Text.Length))) + 1 : 0;
            if (Dialog.Ask(this, "Characters would be lost", $"{d.Format.Name} cannot store some characters of this text{(line > 0 ? $" (the first is on line {line:N0})" : "")}.", "Save as UTF-8", "Cancel") != 0) return false;
            d.Format = TextFormat.Utf8;
            bytes = utf8;
        }
        try
        {
            KeepPreviousVersion(path);
            if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
            {
                if (Dialog.Ask(this, "Read-only file", $"{path}\n\nis marked read-only in Windows. Clear the mark and save?", "Save", "Cancel") != 0) return false;
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            }
            Files.WriteInPlace(path, bytes);
            return true;
        }
        catch (UnauthorizedAccessException) { return SaveElevated(path, bytes); }
        catch (Exception e) when (Files.IsFileError(e)) { Dialog.Tell(this, "Could not save", $"{path}\n\n{e.Message}\n\nYour text is still in the editor."); return false; }
    }

    bool SaveElevated(string path, byte[] bytes)
    {
        if (Dialog.Ask(this, "Protected location", $"{path}\n\nneeds administrator rights.", "Save as administrator", "Cancel") != 0) return false;
        var tmp = Path.Combine(Path.GetTempPath(), $"calepin-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tmp, bytes);
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "--elevated-copy", tmp, path }, Verb = "runas", UseShellExecute = true })!;
            p.WaitForExit();
            if (p.ExitCode == 0) return true;
            Dialog.Tell(this, "Could not save", $"{path}\n\nrefused the new content, even as administrator. Your text is still in the editor.");
            return false;
        }
        catch (Win32Exception) { return false; } // the user said no to Windows
        catch (Exception e) when (Files.IsFileError(e)) { Dialog.Tell(this, "Could not save", e.Message); return false; }
        finally { try { File.Delete(tmp); } catch (Exception e) when (Files.IsFileError(e)) { } }
    }

    /// <summary>Optional copy of the file as it was before this save ("Simple": name.bak, "Versioned": one per save).</summary>
    static void KeepPreviousVersion(string path)
    {
        if (S.BackupOnSave == "None" || !File.Exists(path)) return;
        var folder = S.BackupFolder.Length > 0 ? S.BackupFolder : S.BackupOnSave == "Versioned" ? Path.Combine(Path.GetDirectoryName(path)!, "calepin-backup") : Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        File.Copy(path, Path.Combine(folder, Path.GetFileName(path) + (S.BackupOnSave == "Versioned" ? $".{DateTime.Now:yyyy-MM-dd_HHmmss}.bak" : ".bak")), true);
    }

    void SaveAll() { foreach (var d in AllDocs.Where(d => d.Dirty).ToList()) if (!Save(d)) break; }

    void Rename()
    {
        var d = Doc!;
        var name = Dialog.Prompt(this, "Rename", "New name", d.Name, "Rename", n =>
            n.Trim().Length == 0 ? "Type a name." : n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "A file name cannot contain \\ / : * ? \" < > |"
            : d.Path != null && !n.Equals(d.Name, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(Path.GetDirectoryName(d.Path)!, n)) ? "A file with this name already exists." : null);
        if (name == null || name == d.Name) return;
        if (d.Path == null) { d.SetName(name.Trim()); Redetect(d); ActiveEditorChanged(); return; }
        var to = Path.Combine(Path.GetDirectoryName(d.Path)!, name.Trim());
        try { File.Move(d.Path, to); d.SetPath(to); NoteDiskState(d); Redetect(d); ActiveEditorChanged(); }
        catch (Exception e) when (Files.IsFileError(e)) { Dialog.Tell(this, "Could not rename", e.Message); }
    }

    void Recycle()
    {
        var d = Doc!;
        if (d.Path == null || Dialog.Ask(this, "Move to Recycle Bin", $"{d.Path}\n\nwill go to the Recycle Bin and its tab will close.", "Move to Recycle Bin", "Cancel") != 0) return;
        if (!Native.MoveToRecycleBin(d.Path)) { Dialog.Tell(this, "Could not move it", d.Path); return; }
        foreach (var p in PaneList) if (p.Docs.Contains(d)) RemoveTab(p, d);
        KeepOneTab();
    }

    // ---- Close -----------------------------------------------------------------------------------------------

    readonly List<string> _closed = [];

    /// <summary>Asks about unsaved text. False means "keep it open".</summary>
    bool MayClose(Document d)
    {
        if (!d.Dirty) return true;
        Activate(d, false);
        return Dialog.Ask(this, "Unsaved changes", $"Save {d.Name} before closing it?", "Save", "Don't save", "Cancel") switch { 0 => Save(d), 1 => true, _ => false };
    }

    void CloseTab(Pane p, Document d)
    {
        bool shownTwice = PaneList.All(x => x.Docs.Contains(d));
        if (!shownTwice && !MayClose(d)) return;
        RemoveTab(p, d);
        KeepOneTab();
    }

    public bool CloseMany(IEnumerable<Document> docs)
    {
        bool all = true;
        foreach (var d in docs.ToList())
        {
            if (!MayClose(d)) { all = false; break; }
            foreach (var p in PaneList) if (p.Docs.Contains(d)) RemoveTab(p, d);
        }
        KeepOneTab();
        return all;
    }

    void RemoveTab(Pane p, Document d)
    {
        bool last = !PaneList.Any(x => x != p && x.Docs.Contains(d));
        // Choose the neighbour before removing, so that the editor never shows an empty pane in between.
        if (p.Active == d && p.Docs.Count > 1)
        {
            var next = _recentTabs.FirstOrDefault(x => x.Pane == p && x.Doc != d).Doc;
            p.Active = next != null && p.Docs.Contains(next) ? next : p.Docs[p.Docs.IndexOf(d) is var i && i + 1 < p.Docs.Count ? i + 1 : i - 1];
        }
        p.Docs.Remove(d);
        if (p.Docs.Count == 0) p.Host.Show(null);
        _recentTabs.RemoveAll(x => x == (p, d));
        if (Map.IsVisible) Map.Follow(null);
        if (p.Host.Active != null && p.Host.Active == d.Editors[p.Index]) p.Host.Show(null);
        if (d.Editors[p.Index] is { } gone) { _highlighted.Remove(gone); gone.Dispose(); }
        d.Editors[p.Index] = null;
        if (last)
        {
            if (d.Path != null) { _closed.Remove(d.Path); _closed.Add(d.Path); }
            DropBackup(d);
            _formatDirty.Remove(d);
        }
        AfterPaneChange();
    }

    /// <summary>The second pane exists only while it has tabs; if the first one empties, the second takes its place.</summary>
    void AfterPaneChange()
    {
        if (PaneList[0].Docs.Count == 0 && PaneList[1].Docs.Count > 0)
        {
            var active = PaneList[1].Active;
            foreach (var d in PaneList[1].Docs.ToList())
            {
                PaneList[1].Docs.Remove(d);
                (d.Editors[0], d.Editors[1]) = (d.Editors[1], null);
                PaneList[0].Docs.Add(d);
            }
            PaneList[1].Host.Show(null);
            _recentTabs.Clear();
            _activePane = 0;
            PaneList[0].Active = active;
        }
        if (!IsSplit) { _activePane = 0; PaneList[1].Host.Show(null); }
        if ((PaneList[1].Visibility == Visibility.Visible) != IsSplit) LayoutPanes();
        ActiveEditorChanged();
    }

    void KeepOneTab() { if (!AllDocs.Any()) NewDocument(); else FocusEditor(); }

    void RestoreClosed()
    {
        while (_closed.Count > 0)
        {
            var path = _closed[^1];
            _closed.RemoveAt(_closed.Count - 1);
            if (File.Exists(path)) { Open(path); return; }
        }
    }

    bool _closing;

    void OnClosingWindow(object? sender, CancelEventArgs e)
    {
        if (_closing) return;
        bool keeps = _primary && S.RestoreSession && S.KeepUnsaved;
        if (!keeps) foreach (var d in AllDocs.Where(d => d.Dirty).ToList()) if (!MayClose(d)) { e.Cancel = true; return; }
        if (!SaveSession() && keeps)
        {
            // The safety net failed (disk full...): fall back to asking, never lose text silently.
            foreach (var d in AllDocs.Where(d => d.Dirty).ToList()) if (!MayClose(d)) { e.Cancel = true; return; }
        }
        _closing = true;
        S.Maximized = WindowState == WindowState.Maximized;
        var b = RestoreBounds;
        if (!b.IsEmpty && !_fullScreen) S.WindowBounds = [b.X, b.Y, b.Width, b.Height];
        if (Side.IsVisible) S.SideWidth = SideColumn.ActualWidth;
        if (Results.IsVisible) S.ResultsHeight = ResultsRow.ActualHeight;
        S.Save();
    }

    void OnWindowsShutdown(SessionEndingCancelEventArgs e)
    {
        bool kept = SaveSession();
        // Without the safety net, Windows must wait for the user's answer.
        // Otherwise nothing more to do: if the shutdown goes on, the window closes the usual way; if not, work continues.
        if (AllDocs.Any(d => d.Dirty) && !(kept && _primary && S.RestoreSession && S.KeepUnsaved)) e.Cancel = true;
    }

    // ---- Session and unsaved text ----------------------------------------------------------------------------

    static string BackupDir => Path.Combine(Settings.Folder, "backup");
    static string SessionPath => Path.Combine(Settings.Folder, "session.json");
    DispatcherTimer? _snapshot, _disk;

    void StartTimers()
    {
        _snapshot = new() { Interval = TimeSpan.FromSeconds(Math.Max(1, S.SnapshotSeconds)) };
        _snapshot.Tick += (_, _) => SaveSession(background: true);
        if (_primary) _snapshot.Start();
        _disk = new() { Interval = TimeSpan.FromSeconds(1.5) };
        _disk.Tick += (_, _) => _ = CheckDisk();
        _disk.Start();
    }

    static void DropBackup(Document d)
    {
        d.BackupTask?.Wait();
        if (d.Backup != null) try { File.Delete(d.Backup); } catch (Exception e) when (Files.IsFileError(e)) { }
        d.Backup = null;
        d.BackupVersion = -1;
    }

    string _lastSession = "";

    /// <summary>
    /// Writes unsaved text that changed since the last time, then the list of tabs. Called by a timer, on exit and after an error.
    /// Returns false when some unsaved text could not be written.
    /// </summary>
    public bool SaveSession(bool background = false)
    {
        if (!_primary || _closing) return true;
        if (!background) foreach (var d in AllDocs) d.BackupTask?.Wait();
        bool ok = true;
        if (S.KeepUnsaved && S.RestoreSession)
            foreach (var d in AllDocs.Where(d => d.Loaded && d.Dirty && d.BackupVersion != d.TextVersion))
            {
                try
                {
                    var file = d.Backup ?? Path.Combine(BackupDir, $"{Guid.NewGuid():N}.txt");
                    int version = d.TextVersion;
                    if (background && d.Editor.Length > 8 << 20)
                    {
                        if (d.BackupTask is { IsCompleted: false }) continue;
                        // Only the copy happens here; the disk must not hold up typing in a big file.
                        var copy = d.Editor.Bytes(0, d.Editor.Length).ToArray();
                        d.BackupTask = Task.Run(() =>
                        {
                            try { Settings.WriteAtomic(file, copy); (d.Backup, d.BackupVersion) = (file, version); }
                            catch (Exception e) when (Files.IsFileError(e)) { } // tried again at the next tick, and on exit where a failure is reported
                        });
                        continue;
                    }
                    Settings.WriteAtomic(file, d.Editor.Bytes(0, d.Editor.Length));
                    d.Backup = file;
                    d.BackupVersion = version;
                }
                catch (Exception e) when (Files.IsFileError(e)) { ok = false; }
            }
        if (!S.RestoreSession) return ok;
        try
        {
            var json = JsonSerializer.Serialize(Describe(), Settings.Json);
            if (json != _lastSession) { Settings.WriteAtomic(SessionPath, Encoding.UTF8.GetBytes(json)); _lastSession = json; }
        }
        catch (Exception e) when (Files.IsFileError(e)) { ok = false; }
        return ok;
    }

    Session Describe()
    {
        var s = new Session { ActiveView = _activePane, Stacked = _stacked };
        foreach (var p in PaneList)
            foreach (var d in p.Docs)
            {
                if (d.Pending != null && !d.Loaded) { d.Pending.View = p.Index; d.Pending.Active = p.Active == d; d.Pending.Pinned = d.Pinned; d.Pending.Color = d.ColorIndex; s.Docs.Add(d.Pending); continue; }
                if (d.IsBlank || d.Editors[p.Index] is not { } e) continue;
                s.Docs.Add(new SessionDoc
                {
                    Path = d.Path, Title = d.Path == null ? d.Name : null, Backup = d.Dirty ? d.Backup : null, Format = d.Format.Name, Eol = e.Send(SCI_GETEOLMODE), DiskTime = d.DiskTime,
                    Caret = e.Caret, Anchor = e.Anchor, FirstLine = e.Send(SCI_GETFIRSTVISIBLELINE), Color = d.ColorIndex, View = p.Index, Pinned = d.Pinned, ReadOnly = d.UserReadOnly,
                    Monitoring = d.Monitoring, Active = p.Active == d, Language = d.LanguageChosen ? d.Language?.Name ?? "Normal text" : null, Clone = p.Index == 1 && PaneList[0].Docs.Contains(d), Bookmarks = e.MarkedLines(Editor.MarkBookmark).ToArray() is { Length: > 0 } b ? b : null,
                });
            }
        return s;
    }

    void RestoreSession()
    {
        var s = Settings.Read<Session>(SessionPath) ?? new();
        RecoverOrphans(s);
        _stacked = s.Stacked;
        Document? active = null;
        foreach (var x in s.Docs)
        {
            if (x.Backup != null && !File.Exists(x.Backup)) x.Backup = null;
            if (x.Path == null && x.Backup == null) continue;
            var p = PaneList[x.View == 1 ? 1 : 0];
            var d = x.Clone ? PaneList[0].Docs.FirstOrDefault(o => o.Path == x.Path && (x.Path != null || o.Name == x.Title)) : null;
            if (d == null)
            {
                d = new Document(x.Path, x.Title) { Pending = x, Backup = x.Backup, Pinned = x.Pinned, ColorIndex = x.Color, UserReadOnly = x.ReadOnly, Language = Languages.Find(x.Language), LanguageChosen = x.Language != null };
                d.Dirty = x.Backup != null;
            }
            p.Docs.Add(d);
            if (x.Active && x.View == s.ActiveView) active = d;
        }
        LayoutPanes();
        // Only the visible tabs are read now: a big session starts as fast as an empty one.
        foreach (var p in PaneList.Reverse())
            if (p.Docs.Count > 0)
                p.Active = s.Docs.FirstOrDefault(x => x.Active && (x.View == 1 ? 1 : 0) == p.Index) is { } a ? p.Docs.FirstOrDefault(d => d.Pending == a || (a.Clone && d.Path == a.Path)) ?? p.Docs[0] : p.Docs[0];
        if (active != null && AllDocs.Contains(active)) Activate(active);
    }

    /// <summary>Unsaved text that the session does not list (a crash between two writes, a damaged session file) comes back as new tabs.</summary>
    static void RecoverOrphans(Session s)
    {
        if (!Directory.Exists(BackupDir)) return;
        try
        {
            var known = s.Docs.Select(d => Path.GetFileName(d.Backup)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(BackupDir, "*.txt").Where(f => !known.Contains(Path.GetFileName(f))))
                if (new FileInfo(f).Length > 0) s.Docs.Add(new SessionDoc { Backup = f, Title = $"Recovered {File.GetLastWriteTime(f):yyyy-MM-dd HH.mm.ss}", Format = S.NewEncoding, Eol = TextOps.DetectEol(File.ReadAllBytes(f)) ?? SC_EOL_CRLF });
        }
        catch (Exception e) when (Files.IsFileError(e)) { }
    }

    /// <summary>Creates the editor of a tab the first time it is needed. False: the file is gone, and so is the tab.</summary>
    bool EnsureLoaded(Document d, int? pane = null)
    {
        int at = pane ?? (PaneList[0].Docs.Contains(d) ? 0 : 1);
        if (d.Editors[at] != null) return true;
        if (d.Loaded) { if (pane != null) CreateEditor(d, at); return true; }
        var x = d.Pending;
        bool ok = true;
        if (x?.Backup != null)
        {
            try
            {
                var text = File.ReadAllBytes(x.Backup);
                d.Format = TextFormat.ByName(x.Format);
                Fill(d, at, text, x.Eol);
                d.Dirty = true;
                d.BackupVersion = d.TextVersion;
                _formatDirty.Add(d); // stays "unsaved" even if the user undoes every later change
                // Compared with the file as it was when this text was typed: a newer file triggers the usual question.
                d.DiskTime = x.DiskTime;
                if (d.Path != null && File.Exists(d.Path)) d.FileReadOnly = new FileInfo(d.Path).IsReadOnly;
            }
            catch (Exception e) when (Files.IsFileError(e)) { Dialog.Tell(this, "Could not read the saved copy", $"{x.Backup}\n\n{e.Message}"); ok = false; }
        }
        else ok = Load(d, at, x?.Format is { } f && !TextFormat.Main.Contains(TextFormat.ByName(f)) ? TextFormat.ByName(f) : null);
        if (!ok)
        {
            d.Pending = null;
            d.Backup = null; // never delete a copy that could not be read
            Dispatcher.BeginInvoke(() => { foreach (var p in PaneList) if (p.Docs.Contains(d)) RemoveTab(p, d); KeepOneTab(); });
            return false;
        }
        d.Pending = null;
        if (x != null)
        {
            var e = d.Editor;
            e.Send(SCI_SETSEL, Math.Min(x.Anchor, e.Length), Math.Min(x.Caret, e.Length));
            foreach (int l in x.Bookmarks ?? []) if (l < e.LineCount) e.Send(SCI_MARKERADD, l, Editor.MarkBookmark);
            // The window has no size yet: scrolling works once it is laid out.
            Dispatcher.BeginInvoke(() => { if (d.Editors[at] == e) e.Send(SCI_SETFIRSTVISIBLELINE, x.FirstLine); }, DispatcherPriority.Loaded);
            if (x.Monitoring) SetMonitoring(d, true);
        }
        d.ApplyReadOnly();
        return true;
    }

    void LoadSessionDialog()
    {
        var d = new OpenFileDialog { Filter = "Calepin session|*.calepin-session|All files|*.*", Title = "Load session" };
        if (d.ShowDialog(this) == true) LoadSessionFile(d.FileName);
    }

    void LoadSessionFile(string path)
    {
        if (Settings.Read<Session>(path) is not { Docs.Count: > 0 } s) { Dialog.Tell(this, "Not a session", $"{path}\n\ndoes not list any file."); return; }
        foreach (var x in s.Docs)
        {
            if (x.Path == null || !File.Exists(x.Path) || !Open(x.Path)) continue;
            Doc!.ColorIndex = x.Color;
            foreach (int l in x.Bookmarks ?? []) if (l < E.LineCount) E.Send(SCI_MARKERADD, l, Editor.MarkBookmark);
            E.GoTo(Math.Min(x.Caret, E.Length));
        }
    }

    void SaveSessionDialog()
    {
        var d = new SaveFileDialog { Filter = "Calepin session|*.calepin-session", FileName = "session", Title = "Save session" };
        if (d.ShowDialog(this) != true) return;
        var s = Describe();
        s.Docs.RemoveAll(x => x.Path == null);
        foreach (var x in s.Docs) x.Backup = null;
        try { Settings.WriteAtomic(d.FileName, JsonSerializer.SerializeToUtf8Bytes(s, Settings.Json)); }
        catch (Exception e) when (Files.IsFileError(e)) { Dialog.Tell(this, "Could not save the session", e.Message); }
    }

    // ---- Changes made by other programs ----------------------------------------------------------------------

    bool _checking;

    /// <summary>Looks at the open files off the UI thread: a sleeping network drive must not freeze the window.</summary>
    async Task CheckDisk()
    {
        if (_checking || _closing || !S.DetectChanges && !AllDocs.Any(d => d.Monitoring)) return;
        _checking = true;
        try
        {
            var docs = AllDocs.Where(d => d.Loaded && d.Path != null).Select(d => (Doc: d, Path: d.Path!)).ToList();
            var states = await Task.Run(() => docs.Select(d => { try { var f = new FileInfo(d.Path); return (Ok: true, f.Exists, Time: f.Exists ? f.LastWriteTimeUtc : default, Size: f.Exists ? f.Length : 0, ReadOnly: f.Exists && f.IsReadOnly); } catch (Exception e) when (Files.IsFileError(e)) { return default; } }).ToList());
            for (int i = 0; i < docs.Count; i++)
            {
                var (d, path) = docs[i];
                var now = states[i];
                if (!now.Ok || !d.Loaded || d.Path != path) continue;
                if (now.Exists && now.ReadOnly != d.FileReadOnly) { d.FileReadOnly = now.ReadOnly; d.ApplyReadOnly(); }
                if (now.Exists ? now.Time == d.DiskTime : d.DiskTime == default) continue;
                if (d.Monitoring && now.Exists) { if (Follow(d, now.Size)) d.DiskTime = now.Time; continue; }
                if (!S.DetectChanges || !IsActive) continue; // asked when the user comes back
                d.DiskTime = now.Exists ? now.Time : default;
                if (!now.Exists)
                {
                    Activate(d, false);
                    if (Dialog.Ask(this, "File removed", $"{path}\n\nno longer exists. Keep its text in the editor?", "Keep", "Close") == 1) { d.Dirty = false; CloseMany([d]); }
                    else { d.Dirty = true; _formatDirty.Add(d); }
                }
                else if (S.ReloadSilently && !d.Dirty) Reload(d);
                else
                {
                    Activate(d, false);
                    if (Dialog.Ask(this, "File changed", $"{path}\n\nwas changed by another program.{(d.Dirty ? " Reloading discards your unsaved changes." : "")}", d.Dirty ? ["Keep mine", "Reload"] : ["Reload", "Keep mine"]) == (d.Dirty ? 1 : 0)) Reload(d);
                    else { d.Dirty = true; _formatDirty.Add(d); }
                }
            }
        }
        finally { _checking = false; }
    }

    /// <summary>tail -f: adds what was appended. A file that shrank was rotated, and is read again.</summary>
    bool Follow(Document d, long size)
    {
        try
        {
            if (size < d.DiskSize || d.Format.Encoding is not UTF8Encoding) { Reload(d, toEnd: true); d.Monitoring = true; d.ApplyReadOnly(); return true; }
            using var f = new FileStream(d.Path!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            f.Seek(d.DiskSize, SeekOrigin.Begin);
            var more = new byte[Math.Min(size - d.DiskSize, 256 << 20)];
            int n = f.ReadAtLeast(more, more.Length, false);
            d.Editor.ReadOnly = false;
            d.Editor.Append(more.AsSpan(0, n));
            d.Editor.Send(SCI_EMPTYUNDOBUFFER);
            d.Editor.Send(SCI_SETSAVEPOINT);
            d.DiskSize += n;
            d.ApplyReadOnly();
            foreach (var e in d.Editors) e?.Send(SCI_GOTOPOS, e.Length);
            return true;
        }
        catch (Exception e) when (Files.IsFileError(e)) { return false; } // busy: next tick
    }

    void SetMonitoring(Document d, bool on)
    {
        if (on && (d.Path == null || d.Dirty)) { Dialog.Tell(this, "Cannot follow this file", "Save it first: following shows what other programs write to it."); return; }
        d.Monitoring = on;
        d.ApplyReadOnly();
        if (on) d.Editor.Send(SCI_GOTOPOS, d.Editor.Length);
    }

    // ---- Folders ---------------------------------------------------------------------------------------------

    public static void ShowInExplorer(string path) => Process.Start("explorer.exe", Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"");

    static void Shell(string exe, string folder)
    {
        try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = folder, UseShellExecute = true }); }
        catch (Win32Exception e) { Dialog.Tell(Application.Current.MainWindow, "Could not start " + exe, e.Message); }
    }

    public void OpenFolder()
    {
        var d = new OpenFolderDialog { Title = "Open folder" };
        if (d.ShowDialog(this) == true) AddFolder(d.FolderName);
    }

    void AddFolder(string path)
    {
        if (!S.Folders.Contains(path, StringComparer.OrdinalIgnoreCase)) S.Folders.Add(path);
        S.Save();
        ShowSide("Folder", true);
        Side.ReloadFolders();
    }

    void OpenInNewWindow(bool close)
    {
        var d = Doc!;
        if (d.Path == null || d.Dirty) { Dialog.Tell(this, "Save it first", "Only saved files can go to another window."); return; }
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "-multiInst", d.Path } });
        if (close) CloseMany([d]);
    }

    void RecentItems(ItemsControl menu)
    {
        menu.Items.Add(new Separator());
        int n = 0;
        foreach (var path in S.Recent.Where(r => !AllDocs.Any(d => string.Equals(d.Path, r, StringComparison.OrdinalIgnoreCase))).Take(S.MaxRecent))
            menu.Items.Add(Item($"{++n}: {path}", () => { if (!File.Exists(path)) { S.Recent.Remove(path); S.Save(); } Open(path); }));
    }

    void WindowItems(ItemsControl menu)
    {
        menu.Items.Add(new Separator());
        foreach (var d in AllDocs.Take(30))
        {
            var i = Item(d.Name + (d.Dirty ? " *" : ""), () => Activate(d));
            i.IsChecked = d == Doc;
            menu.Items.Add(i);
        }
    }
}
