using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace Calepin;

/// <summary>Base of every secondary window: themed, centred on its owner, Esc closes it.</summary>
public class Dialog : Window
{
    protected readonly StackPanel Body = new() { Margin = new(22, 18, 22, 0) };
    readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(22, 18, 22, 20) };
    readonly DockPanel _root = new();

    public Dialog(Window? owner, string title, double width = 440)
    {
        Title = title;
        Owner = owner is { IsLoaded: true } ? owner : null;
        WindowStartupLocation = Owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        Width = width;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        FontFamily = (FontFamily)FindResource("Ui");
        FontSize = 13;
        SetResourceReference(BackgroundProperty, "Raised");
        SetResourceReference(ForegroundProperty, "Text");
        DockPanel.SetDock(_buttons, Dock.Bottom);
        _root.Children.Add(_buttons);
        _root.Children.Add(Body);
        Content = _root;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        SourceInitialized += (_, _) => Theme.TitleBar(new WindowInteropHelper(this).Handle);
    }

    /// <summary>Replaces the stacked body with one element that fills the window.</summary>
    protected void Fill(FrameworkElement content, double height)
    {
        _root.Children.Remove(Body);
        _root.Children.Add(content);
        SizeToContent = SizeToContent.Manual;
        Height = height;
        ResizeMode = ResizeMode.CanResize;
    }

    public Button Button(string text, Action click, bool main = false)
    {
        var b = new Button { Content = text, MinWidth = 92, Margin = new(8, 0, 0, 0), Padding = new(14, 6, 14, 6), IsDefault = main };
        if (main) { b.SetResourceReference(BackgroundProperty, "Accent"); b.SetResourceReference(ForegroundProperty, "OnAccent"); }
        b.Click += (_, _) => click();
        _buttons.Children.Add(b);
        return b;
    }

    public TextBlock Text(string text, bool muted = false, double top = 0)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new(0, top, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, muted ? "Muted" : "Text");
        Body.Children.Add(t);
        return t;
    }

    protected TextBox Input(string label, string value, double top = 8)
    {
        Text(label, true, top);
        var box = new TextBox { Text = value };
        AutomationProperties.SetName(box, label);
        Body.Children.Add(box);
        return box;
    }

    protected T Add<T>(T e, double top = 8) where T : FrameworkElement { e.Margin = new(0, top, 0, 0); Body.Children.Add(e); return e; }

    protected static void FocusFirst(Window w, Control c) => w.Loaded += (_, _) => { c.Focus(); (c as TextBox)?.SelectAll(); };

    // ---- One-liners ------------------------------------------------------------------------------------------

    /// <summary>Returns the index of the chosen button, or -1 for Esc and the close box.</summary>
    public static int Ask(Window? owner, string title, string text, params string[] buttons)
    {
        int result = -1;
        var d = new Dialog(owner, title, buttons.Length > 3 ? 600 : 440);
        d.Text(text);
        for (int i = 0; i < buttons.Length; i++) { int n = i; d.Button(buttons[i], () => { result = n; d.Close(); }, i == 0); }
        d.ShowDialog();
        return result;
    }

    public static void Tell(Window? owner, string title, string text) => Ask(owner, title, text, "OK");

    public static string? Prompt(Window? owner, string title, string label, string value, string ok = "OK", Func<string, string?>? check = null)
    {
        string? result = null;
        var d = new Dialog(owner, title, 400);
        var box = d.Input(label, value, 0);
        var error = d.Text("", false, 6);
        error.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        d.Button(ok, () =>
        {
            if (check?.Invoke(box.Text) is { } problem) { error.Text = problem; return; }
            result = box.Text;
            d.Close();
        }, true);
        d.Button("Cancel", d.Close);
        FocusFirst(d, box);
        d.ShowDialog();
        return result;
    }
}

