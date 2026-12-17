using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Markup;

namespace Calepin;

/// <summary>Search results: one header per file, then its matching lines.</summary>
public sealed class ResultsPanel : DockPanel
{
    public sealed record FileRow(string Title, string Count, Document? Doc, string? Path);

    readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended };
    static MainWindow W => (MainWindow)Application.Current.MainWindow;

    public ResultsPanel()
    {
        var bar = new DockPanel { Margin = new(14, 4, 8, 2), LastChildFill = true };
        Button Icon(string glyph, string name, Action click)
        {
            var b = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Content = glyph, ToolTip = name };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => click();
            SetDock(b, Dock.Right);
            bar.Children.Add(b);
            return b;
        }
        Icon("\uE711", "Close results (F7)", () => W.ShowResults(false));
        Icon("\uE8C8", "Copy lines", CopyLines);
        Icon("\uE74B", "Next result (F4)", () => Step(1));
        Icon("\uE74A", "Previous result (Shift+F4)", () => Step(-1));
        bar.Children.Add(_title);
        SetDock(bar, Dock.Top);
        Children.Add(bar);

        _list.Style = (Style)Application.Current.FindResource("Rows");
        AutomationProperties.SetName(_list, "Search results");
        _list.ItemTemplateSelector = new Selector();
        _list.MouseDoubleClick += (_, _) => Go();
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Go(); e.Handled = true; }
            if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { CopyLines(); e.Handled = true; }
        };
        var menu = new ContextMenu();
        foreach (var (text, action) in new (string, Action)[] { ("Copy lines", CopyLines), ("Copy file paths", CopyPaths), ("Open all files", OpenAll), ("Clear", Clear) })
        {
            var i = new MenuItem { Header = text };
            i.Click += (_, _) => action();
            menu.Items.Add(i);
        }
        _list.ContextMenu = menu;
        Children.Add(_list);
    }

    sealed class Selector : DataTemplateSelector
    {
        static DataTemplate Parse(string body) => (DataTemplate)XamlReader.Parse($"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>{body}</DataTemplate>");
        static readonly DataTemplate File = Parse("<TextBlock TextTrimming='CharacterEllipsis' Margin='0,3,0,0'><Run Text='{Binding Title, Mode=OneWay}' FontWeight='SemiBold'/><Run Text='{Binding Count, Mode=OneWay}' Foreground='{DynamicResource Muted}'/></TextBlock>");
        static readonly DataTemplate Line = Parse("""
            <DockPanel><TextBlock Text='{Binding Number}' Width='64' TextAlignment='Right' Foreground='{DynamicResource Muted}' Margin='0,0,14,0'/>
            <TextBlock FontFamily='Cascadia Mono, Consolas' TextTrimming='CharacterEllipsis'><Run Text='{Binding Before, Mode=OneWay}'/><Run Text='{Binding Match, Mode=OneWay}' Background='{DynamicResource Selection}'/><Run Text='{Binding After, Mode=OneWay}'/></TextBlock></DockPanel>
            """);
        public override DataTemplate SelectTemplate(object item, DependencyObject c) => item is Hit ? Line : File;
    }

    public void Show(string title, List<Hit> hits)
    {
        _title.Text = title;
        var rows = new List<object>(hits.Count + 16);
        // Hits arrive grouped by file.
        for (int i = 0; i < hits.Count;)
        {
            int j = i;
            while (j < hits.Count && hits[j].Doc == hits[i].Doc && hits[j].Path == hits[i].Path) j++;
            rows.Add(new FileRow(hits[i].Path ?? hits[i].Doc!.Name, $"  {j - i:N0}", hits[i].Doc, hits[i].Path));
            rows.AddRange(hits[i..j]);
            i = j;
        }
        _list.ItemsSource = rows;
        if (rows.Count > 0) _list.ScrollIntoView(rows[0]);
    }

    public void Title(string text) => _title.Text = text;
    void Clear() => Show("Search results", []);

    void Go()
    {
        if (_list.SelectedItem is Hit h) W.GoToHit(h);
        else if (_list.SelectedItem is FileRow f) W.GoToHit(new Hit(f.Path, f.Doc, -1, 0, 0, "", 0));
    }

    public void Step(int by)
    {
        for (int i = _list.SelectedIndex + by; i >= 0 && i < _list.Items.Count; i += by)
            if (_list.Items[i] is Hit h) { _list.SelectedIndex = i; _list.ScrollIntoView(h); W.GoToHit(h); return; }
    }

    IEnumerable<object> Picked => _list.SelectedItems.Count > 1 ? _list.SelectedItems.Cast<object>().OrderBy(_list.Items.IndexOf) : _list.Items.Cast<object>();
    void CopyLines() => ClipText.Set(string.Join("\r\n", Picked.OfType<Hit>().Select(h => h.LineText)));
    void CopyPaths() => ClipText.Set(string.Join("\r\n", Picked.OfType<FileRow>().Select(f => f.Title)));
    void OpenAll() { foreach (var f in _list.Items.OfType<FileRow>().Take(100).ToList()) if (f.Path != null) W.Open(f.Path); }
}

