namespace Calepin;

/// <summary>One thing the user can do. It feeds the menus, the command search, the shortcuts and their editor.</summary>
/// <param name="Menu">Menu path, e.g. "Edit/Convert case".</param>
/// <param name="Keys">Default shortcuts separated by " | ".</param>
/// <param name="EditorOnly">The shortcut only works while typing in the text: elsewhere it has its usual meaning (Ctrl+V in a search box).</param>
public sealed record Command(string Menu, string Title, string Keys, Action Run, Func<bool>? Checked = null, Func<bool>? Enabled = null, bool EditorOnly = false)
{
    public string Id { get; } = Menu + "/" + MainWindow.Plain(Title);
}

public partial class MainWindow
{
    readonly List<Command> _commands = [];
    public IReadOnlyList<Command> Commands => _commands;
    Command Find(string id) => _commands.Find(c => c.Id == id) ?? throw new KeyNotFoundException(id);
    public static string Plain(string title) => title.Replace("_", "");

    void OnPalette(object sender, RoutedEventArgs e) => new Palette(this).Show();

    void BuildCommands()
    {
        string menu = "";
        void C(string title, string keys, Action run, Func<bool>? on = null, Func<bool>? enabled = null) => _commands.Add(new(menu, title, keys, run, on, enabled));
        // Commands whose keys mean something else in a text box.
        void T(string title, string keys, Action run, Func<bool>? on = null, Func<bool>? enabled = null) => _commands.Add(new(menu, title, keys, run, on, enabled, true));
        void Sep() => _commands.Add(new(menu, "-", "", () => { }));
        bool HasPath() => Doc?.Path != null;
        bool Sel() => E.HasSelection;

        // ---- File
        menu = "File";
        C("_New", "Ctrl+N", NewDocument);
        C("_Open...", "Ctrl+O", OpenDialog);
        C("Open _folder...", "", OpenFolder);
        menu = "File/Recent files";
        C("Reopen last closed file", "Ctrl+Shift+T", RestoreClosed);
        C("Open all recent files", "", () => OpenMany(S.Recent.Where(File.Exists).ToList()));
        C("Clear this list", "", () => { S.Recent.Clear(); S.Save(); });
        menu = "File/Open containing folder";
        C("Explorer", "", () => ShowInExplorer(Doc!.Path!), enabled: HasPath);
        C("Command prompt", "", () => Shell("cmd.exe", Path.GetDirectoryName(Doc!.Path)!), enabled: HasPath);
        C("PowerShell", "", () => Shell("powershell.exe", Path.GetDirectoryName(Doc!.Path)!), enabled: HasPath);
        C("Folder panel", "", () => AddFolder(Path.GetDirectoryName(Doc!.Path)!), enabled: HasPath);
        menu = "File";
        C("Open in _default app", "", () => About.Open(Doc!.Path!), enabled: HasPath);
        Sep();
        C("_Save", "Ctrl+S", () => Save(Doc!));
        C("Save _as...", "Ctrl+Alt+S", () => SaveAs(Doc!));
        C("Save a cop_y as...", "", () => SaveAs(Doc!, copy: true));
        C("Sav_e all", "Ctrl+Shift+S", SaveAll);
        C("_Rename...", "", Rename);
        C("Re_load from disk", "Ctrl+R", ReloadCommand, enabled: HasPath);
        Sep();
        C("_Close", "Ctrl+W | Ctrl+F4", () => CloseTab(P, Doc!));
        C("Close all", "Ctrl+Shift+W", () => CloseMany(AllDocs));
        menu = "File/Close multiple";
        C("All but this one", "", () => CloseMany(AllDocs.Where(d => d != Doc)));
        C("All but pinned", "", () => CloseMany(AllDocs.Where(d => !d.Pinned)));
        C("All to the left", "", () => CloseMany(P.Docs.Take(P.Docs.IndexOf(Doc!))));
        C("All to the right", "", () => CloseMany(P.Docs.Skip(P.Docs.IndexOf(Doc!) + 1)));
        C("All unchanged", "", () => CloseMany(AllDocs.Where(d => !d.Dirty)));
        menu = "File";
        C("Move to Recycle _Bin", "", Recycle, enabled: HasPath);
        Sep();
        C("Load sess_ion...", "", LoadSessionDialog);
        C("Save session...", "", SaveSessionDialog);
        Sep();
        C("_Print...", "Ctrl+P", () => Printing.Print(this, Doc!, true));
        C("Print preview...", "", () => Printing.Preview(this, Doc!));
        C("Print no_w", "", () => Printing.Print(this, Doc!, false));
        Sep();
        C("E_xit", "Alt+F4", Close);

        // ---- Edit
        menu = "Edit";
        T("_Undo", "Ctrl+Z | Alt+Back", () => E.Send(SCI_UNDO), enabled: () => E.Send(SCI_CANUNDO) != 0);
        T("_Redo", "Ctrl+Y | Ctrl+Shift+Z", () => E.Send(SCI_REDO), enabled: () => E.Send(SCI_CANREDO) != 0);
        Sep();
        T("Cu_t", "Ctrl+X | Shift+Delete", () => CutOrCopy(true));
        T("_Copy", "Ctrl+C | Ctrl+Insert", () => CutOrCopy(false));
        T("Copy _link", "", () => ClipText.Set(LinkAtCaret() ?? ""), enabled: () => LinkAtCaret() != null);
        T("_Paste", "Ctrl+V | Shift+Insert", () => E.Send(SCI_PASTE));
        T("_Delete", "", () => E.Send(SCI_CLEAR));
        T("Select _all", "Ctrl+A", () => E.Send(SCI_SELECTALL));
        T("Begin/End _select", "Ctrl+Shift+B", () => BeginEndSelect(false), () => _selectFrom >= 0 && !_selectColumn);
        T("Begin/End select in column mode", "Alt+Shift+B", () => BeginEndSelect(true), () => _selectFrom >= 0 && _selectColumn);
        Sep();
        menu = "Edit/Insert";
        T("Date and time (short)", "", () => InsertDate("g"));
        T("Date and time (long)", "", () => InsertDate("f"));
        T("Date and time (custom)", "", () => InsertDate(S.DateFormat));
        menu = "Edit/Copy to clipboard";
        C("File path", "", () => ClipText.Set(Doc!.Path ?? Doc.Name));
        C("File name", "", () => ClipText.Set(Doc!.Name));
        C("Folder path", "", () => ClipText.Set(Path.GetDirectoryName(Doc!.Path) ?? ""), enabled: HasPath);
        C("All file names", "", () => ClipText.Set(string.Join("\r\n", AllDocs.Select(d => d.Name))));
        C("All file paths", "", () => ClipText.Set(string.Join("\r\n", AllDocs.Select(d => d.Path ?? d.Name))));
        menu = "Edit/Indent";
        T("Increase line indent", "", () => E.Send(E.LineOf(E.SelStart) == E.LineOf(E.SelEnd) ? SCI_LINEINDENT : SCI_TAB));
        T("Decrease line indent", "", () => E.Send(E.LineOf(E.SelStart) == E.LineOf(E.SelEnd) ? SCI_LINEDEDENT : SCI_BACKTAB));
        menu = "Edit/Convert case";
        T("UPPERCASE", "Ctrl+Shift+U", () => MapText(TextOps.Upper));
        T("lowercase", "Ctrl+U", () => MapText(TextOps.Lower));
        T("Proper Case", "Alt+U", () => MapText(s => TextOps.Proper(s, false)));
        T("Proper Case (blend)", "Alt+Shift+U", () => MapText(s => TextOps.Proper(s, true)));
        T("Sentence case", "Ctrl+Alt+U", () => MapText(s => TextOps.Sentence(s, false)));
        T("Sentence case (blend)", "Ctrl+Alt+Shift+U", () => MapText(s => TextOps.Sentence(s, true)));
        T("iNVERT cASE", "", () => MapText(TextOps.Invert));
        T("ranDOm CasE", "", () => MapText(TextOps.RandomCase));
        menu = "Edit/Line operations";
        T("Duplicate line or selection", "Ctrl+D", () => E.Send(SCI_SELECTIONDUPLICATE));
        T("Delete line", "Ctrl+Shift+L", () => E.Send(SCI_LINEDELETE));
        T("Cut line", "Ctrl+L", () => E.Send(SCI_LINECUT));
        T("Swap with line above", "Ctrl+T", () => E.Send(SCI_LINETRANSPOSE));
        T("Move up", "Ctrl+Shift+Up", () => E.Send(SCI_MOVESELECTEDLINESUP));
        T("Move down", "Ctrl+Shift+Down", () => E.Send(SCI_MOVESELECTEDLINESDOWN));
        Sep();
        T("Split lines", "Ctrl+I", SplitLines);
        T("Join lines", "Ctrl+J", JoinLines);
        T("Insert blank line above", "Ctrl+Alt+Enter", () => InsertLine(true));
        T("Insert blank line below", "Ctrl+Alt+Shift+Enter", () => InsertLine(false));
        Sep();
        T("Remove duplicate lines", "", () => MapLines(l => l.Distinct(StringComparer.Ordinal)));
        T("Remove consecutive duplicate lines", "", () => MapLines(TextOps.RemoveConsecutiveDuplicates));
        T("Remove empty lines", "", () => MapLines(l => l.Where(x => x.Length > 0)));
        T("Remove empty lines (with blanks)", "", () => MapLines(l => l.Where(x => !string.IsNullOrWhiteSpace(x))));
        menu = "Edit/Sort lines";
        foreach (var (name, kind) in new[] { ("A to Z", TextOps.Sort.Ordinal), ("A to Z, ignore case", TextOps.Sort.IgnoreCase), ("A to Z, my language", TextOps.Sort.Locale), ("By length", TextOps.Sort.Length), ("As integers", TextOps.Sort.Integer), ("As decimals (comma)", TextOps.Sort.DecimalComma), ("As decimals (dot)", TextOps.Sort.DecimalDot) })
        {
            T(name + ", ascending", "", () => Sort(kind, false));
            T(name + ", descending", "", () => Sort(kind, true));
        }
        Sep();
        T("Reverse order", "", () => MapLines(l => l.AsEnumerable().Reverse()));
        T("Randomize order", "", () => MapLines(TextOps.Shuffle));
        menu = "Edit/Blank operations";
        T("Trim trailing space", "", () => EachLine(TextOps.TrimEnd));
        T("Trim leading space", "", () => EachLine(TextOps.TrimStart));
        T("Trim leading and trailing space", "", () => EachLine(TextOps.TrimBoth));
        T("Line ends to space", "", () => MapLines(l => [string.Join(" ", l)]));
        T("Trim both and line ends to space", "", () => MapLines(l => [string.Join(" ", l.Select(TextOps.TrimBoth))]));
        Sep();
        T("Tabs to spaces", "", () => EachLine(l => TextOps.TabsToSpaces(l, S.TabWidth)));
        T("Spaces to tabs (all)", "", () => EachLine(l => TextOps.SpacesToTabs(l, S.TabWidth, false)));
        T("Spaces to tabs (leading)", "", () => EachLine(l => TextOps.SpacesToTabs(l, S.TabWidth, true)));
        menu = "Edit/Line endings";
        C("Windows (CR LF)", "", () => ConvertEol(SC_EOL_CRLF), () => E.Send(SCI_GETEOLMODE) == SC_EOL_CRLF);
        C("Unix (LF)", "", () => ConvertEol(SC_EOL_LF), () => E.Send(SCI_GETEOLMODE) == SC_EOL_LF);
        C("Macintosh (CR)", "", () => ConvertEol(SC_EOL_CR), () => E.Send(SCI_GETEOLMODE) == SC_EOL_CR);
        menu = "Edit/Auto-completion";
        T("Complete word", "Ctrl+Enter | Ctrl+Space", () => CompleteWord(E, quiet: false));
        T("Complete path", "Ctrl+Alt+Space", CompletePath);
        menu = "Edit/Paste special";
        T("Paste HTML content", "", () => PasteFormat(DataFormats.Html));
        T("Paste RTF content", "", () => PasteFormat(DataFormats.Rtf));
        Sep();
        T("Copy binary content", "", () => CopyBinary(false), enabled: Sel);
        T("Cut binary content", "", () => CopyBinary(true), enabled: Sel);
        T("Paste binary content", "", PasteBinary);
        menu = "Edit/On selection";
        T("Open file", "", () => OpenSelection(false), enabled: Sel);
        T("Open containing folder", "", () => OpenSelection(true), enabled: Sel);
        T("Redact with \u2588", "", () => MapText(s => TextOps.Redact(s, '\u2588')), enabled: Sel);
        T("Redact with \u25CF", "", () => MapText(s => TextOps.Redact(s, '\u25CF')), enabled: Sel);
        T("Search on Internet", "", SearchOnline);
        menu = "Edit/Multi-select/All matches";
        T("Ignore case and whole word", "", () => MultiSelect(true, false, false));
        T("Match case only", "", () => MultiSelect(true, true, false));
        T("Match whole word only", "", () => MultiSelect(true, false, true));
        T("Match case and whole word", "", () => MultiSelect(true, true, true));
        menu = "Edit/Multi-select/Next match";
        T("Ignore case and whole word", "Alt+J", () => MultiSelect(false, false, false));
        T("Match case only", "", () => MultiSelect(false, true, false));
        T("Match whole word only", "", () => MultiSelect(false, false, true));
        T("Match case and whole word", "", () => MultiSelect(false, true, true));
        menu = "Edit/Multi-select";
        T("Undo the last one added", "Alt+Shift+J", UndoMultiSelect);
        T("Skip this one and go to the next", "", SkipMultiSelect);
        menu = "Edit";
        Sep();
        T("Colum_n editor...", "Alt+C", ColumnEditor);
        C("Column mode...", "", () => Dialog.Tell(this, "Column mode", "Select a rectangle with Alt + mouse drag, or with Alt + Shift + arrow keys. Typing then writes on every line of it.\n\nCtrl + click adds more carets."));
        menu = "Edit/Read-only";
        C("This document", "", () => { Doc!.UserReadOnly = !Doc.UserReadOnly; if (!Doc.UserReadOnly) Doc.Lossy &= Doc.FileReadOnly; Doc.ApplyReadOnly(); }, () => Doc!.UserReadOnly || Doc.Lossy);
        C("All documents", "", () => SetAllReadOnly(true));
        C("Clear for all documents", "", () => SetAllReadOnly(false));
        C("Attribute in Windows", "", ToggleFileReadOnly, () => Doc!.FileReadOnly, HasPath);

        // ---- Search
        menu = "Search";
        C("_Find...", "Ctrl+F", () => OpenFind(FindTab.Find));
        C("Find in f_iles...", "Ctrl+Shift+F", () => OpenFind(FindTab.Files));
        C("Find _next", "F3", () => RepeatFind(true));
        C("Find _previous", "Shift+F3", () => RepeatFind(false));
        C("_Select and find next", "Ctrl+F3", () => SelectAndFind(true));
        C("Select and find previous", "Ctrl+Shift+F3", () => SelectAndFind(false));
        C("Find word next (without the panel)", "Ctrl+Alt+F3", () => VolatileFind(true));
        C("Find word previous (without the panel)", "Ctrl+Alt+Shift+F3", () => VolatileFind(false));
        C("_Replace...", "Ctrl+H", () => OpenFind(FindTab.Replace));
        C("Incremental search", "Ctrl+Alt+I", () => OpenFind(FindTab.Find));
        Sep();
        C("Search results _window", "F7", () => ShowResults(!Results.IsVisible), () => Results.IsVisible);
        C("Next search result", "F4", () => Results.Step(1));
        C("Previous search result", "Shift+F4", () => Results.Step(-1));
        Sep();
        C("_Go to...", "Ctrl+G", () => { var d = new GoToDialog(this, E); d.ShowDialog(); if (d.Target >= 0) E.GoTo(d.Target); FocusEditor(); });
        T("Go to _matching brace", "Ctrl+B", () => GoToBrace(false));
        T("Select all in-between {} [] or ()", "Ctrl+Alt+B", () => GoToBrace(true));
        Sep();
        C("Mar_k...", "Ctrl+M", () => OpenFind(FindTab.Mark));
        menu = "Search/Change history";
        C("Go to next change", "", () => JumpChange(true));
        C("Go to previous change", "", () => JumpChange(false));
        C("Clear change history", "", ClearChangeHistory);
        string[] nth = ["1st", "2nd", "3rd", "4th", "5th"];
        menu = "Search/Style all occurrences";
        for (int i = 0; i < 5; i++) { int n = i; T($"Using {nth[i]} style", "", () => StyleToken(n, true)); }
        menu = "Search/Style one occurrence";
        for (int i = 0; i < 5; i++) { int n = i; T($"Using {nth[i]} style", "", () => StyleToken(n, false)); }
        menu = "Search/Clear style";
        for (int i = 0; i < 5; i++) { int n = i; T($"Clear {nth[i]} style", "", () => ClearStyle(n)); }
        T("Clear all styles", "", () => ClearStyle(null));
        menu = "Search/Jump down";
        for (int i = 0; i < 5; i++) { int n = i; T($"{nth[i]} style", $"Ctrl+{i + 1}", () => JumpToStyle(Editor.IndStyle1 + n, true)); }
        T("Find mark style", "Ctrl+0", () => JumpToStyle(Editor.IndFind, true));
        menu = "Search/Jump up";
        for (int i = 0; i < 5; i++) { int n = i; T($"{nth[i]} style", $"Ctrl+Shift+{i + 1}", () => JumpToStyle(Editor.IndStyle1 + n, false)); }
        T("Find mark style", "Ctrl+Shift+0", () => JumpToStyle(Editor.IndFind, false));
        menu = "Search/Copy styled text";
        for (int i = 0; i < 5; i++) { int n = i; T($"{nth[i]} style", "", () => CopyStyled(Editor.IndStyle1 + n)); }
        T("All styles", "", () => CopyStyled([.. Enumerable.Range(Editor.IndStyle1, 5)]));
        T("Find mark style", "", () => CopyStyled(Editor.IndFind));
        menu = "Search/Bookmarks";
        C("Toggle bookmark", "Ctrl+F2", () => ToggleBookmark(E, E.CaretLine));
        C("Next bookmark", "F2", () => JumpBookmark(true));
        C("Previous bookmark", "Shift+F2", () => JumpBookmark(false));
        C("Clear all bookmarks", "Ctrl+Shift+F2", () => E.Send(SCI_MARKERDELETEALL, Editor.MarkBookmark));
        Sep();
        C("Cut bookmarked lines", "", () => ClipText.Set(MarkedText(true)));
        C("Copy bookmarked lines", "", () => ClipText.Set(MarkedText(false)));
        C("Paste over bookmarked lines", "", PasteOverMarked);
        C("Remove bookmarked lines", "", () => RemoveLines([.. E.MarkedLines(Editor.MarkBookmark)]));
        C("Remove lines without bookmark", "", () => RemoveLines([.. Enumerable.Range(0, E.LineCount).Where(l => !E.HasMark(l, Editor.MarkBookmark))]));
        C("Invert bookmarks", "", InvertBookmarks);
        menu = "Search";
        C("Find characters in rang_e...", "", FindCharRange);

        // ---- View
        menu = "View";
        C("_Word wrap", "Alt+Z", () => Toggle(ref S.WordWrap), () => S.WordWrap);
        menu = "View/Show symbols";
        C("Spaces and tabs", "", () => Toggle(ref S.ShowSpaces), () => S.ShowSpaces);
        C("Line ends", "", () => Toggle(ref S.ShowEol), () => S.ShowEol);
        C("Non-printing characters", "", () => Toggle(ref S.ShowNonPrinting), () => S.ShowNonPrinting);
        C("Control characters and Unicode line ends", "", () => Toggle(ref S.ShowControl), () => S.ShowControl);
        C("All characters", "", ToggleAllSymbols, () => AllSymbols);
        Sep();
        C("Indent guide", "", () => Toggle(ref S.IndentGuides), () => S.IndentGuides);
        C("Wrap symbol", "", () => Toggle(ref S.WrapSymbols), () => S.WrapSymbols);
        menu = "View/Zoom";
        C("Zoom in", "Ctrl+Add | Ctrl+OemPlus", () => E.Send(SCI_ZOOMIN));
        C("Zoom out", "Ctrl+Subtract | Ctrl+OemMinus", () => E.Send(SCI_ZOOMOUT));
        C("Restore default zoom", "Ctrl+Divide", () => E.Send(SCI_SETZOOM, 0));
        menu = "View";
        Sep();
        C("_Side panel", "Ctrl+Alt+P", () => ShowSide(S.SidePage), () => S.SideOpen);
        C("_Folder panel", "", () => ShowSide("Folder"), () => S.SideOpen && S.SidePage == "Folder");
        C("Document _list", "", () => ShowSide("Documents"), () => S.SideOpen && S.SidePage == "Documents");
        C("Character _panel", "", () => ShowSide("Characters"), () => S.SideOpen && S.SidePage == "Characters");
        C("Clip_board history", "", () => ShowSide("Clipboard"), () => S.SideOpen && S.SidePage == "Clipboard");
        C("Document _map", "", () => { S.MapOpen = !S.MapOpen; S.Save(); ApplyViewState(); }, () => S.MapOpen);
        Sep();
        menu = "View/Move or clone document";
        C("Move to other view", "", () => MoveToOtherView(Doc!, P), enabled: () => IsSplit || P.Docs.Count > 1);
        C("Clone to other view", "", CloneToOtherView);
        C("Move to new window", "", () => OpenInNewWindow(true), enabled: HasPath);
        C("Open in new window", "", () => OpenInNewWindow(false), enabled: HasPath);
        menu = "View/Two views";
        C("Focus the other view", "F8", FocusOtherView, enabled: () => IsSplit);
        C("One above the other", "", () => { _stacked = !_stacked; LayoutPanes(); }, () => _stacked);
        C("Scroll together vertically", "", () => ToggleSync(true), () => _syncV);
        C("Scroll together horizontally", "", () => ToggleSync(false), () => _syncH);
        menu = "View";
        menu = "View/Folding";
        bool Folds() => Doc!.Language != null && S.Folding;
        C("Fold all", "Alt+0", () => E.FoldAll(true), enabled: Folds);
        C("Unfold all", "Alt+Shift+0", () => E.FoldAll(false), enabled: Folds);
        C("Fold current block", "Ctrl+Alt+F", () => E.FoldCurrent(true), enabled: Folds);
        C("Unfold current block", "Ctrl+Alt+Shift+F", () => E.FoldCurrent(false), enabled: Folds);
        menu = "View/Folding/Fold level";
        for (int i = 0; i < 8; i++) { int n = i; C($"Level {i + 1}", $"Alt+{i + 1}", () => E.FoldLevel(n, true), enabled: Folds); }
        menu = "View/Folding/Unfold level";
        for (int i = 0; i < 8; i++) { int n = i; C($"Level {i + 1}", $"Alt+Shift+{i + 1}", () => E.FoldLevel(n, false), enabled: Folds); }
        menu = "View";
        C("_Hide lines", "Alt+H", HideLines);
        C("Show hidden lines", "", ShowAllHidden);
        C("Text direction right to left", "Ctrl+Alt+R", () => SetRtl(true), () => IsRtl);
        C("Text direction left to right", "Ctrl+Alt+L", () => SetRtl(false), () => !IsRtl);
        Sep();
        C("Mo_nitoring (tail -f)", "", () => SetMonitoring(Doc!, !Doc!.Monitoring), () => Doc!.Monitoring, HasPath);
        C("S_ummary...", "", Summary);
        Sep();
        C("_Dark mode", "", CycleTheme, () => Theme.Current.Dark);
        C("Always on _top", "", () => { S.AlwaysOnTop = !S.AlwaysOnTop; Topmost = S.AlwaysOnTop; S.Save(); }, () => S.AlwaysOnTop);
        C("Full s_creen", "F11", () => SetFullScreen(!_fullScreen), () => _fullScreen);
        C("P_ost-it", "F12", () => SetPostIt(!_postIt), () => _postIt);
        C("D_istraction free", "", () => SetDistractionFree(!_distractionFree), () => _distractionFree);

        // ---- Encoding
        foreach (var (path, act) in new (string, Action<TextFormat>)[] { ("Encoding/Reopen as", Reinterpret), ("Encoding/Convert to", ConvertTo) })
        {
            menu = path;
            foreach (var f in TextFormat.Main) C(f.Name, "", () => act(f), () => Doc!.Format == f);
            Sep();
            foreach (var (group, items) in TextFormat.CharacterSets)
            {
                menu = path + "/" + group;
                foreach (var f in items) C(f.Name, "", () => act(f), () => Doc!.Format == f);
            }
        }

        // ---- Language
        menu = "Language";
        C("Normal text", "", () => PickLanguage(null), () => Doc!.Language == null);
        Sep();
        foreach (var l in Languages.All) { menu = "Language/" + char.ToUpperInvariant(l.Name[0]); C(l.Name, "", () => PickLanguage(l), () => Doc!.Language == l); }

        // ---- Tools
        menu = "Tools/JSON";
        T("Format", "Ctrl+Alt+Shift+M", () => RewriteJson(true));
        T("Compact", "Ctrl+Alt+Shift+C", () => RewriteJson(false));
        C("Check", "Ctrl+Alt+Shift+J", CheckJson);
        menu = "Tools";
        C("_Checksums...", "", () => new HashDialog(this, E.SelectedText).ShowDialog());
        menu = "Tools/Copy checksum of selection";
        foreach (var name in HashDialog.Names) C(name, "", () => ClipText.Set(HashDialog.Hash(name, Encoding.UTF8.GetBytes(E.SelectedText))), enabled: Sel);
        menu = "Tools";
        Sep();
        C("_Preferences...", "Ctrl+OemComma", () => new SettingsWindow(this, 0).ShowDialog());
        C("_Keyboard shortcuts...", "", () => new SettingsWindow(this, SettingsWindow.Shortcuts).ShowDialog());

        // ---- Window
        menu = "Window";
        C("_Next tab", "Ctrl+PageDown", () => StepTab(1));
        C("_Previous tab", "Ctrl+PageUp", () => StepTab(-1));
        C("Recent tab", "Ctrl+Tab", () => SwitchTabs(false));
        C("Oldest tab", "Ctrl+Shift+Tab", () => SwitchTabs(true));
        menu = "Window/Go to tab";
        C("First tab", "", () => GoToTab(0));
        C("Last tab", "", () => GoToTab(P.Docs.Count - 1));
        for (int i = 0; i < 9; i++) { int n = i; C($"Tab {i + 1}", $"Ctrl+NumPad{i + 1}", () => GoToTab(n)); }
        menu = "Window/Move tab";
        C("Forward", "Ctrl+Shift+PageDown", () => MoveTab(P.Docs.IndexOf(Doc!) + 1));
        C("Backward", "Ctrl+Shift+PageUp", () => MoveTab(P.Docs.IndexOf(Doc!) - 1));
        C("To start", "", () => MoveTab(0));
        C("To end", "", () => MoveTab(int.MaxValue));
        menu = "Window/Tab color";
        for (int i = 1; i <= 5; i++) { int n = i; C($"Color {i}", "", () => Doc!.ColorIndex = n, () => Doc!.ColorIndex == n); }
        C("No color", "", () => Doc!.ColorIndex = 0, () => Doc!.ColorIndex == 0);
        menu = "Window/Sort tabs";
        C("Name A to Z", "", () => SortTabs(d => d.Name.ToUpperInvariant()));
        C("Name Z to A", "", () => SortTabs(d => d.Name.ToUpperInvariant(), true));
        C("Path A to Z", "", () => SortTabs(d => (d.Path ?? "").ToUpperInvariant()));
        C("Path Z to A", "", () => SortTabs(d => (d.Path ?? "").ToUpperInvariant(), true));
        C("Type A to Z", "", () => SortTabs(d => Path.GetExtension(d.Name).ToUpperInvariant()));
        C("Type Z to A", "", () => SortTabs(d => Path.GetExtension(d.Name).ToUpperInvariant(), true));
        C("Smallest first", "", () => SortTabs(d => SizeOf(d)));
        C("Largest first", "", () => SortTabs(d => SizeOf(d), true));
        C("Oldest first", "", () => SortTabs(d => TimeOf(d)));
        C("Newest first", "", () => SortTabs(d => TimeOf(d), true));
        menu = "Window";
        C("Pin _tab", "", Pin, () => Doc!.Pinned);
        C("_Windows...", "", () => new DocumentsDialog(this, AllDocs.ToList()).ShowDialog());

        // ---- Help
        menu = "Help";
        C("_Search commands", "F1 | Ctrl+Shift+P", () => new Palette(this).Show());
        C("Command _line options...", "", () => Dialog.Tell(this, "Command line", Args.Help));
        Sep();
        C("_Website", "", () => About.Open(About.Site));
        C("_Report a problem", "", () => About.Open(About.Repo + "/issues"));
        Sep();
        C("Check for _updates...", "", () => _ = CheckForUpdate(quiet: false));
        C("_About Calepin", "", () => About.Show(this));

        BindKeys();
    }