public sealed class GoToDialog : Dialog
{
    public int Target = -1;
    public GoToDialog(Window owner, Editor e) : base(owner, "Go to", 380)
    {
        var line = new RadioButton { Content = $"Line (1 to {e.LineCount:N0})", IsChecked = true };
        var offset = new RadioButton { Content = $"Character position (0 to {e.ToIndex(e.Length):N0})" };
        Add(line, 0);
        Add(offset, 4);
        var box = Input("Number, or line:column", (e.CaretLine + 1).ToString(CultureInfo.CurrentCulture), 12);
        Button("Go", () =>
        {
            var parts = box.Text.Split(':', ',');
            if (!int.TryParse(parts[0], NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out int n)) { box.Focus(); return; }
            if (offset.IsChecked == true) Target = e.ToByte(Math.Clamp(n, 0, e.Text.Length));
            else
            {
                int l = Math.Clamp(n, 1, e.LineCount) - 1;
                Target = parts.Length > 1 && int.TryParse(parts[1], out int c) ? e.Send(SCI_FINDCOLUMN, l, Math.Max(0, c - 1)) : e.LineStart(l);
            }
            Close();
        }, true);
        Button("Cancel", Close);
        FocusFirst(this, box);
    }
}

/// <summary>Inserts a text or a number series on every line of a column.</summary>
public sealed class ColumnDialog : Dialog
{
    public Func<int, List<string>>? Result;
    public ColumnDialog(Window owner) : base(owner, "Column editor", 420)
    {
        var useText = new RadioButton { Content = "Text to insert", IsChecked = true };
        Add(useText, 0);
        var text = new TextBox();
        AutomationProperties.SetName(text, "Text to insert");
        Add(text, 6);
        var useNumber = new RadioButton { Content = "Number to insert" };
        Add(useNumber, 14);
        var grid = new UniformGrid { Columns = 3 };
        TextBox Box(string label, string v)
        {
            var p = new StackPanel { Margin = new(0, 0, 8, 0) };
            var t = new TextBlock { Text = label, Margin = new(0, 0, 0, 4) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var b = new TextBox { Text = v };
            AutomationProperties.SetName(b, label);
            b.GotKeyboardFocus += (_, _) => useNumber.IsChecked = true;
            p.Children.Add(t); p.Children.Add(b); grid.Children.Add(p);
            return b;
        }
        var first = Box("Initial", "1");
        var step = Box("Increase by", "1");
        var repeat = Box("Repeat", "1");
        Add(grid, 8);
        var format = new ComboBox { ItemsSource = new[] { "Decimal", "Hexadecimal", "HEXADECIMAL", "Octal", "Binary" }, SelectedIndex = 0 };
        var pad = new ComboBox { ItemsSource = new[] { "No leading characters", "Leading zeros", "Leading spaces" }, SelectedIndex = 0 };
        AutomationProperties.SetName(format, "Format");
        AutomationProperties.SetName(pad, "Leading");
        var row = new UniformGrid { Columns = 2 };
        format.Margin = new(0, 0, 8, 0);
        pad.Margin = new(0, 0, 8, 0);
        row.Children.Add(format);
        row.Children.Add(pad);
        Add(row, 10);
        format.DropDownOpened += (_, _) => useNumber.IsChecked = true;
        Text("Applies to the column selection, or from the caret down to the last line.", true, 12);
        Button("Insert", () =>
        {
            if (useText.IsChecked == true) { var s = text.Text; Result = n => [.. Enumerable.Repeat(s, n)]; Close(); return; }
            if (!long.TryParse(first.Text, out long f)) { first.Focus(); return; }
            if (!long.TryParse(step.Text, out long by)) { step.Focus(); return; }
            if (!int.TryParse(repeat.Text, out int r) || r < 1) { repeat.Focus(); return; }
            int radix = format.SelectedIndex switch { 1 or 2 => 16, 3 => 8, 4 => 2, _ => 10 };
            char p = pad.SelectedIndex switch { 1 => '0', 2 => ' ', _ => '\0' };
            bool upper = format.SelectedIndex == 2;
            Result = n => TextOps.Numbers(f, by, r, n, radix, p, upper);
            Close();
        }, true);
        Button("Cancel", Close);
        FocusFirst(this, text);
    }
}

public sealed class CharRangeDialog : Dialog
{
    public (int From, int To)? Range;
    public CharRangeDialog(Window owner) : base(owner, "Find characters in range", 380)
    {
        var non = new RadioButton { Content = "Non-ASCII characters (128 and up)", IsChecked = true };
        var ascii = new RadioButton { Content = "ASCII characters (0 to 127)" };
        var custom = new RadioButton { Content = "Custom range of character codes" };
        Add(non, 0); Add(ascii, 4); Add(custom, 4);
        var from = Input("From", "0");
        var to = Input("To", "255");
        from.GotKeyboardFocus += (_, _) => custom.IsChecked = true;
        to.GotKeyboardFocus += (_, _) => custom.IsChecked = true;
        Button("Find", () =>
        {
            if (custom.IsChecked == true)
            {
                if (!int.TryParse(from.Text, out int a) || a is < 0 or > 0xFFFF) { from.Focus(); return; }
                if (!int.TryParse(to.Text, out int b) || b < a || b > 0xFFFF) { to.Focus(); return; }
                Range = (a, b);
            }
            else Range = non.IsChecked == true ? (128, 0xFFFF) : (0, 127);
            Close();
        }, true);
        Button("Cancel", Close);
    }
}

public sealed class HashDialog : Dialog
{
    public static readonly string[] Names = ["MD5", "SHA-1", "SHA-256", "SHA-512"];
    public static string Hash(string name, ReadOnlySpan<byte> data) => Convert.ToHexStringLower(name switch
    {
        "MD5" => MD5.HashData(data), "SHA-1" => SHA1.HashData(data), "SHA-512" => SHA512.HashData(data), _ => SHA256.HashData(data),
    });

