using System.Windows.Interop;
using System.Windows.Threading;
using static Calepin.Native;

namespace Calepin;

// Views, tabs, bookmarks, hidden lines, scrolling together, special window modes.
public partial class MainWindow
{
    // ---- Panels ----------------------------------------------------------------------------------------------

    void ApplyViewState()
    {
        ShowPart(Side, SideColumn, SideSplitter, S.SideOpen, S.SideWidth);
        if (S.SideOpen) Side.Show(S.SidePage);
        Map.Visibility = S.MapOpen ? Visibility.Visible : Visibility.Collapsed;
        MapColumn.Width = new(S.MapOpen ? 130 : 0);
        if (S.MapOpen) Dispatcher.BeginInvoke(() => { if (Doc?.Editors[_activePane] != null && Map.IsVisible) { Map.Follow(E); Map.Sync(); } }, DispatcherPriority.Loaded);
        else Map.Follow(null);
        Status.Visibility = S.StatusBar && !_distractionFree && !_postIt ? Visibility.Visible : Visibility.Collapsed;
        UpdateQuickBar();
    }

    static void ShowPart(FrameworkElement part, ColumnDefinition column, FrameworkElement splitter, bool on, double width)
    {
        part.Visibility = splitter.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        column.MinWidth = on ? 160 : 0;
        column.Width = new(on ? Math.Max(160, width) : 0);
    }

    public void ShowSide(string page, bool keepOpen = false)
    {
        if (S.SideOpen) S.SideWidth = SideColumn.ActualWidth;
        // The same command closes the page it opened.
        S.SideOpen = keepOpen || !S.SideOpen || S.SidePage != page;
        S.SidePage = page;
        S.Save();
        ApplyViewState();
    }

    public void ShowResults(bool on)
    {
        if (Results.IsVisible && !on) { S.ResultsHeight = ResultsRow.ActualHeight; FocusEditor(); }
        Results.Visibility = ResultsSplitter.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ResultsRow.MinHeight = on ? 90 : 0;
        if (!on || ResultsRow.Height.Value == 0) ResultsRow.Height = new(on ? Math.Max(120, S.ResultsHeight) : 0);
    }

    void Toggle(ref bool setting) { setting = !setting; S.Apply(); }

    bool AllSymbols => S.ShowSpaces && S.ShowEol && S.ShowNonPrinting;
    void ToggleAllSymbols() { bool on = !AllSymbols; (S.ShowSpaces, S.ShowEol, S.ShowNonPrinting) = (on, on, on); if (on) S.ShowControl = true; S.Apply(); }

    void CycleTheme()
    {
        S.Theme = Theme.Current.Dark ? "Light" : "Dark";
        S.Apply();
    }

    // ---- Special window modes --------------------------------------------------------------------------------

    bool _fullScreen, _distractionFree, _postIt;
    (WindowState State, Rect Bounds) _before;

    void SetFullScreen(bool on)
    {
        if (on == _fullScreen) return;
        if (on) _before = (WindowState, RestoreBounds);
        _fullScreen = on;
        if (on)
        {
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(MonitorFromWindow(_hwnd, 2), ref mi);
            SetWindowPos(_hwnd, 0, mi.Monitor.Left, mi.Monitor.Top, mi.Monitor.Right - mi.Monitor.Left, mi.Monitor.Bottom - mi.Monitor.Top, 0x20);
        }
        else
        {
            SetWindowPos(_hwnd, 0, 0, 0, 0, 0, 0x37);
            ResizeMode = ResizeMode.CanResize;
            (Left, Top, Width, Height) = (_before.Bounds.X, _before.Bounds.Y, _before.Bounds.Width, _before.Bounds.Height);
            WindowState = _before.State;
        }
        TitleBar.Visibility = on || _postIt ? Visibility.Collapsed : Visibility.Visible;
        FitMaximized();
        FocusEditor();
    }

