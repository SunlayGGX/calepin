using System.Reflection;
using System.Windows.Automation;

namespace Calepin;

/// <summary>Preferences. Every change applies at once; there is no OK button to forget.</summary>
public sealed class SettingsWindow : Dialog
{
    public const int Shortcuts = 7;
    static Settings S => Settings.Current;
    readonly MainWindow _main;
    readonly ContentControl _page = new() { Focusable = false };
    StackPanel _rows = new();

    public SettingsWindow(MainWindow owner, int page) : base(owner, "Preferences", 860)
    {
        _main = owner;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new(190) });
        grid.ColumnDefinitions.Add(new());
        var nav = new ListBox { Style = (Style)FindResource("Rows"), Margin = new(8, 10, 0, 8), FontSize = 13 };
        AutomationProperties.SetName(nav, "Preference pages");
        (string Name, Action Build)[] pages = [("Appearance", Appearance), ("Editing", Editing), ("Auto-completion", Completion), ("New documents", NewDocs), ("Files and backup", FilesPage), ("Search", SearchPage), ("Printing", PrintPage), ("Keyboard shortcuts", ShortcutPage), ("Updates", Updates)];
        foreach (var p in pages) nav.Items.Add(new ListBoxItem { Content = p.Name, Padding = new(10, 7, 10, 7) });
        nav.SelectionChanged += (_, _) =>
        {
            _rows = new StackPanel { Margin = new(18, 14, 24, 14) };
            var scroll = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            _page.Content = scroll;
            var title = new TextBlock { Text = pages[nav.SelectedIndex].Name, FontSize = 20, Margin = new(0, 0, 0, 10) };
            _rows.Children.Add(title);
            pages[nav.SelectedIndex].Build();
        };
        Grid.SetColumn(_page, 1);
        grid.Children.Add(nav);
        grid.Children.Add(_page);
        Fill(grid, 620);
        Button("Close", Close, true).IsDefault = false;
        nav.SelectedIndex = page;
        Closed += (_, _) => owner.FocusEditor();
    }

    // ---- Row builders ----------------------------------------------------------------------------------------

    static FieldInfo F(string name) => typeof(Settings).GetField(name)!;

    FrameworkElement Row(string label, string? note, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new(0, 5, 0, 5), MinHeight = 32 };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 16, 0) };
        text.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        if (note != null)
        {
            var n = new TextBlock { Text = note, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 1, 0, 0) };
            n.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            text.Children.Add(n);
        }
        control.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(control, label);
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        row.Children.Add(text);
        _rows.Children.Add(row);
        return row;
    }

    void Head(string text) => _rows.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new(0, 16, 0, 2) });

    void Switch(string label, string field, string? note = null)
    {
        var c = new CheckBox { IsChecked = (bool)F(field).GetValue(S)!, MinWidth = 0 };
        c.Click += (_, _) => { F(field).SetValue(S, c.IsChecked == true); S.Apply(); };
        Row(label, note, c);
    }

    void Number(string label, string field, double min, double max, string? note = null)
    {
        var b = new TextBox { Text = Convert.ToString(F(field).GetValue(S)), Width = 80 };
        void Take()
        {
            if (double.TryParse(b.Text, out double v) && v >= min && v <= max) { F(field).SetValue(S, Convert.ChangeType(v, F(field).FieldType)); S.Apply(); }
            b.Text = Convert.ToString(F(field).GetValue(S)); // an impossible value goes back to the last good one
        }
        b.LostKeyboardFocus += (_, _) => Take();
        b.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Take(); e.Handled = true; } };
        Row(label, note ?? $"{min} to {max}", b);
    }

    TextBox String(string label, string field, string? note = null, double width = 260)
    {
        var b = new TextBox { Text = (string)F(field).GetValue(S)!, Width = width };
        b.LostKeyboardFocus += (_, _) => { if ((string)F(field).GetValue(S)! != b.Text) { F(field).SetValue(S, b.Text); S.Apply(); } };
        b.KeyDown += (_, e) => { if (e.Key == Key.Enter) { F(field).SetValue(S, b.Text); S.Apply(); e.Handled = true; } };
        Row(label, note, b);
        return b;
    }

    void Choice(string label, string field, (string Value, string Text)[] options, string? note = null, double width = 200)
    {
        var c = new ComboBox { ItemsSource = options.Select(o => o.Text).ToList(), Width = width };
        bool number = F(field).FieldType == typeof(int);
        c.SelectedIndex = Math.Max(0, Array.FindIndex(options, o => o.Value == Convert.ToString(F(field).GetValue(S))));
        c.SelectionChanged += (_, _) => { F(field).SetValue(S, number ? int.Parse(options[c.SelectedIndex].Value) : options[c.SelectedIndex].Value); S.Apply(); };
        Row(label, note, c);
    }

    // ---- Pages -----------------------------------------------------------------------------------------------

    void Appearance()
    {
        Choice("Theme", nameof(S.Theme), [("System", "Same as Windows"), ("Light", "Light"), ("Dark", "Dark")]);
        var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Order().ToArray();
        Choice("Font", nameof(S.FontFamily), [.. fonts.Append(S.FontFamily).Distinct().Select(f => (f, f))], width: 260);
        Number("Font size", nameof(S.FontSize), 5, 72);
        Number("Space between lines", nameof(S.LineSpacing), 0, 30);
        Head("Caret");
        Number("Caret width", nameof(S.CaretWidth), 1, 4);
        Number("Blink rate", nameof(S.CaretBlink), 0, 2000, "Milliseconds, 0 for no blinking");
        Switch("Highlight the current line", nameof(S.HighlightLine));
        Head("Margins");
        Switch("Line numbers", nameof(S.LineNumbers));
        Switch("Bookmarks", nameof(S.BookmarkMargin), "Click in this margin to set or clear one");
        Switch("Change history", nameof(S.ChangeMargin), "Orange: not saved yet. Green: saved");
        Switch("Folding", nameof(S.Folding), "Click + and \u2212 to hide and show blocks of code");
        Switch("Red margin line", nameof(S.RedMargin), "As in a school notebook");
        String("Vertical edges", nameof(S.EdgeColumns), "Columns, e.g. 80 120. Split lines uses the first one", 160);
        Head("Window");
        Switch("Status bar", nameof(S.StatusBar));
    }

    void Editing()
    {
        Number("Tab width", nameof(S.TabWidth), 1, 64);
        Switch("Insert spaces instead of tabs", nameof(S.TabsToSpaces));
        Switch("Keep the indent on a new line", nameof(S.AutoIndent));
        Switch("Backspace removes one indent level", nameof(S.BackspaceUnindents));
        Choice("Wrapped lines", nameof(S.WrapIndent), [("0", "Start at the left"), ("1", "Align with the text"), ("2", "Indent more")]);
        Head("Caret and selection");
        Switch("Scroll past the last line", nameof(S.ScrollPastEnd));
        Switch("Caret can go past the end of lines", nameof(S.VirtualSpace));
        Switch("Copy and cut the whole line without selection", nameof(S.CopyLineWithoutSelection));
        String("Extra word characters", nameof(S.ExtraWordChars), "Counted as part of words by double-click and completion, e.g. -$", 120);
        Head("Highlights");
        Switch("Highlight all occurrences of the selected word", nameof(S.SmartHighlight));
        Switch("Match case", nameof(S.SmartCase), "For occurrences and token styles");
        Switch("Whole words only", nameof(S.SmartWholeWord), "For occurrences and token styles");
        Switch("Highlight matching braces", nameof(S.BraceHighlight));
        Switch("Links", nameof(S.ClickableLinks), "Double-click opens them");
        Head("Other");
        String("Custom date format", nameof(S.DateFormat), "For Edit > Insert, e.g. yyyy-MM-dd HH:mm:ss");
        String("Internet search address", nameof(S.SearchEngine), "{0} is replaced by the selected text");
    }

    void Completion()
    {
        Switch("Suggest words while typing", nameof(S.AutoComplete), "Words come from the current document");
        Number("From the nth character", nameof(S.CompleteFrom), 1, 9);
        Switch("Enter accepts the suggestion", nameof(S.CompleteWithEnter));
        Switch("Tab accepts the suggestion", nameof(S.CompleteWithTab));
        Switch("Ignore words that start with a digit", nameof(S.CompleteIgnoreNumbers));
        Head("Pairs");
        String("Close automatically", nameof(S.AutoPairs), "Characters in pairs, e.g. ()[]{}\"\"«»   Empty for none", 200);
    }

    void NewDocs()
    {
        Choice("Line endings", nameof(S.NewEol), [("Windows", "Windows (CR LF)"), ("Unix", "Unix (LF)"), ("Mac", "Macintosh (CR)")]);
        Choice("Encoding", nameof(S.NewEncoding), [.. TextFormat.Main.Select(f => (f.Name, f.Name))]);
    }

    void FilesPage()
    {
        Switch("Reopen the last session at start", nameof(S.RestoreSession));
        Switch("Keep unsaved text between sessions", nameof(S.KeepUnsaved), "Closing never asks: unsaved tabs come back as they were");
        Number("Back up unsaved text every", nameof(S.SnapshotSeconds), 1, 600, "Seconds. Applies at the next start");
        Switch("Notice changes made by other programs", nameof(S.DetectChanges));
        Switch("Reload changed files without asking", nameof(S.ReloadSilently), "Never when there are unsaved changes");
        Choice("Keep the previous version when saving", nameof(S.BackupOnSave), [("None", "No"), ("Simple", "One .bak file"), ("Versioned", "One file per save")]);
        String("Folder for previous versions", nameof(S.BackupFolder), "Empty: next to the file");
        Head("Opening");
        Switch("Open dialog starts in the folder of the current file", nameof(S.OpenInFileFolder));
        Switch("Each start opens a new window", nameof(S.NewInstance), "Extra windows are outside the session");
        Number("Recent files", nameof(S.MaxRecent), 0, 50);
        Number("Large file from", nameof(S.LargeFileMB), 1, 2000, "Megabytes. Above it, wrapping, completion, colors and highlights are off");
    }

    void SearchPage()
    {
        Switch("Fill the search box with the selected text", nameof(S.FillFind));
        Switch("Wrap around", nameof(S.WrapAround));
        Switch("Bookmark marked lines", nameof(S.MarkLines));
        Switch("Purge marks for each search", nameof(S.PurgeMarks));
        var b = new Button { Content = "Clear" };
        b.Click += (_, _) => { S.FindHistory.Clear(); S.ReplaceHistory.Clear(); S.FolderHistory.Clear(); S.FilterHistory.Clear(); S.Save(); b.IsEnabled = false; };
        Row("Search history", null, b);
    }

    void PrintPage()
    {
        Switch("Print line numbers", nameof(S.PrintLineNumbers));
        Switch("Print token styles in color", nameof(S.PrintColors));
        const string help = "left|center|right, with {name} {path} {date} {time} {page}";
        String("Header", nameof(S.PrintHeader), help);
        String("Footer", nameof(S.PrintFooter), help);
    }

    void Updates()
    {
        Switch("Check for updates automatically", nameof(S.AutoUpdate), "Only asks GitHub for the latest version number. Nothing is installed without your click");
        Number("Days between checks", nameof(S.UpdateDays), 1, 365);
        String("Proxy", nameof(S.UpdateProxy), "host:port, empty for the Windows setting");
        var b = new Button { Content = "Check now" };
        b.Click += (_, _) => _ = _main.CheckForUpdate(quiet: false);
        Row($"Calepin {About.Version}", S.LastUpdateCheck == default ? "Never checked" : $"Last check: {S.LastUpdateCheck.ToLocalTime():g}", b);
    }

    void ShortcutPage()
    {
        var search = new TextBox { Margin = new(0, 0, 0, 8) };
        AutomationProperties.SetName(search, "Search commands or keys");
        var hint = new TextBlock { Text = "Type a command or a shortcut to find it. Click a shortcut, then press the new keys. Backspace removes it, Esc cancels.", TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var list = new StackPanel();
        _rows.Children.Add(hint);
        _rows.Children.Add(search);
        _rows.Children.Add(list);
        void Fill()
        {
            list.Children.Clear();
            foreach (var c in _main.Commands.Where(c => c.Title != "-" && Palette.Matches(c, search.Text)).Take(search.Text == "" ? 400 : 100)) list.Children.Add(ShortcutRow(c, Fill));
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        var reset = new Button { Content = "Restore all default shortcuts", Margin = new(0, 12, 0, 0) };
        reset.Click += (_, _) => { if (Ask(this, "Restore shortcuts", "Forget all your own shortcuts?", "Restore", "Cancel") == 0) { S.Shortcuts.Clear(); S.Apply(); Fill(); } };
        _rows.Children.Add(reset);
    }

    FrameworkElement ShortcutRow(Command c, Action refresh)
    {
        var row = new DockPanel { Margin = new(0, 1, 0, 1) };
        var keys = new Button { Content = MainWindow.KeyText(c) is { Length: > 0 } k ? k : "None", Width = 170, Padding = new(8, 3, 8, 3) };
        AutomationProperties.SetName(keys, $"Shortcut of {MainWindow.Plain(c.Title)}");
        if (S.Shortcuts.ContainsKey(c.Id)) keys.SetResourceReference(ForegroundProperty, "Accent");
        bool listening = false;
        keys.Click += (_, _) => { listening = true; keys.Content = "Press keys..."; };
        keys.LostKeyboardFocus += (_, _) => { if (listening) { listening = false; keys.Content = MainWindow.KeyText(c) is { Length: > 0 } t ? t : "None"; } };
        keys.PreviewKeyDown += (_, e) =>
        {
            if (!listening) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            listening = false;
            var mods = Keyboard.Modifiers;
            if (key == Key.Escape && mods == 0) { refresh(); return; }
            if (key == Key.Back && mods == 0) { S.Shortcuts[c.Id] = ""; S.Apply(); refresh(); return; }
            // A bare letter would make that letter impossible to type.
            if ((mods & ~ModifierKeys.Shift) == 0 && key is not (>= Key.F1 and <= Key.F24)) { Tell(this, "Shortcut", "Use Ctrl, Alt or a function key."); refresh(); return; }
            var text = MainWindow.FormatKeys(key, mods);
            var taken = _main.Commands.FirstOrDefault(o => o != c && MainWindow.KeysOf(o).Split('|').Any(p => p.Trim() != "" && MainWindow.ParseKeys(p) == (key, mods)));
            if (taken != null)
            {
                if (Ask(this, "Shortcut in use", $"{text} is used by \"{MainWindow.Plain(taken.Title)}\". Give it to \"{MainWindow.Plain(c.Title)}\" instead?", "Reassign", "Cancel") != 0) { refresh(); return; }
                S.Shortcuts[taken.Id] = string.Join(" | ", MainWindow.KeysOf(taken).Split('|').Where(p => MainWindow.ParseKeys(p) != (key, mods)).Select(p => p.Trim()));
            }
            S.Shortcuts[c.Id] = text;
            S.Apply();
            refresh();
        };
        DockPanel.SetDock(keys, Dock.Right);
        row.Children.Add(keys);
        var where = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 0, 10, 0) };
        var path = new System.Windows.Documents.Run(c.Menu.Replace("/", " > ") + " > ");
        path.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Muted");
        where.Inlines.Add(path);
        where.Inlines.Add(new System.Windows.Documents.Run(MainWindow.Plain(c.Title)));
        row.Children.Add(where);
        return row;
    }
}