    static async Task<string> HashFile(string name, string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexStringLower(name switch
        {
            "MD5" => await MD5.HashDataAsync(f), "SHA-1" => await SHA1.HashDataAsync(f), "SHA-512" => await SHA512.HashDataAsync(f), _ => await SHA256.HashDataAsync(f),
        });
    }

    public HashDialog(Window owner, string text) : base(owner, "Checksums", 640)
    {
        var kind = new ComboBox { ItemsSource = Names, SelectedIndex = 2, Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(kind, "Algorithm");
        Add(kind, 0);
        Text("Text (hashed as UTF-8)", true, 12);
        var input = Add(new TextBox { Text = text, AcceptsReturn = true, Height = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 0);
        AutomationProperties.SetName(input, "Text to hash");
        var each = Add(new CheckBox { Content = "Treat each line as a separate text" });
        Text("Result", true, 12);
        var output = Add(new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new("Cascadia Mono, Consolas") }, 0);
        AutomationProperties.SetName(output, "Result");
        string[]? files = null;
        async void Update()
        {
            var name = (string)kind.SelectedItem;
            if (files == null)
            {
                string One(string s) => Hash(name, Encoding.UTF8.GetBytes(s));
                output.Text = each.IsChecked == true ? string.Join("\r\n", TextOps.Lines(input.Text).Select(l => l == "" ? "" : One(l))) : input.Text == "" ? "" : One(input.Text);
                return;
            }
            output.Text = "Reading...";
            var sb = new StringBuilder();
            foreach (var f in files)
            {
                try { sb.AppendLine($"{await HashFile(name, f)}  {Path.GetFileName(f)}"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { sb.AppendLine($"{Path.GetFileName(f)}: {e.Message}"); }
            }
            output.Text = sb.ToString();
        }
        kind.SelectionChanged += (_, _) => Update();
        each.Click += (_, _) => Update();
        input.TextChanged += (_, _) => { files = null; Update(); };
        Button("Hash files...", () =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Files to hash" };
            if (d.ShowDialog(this) == true) { files = d.FileNames; Update(); }
        });
        Button("Copy result", () => ClipText.Set(output.Text));
        Button("Close", Close, true);
        FocusFirst(this, input);
        Update();
    }
}

/// <summary>Window > Windows: every open document, sortable, with bulk actions.</summary>
public sealed class DocumentsDialog : Dialog
{
    public sealed record Row(Document Doc, string Name, string Folder, string Type, long Size);
    public DocumentsDialog(MainWindow owner, List<Document> docs) : base(owner, "Open documents", 760)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Extended, HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.None, Margin = new(16, 14, 16, 0),
            ItemsSource = docs.Select(d => new Row(d, d.Name + (d.Dirty ? " *" : ""), Path.GetDirectoryName(d.Path) ?? "", Path.GetExtension(d.Path ?? "").TrimStart('.'), d.Loaded ? d.Editor.Length : d.DiskSize)).ToList(),
        };
        foreach (var (h, p, w) in new[] { ("Name", "Name", 2.0), ("Folder", "Folder", 4), ("Type", "Type", 1), ("Size", "Size", 1) })
            grid.Columns.Add(new DataGridTextColumn { Header = h, Binding = new System.Windows.Data.Binding(p) { StringFormat = p == "Size" ? "N0" : null }, Width = new(w, DataGridLengthUnitType.Star) });
        Fill(grid, 440);
        List<Document> Picked() => [.. grid.SelectedItems.Cast<Row>().Select(r => r.Doc)];
        void Go() { if (Picked() is [var d, ..]) { owner.Activate(d); Close(); } }
        grid.MouseDoubleClick += (_, _) => Go();
        Button("Activate", Go, true);
        Button("Save", () => { foreach (var d in Picked()) owner.Save(d); });
        Button("Copy names", () => ClipText.Set(string.Join("\r\n", Picked().Select(d => d.Name))));
        Button("Copy paths", () => ClipText.Set(string.Join("\r\n", Picked().Select(d => d.Path ?? d.Name))));
        Button("Close documents", () => { if (owner.CloseMany(Picked())) Close(); });
    }
}

public static class About
{
    public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
    public const string Repo = "https://github.com/SunlayGGX/calepin", Site = "https://sunlayggx.github.io/calepin/";