    void SetDistractionFree(bool on)
    {
        _distractionFree = on;
        SetFullScreen(on);
        foreach (var p in PaneList) p.Children[0].Visibility = on || _postIt ? Visibility.Collapsed : Visibility.Visible;
        // Text in the middle of the screen, like a page.
        Panes.Margin = on ? new(Math.Max(0, ActualWidth * 0.18), 30, Math.Max(0, ActualWidth * 0.18), 0) : new(0);
        Panes.Background = on ? (Brush)FindResource("Surface") : null;
        ApplyViewState();
        if (on) { Side.Visibility = SideSplitter.Visibility = Map.Visibility = Visibility.Collapsed; SideColumn.MinWidth = 0; SideColumn.Width = MapColumn.Width = new(0); ShowResults(false); }
        FocusEditor();
    }

    /// <summary>A bare sticky note above the other windows. F12 or Esc brings everything back.</summary>
    void SetPostIt(bool on)
    {
        _postIt = on;
        Topmost = on || S.AlwaysOnTop;
        TitleBar.Visibility = on || _fullScreen ? Visibility.Collapsed : Visibility.Visible;
        foreach (var p in PaneList) p.Children[0].Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        // With no title bar, a thin frame stays to move the window by.
        Root.Margin = on ? new(6, 14, 6, 6) : new(0);
        ApplyViewState();
        FocusEditor();
    }

    void LeaveSpecialModes()
    {
        if (_distractionFree) SetDistractionFree(false);
        if (_postIt) SetPostIt(false);
        if (_fullScreen) SetFullScreen(false);
    }

    // ---- Two views -------------------------------------------------------------------------------------------

    void MoveToOtherView(Document d, Pane from)
    {
        var to = PaneList[1 - from.Index];
        if (!IsSplit && from.Docs.Count == 1) return; // nothing would be left behind
        if (!EnsureLoaded(d, from.Index)) return;
        if (to.Docs.Contains(d)) { RemoveTab(from, d); Activate(d); return; }
        // The editor window itself moves: undo, scroll and selection go with it.
        var e = d.Editors[from.Index]!;
        if (from.Active == d && from.Docs.Count > 1) from.Active = from.Docs[from.Docs.IndexOf(d) is var i && i + 1 < from.Docs.Count ? i + 1 : i - 1];
        from.Docs.Remove(d);
        if (from.Host.Active == e) from.Host.Show(null);
        _recentTabs.RemoveAll(x => x == (from, d));
        d.Editors[from.Index] = null;
        d.Editors[to.Index] = e;
        to.Docs.Add(d);
        LayoutPanes();
        to.Active = d;
        AfterPaneChange();
        FocusEditor();
    }

    void CloneToOtherView()
    {
        var d = Doc!;
        var to = PaneList[1 - _activePane];
        int first = E.Send(SCI_GETFIRSTVISIBLELINE), caret = E.Caret;
        if (!to.Docs.Contains(d)) { CreateEditor(d, to.Index); to.Docs.Add(d); }
        LayoutPanes();
        to.Active = d;
        E.Send(SCI_GOTOPOS, caret);
        E.Send(SCI_SETFIRSTVISIBLELINE, first);
        FocusEditor();
    }

    void FocusOtherView()
    {
        if (!IsSplit) return;
        SetActivePane(PaneList[1 - _activePane]);
        FocusEditor();
    }

    bool _syncV, _syncH, _syncing;
    int _offsetV, _offsetH;

    void ToggleSync(bool vertical)
    {
        if (PaneList[0].Host.Active is { } a && PaneList[1].Host.Active is { } b)
        {
            // Keeps the distance that the two views have now.
            _offsetV = b.Send(SCI_GETFIRSTVISIBLELINE) - a.Send(SCI_GETFIRSTVISIBLELINE);
            _offsetH = b.Send(SCI_GETXOFFSET) - a.Send(SCI_GETXOFFSET);
        }
        if (vertical) _syncV = !_syncV; else _syncH = !_syncH;
    }

