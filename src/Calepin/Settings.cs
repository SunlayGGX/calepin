using System.Text.Json;
using System.Text.Json.Serialization;

namespace Calepin;

/// <summary>User preferences. Plain fields: the settings window edits them by name, then raises <see cref="Changed"/>.</summary>
public sealed class Settings
{
    // Appearance
    public string Theme = "System";
    public string FontFamily = "Cascadia Mono";
    public double FontSize = 11;
    public int Zoom, LineSpacing = 2, CaretWidth = 2, CaretBlink = 530;
    public bool HighlightLine = true, LineNumbers = true, BookmarkMargin = true, ChangeMargin = true, StatusBar = true, RedMargin = true, Folding = true;
    public string EdgeColumns = "";

    // View state kept between runs
    public bool WordWrap, ShowSpaces, ShowEol, ShowNonPrinting, ShowControl = true, IndentGuides, WrapSymbols, AlwaysOnTop;
    public bool SideOpen, MapOpen;
    public string SidePage = "Folder";
    public double SideWidth = 260, ResultsHeight = 220;
    public double[]? WindowBounds;
    public bool Maximized;

    // Editing
    public int TabWidth = 4;
    public bool TabsToSpaces, AutoIndent = true, BackspaceUnindents, ScrollPastEnd, VirtualSpace, CopyLineWithoutSelection = true, ClickableLinks = true;
    public int WrapIndent;
    public string ExtraWordChars = "";
    public bool SmartHighlight = true, SmartCase, SmartWholeWord = true, BraceHighlight = true;
    public string DateFormat = "yyyy-MM-dd HH:mm:ss";
    public string SearchEngine = "https://duckduckgo.com/?q={0}";

    // Completion
    public bool AutoComplete = true, CompleteWithEnter = true, CompleteWithTab = true, CompleteIgnoreNumbers = true;
    public int CompleteFrom = 3;
    public string AutoPairs = "";

    // New documents
    public string NewEol = "Windows", NewEncoding = "UTF-8";

    // Files
    public bool RestoreSession = true, KeepUnsaved = true, DetectChanges = true, ReloadSilently, NewInstance, OpenInFileFolder = true;
    public int SnapshotSeconds = 7, MaxRecent = 15, LargeFileMB = 200;
    public string BackupOnSave = "None", BackupFolder = "";
    public List<string> Recent = [];
    public List<string> Folders = [];

    // Search
    public bool MatchCase, WholeWord, DotNewline, WrapAround = true, SearchSubfolders = true, SearchHidden, MarkLines, PurgeMarks = true, FillFind = true;
    public SearchMode SearchMode;
    public List<string> FindHistory = [], ReplaceHistory = [], FilterHistory = [], FolderHistory = [];

    // Print
    public bool PrintLineNumbers, PrintColors;
    public string PrintHeader = "{name}||{date}", PrintFooter = "||{page}";

    // Updates
    public bool AutoUpdate = true;
    public int UpdateDays = 15;
    public DateTime LastUpdateCheck;
    public string SkipVersion = "", UpdateProxy = "";

    public Dictionary<string, string> Shortcuts = [];

    // ---------------------------------------------------------------------------------------------------------

    public static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    };

    /// <summary>%AppData%\Calepin, or CALEPIN_DATA for tests and portable use.</summary>
    public static readonly string Folder = Environment.GetEnvironmentVariable("CALEPIN_DATA") is { Length: > 0 } d
        ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Calepin");

    static string FilePath => Path.Combine(Folder, "settings.json");
    public static Settings Current { get; } = Read<Settings>(FilePath) ?? new();
    public static event Action? Changed;

    public void Apply() { Save(); Changed?.Invoke(); }

    public void Save()
    {
        try { WriteAtomic(FilePath, JsonSerializer.SerializeToUtf8Bytes(this, Json)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // preferences are not worth an error box
    }

    public static void Remember(List<string> history, string value, int max = 20)
    {
        if (value.Length == 0) return;
        history.Remove(value);
        history.Insert(0, value);
        if (history.Count > max) history.RemoveRange(max, history.Count - max);
    }

    public static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the unreadable file: it may be a session that lists unsaved work.
            try { File.Copy(path, path + ".bad", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            return null;
        }
    }

    /// <summary>A crash or power cut leaves either the old file or the new one, never half of it.</summary>
    public static void WriteAtomic(string path, ReadOnlySpan<byte> data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { f.Write(data); f.Flush(true); }
        File.Move(tmp, path, true);
    }
}

public sealed class SessionDoc
{
    public string? Path, Backup, Title, Format, Language;
    public int Eol, Caret, Anchor, FirstLine, Color, View;
    public bool Pinned, ReadOnly, Monitoring, Active, Clone;
    public int[]? Bookmarks;
    public DateTime DiskTime;
}

public sealed class Session
{
    public List<SessionDoc> Docs = [];
    public int ActiveView;
    public bool Stacked;
}