/// <summary>F1: type a few letters of any command and press Enter.</summary>
public sealed class Palette : Window
{
    public sealed record Row(Command Command, string Title, string Where, string Keys);

    public static bool Matches(Command c, string text)
    {
        var hay = c.Menu + " " + MainWindow.Plain(c.Title) + " " + MainWindow.KeyText(c);
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => hay.Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }

    public Palette(MainWindow main)
    {
        Owner = main;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Title = "Search commands";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        FontFamily = main.FontFamily;
        FontSize = 13;
        var at = main.PointToScreen(new(main.ActualWidth / 2, 44));
        var dpi = VisualTreeHelper.GetDpi(main);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = at.X / dpi.DpiScaleX - Width / 2;
        Top = at.Y / dpi.DpiScaleY;

        var box = new TextBox { FontSize = 15, Padding = new(8, 7, 8, 7), BorderThickness = new(0), Background = Brushes.Transparent };
        AutomationProperties.SetName(box, "Search commands");
        var list = new ListBox { Style = (Style)FindResource("Rows"), MaxHeight = 400, Focusable = false };
        list.ItemTemplate = (DataTemplate)System.Windows.Markup.XamlReader.Parse("""
            <DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><DockPanel Margin='0,2'>
            <TextBlock DockPanel.Dock='Right' Text='{Binding Keys}' Foreground='{DynamicResource Muted}' FontSize='12' VerticalAlignment='Center'/>
            <TextBlock TextTrimming='CharacterEllipsis'><Run Text='{Binding Title, Mode=OneWay}'/><Run Text='{Binding Where, Mode=OneWay}' Foreground='{DynamicResource Muted}' FontSize='11.5'/></TextBlock>
            </DockPanel></DataTemplate>
            """);
        var line = new Border { Height = 1 };
        line.SetResourceReference(Border.BackgroundProperty, "Border");
        var stack = new StackPanel();
        stack.Children.Add(box);
        stack.Children.Add(line);
        stack.Children.Add(list);
        var frame = new Border { Child = stack, CornerRadius = new(10), BorderThickness = new(1), Padding = new(4), Margin = new(16), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.35 } };
        frame.SetResourceReference(Border.BackgroundProperty, "Raised");
        frame.SetResourceReference(Border.BorderBrushProperty, "Border");
        SetResourceReference(ForegroundProperty, "Text");
        Content = frame;

