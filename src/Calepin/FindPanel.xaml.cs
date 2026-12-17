using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Calepin;

public enum FindTab { Find, Replace, Files, Mark }

/// <summary>The inline find bar. It only holds what the user typed: the searching lives in MainWindow.Search.cs.</summary>
public partial class FindPanel : UserControl
{
    readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(180) };
    static MainWindow W => (MainWindow)Application.Current.MainWindow;
    static Settings S => Settings.Current;

    public FindPanel()
    {
        InitializeComponent();
        MatchCase.IsChecked = S.MatchCase;
        WholeWord.IsChecked = S.WholeWord;
        DotNewline.IsChecked = S.DotNewline;
        Wrap.IsChecked = S.WrapAround;
        Extended.IsChecked = S.SearchMode == SearchMode.Extended;
        UseRegex.IsChecked = S.SearchMode == SearchMode.Regex;
        MarkLines.IsChecked = S.MarkLines;
        Purge.IsChecked = S.PurgeMarks;
        Subfolders.IsChecked = S.SearchSubfolders;
        Hidden.IsChecked = S.SearchHidden;
        foreach (var (box, list) in new[] { (What, S.FindHistory), (With, S.ReplaceHistory), (Folder, S.FolderHistory), (Filters, S.FilterHistory) })
        {
            box.DropDownOpened += (_, _) => { var t = box.Text; box.ItemsSource = list.ToList(); box.Text = t; };
            box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { OnEnter(box); e.Handled = true; } };
        }
        Folder.Text = S.FolderHistory.FirstOrDefault() ?? "";
        Filters.Text = S.FilterHistory.FirstOrDefault() ?? "*.*";

        Extended.Checked += (_, _) => UseRegex.IsChecked = false;
        UseRegex.Checked += (_, _) => Extended.IsChecked = false;
        foreach (var t in new ToggleButton[] { MatchCase, WholeWord, Extended, UseRegex, DotNewline, InSelection, Wrap, MarkLines, Purge, Subfolders, Hidden })
            t.Click += (_, _) => { if (t == InSelection) W.CaptureScope(); Store(); Retry(); };
        What.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Retry()));
        _typing.Tick += (_, _) => { _typing.Stop(); if (IsVisible) W.CountMatches(); };
        PreviewKeyDown += OnKey;
        UpdateModes();
    }

    public FindTab Tab => TabReplace.IsChecked == true ? FindTab.Replace : TabFiles.IsChecked == true ? FindTab.Files : TabMark.IsChecked == true ? FindTab.Mark : FindTab.Find;
    public SearchQuery Query => new(What.Text, S.SearchMode, MatchCase.IsChecked == true, WholeWord.IsChecked == true, DotNewline.IsChecked == true);
    public string Replacement => With.Text;
    public bool SelectionOnly => InSelection.IsChecked == true;

    void Store()
    {
        S.MatchCase = MatchCase.IsChecked == true;
        S.WholeWord = WholeWord.IsChecked == true;
        S.DotNewline = DotNewline.IsChecked == true;
        S.WrapAround = Wrap.IsChecked == true;
        S.SearchMode = UseRegex.IsChecked == true ? SearchMode.Regex : Extended.IsChecked == true ? SearchMode.Extended : SearchMode.Normal;
        S.MarkLines = MarkLines.IsChecked == true;
        S.PurgeMarks = Purge.IsChecked == true;
        S.SearchSubfolders = Subfolders.IsChecked == true;
        S.SearchHidden = Hidden.IsChecked == true;
        UpdateModes();
    }

    void UpdateModes()
    {
        WholeWord.IsEnabled = UseRegex.IsChecked != true;
        DotNewline.Visibility = UseRegex.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Counts again once the user pauses.</summary>
    public void Retry() { _typing.Stop(); _typing.Start(); }

    public void Remember()
    {
        Settings.Remember(S.FindHistory, What.Text);
        if (Tab is FindTab.Replace or FindTab.Files) Settings.Remember(S.ReplaceHistory, With.Text);
        if (Tab == FindTab.Files) { Settings.Remember(S.FolderHistory, Folder.Text); Settings.Remember(S.FilterHistory, Filters.Text); }
        S.Save();
    }

    public void Open(FindTab tab, string? text)
    {
        Visibility = Visibility.Visible;
        (tab switch { FindTab.Replace => TabReplace, FindTab.Files => TabFiles, FindTab.Mark => TabMark, _ => TabFind }).IsChecked = true;
        // A multi-line selection is where to search, not what to search.
        bool block = text != null && text.AsSpan().ContainsAny('\r', '\n');
        InSelection.IsChecked = block && tab != FindTab.Files;
        if (!string.IsNullOrEmpty(text) && !block && text.Length < 1000) What.Text = text;
        if (tab == FindTab.Files && Folder.Text.Length == 0) OnCurrentFolder(this, null!);
        Say("");
        Dispatcher.BeginInvoke(FocusWhat, DispatcherPriority.Input);
        Retry();
    }

    public void FocusWhat()
    {
        What.Focus();
        if (What.Template?.FindName("PART_EditableTextBox", What) is TextBox t) { t.Focus(); t.SelectAll(); }
    }

    public void Say(string text, bool error = false)
    {
        Message.Text = text;
        Message.SetResourceReference(TextBlock.ForegroundProperty, error ? "Danger" : "Muted");
    }

    void OnTab(object sender, RoutedEventArgs e)
    {
        if (FilesRow == null) return; // still loading the XAML
        static Visibility If(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
        With.Visibility = ReplaceButtons.Visibility = If(Tab is FindTab.Replace or FindTab.Files);
        ReplaceOne.Visibility = ReplaceAll.Visibility = ReplaceOpen.Visibility = If(Tab == FindTab.Replace);
        ReplaceFiles.Visibility = FilesRow.Visibility = If(Tab == FindTab.Files);
        WithLabel.Visibility = With.Visibility;
        FolderLabel.Visibility = FilesRow.Visibility;
        FindButtons.Visibility = If(Tab == FindTab.Find);
        MarkButtons.Visibility = If(Tab == FindTab.Mark);
        InSelection.Visibility = Previous.Visibility = Next.Visibility = Wrap.Visibility = If(Tab != FindTab.Files);
        Say("");
        if (IsVisible) Retry();
    }

    void OnEnter(ComboBox box)
    {
        if (Tab == FindTab.Files) OnFindFiles(this, null!);
        else if (Tab == FindTab.Mark) W.MarkAll();
        else if (box == With) W.ReplaceOne();
        else W.FindNext(Keyboard.Modifiers != ModifierKeys.Shift);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        if (Keyboard.Modifiers != ModifierKeys.Alt) return;
        ToggleButton? t = e.SystemKey switch { Key.C => MatchCase, Key.W => WholeWord, Key.E => Extended, Key.R => UseRegex, Key.S => InSelection, _ => null };
        if (t == null) return;
        if (t.IsEnabled) { t.IsChecked = t.IsChecked != true; Store(); Retry(); }
        e.Handled = true;
    }

    public void Close() { Visibility = Visibility.Collapsed; W.CancelSearch(); W.FocusEditor(); }

    void OnClose(object s, RoutedEventArgs e) => Close();
    void OnNext(object s, RoutedEventArgs e) => W.FindNext(true);
    void OnPrevious(object s, RoutedEventArgs e) => W.FindNext(false);
    void OnReplace(object s, RoutedEventArgs e) => W.ReplaceOne();
    void OnReplaceAll(object s, RoutedEventArgs e) => W.ReplaceAllIn([W.Doc!]);
    void OnReplaceOpen(object s, RoutedEventArgs e) => W.ReplaceAllIn(W.AllDocs, confirm: true);
    void OnFindAll(object s, RoutedEventArgs e) => W.FindAllIn([W.Doc!]);
    void OnFindAllOpen(object s, RoutedEventArgs e) => W.FindAllIn(W.AllDocs);
    void OnSelectAll(object s, RoutedEventArgs e) => W.SelectAllMatches();
    void OnMark(object s, RoutedEventArgs e) => W.MarkAll();
    void OnClearMarks(object s, RoutedEventArgs e) => W.ClearMarks();
    void OnCopyMarked(object s, RoutedEventArgs e) => W.CopyStyled(Editor.IndFind);
    void OnFindFiles(object s, RoutedEventArgs e) => W.FindInFiles(Folder.Text, Filters.Text, null);
    void OnReplaceFiles(object s, RoutedEventArgs e) => W.FindInFiles(Folder.Text, Filters.Text, With.Text);
    void OnSwap(object s, RoutedEventArgs e) => (What.Text, With.Text) = (With.Text, What.Text);
    void OnCurrentFolder(object s, RoutedEventArgs e) { if (Path.GetDirectoryName(W.Doc?.Path) is { } d) Folder.Text = d; }

    void OnBrowse(object s, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Search in folder", InitialDirectory = Directory.Exists(Folder.Text) ? Folder.Text : "" };
        if (d.ShowDialog(W) == true) Folder.Text = d.FolderName;
    }

    public void SearchFolder(string folder) { Open(FindTab.Files, null); Folder.Text = folder; }
}
