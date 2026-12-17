using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using static Calepin.Native;

namespace Calepin;

/// <summary>The window itself: panes, menus, keys, status bar. Files, editing, searching and views are in the sibling files.</summary>
public partial class MainWindow : Window
{
    public readonly Pane[] PaneList = [new(0), new(1)];
    readonly bool _primary;
    readonly Args _args;
    int _activePane;
    nint _hwnd;

    static Settings S => Settings.Current;
    public Pane P => PaneList[_activePane];
    public Document? Doc => P.Active;
    /// <summary>The editor in use. Commands only run when there is one: the window always keeps at least one document.</summary>
    public Editor E => Doc?.Editors[_activePane] ?? throw new InvalidOperationException("No active editor");
    public IEnumerable<Document> AllDocs => PaneList.SelectMany(p => p.Docs).Distinct();

    /// <param name="primary">This instance owns the session: it restores it, saves it and keeps the unsaved text.</param>
    public MainWindow(bool primary, Args args)
    {
        _primary = primary && !args.NoSession;
        _args = args;
        InitializeComponent();
        Application.Current.MainWindow = this;
        Topmost = S.AlwaysOnTop || args.OnTop;
        RestoreBounds_();

        foreach (var p in PaneList)
        {
            Panes.Children.Add(p);
            p.ActiveChanged += OnActiveChanged;
            p.NewRequested += x => { _activePane = x.Index; NewDocument(); };
            p.CloseRequested += (x, d) => CloseTab(x, d);
            p.MenuRequested += (x, d) => { SetActivePane(x); TabMenu(); };
            p.DraggedOut += (x, d, at) => { if (x.Docs.Count > 1 || IsSplit) MoveToOtherView(d, x); };
        }
        LayoutPanes();

        BuildCommands();
        BuildMenus();
        BuildQuickBar();
        BuildStatus();
        HostWindow.ContextMenu += e => { FocusDocEditor(e); EditorMenu(); };
        Editor.FilesDropped = files => Dispatcher.BeginInvoke(() => { Activate(); OpenMany(files); });
        EditorHost.FocusReturned = FocusEditor;
        AllowDrop = true;
        DragOver += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) OpenMany(f); };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd).AddHook(WindowHook);
            Theme.TitleBar(_hwnd);
            int round = 2;
            DwmSetWindowAttribute(_hwnd, 33, ref round, 4);
            SetWindowPos(_hwnd, 0, 0, 0, 0, 0, 0x37); // frame changed: ask for the client area again
        };
        StateChanged += (_, _) => FitMaximized();
        Settings.Changed += ApplySettings;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsTheme;
        ComponentDispatcher.ThreadFilterMessage += OnKeyMessage;
        Closing += OnClosingWindow;
        Closed += (_, _) =>
        {
            ComponentDispatcher.ThreadFilterMessage -= OnKeyMessage;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnWindowsTheme;
        };
        Application.Current.SessionEnding += (_, e) => OnWindowsShutdown(e);
        Activated += (_, _) => { if (IsLoaded) _ = CheckDisk(); };
        Loaded += (_, _) => Start();
    }

    void Start()
    {
        ApplyViewState();
        if (_primary && S.RestoreSession) RestoreSession();
        OpenFromOutside(_args, false);
        if (!AllDocs.Any()) NewDocument();
        FocusEditor();
        StartTimers();
        if (S.AutoUpdate && DateTime.UtcNow - S.LastUpdateCheck > TimeSpan.FromDays(S.UpdateDays)) _ = CheckForUpdate(quiet: true);
    }

    /// <summary>Files from the command line, from Explorer or from a second start of Calepin.</summary>
    public void OpenFromOutside(Args a, bool bringToFront = true)
    {
        if (bringToFront)
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            SetForegroundWindow(_hwnd);
        }
        if (a.Session != null) LoadSessionFile(a.Session);
        if (a.OnTop) Topmost = true;
        foreach (var f in a.Files)
        {
            if (Directory.Exists(f) && a.OpenFolders) { AddFolder(f); continue; }
            if (!(Directory.Exists(f) ? OpenMany([f]) : Open(f, offerCreate: true)) || Doc == null) continue;
            if (a.ReadOnly) { Doc.UserReadOnly = true; Doc.ApplyReadOnly(); }
            if (a.Monitor) SetMonitoring(Doc, true);
            if (a.Line > 0 || a.Column > 0)
                E.GoTo(E.Send(SCI_FINDCOLUMN, Math.Clamp(a.Line > 0 ? a.Line - 1 : 0, 0, E.LineCount - 1), Math.Max(0, a.Column - 1)));
            else if (a.Position >= 0) E.GoTo(E.ToByte(Math.Min(a.Position, E.Text.Length)));
        }
    }

    // ---- Panes -----------------------------------------------------------------------------------------------

    public bool IsSplit => PaneList[1].Docs.Count > 0;
    GridSplitter? _splitter;
    bool _stacked;

    void LayoutPanes()
    {
        Panes.ColumnDefinitions.Clear();
        Panes.RowDefinitions.Clear();
        if (_splitter != null) Panes.Children.Remove(_splitter);
        PaneList[1].Visibility = IsSplit ? Visibility.Visible : Visibility.Collapsed;
        if (!IsSplit) return;
        _splitter = new GridSplitter { Background = Brushes.Transparent, Focusable = false, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        Panes.Children.Add(_splitter);
        if (_stacked)
        {
            foreach (var h in new GridLength[] { new(1, GridUnitType.Star), new(5), new(1, GridUnitType.Star) }) Panes.RowDefinitions.Add(new() { Height = h });
            _splitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            _splitter.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetRow(_splitter, 1); Grid.SetColumn(_splitter, 0);
            Grid.SetRow(PaneList[1], 2); Grid.SetColumn(PaneList[1], 0);
        }
        else
        {
            foreach (var w in new GridLength[] { new(1, GridUnitType.Star), new(5), new(1, GridUnitType.Star) }) Panes.ColumnDefinitions.Add(new() { Width = w });
            _splitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(_splitter, 1); Grid.SetRow(_splitter, 0);
            Grid.SetColumn(PaneList[1], 2); Grid.SetRow(PaneList[1], 0);
        }
    }

    readonly List<(Pane Pane, Document Doc)> _recentTabs = []; // most recent first, for Ctrl+Tab

    void OnActiveChanged(Pane p)
    {
        if (p.Active is not { } d) { p.Host.Show(null); return; }
        if (!EnsureLoaded(d, p.Index)) return;
        p.Host.Show(d.Editors[p.Index]);
        _activePane = p.Index;
        _recentTabs.RemoveAll(x => x == (p, d));
        if (!_switching) _recentTabs.Insert(0, (p, d));
        ActiveEditorChanged();
    }

    void SetActivePane(Pane p)
    {
        if (_activePane == p.Index || p.Active == null) return;
        _activePane = p.Index;
        _recentTabs.RemoveAll(x => x == (p, p.Active));
        _recentTabs.Insert(0, (p, p.Active));
        ActiveEditorChanged();
    }

    void ActiveEditorChanged()
    {
        if (Doc == null || Doc.Editors[_activePane] == null) return;
        if (E.Send(SCI_GETZOOM) != S.Zoom) E.Send(SCI_SETZOOM, S.Zoom);
        Title = $"{Doc.Path ?? Doc.Name} - Calepin";
        UpdateStatus();
        UpdateHighlights(E);
        if (Map.IsVisible) { Map.Follow(E); Map.Sync(); }
        if (FindBar.IsVisible) FindBar.Retry();
    }

    /// <summary>Shows a document, in the pane where it already is.</summary>
    public void Activate(Document d, bool focus = true)
    {
        var p = P.Docs.Contains(d) ? P : PaneList.First(x => x.Docs.Contains(d));
        p.Active = d;
        SetActivePane(p);
        if (focus) FocusEditor();
    }

    void FocusDocEditor(Editor e) { foreach (var p in PaneList) if (p.Host.Active == e) SetActivePane(p); }

    public void FocusEditor() => P.Host.FocusEditor();

    // ---- Editor notifications --------------------------------------------------------------------------------

    void OnNotified(Editor e, SCNotification n)
    {
        switch ((int)n.code)
        {
            case SCN_MODIFIED: e.Doc.TextVersion++; break;
            case SCN_SAVEPOINTREACHED: e.Doc.Dirty = _formatDirty.Contains(e.Doc); break;
            case SCN_SAVEPOINTLEFT: e.Doc.Dirty = true; break;
            case SCN_UPDATEUI: OnUpdateUi(e, n.updated); break;
            case SCN_CHARADDED: OnCharAdded(e, n.ch); break;
            case SCN_MARGINCLICK: OnMarginClick(e, (int)n.position); break;
            case SCN_DOUBLECLICK: OnDoubleClick(e, (int)n.position); break;
            case SCN_FOCUSIN: FocusDocEditor(e); break;
            case SCN_ZOOM:
                S.Zoom = e.Send(SCI_GETZOOM);
                e.UpdateNumberMargin(S.LineNumbers, true);
                UpdateStatus();
                break;
            case SCN_AUTOCSELECTION: OnCompletionPicked(e, n); break;
        }
    }

    void OnUpdateUi(Editor e, int updated)
    {
        if (e.Doc.Editors[0] != e && e.Doc.Editors[1] != e) return;
        e.UpdateNumberMargin(S.LineNumbers);
        MatchBraces(e);
        UpdateHighlights(e);
        if ((updated & (SC_UPDATE_V_SCROLL | SC_UPDATE_H_SCROLL)) != 0) SyncScroll(e);
        if (Doc?.Editors[_activePane] != e) return;
        UpdateStatus();
        if (Map.IsVisible) Map.Sync();
    }

    // ---- Keys ------------------------------------------------------------------------------------------------

    readonly Dictionary<(Key, ModifierKeys), Command> _keys = [];

    bool _altAlone, _altUsed;

    /// <summary>
    /// Sees every key before WPF. Shortcuts run here; the rest of what is typed in an editor goes straight to Scintilla,
    /// because WPF would otherwise use Tab and the arrows to move the focus out of it.
    /// </summary>
    void OnKeyMessage(ref MSG m, ref bool handled)
    {
        if (handled || m.message is not (>= 0x0100 and <= 0x0109) || !IsActive || _switching) return;
        bool inEditor = Editor.FromHwnd(m.hwnd) != null, down = m.message is 0x0100 or 0x0104;
        int vk = (int)m.wParam;
        bool ctrl = GetKeyState(0x11) < 0, shift = GetKeyState(0x10) < 0, alt = GetKeyState(0x12) < 0;

        if (down && vk != 0x12)
        {
            _altAlone = false;
            var mods = (ctrl ? ModifierKeys.Control : 0) | (shift ? ModifierKeys.Shift : 0) | (alt ? ModifierKeys.Alt : 0);
            // AltGr is Ctrl+RightAlt: on many keyboards it types characters, so it never triggers a shortcut.
            bool altGr = ctrl && GetKeyState(0xA5) < 0;
            var key = KeyInterop.KeyFromVirtualKey(vk);
            if (!altGr && _keys.TryGetValue((key, mods), out var c) && (inEditor || !c.EditorOnly))
            {
                handled = true;
                _altUsed |= alt;
                Run(c);
                return;
            }
            if (inEditor && key == Key.Escape && OnEscape()) { handled = true; return; }
        }
        // A shortcut with Alt must not also open the menu when Alt goes up.
        if (!down && vk == 0x12 && m.message is 0x0101 or 0x0105 && _altUsed) { _altUsed = false; handled = true; return; }
        if (!inEditor) return;

        if (m.message is >= 0x0104 and <= 0x0107 || vk == 0x12)
        {
            if (vk is >= 0x21 and <= 0x28) _altUsed = down || _altUsed; // Alt+Shift+arrows: column selection, for Scintilla
            else if (vk is 0x20 or 0x73) return; // Alt+Space and Alt+F4 belong to Windows
            else
            {
                handled = true;
                if (vk == 0x12 && down) _altAlone = true;
                else if (vk == 0x12 && m.message is 0x0101 or 0x0105) { if (_altAlone) FocusMenu(null); _altAlone = false; }
                else if (down && vk == 0x79) FocusMenu(null); // F10
                else if (down && vk is >= 'A' and <= 'Z') FocusMenu((char)vk);
                return;
            }
        }
        // Ctrl+letter without a shortcut would insert a control character.
        if (m.message == 0x0102 && vk is < 32 or 127 && ctrl && !alt) { handled = true; return; }
        TranslateMessage(ref m);
        DispatchMessage(ref m);
        handled = true;
    }

    void FocusMenu(char? access)
    {
        var top = MenuBar.Items.Cast<MenuItem>().FirstOrDefault(i => access == null || ((string)i.Header).Contains("_" + access, StringComparison.OrdinalIgnoreCase));
        if (top == null) return;
        top.Focus();
        if (access != null) top.IsSubmenuOpen = true;
    }
    bool OnEscape()
    {
        if (E.Send(SCI_AUTOCACTIVE) != 0 || E.Send(SCI_CALLTIPACTIVE) != 0) return false;
        if (_fullScreen || _distractionFree || _postIt) { LeaveSpecialModes(); return true; }
        if (FindBar.IsVisible) { FindBar.Close(); return true; }
        return false;
    }

    public void Run(Command c)
    {
        if (c.Enabled?.Invoke() == false || Doc == null) return;
        c.Run();
        UpdateQuickBar();
    }

    // ---- Menus -----------------------------------------------------------------------------------------------

    void BuildMenus()
    {
        ReadableShortcuts(MenuBar);
        foreach (var name in new[] { "_File", "_Edit", "_Search", "_View", "En_coding", "_Language", "_Tools", "_Window", "_Help" })
        {
            var top = new MenuItem { Header = name, Padding = new(-2, -8, -2, -8) }; // the Fluent template adds 14 around it
            top.Items.Add(new MenuItem()); // filled at first opening: 250 items would slow the start
            var key = name.Replace("_", "");
            top.SubmenuOpened += (_, e) => { if (e.OriginalSource == top) Fill(top, key); };
            MenuBar.Items.Add(top);
        }
        // Back to the text once a menu closes without opening something else.
        MenuBar.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() => { if (Keyboard.FocusedElement is null or MainWindow) FocusEditor(); }, DispatcherPriority.Input);
    }

    /// <summary>Fluent draws the shortcuts of menus in the color of disabled text, too faint to read.</summary>
    static void ReadableShortcuts(FrameworkElement menu) => menu.Resources["TextFillColorDisabledBrush"] = Application.Current.Resources["Muted"];

    void Fill(ItemsControl menu, string path)
    {
        menu.Items.Clear();
        var depth = path + "/";
        var made = new HashSet<string>();
        foreach (var c in _commands)
        {
            if (c.Menu == path)
            {
                if (c.Title == "-") { if (menu.Items.Count > 0 && menu.Items[^1] is not Separator) menu.Items.Add(new Separator()); }
                else menu.Items.Add(Item(c));
            }
            else if (c.Menu.StartsWith(depth, StringComparison.Ordinal))
            {
                var name = c.Menu[depth.Length..].Split('/')[0];
                if (!made.Add(name)) continue;
                var sub = new MenuItem { Header = name };
                Fill(sub, depth + name);
                menu.Items.Add(sub);
            }
        }
        if (path == "File/Recent files") RecentItems(menu);
        if (path == "Window") WindowItems(menu);
    }

    MenuItem Item(Command c)
    {
        var i = new MenuItem { Header = c.Title, InputGestureText = KeyText(c), IsChecked = c.Checked?.Invoke() == true, IsEnabled = c.Enabled?.Invoke() != false };
        i.Click += (_, _) => { Dispatcher.BeginInvoke(() => Run(c), DispatcherPriority.Input); };
        return i;
    }

    static MenuItem Item(string header, Action run)
    {
        var i = new MenuItem { Header = header.Replace("_", "__") };
        i.Click += (_, _) => run();
        return i;
    }

    void Popup(params string[] ids)
    {
        var m = new ContextMenu { Placement = PlacementMode.MousePoint, PlacementTarget = this };
        ReadableShortcuts(m);
        foreach (var id in ids)
        {
            if (id == "-") m.Items.Add(new Separator());
            else if (id.EndsWith('/'))
            {
                var sub = new MenuItem { Header = id.TrimEnd('/').Split('/')[^1] };
                Fill(sub, id.TrimEnd('/'));
                m.Items.Add(sub);
            }
            else m.Items.Add(Item(Find(id)));
        }
        m.Closed += (_, _) => Dispatcher.BeginInvoke(() => { if (IsActive && Keyboard.FocusedElement is null or MainWindow) FocusEditor(); }, DispatcherPriority.Input);
        m.IsOpen = true;
    }

    void EditorMenu() => Popup("Edit/Cut", "Edit/Copy", "Edit/Paste", "Edit/Delete", "Edit/Select all", "-", "Edit/Convert case/", "Edit/Line operations/", "Edit/Blank operations/", "Edit/On selection/", "-",
        "Search/Style all occurrences/", "Search/Style one occurrence/", "Search/Clear style/", "-", "Search/Bookmarks/Toggle bookmark", "View/Hide lines", "Edit/Copy link");

    void TabMenu() => Popup("File/Close", "File/Close multiple/", "Window/Pin tab", "-", "File/Save", "File/Save as...", "File/Rename...", "File/Move to Recycle Bin", "File/Reload from disk", "-",
        "File/Open containing folder/", "Edit/Copy to clipboard/", "Edit/Read-only/", "-", "View/Move or clone document/", "Window/Tab color/");

    // ---- Quick bar -------------------------------------------------------------------------------------------

    readonly List<(ToggleButton Button, Command Command)> _quick = [];

    void BuildQuickBar()
    {
        foreach (var (glyph, id) in new[] { ("\uE721", "Search/Find..."), ("\uE751", "View/Word wrap"), ("\uE890", "View/Show symbols/All characters"), ("\uE8B7", "View/Side panel"), ("\uE81E", "View/Document map"), ("\uE713", "Tools/Preferences...") })
        {
            var c = Find(id);
            var b = new ToggleButton { Style = (Style)FindResource("IconButton"), Content = glyph, Focusable = false, ToolTip = Plain(c.Title) + (KeyText(c) is { Length: > 0 } k ? $" ({k})" : "") };
            AutomationProperties.SetName(b, Plain(c.Title));
            b.Click += (_, _) => Run(c);
            QuickBar.Children.Add(b);
            _quick.Add((b, c));
        }
    }

    void UpdateQuickBar() { foreach (var (b, c) in _quick) b.IsChecked = c.Checked?.Invoke() == true; }

    // ---- Status bar ------------------------------------------------------------------------------------------

    Button _cellLanguage = null!, _cellPos = null!, _cellEol = null!, _cellFormat = null!, _cellMode = null!, _cellZoom = null!, _cellUpdate = null!;

    void BuildStatus()
    {
        Button Cell(string name, Action click)
        {
            var b = new Button { Style = (Style)FindResource("TextToggle"), Height = 22, Focusable = false, ToolTip = name };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => click();
            StatusCells.Children.Add(b);
            return b;
        }
        _cellUpdate = Cell("Install the new version", () => _ = CheckForUpdate(quiet: false));
        _cellUpdate.Visibility = Visibility.Collapsed;
        _cellUpdate.SetResourceReference(ForegroundProperty, "Accent");
        _cellLanguage = Cell("Language", () => Popup(["Language/Normal text", "-", .. Languages.All.Select(l => $"Language/{char.ToUpperInvariant(l.Name[0])}/").Distinct()]));
        _cellPos = Cell("Go to line", () => Run(Find("Search/Go to...")));
        _cellEol = Cell("Line endings", () => Popup("Edit/Line endings/Windows (CR LF)", "Edit/Line endings/Unix (LF)", "Edit/Line endings/Macintosh (CR)"));
        _cellFormat = Cell("Encoding", () => Popup("Encoding/Reopen as/", "Encoding/Convert to/"));
        _cellMode = Cell("Insert or overwrite (Insert key)", () => { E.Send(SCI_EDITTOGGLEOVERTYPE); UpdateStatus(); });
        _cellZoom = Cell("Reset zoom", () => Run(Find("View/Zoom/Restore default zoom")));
    }

    void UpdateStatus()
    {
        if (Doc == null || Doc.Editors[_activePane] == null || !Status.IsVisible) return;
        var e = E;
        int pos = e.Caret, line = e.LineOf(pos), n = e.Send(SCI_GETSELECTIONS);
        string sel = "";
        if (n > 1 && !e.IsRectangular) sel = $"   {n:N0} carets";
        else if (e.HasSelection)
        {
            int chars = e.Selections().Sum(s => e.Send(SCI_COUNTCHARACTERS, s.Start, s.End));
            int lines = e.LineOf(e.SelEnd) - e.LineOf(e.SelStart) + 1;
            sel = $"   {chars:N0} selected" + (lines > 1 ? $", {lines:N0} lines" : "");
        }
        _cellPos.Content = $"Ln {line + 1:N0}, Col {e.Send(SCI_GETCOLUMN, pos) + 1:N0}{sel}";
        _cellEol.Content = e.Send(SCI_GETEOLMODE) switch { SC_EOL_CRLF => "Windows (CR LF)", SC_EOL_CR => "Macintosh (CR)", _ => "Unix (LF)" };
        _cellFormat.Content = Doc.Format.Name;
        _cellLanguage.Content = Doc.Language?.Name ?? "Normal text";
        _cellMode.Content = e.Send(SCI_GETOVERTYPE) != 0 ? "OVR" : "INS";
        _cellZoom.Content = $"{Math.Max(10, Math.Round((S.FontSize + S.Zoom) / S.FontSize * 100))}%";
        _cellZoom.Visibility = S.Zoom == 0 ? Visibility.Collapsed : Visibility.Visible;
        StatusInfo.Text = $"{e.Length:N0} bytes   {e.LineCount:N0} line{(e.LineCount == 1 ? "" : "s")}";
    }

    // ---- Window chrome ---------------------------------------------------------------------------------------

    void OnMinimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnMaximize(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void OnCloseWindow(object s, RoutedEventArgs e) => Close();

    void FitMaximized()
    {
        bool max = WindowState == WindowState.Maximized;
        MaxButton.Content = max ? "\uE923" : "\uE922";
        AutomationProperties.SetName(MaxButton, max ? "Restore" : "Maximize");
    }

    /// <summary>
    /// The title bar is drawn by us inside a standard window frame: Windows keeps doing the shadow, the borders, resizing and snapping.
    /// (WPF's WindowChrome makes the whole window glass, and the desktop then shows through the editors.)
    /// </summary>
    unsafe nint WindowHook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        Point At() => new((short)(l & 0xFFFF), (short)(l >> 16 & 0xFFFF));
        switch (msg)
        {
            case 0x0083 when w != 0: // WM_NCCALCSIZE: no system title bar
                handled = true;
                if (_fullScreen) return 0;
                var r = (RECT*)l;
                int top = r->Top;
                DefWindowProc(hwnd, (uint)msg, w, l);
                uint dpi = GetDpiForWindow(hwnd);
                r->Top = top + (IsZoomed(hwnd) ? GetSystemMetricsForDpi(33, dpi) + GetSystemMetricsForDpi(92, dpi) : 0);
                return 0;
            case 0x0084: // WM_NCHITTEST
                nint hit = DefWindowProc(hwnd, (uint)msg, w, l);
                handled = true;
                MaxButton.Tag = null;
                if (hit != 1 || !Root.IsVisible) return hit;
                var p = Root.PointFromScreen(At());
                if (WindowState == WindowState.Normal && !_fullScreen && p.Y < 6) return p.X < 12 ? 13 : p.X > Root.ActualWidth - 12 ? 14 : 12; // top edge and corners
                if (_postIt && p.Y < 16) return 2;
                if (!TitleBar.IsVisible || p.Y > TitleBar.ActualHeight) return 1;
                // A menu header showing its access key underline hits a Run, which is not a Visual: its parent is a logical one.
                for (var o = TitleBar.InputHitTest(Root.TranslatePoint(p, TitleBar)) as DependencyObject; o != null && o != TitleBar; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
                {
                    // Windows 11 shows its snap layouts over a button that answers HTMAXBUTTON.
                    if (o == MaxButton) { MaxButton.Tag = "hot"; return 9; }
                    if (o is ButtonBase or MenuItem) return 1;
                }
                return 2;
            case 0x02A2: MaxButton.Tag = null; break; // WM_NCMOUSELEAVE
            case 0x00A1 when w == 9: handled = true; break; // the maximize button acts on release
            case 0x00A2 when w == 9: handled = true; OnMaximize(this, null!); break;
        }
        return 0;
    }
    void RestoreBounds_()
    {
        if (S.WindowBounds is [var x, var y, var w, var h]
            && x + w > SystemParameters.VirtualScreenLeft + 50 && x < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 50
            && y >= SystemParameters.VirtualScreenTop - 10 && y < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 50)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top, Width, Height) = (x, y, w, h);
        }
        if (S.Maximized) WindowState = WindowState.Maximized;
        Loaded += (_, _) => FitMaximized();
    }

    void OnWindowsTheme(object s, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (S.Theme == "System" && e.Category == Microsoft.Win32.UserPreferenceCategory.General) Dispatcher.BeginInvoke(ApplySettings);
    }

    void ApplySettings()
    {
        Theme.Load(S.Theme);
        ReadableShortcuts(MenuBar);
        foreach (Window w in Application.Current.Windows) Theme.TitleBar(new WindowInteropHelper(w).Handle);
        foreach (var d in AllDocs) { foreach (var e in d.Editors) e?.Apply(S, d.LargeFile); d.Refresh(); }
        Map.Restyle();
        BindKeys();
        ApplyViewState();
        UpdateStatus();
        UpdateQuickBar();
        if (Doc != null && Doc.Editors[_activePane] != null) RefreshHighlights();
    }
}