    void SyncScroll(Editor e)
    {
        if (_syncing || !IsSplit || !(_syncV || _syncH)) return;
        int from = PaneList[0].Host.Active == e ? 0 : PaneList[1].Host.Active == e ? 1 : -1;
        if (from < 0 || PaneList[1 - from].Host.Active is not { } other || P.Index != from) return;
        _syncing = true;
        int sign = from == 0 ? 1 : -1;
        if (_syncV) other.Send(SCI_SETFIRSTVISIBLELINE, Math.Max(0, e.Send(SCI_GETFIRSTVISIBLELINE) + sign * _offsetV));
        if (_syncH) other.Send(SCI_SETXOFFSET, Math.Max(0, e.Send(SCI_GETXOFFSET) + sign * _offsetH));
        _syncing = false;
    }

    // ---- Tabs ------------------------------------------------------------------------------------------------

    void GoToTab(int index) { if (index >= 0 && index < P.Docs.Count) { P.Active = P.Docs[index]; FocusEditor(); } }
    void StepTab(int by) => GoToTab((P.Docs.IndexOf(Doc!) + by + P.Docs.Count) % P.Docs.Count);

    void MoveTab(int to)
    {
        int from = P.Docs.IndexOf(Doc!);
        to = Math.Clamp(to, 0, P.Docs.Count - 1);
        if (from == to) return;
        // Pinned tabs stay in front.
        int pinned = P.Docs.Count(d => d.Pinned);
        to = Doc!.Pinned ? Math.Min(to, pinned - 1) : Math.Max(to, pinned);
        P.Move(from, to);
    }

    void Pin()
    {
        var d = Doc!;
        int to = P.Docs.Count(x => x.Pinned && x != d);
        d.Pinned = !d.Pinned;
        P.Move(P.Docs.IndexOf(d), to);
    }

    void SortTabs(Func<Document, IComparable> key, bool descending = false)
    {
        var sorted = (descending ? P.Docs.OrderByDescending(d => d.Pinned).ThenByDescending(key) : P.Docs.OrderByDescending(d => d.Pinned).ThenBy(key)).ToList();
        for (int i = 0; i < sorted.Count; i++) if (P.Docs.IndexOf(sorted[i]) is var at && at != i) P.Move(at, i);
    }

    static long SizeOf(Document d) => d.Loaded ? d.Editor.Length : d.Path != null && File.Exists(d.Path) ? new FileInfo(d.Path).Length : 0;
    static DateTime TimeOf(Document d) => d.Path != null && File.Exists(d.Path) ? File.GetLastWriteTime(d.Path) : DateTime.MaxValue;

    // ---- Ctrl+Tab: most recent first, as long as Ctrl is held ------------------------------------------------

    bool _switching;

    void SwitchTabs(bool back)
    {
        if (_recentTabs.Count < 2) { StepTab(back ? -1 : 1); return; }
        _switching = true;
        var list = new ListBox { Style = (Style)FindResource("Rows"), Width = 420, MaxHeight = 480, ItemsSource = _recentTabs.Select(x => x.Doc.Name + (x.Doc.Dirty ? " *" : "")).ToList(), SelectedIndex = back ? _recentTabs.Count - 1 : 1 };
        var w = new Window
        {
            Owner = this, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border { Child = list, BorderThickness = new(1), Padding = new(4), BorderBrush = (Brush)FindResource("Border"), Background = (Brush)FindResource("Raised") }, FontFamily = FontFamily,
        };
        bool done = false;
        void Finish(bool take)
        {
            if (done) return;
            done = true;
            _switching = false;
            int i = list.SelectedIndex;
            w.Close();
            if (take && i >= 0 && i < _recentTabs.Count) { var (p, d) = _recentTabs[i]; p.Active = d; _activePane = p.Index; _recentTabs.RemoveAt(i); _recentTabs.Insert(0, (p, d)); ActiveEditorChanged(); }
            FocusEditor();
        }
        w.PreviewKeyDown += (_, e) =>
        {
            int n = _recentTabs.Count, step = e.Key == Key.Tab ? Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1 : e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : 0;
            if (step != 0) { list.SelectedIndex = (list.SelectedIndex + step + n) % n; list.ScrollIntoView(list.SelectedItem); }
            if (e.Key == Key.Escape) Finish(false);
            e.Handled = true;
        };
        w.PreviewKeyUp += (_, e) => { if (e.Key is Key.LeftCtrl or Key.RightCtrl) Finish(true); };
        list.PreviewMouseLeftButtonUp += (_, _) => Finish(true);
        w.Deactivated += (_, _) => Finish(false);
        w.ContentRendered += (_, _) => { if (!Keyboard.IsKeyDown(Key.LeftCtrl) && !Keyboard.IsKeyDown(Key.RightCtrl)) Finish(true); };
        w.Show();
        w.Activate();
        list.Focus();
    }