        void Filter()
        {
            var t = box.Text.Trim();
            list.ItemsSource = main.Commands.Where(c => c.Title != "-" && Matches(c, t))
                // Titles that start with what was typed come first, then titles that contain it, then menu names.
                .OrderBy(c => MainWindow.Plain(c.Title) is var p && p.StartsWith(t, StringComparison.CurrentCultureIgnoreCase) ? 0 : p.Contains(t, StringComparison.CurrentCultureIgnoreCase) ? 1 : 2)
                .Select(c => new Row(c, MainWindow.Plain(c.Title), "   " + c.Menu.Replace("/", " > "), MainWindow.KeyText(c))).ToList();
            list.SelectedIndex = 0;
        }
        bool closed = false;
        void Leave() { if (!closed) { closed = true; Close(); } }
        void Go()
        {
            var row = list.SelectedItem as Row;
            Leave();
            main.Activate();
            main.FocusEditor();
            if (row != null) main.Dispatcher.BeginInvoke(() => main.Run(row.Command), System.Windows.Threading.DispatcherPriority.Input);
        }
        box.TextChanged += (_, _) => Filter();
        PreviewKeyDown += (_, e) =>
        {
            int step = e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => 10, Key.PageUp => -10, _ => 0 };
            if (step != 0 && list.Items.Count > 0) { list.SelectedIndex = Math.Clamp(list.SelectedIndex + step, 0, list.Items.Count - 1); list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
            if (e.Key == Key.Enter) { Go(); e.Handled = true; }
            if (e.Key == Key.Escape) { Leave(); main.FocusEditor(); e.Handled = true; }
        };
        list.PreviewMouseLeftButtonUp += (_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is Row) Go(); };
        Deactivated += (_, _) => Leave();
        Loaded += (_, _) => { Filter(); box.Focus(); };
    }
}