    public static void Show(Window owner)
    {
        var d = new Dialog(owner, "About Calepin", 420);
        d.Text("Calepin " + Version).FontSize = 22;
        d.Text("A text editor for text. Everything Notepad++ does to plain text, without the programming tools.");
        d.Text("Built on Scintilla by Neil Hodgson, the same editing engine as Notepad++. Calepin is an independent project, not affiliated with Notepad++. MIT License.", true, 6);
        d.Button("Close", d.Close, true);
        d.Button("Copy debug info", () => ClipText.Set($"Calepin {Version}\r\n{Environment.OSVersion} {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}\r\n.NET {Environment.Version}\r\nPath: {Environment.ProcessPath}\r\nData: {Settings.Folder}\r\nANSI code page: {TextFormat.Ansi.Encoding.CodePage}"));
        d.Button("Website", () => Open(Site));
        d.ShowDialog();
    }

    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { Dialog.Tell(Application.Current.MainWindow, "Could not open it", e.Message); }
    }
}

public static class ClipText
{
    /// <summary>Another program can hold the clipboard for a moment: WPF retries, then this gives up quietly.</summary>
    public static void Set(string text)
    {
        if (text.Length == 0) return;
        try { Clipboard.SetDataObject(text, true); } catch (System.Runtime.InteropServices.COMException) { }
    }

    public static string Get()
    {
        try { return Clipboard.GetText(); } catch (System.Runtime.InteropServices.COMException) { return ""; }
    }
}