/// <summary>Left panel with four pages: folder tree, open documents, characters, clipboard history.</summary>
public sealed class SidePanel : DockPanel
{
    public static readonly (string Id, string Glyph, string Title)[] Pages =
        [("Folder", "\uE8B7", "Folder"), ("Documents", "\uE8A5", "Open documents"), ("Characters", "\uE8C1", "Characters"), ("Clipboard", "\uE77F", "Clipboard history")];

    readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly ContentControl _page = new() { Focusable = false };
    readonly Dictionary<string, RadioButton> _tabs = [];
    readonly Dictionary<string, FrameworkElement> _built = [];
    static MainWindow W => (MainWindow)Application.Current.MainWindow;
    static Settings S => Settings.Current;

    public SidePanel()
    {
        var bar = new DockPanel { Margin = new(14, 6, 4, 4) };
        foreach (var (id, glyph, title) in Pages.Reverse())
        {
            var b = new RadioButton { Style = (Style)Application.Current.FindResource("IconButton"), Content = glyph, ToolTip = title, GroupName = "side" };
            AutomationProperties.SetName(b, title);
            b.Click += (_, _) => W.ShowSide(id);
            SetDock(b, Dock.Right);
            bar.Children.Add(b);
            _tabs[id] = b;
        }
        bar.Children.Add(_title);
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        Children.Add(_page);
    }

    public void Show(string id)
    {
        var page = Pages.First(p => p.Id == id);
        _tabs[id].IsChecked = true;
        _title.Text = page.Title;
        if (!_built.TryGetValue(id, out var content))
            _built[id] = content = id switch { "Documents" => Documents(), "Characters" => Characters(), "Clipboard" => ClipboardPage(), _ => Folders() };
        _page.Content = content;
    }

    static ListBox Rows(string name, string template)
    {
        var l = new ListBox { Style = (Style)Application.Current.FindResource("Rows") };
        AutomationProperties.SetName(l, name);
        l.ItemTemplate = (DataTemplate)XamlReader.Parse($"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>{template}</DataTemplate>");
        return l;
    }

    static void OnPick(ListBox l, Action<object> act)
    {
        l.MouseDoubleClick += (_, _) => { if (l.SelectedItem != null) act(l.SelectedItem); };
        l.KeyDown += (_, e) => { if (e.Key == Key.Enter && l.SelectedItem != null) { act(l.SelectedItem); e.Handled = true; } };
    }

    // ---- Open documents --------------------------------------------------------------------------------------

    FrameworkElement Documents()
    {
        var l = Rows("Open documents", "<DockPanel><Ellipse DockPanel.Dock='Right' Width='7' Height='7' Fill='{DynamicResource Accent}' Visibility='{Binding Dirty, Converter={StaticResource Show}}'/><TextBlock Text='{Binding Name}' ToolTip='{Binding Tip}' TextTrimming='CharacterEllipsis'/></DockPanel>");
        void Fill() => l.ItemsSource = W.AllDocs.ToList();
        foreach (var p in W.PaneList) p.Docs.CollectionChanged += (_, _) => Fill();
        l.SelectionChanged += (_, _) => { if (l.SelectedItem is Document d && l.IsKeyboardFocusWithin) W.Activate(d, focus: false); };
        l.MouseLeftButtonUp += (_, _) => { if (l.SelectedItem is Document d) W.Activate(d); };
        Fill();
        return l;
    }

    // ---- Characters ------------------------------------------------------------------------------------------

    public sealed record CharRow(int Code, string Dec, string Hex, string Shown);
    static readonly string[] Control = "NUL SOH STX ETX EOT ENQ ACK BEL BS TAB LF VT FF CR SO SI DLE DC1 DC2 DC3 DC4 NAK SYN ETB CAN EM SUB ESC FS GS RS US Space".Split(' ');

    FrameworkElement Characters()
    {
        var l = Rows("Characters", "<DockPanel><TextBlock Text='{Binding Dec}' Width='44' Foreground='{DynamicResource Muted}'/><TextBlock Text='{Binding Hex}' Width='52' Foreground='{DynamicResource Muted}'/><TextBlock Text='{Binding Shown}' FontSize='15'/></DockPanel>");
        l.ItemsSource = Enumerable.Range(0, 256).Select(i => new CharRow(i, i.ToString(), i.ToString("X2"), i < 33 ? Control[i] : i == 127 ? "DEL" : i is >= 128 and < 160 ? $"U+{i:X4}" : i == 160 ? "No-break space" : ((char)i).ToString())).ToList();
        OnPick(l, o => W.Insert(((char)((CharRow)o).Code).ToString()));
        l.ToolTip = "Double-click to insert";
        return l;
    }