    // ---- Bookmarks -------------------------------------------------------------------------------------------

    static void ToggleBookmark(Editor e, int line) => e.Send(e.HasMark(line, Editor.MarkBookmark) ? SCI_MARKERDELETE : SCI_MARKERADD, line, Editor.MarkBookmark);

    void JumpBookmark(bool next)
    {
        int line = E.CaretLine, mask = 1 << Editor.MarkBookmark;
        int to = next ? E.Send(SCI_MARKERNEXT, line + 1, mask) : E.Send(SCI_MARKERPREVIOUS, line - 1, mask);
        if (line == 0 && !next) to = -1;
        if (to < 0) to = next ? E.Send(SCI_MARKERNEXT, 0, mask) : E.Send(SCI_MARKERPREVIOUS, E.LineCount - 1, mask);
        if (to >= 0) E.GoTo(E.LineStart(to));
    }

    void JumpChange(bool next)
    {
        int line = E.CaretLine, mask = SC_MASK_HISTORY, last = E.LineCount - 1;
        bool Changed(int l) => (E.Send(SCI_MARKERGET, l) & mask) != 0;
        // Step over the block of changed lines around the caret first.
        while (Changed(line) && line >= 0 && line <= last) { line += next ? 1 : -1; if (line < 0 || line > last) break; }
        int to = line < 0 || line > last ? -1 : next ? E.Send(SCI_MARKERNEXT, line, mask) : E.Send(SCI_MARKERPREVIOUS, line, mask);
        if (to < 0) to = next ? E.Send(SCI_MARKERNEXT, 0, mask) : E.Send(SCI_MARKERPREVIOUS, last, mask);
        if (to >= 0) E.GoTo(E.LineStart(to));
    }

    void ClearChangeHistory()
    {
        if (Dialog.Ask(this, "Clear change history", "This also clears undo for this document. Continue?", "Clear", "Cancel") != 0) return;
        bool dirty = Doc!.Dirty;
        E.Send(SCI_EMPTYUNDOBUFFER);
        E.Send(SCI_SETCHANGEHISTORY, SC_CHANGE_HISTORY_DISABLED);
        E.Send(SCI_SETCHANGEHISTORY, SC_CHANGE_HISTORY_ENABLED | SC_CHANGE_HISTORY_MARKERS);
        // An empty undo buffer counts as "saved": unsaved text must stay marked as such.
        if (dirty) { _formatDirty.Add(Doc); Doc.Dirty = true; }
    }

    string MarkedText(bool remove)
    {
        var sb = new StringBuilder();
        var lines = E.MarkedLines(Editor.MarkBookmark).ToList();
        foreach (int l in lines) sb.Append(E.Line(l)).Append(E.Eol);
        if (remove) RemoveLines(lines);
        return sb.ToString();
    }