    void SetAllReadOnly(bool on) { foreach (var d in AllDocs) { d.UserReadOnly = on; d.ApplyReadOnly(); } }

    void ToggleFileReadOnly()
    {
        try { File.SetAttributes(Doc!.Path!, File.GetAttributes(Doc.Path!) ^ FileAttributes.ReadOnly); NoteDiskState(Doc); Doc.ApplyReadOnly(); }
        catch (Exception e) when (Files.IsFileError(e)) { Dialog.Tell(this, "Could not change the attribute", e.Message); }
    }

    // ---- Shortcuts -------------------------------------------------------------------------------------------

    static readonly Dictionary<string, Key> KeyNames = new(StringComparer.OrdinalIgnoreCase) { ["Enter"] = Key.Enter, ["Esc"] = Key.Escape, ["PageDown"] = Key.PageDown, ["PageUp"] = Key.PageUp, ["Space"] = Key.Space };

    public static (Key, ModifierKeys)? ParseKeys(string text)
    {
        var mods = ModifierKeys.None;
        var parts = text.Trim().Split('+');
        foreach (var p in parts[..^1])
            mods |= p switch { "Ctrl" => ModifierKeys.Control, "Shift" => ModifierKeys.Shift, "Alt" => ModifierKeys.Alt, _ => 0 };
        var name = parts[^1];
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) name = "D" + name;
        return KeyNames.TryGetValue(name, out var k) || Enum.TryParse(name, true, out k) && k != Key.None ? (k, mods) : null;
    }

    public static string FormatKeys(Key k, ModifierKeys m)
    {
        var name = k switch { >= Key.D0 and <= Key.D9 => ((char)('0' + (k - Key.D0))).ToString(), Key.Return => "Enter", Key.Prior => "PageUp", Key.Next => "PageDown", Key.Escape => "Esc", _ => k.ToString() };
        return (m.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (m.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (m.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + name;
    }

    public static string KeysOf(Command c) => S.Shortcuts.TryGetValue(c.Id, out var k) ? k : c.Keys;

    /// <summary>The first shortcut, as written in menus.</summary>
    public static string KeyText(Command c) => KeysOf(c).Split('|')[0].Trim()
        .Replace("OemPlus", "+").Replace("OemMinus", "-").Replace("OemComma", ",").Replace("OemPeriod", ".").Replace("NumPad", "Num ").Replace("Subtract", "Num -").Replace("Divide", "Num /").Replace("Add", "Num +").Replace("Back", "Backspace").Replace("Delete", "Del").Replace("Insert", "Ins");

    void BindKeys()
    {
        _keys.Clear();
        foreach (var c in _commands)
            foreach (var part in KeysOf(c).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (ParseKeys(part) is { } k) _keys[k] = c;
    }
}