    // ---- Clipboard -------------------------------------------------------------------------------------------

    readonly ObservableCollection<string> _clips = [];

    /// <summary>Recorded only once the page has been opened, in memory only: passwords pass through the clipboard.</summary>
    FrameworkElement ClipboardPage()
    {
        var l = Rows("Clipboard history", "<TextBlock Text='{Binding}' MaxHeight='54' TextTrimming='CharacterEllipsis' FontFamily='Cascadia Mono, Consolas' FontSize='12'/>");
        l.ItemsSource = _clips;
        OnPick(l, o => W.Insert((string)o));
        l.ToolTip = "Double-click to paste";
        var h = new WindowInteropHelper(W).Handle;
        Native.AddClipboardFormatListener(h);
        HwndSource.FromHwnd(h).AddHook((nint hwnd, int msg, nint w, nint lp, ref bool handled) =>
        {
            if (msg == 0x031D && ClipText.Get() is { Length: > 0 and < 1_000_000 } t) // WM_CLIPBOARDUPDATE
            {
                _clips.Remove(t);
                _clips.Insert(0, t);
                if (_clips.Count > 50) _clips.RemoveAt(50);
            }
            return 0;
        });
        if (ClipText.Get() is { Length: > 0 } first) _clips.Add(first);
        return l;
    }

    // ---- Folder tree -----------------------------------------------------------------------------------------

    TreeView? _tree;

    FrameworkElement Folders()
    {
        var root = new DockPanel();
        var open = new Button { Content = "Open folder...", Margin = new(12, 4, 12, 8), HorizontalAlignment = HorizontalAlignment.Stretch };
        open.Click += (_, _) => W.OpenFolder();
        SetDock(open, Dock.Top);
        _tree = new TreeView { BorderThickness = new(0), Background = Brushes.Transparent };
        AutomationProperties.SetName(_tree, "Folder");
        _tree.MouseDoubleClick += (_, e) => { if (_tree.SelectedItem is TreeViewItem { Tag: string f } && File.Exists(f)) { W.Open(f); e.Handled = true; } };
        _tree.KeyDown += (_, e) => { if (e.Key == Key.Enter && _tree.SelectedItem is TreeViewItem { Tag: string f } && File.Exists(f)) { W.Open(f); e.Handled = true; } };
        root.Children.Add(open);
        root.Children.Add(_tree);
        ReloadFolders();
        return root;
    }

    public void ReloadFolders()
    {
        if (_tree == null) return;
        _tree.Items.Clear();
        foreach (var f in S.Folders) _tree.Items.Add(Node(f, true, true));
        if (_tree.Items.Count == 1) ((TreeViewItem)_tree.Items[0]).IsExpanded = true;
    }