    void RemoveLines(List<int> lines) => E.Edit(() =>
    {
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            int l = lines[i];
            E.Send(SCI_MARKERDELETE, l, Editor.MarkBookmark);
            bool last = l == E.LineCount - 1;
            // The last line has no line end of its own: the one before goes instead.
            E.Replace(last && l > 0 ? E.LineEnd(l - 1) : E.LineStart(l), last ? E.Length : E.LineStart(l + 1), "");
        }
    });

    void PasteOverMarked()
    {
        var text = ClipText.Get();
        if (text.Length == 0) return;
        if (text.EndsWith('\n')) text = text.TrimEnd('\n').TrimEnd('\r');
        var lines = E.MarkedLines(Editor.MarkBookmark).ToList();
        E.Edit(() => { for (int i = lines.Count - 1; i >= 0; i--) E.Replace(E.LineStart(lines[i]), E.LineEnd(lines[i]), text); });
    }

    void InvertBookmarks() { for (int l = 0, n = E.LineCount; l < n; l++) ToggleBookmark(E, l); }

    // ---- Hidden lines ----------------------------------------------------------------------------------------

    void HideLines()
    {
        var (first, last) = TargetLines(false);
        first = Math.Max(1, first); // Scintilla always shows line 0, which also carries the marker
        if (last < first) return;
        E.Send(SCI_HIDELINES, first, last);
        E.Send(SCI_MARKERADD, first - 1, Editor.MarkHidden);
        E.Send(SCI_GOTOPOS, E.LineStart(first - 1));
    }

    static void ShowHidden(Editor e, int marker)
    {
        e.Send(SCI_MARKERDELETE, marker, Editor.MarkHidden);
        int last = marker + 1;
        while (last < e.LineCount && e.Send(SCI_GETLINEVISIBLE, last) == 0) last++;
        if (last > marker + 1) e.Send(SCI_SHOWLINES, marker + 1, last - 1);
    }

    void ShowAllHidden()
    {
        E.Send(SCI_SHOWLINES, 0, E.LineCount - 1);
        E.Send(SCI_MARKERDELETEALL, Editor.MarkHidden);
    }

    // ---- Text direction --------------------------------------------------------------------------------------

    void SetRtl(bool rtl)
    {
        // DirectWrite draws mirrored windows wrong: right-to-left uses GDI, as in Notepad++.
        E.Send(SCI_SETTECHNOLOGY, rtl ? SC_TECHNOLOGY_DEFAULT : SC_TECHNOLOGY_DIRECTWRITE);
        const nint layoutRtl = 0x00400000;
        nint style = GetWindowLongPtr(E.Hwnd, -20);
        SetWindowLongPtr(E.Hwnd, -20, rtl ? style | layoutRtl : style & ~layoutRtl);
        InvalidateRect(E.Hwnd, 0, true);
    }

    bool IsRtl => (GetWindowLongPtr(E.Hwnd, -20) & 0x00400000) != 0;

    // ---- Summary ---------------------------------------------------------------------------------------------

    void Summary()
    {
        var text = E.Text;
        var sb = new StringBuilder();
        void Row(string k, string v) => sb.AppendLine($"{k}: {v}");
        if (Doc!.Path is { } path && new FileInfo(path) is { Exists: true } f)
        {
            Row("File", path);
            Row("Created", f.CreationTime.ToString("g"));
            Row("Modified", f.LastWriteTime.ToString("g"));
            Row("Size on disk", $"{f.Length:N0} bytes");
            sb.AppendLine();
        }
        int ends = text.AsSpan().Count('\r') + text.AsSpan().Count('\n');
        Row("Characters", $"{new StringInfoCount(text).Value:N0}");
        Row("Characters without line ends", $"{new StringInfoCount(text).Value - ends:N0}");
        Row("Characters without blanks", $"{text.Count(c => !char.IsWhiteSpace(c) && !char.IsLowSurrogate(c)):N0}");
        Row("Words", $"{TextOps.CountWords(text):N0}");
        Row("Lines", $"{E.LineCount:N0}");
        Row("Document length", $"{E.Length:N0} bytes in UTF-8");
        if (E.HasSelection)
        {
            var sel = E.SelectedText;
            sb.AppendLine();
            Row("Selection", $"{new StringInfoCount(sel).Value:N0} characters, {TextOps.CountWords(sel):N0} words, {E.LineOf(E.SelEnd) - E.LineOf(E.SelStart) + 1:N0} lines, {Encoding.UTF8.GetByteCount(sel):N0} bytes");
        }
        if (Dialog.Ask(this, "Summary", sb.ToString().TrimEnd(), "Close", "Copy") == 1) ClipText.Set(sb.ToString());
    }

    /// <summary>Counts code points: an emoji is one character, not two.</summary>
    readonly struct StringInfoCount(string s) { public int Value { get; } = s.Length - s.Count(char.IsLowSurrogate); }
}