    TreeViewItem Node(string path, bool folder, bool root = false)
    {
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock { Text = folder ? "\uE8B7" : "\uE8A5", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 12, Margin = new(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, folder ? "Accent" : "Muted");
        label.Children.Add(icon);
        label.Children.Add(new TextBlock { Text = Path.GetFileName(path) is { Length: > 0 } n ? n : path });
        var item = new TreeViewItem { Header = label, Tag = path, FontSize = 12.5, ToolTip = root ? path : null };
        AutomationProperties.SetName(item, Path.GetFileName(path));
        if (folder)
        {
            item.Items.Add(new TreeViewItem()); // placeholder: shows the arrow
            // Read again at every expansion, so collapsing and expanding refreshes a folder.
            item.Expanded += (_, e) => { if (e.OriginalSource == item) Load(item, path); };
        }
        item.PreviewMouseRightButtonDown += (_, e) => { item.IsSelected = true; };
        item.ContextMenu = NodeMenu(path, folder, root);
        return item;
    }

    void Load(TreeViewItem item, string path)
    {
        item.Items.Clear();
        try
        {
            foreach (var d in Directory.EnumerateDirectories(path).Order(StringComparer.CurrentCultureIgnoreCase)) item.Items.Add(Node(d, true));
            foreach (var f in Directory.EnumerateFiles(path).Order(StringComparer.CurrentCultureIgnoreCase)) item.Items.Add(Node(f, false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { item.Items.Add(new TreeViewItem { Header = e.Message, IsEnabled = false }); }
    }

    ContextMenu NodeMenu(string path, bool folder, bool root)
    {
        var m = new ContextMenu();
        void Add(string text, Action a) { var i = new MenuItem { Header = text }; i.Click += (_, _) => a(); m.Items.Add(i); }
        if (folder) Add("Find in this folder", () => W.FindBar.SearchFolder(path)); else Add("Open", () => W.Open(path));
        Add("Show in Explorer", () => MainWindow.ShowInExplorer(path));
        Add("Copy path", () => ClipText.Set(path));
        if (root) Add("Remove from panel", () => { S.Folders.Remove(path); S.Save(); ReloadFolders(); });
        return m;
    }
}

/// <summary>Document map: the same text in a tiny font, with the visible part highlighted. Click or drag to scroll.</summary>
public sealed class MapPanel : HwndHost
{
    nint _window, _zone, _brush;
    Editor? _map;
    Editor? _main;
    int _top;

    public static nint ZoneBrush { get; private set; }

    public MapPanel() { HostWindow.Mouse += OnMouse; }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        _window = HostWindow.Create(parent.Handle);
        // Layered child: the zone is translucent over the text without repainting it.
        _zone = Native.CreateWindowEx(0x00080000 | 0x20, "Static", null, 0x40000000 | 0x10000000, 0, 0, 10, 10, _window, 0, Native.GetModuleHandle(null), 0);
        Native.SetLayeredWindowAttributes(_zone, 0, 60, 2);
        return new HandleRef(this, _window);
    }

    protected override void DestroyWindowCore(HandleRef hwnd) { Detach(); Native.DestroyWindow(hwnd.Handle); _window = 0; }

    void Detach() { _map?.Dispose(); _map = null; _main = null; }

    public void Follow(Editor? main)
    {
        if (main == _main || _window == 0) return;
        Detach();
        _main = main;
        if (main == null) return;
        _map = new Editor(main.Doc, main);
        Native.EnableWindow(_map.Hwnd, false); // the mouse goes to the parent window
        Native.SetParent(_map.Hwnd, _window);
        Restyle();
        Native.ShowWindow(_map.Hwnd, 5);
        Fit();
    }

    public void Restyle()
    {
        if (_map == null) return;
        _map.Apply(Settings.Current, true);
        for (int i = 0; i < 4; i++) _map.Send(SCI_SETMARGINWIDTHN, i, 0);
        _map.Send(SCI_SETZOOM, -20);
        _map.Send(SCI_SETEXTRAASCENT, 0);
        _map.Send(SCI_SETEXTRADESCENT, 0);
        _map.Send(SCI_SETVSCROLLBAR, 0);
        _map.Send(SCI_SETHSCROLLBAR, 0);
        _map.Send(SCI_SETCARETSTYLE, CARETSTYLE_INVISIBLE);
        _map.Send(SCI_RESETELEMENTCOLOUR, SC_ELEMENT_CARET_LINE_BACK);
        _map.Send(SCI_SETVIEWWS, SCWS_INVISIBLE);
        _map.Send(SCI_SETVIEWEOL, 0);
        if (_brush != 0) Native.DeleteObject(_brush);
        ZoneBrush = _brush = Native.CreateSolidBrush(Theme.Sci(Theme.Current.Accent));
        Native.InvalidateRect(_zone, 0, true);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); Dispatcher.BeginInvoke(Fit); }

    void Fit()
    {
        if (_map == null || !Native.GetClientRect(_window, out var r)) return;
        Native.MoveWindow(_map.Hwnd, 0, 0, r.Right, r.Bottom, true);
        Sync();
    }

    public void Sync()
    {
        if (_map == null || _main == null || !Native.GetClientRect(_window, out var r)) return;
        var (first, last) = _main.VisibleLines();
        int total = _main.LineCount, rows = _map.Send(SCI_LINESONSCREEN), shown = last - first;
        _top = total <= rows ? 0 : (int)((double)first / Math.Max(1, total - shown) * (total - rows));
        _map.Send(SCI_SETFIRSTVISIBLELINE, _top);
        int h = Math.Max(1, _map.Send(SCI_TEXTHEIGHT));
        Native.SetWindowPos(_zone, 0, 0, (first - _top) * h, r.Right, Math.Max(12, (shown + 1) * h), 0x10); // on top, no activation
        Native.InvalidateRect(_zone, 0, true);
    }

    void OnMouse(nint hwnd, uint msg, nint l)
    {
        if (hwnd != _window || _map == null || _main == null) return;
        if (msg == 0x0202) { Native.ReleaseCapture(); return; }
        if (msg == 0x0201) Native.SetCapture(_window);
        else if (msg != 0x0200 || Native.GetKeyState(1) >= 0) return;
        int y = (short)(l >> 16 & 0xFFFF), line = _top + y / Math.Max(1, _map.Send(SCI_TEXTHEIGHT));
        int target = _main.Send(SCI_VISIBLEFROMDOCLINE, Math.Clamp(line, 0, _main.LineCount - 1)) - _main.Send(SCI_LINESONSCREEN) / 2;
        _main.Send(SCI_SETFIRSTVISIBLELINE, Math.Max(0, target));
    }
}
