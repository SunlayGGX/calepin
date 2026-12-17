using System.Runtime.InteropServices;
using static Calepin.Native;

namespace Calepin;

/// <summary>One Scintilla window. Positions are UTF-8 byte offsets, as Scintilla counts them; documents stay under 2 GB.</summary>
public sealed unsafe class Editor : IDisposable
{
    public const int MarkBookmark = 1, MarkHidden = 2;
    public const int IndSmart = 8, IndFind = 9, IndUrl = 10, IndStyle1 = 11; // 11..15 = the five token styles
    const int MarginNumbers = 0, MarginMarks = 1, MarginChanges = 2, MarginFold = 3, MarginLine = 4;

    static readonly Dictionary<nint, Editor> Map = [];
    static readonly nint Library = LoadLibrary(Path.Combine(AppContext.BaseDirectory, "Scintilla.dll"));

    public readonly nint Hwnd;
    readonly delegate* unmanaged<nint, uint, nint, nint, nint> _call;
    readonly nint _self;

    public Document Doc { get; }
    /// <summary>Text changed, caret moved, char typed, margin clicked...: every Scintilla notification.</summary>
    public event Action<Editor, SCNotification>? Notified;
    public static Action<string[]>? FilesDropped;

    public static Editor? FromHwnd(nint hwnd) => Map.GetValueOrDefault(hwnd);

    public Editor(Document doc, Editor? shareTextWith = null)
    {
        if (Library == 0) throw new DllNotFoundException("Scintilla.dll is missing next to Calepin.exe. Reinstall Calepin.");
        Doc = doc;
        Hwnd = CreateWindowEx(0, "Scintilla", null, 0x40000000 | 0x02000000 /* WS_CHILD | WS_CLIPCHILDREN */, 0, 0, 100, 100, HostWindow.Parking, 0, GetModuleHandle(null), 0);
        if (Hwnd == 0) throw new InvalidOperationException("Could not create the editor window.");
        _call = (delegate* unmanaged<nint, uint, nint, nint, nint>)SendMessage(Hwnd, SCI_GETDIRECTFUNCTION, 0, 0);
        _self = SendMessage(Hwnd, SCI_GETDIRECTPOINTER, 0, 0);
        Map[Hwnd] = this;

        if (shareTextWith != null) Send(SCI_SETDOCPOINTER, 0, shareTextWith.SendPtr(SCI_GETDOCPOINTER));
        Setup();
        if (GetProp(Hwnd, "OleDropTargetInterface") is var p and not 0)
        {
            _textDrop = (IOleDropTarget)Marshal.GetObjectForIUnknown(p);
            RevokeDragDrop(Hwnd);
            RegisterDragDrop(Hwnd, new FileDropTarget(_textDrop, f => FilesDropped?.Invoke(f)));
        }
    }

    readonly IOleDropTarget? _textDrop;

    public void Dispose()
    {
        Map.Remove(Hwnd);
        RevokeDragDrop(Hwnd);
        // Scintilla frees this object with its window: the garbage collector must not touch it afterwards.
        if (_textDrop != null) Marshal.FinalReleaseComObject(_textDrop);
        DestroyWindow(Hwnd);
    }

    internal void Raise(in SCNotification n) => Notified?.Invoke(this, n);

    // ---- Calls -----------------------------------------------------------------------------------------------

    public int Send(int msg, nint w = 0, nint l = 0) => (int)_call(_self, (uint)msg, w, l);
    nint SendPtr(int msg, nint w = 0, nint l = 0) => _call(_self, (uint)msg, w, l);

    public int Send(int msg, nint w, string s)
    {
        fixed (byte* p = Encoding.UTF8.GetBytes(s + "\0")) return (int)_call(_self, (uint)msg, w, (nint)p);
    }

    public void SetProperty(string name, string value)
    {
        fixed (byte* n = Encoding.UTF8.GetBytes(name + "\0")) Send(SCI_SETPROPERTY, (nint)n, value);
    }

    public int Length => Send(SCI_GETLENGTH);
    public int Caret => Send(SCI_GETCURRENTPOS);
    public int Anchor => Send(SCI_GETANCHOR);
    public int SelStart => Send(SCI_GETSELECTIONSTART);
    public int SelEnd => Send(SCI_GETSELECTIONEND);
    public bool HasSelection => Send(SCI_GETSELECTIONEMPTY) == 0;
    public int LineCount => Send(SCI_GETLINECOUNT);
    public int LineOf(int pos) => Send(SCI_LINEFROMPOSITION, pos);
    public int LineStart(int line) => Send(SCI_POSITIONFROMLINE, line);
    public int LineEnd(int line) => Send(SCI_GETLINEENDPOSITION, line);
    public int CaretLine => LineOf(Caret);
    public bool ReadOnly { get => Send(SCI_GETREADONLY) != 0; set => Send(SCI_SETREADONLY, value ? 1 : 0); }
    public bool IsRectangular => Send(SCI_SELECTIONISRECTANGLE) != 0;
    public string Eol => Send(SCI_GETEOLMODE) switch { SC_EOL_CRLF => "\r\n", SC_EOL_CR => "\r", _ => "\n" };

    // ---- Text ------------------------------------------------------------------------------------------------

    string? _text;
    int _textVersion = -1;
    /// <summary>Goes up with every insertion and deletion.</summary>
    public int Version => Doc.TextVersion;

    /// <summary>The whole document. Cached until the next change, because searches ask for it repeatedly.</summary>
    public string Text
    {
        get
        {
            if (_text == null || _textVersion != Version) { _text = GetRange(0, Length); _textVersion = Version; }
            return _text;
        }
    }

    public ReadOnlySpan<byte> Bytes(int from, int to) => to <= from ? default : new((void*)SendPtr(SCI_GETRANGEPOINTER, from, to - from), to - from);
    public string GetRange(int from, int to) => Encoding.UTF8.GetString(Bytes(from, to));
    public string Line(int line) => GetRange(LineStart(line), LineEnd(line));
    public string SelectedText => IsRectangular || Send(SCI_GETSELECTIONS) > 1
        ? string.Join(Eol, Selections().Select(s => GetRange(s.Start, s.End))) : GetRange(SelStart, SelEnd);

    /// <summary>Byte offset of a UTF-16 index of <see cref="Text"/>.</summary>
    public int ToByte(int index) => Encoding.UTF8.GetByteCount(Text.AsSpan(0, index));
    public int ToIndex(int pos) => Encoding.UTF8.GetCharCount(Bytes(0, pos));

    public void SetText(byte[] utf8)
    {
        Send(SCI_CLEARALL);
        Append(utf8);
    }

    public void Append(ReadOnlySpan<byte> utf8) { fixed (byte* p = utf8) if (utf8.Length > 0) Send(SCI_APPENDTEXT, utf8.Length, (nint)p); }

    public void Replace(int from, int to, string text)
    {
        Send(SCI_SETTARGETRANGE, from, to);
        var b = Encoding.UTF8.GetBytes(text);
        fixed (byte* p = b) Send(SCI_REPLACETARGET, b.Length, (nint)p);
    }

    /// <summary>Groups changes into one undo step.</summary>
    public void Edit(Action action)
    {
        Send(SCI_BEGINUNDOACTION);
        try { action(); }
        finally { Send(SCI_ENDUNDOACTION); }
    }

    public List<(int Start, int End)> Selections()
    {
        int n = Send(SCI_GETSELECTIONS);
        var list = new List<(int Start, int End)>(n);
        for (int i = 0; i < n; i++) list.Add((Send(SCI_GETSELECTIONNSTART, i), Send(SCI_GETSELECTIONNEND, i)));
        list.Sort();
        return list;
    }

    public void SetSelections(IReadOnlyList<(int Start, int End)> list)
    {
        for (int i = 0; i < list.Count; i++)
            Send(i == 0 ? SCI_SETSELECTION : SCI_ADDSELECTION, list[i].End, list[i].Start);
        if (list.Count > 0) Send(SCI_SETMAINSELECTION, 0);
    }

    public void Select(int from, int to)
    {
        Send(SCI_ENSUREVISIBLEENFORCEPOLICY, LineOf(from));
        Send(SCI_SETSEL, from, to);
        Center(from);
    }

    public void GoTo(int pos)
    {
        Send(SCI_ENSUREVISIBLEENFORCEPOLICY, LineOf(pos));
        Send(SCI_GOTOPOS, pos);
        Center(pos);
    }

    /// <summary>Scrolls only when the position is outside the view, then puts it in the middle rather than on the edge.</summary>
    void Center(int pos)
    {
        int line = Send(SCI_VISIBLEFROMDOCLINE, LineOf(pos)), first = Send(SCI_GETFIRSTVISIBLELINE), rows = Send(SCI_LINESONSCREEN);
        if (line <= first || line >= first + rows - 1) Send(SCI_SETFIRSTVISIBLELINE, Math.Max(0, line - rows / 2));
        Send(SCI_SCROLLCARET);
    }

    // ---- Indicators and markers ------------------------------------------------------------------------------

    public void Fill(int indicator, int from, int to)
    {
        Send(SCI_SETINDICATORCURRENT, indicator);
        Send(SCI_INDICATORFILLRANGE, from, to - from);
    }

    public void Clear(int indicator)
    {
        Send(SCI_SETINDICATORCURRENT, indicator);
        Send(SCI_INDICATORCLEARRANGE, 0, Length);
    }

    public List<(int Start, int End)> Ranges(int indicator)
    {
        var list = new List<(int, int)>();
        for (int pos = 0, len = Length; pos < len;)
        {
            int end = Send(SCI_INDICATOREND, indicator, pos);
            if (end <= pos) break;
            if (Send(SCI_INDICATORVALUEAT, indicator, pos) != 0) list.Add((pos, end));
            pos = end;
        }
        return list;
    }

    public bool HasMark(int line, int mark) => (Send(SCI_MARKERGET, line) & 1 << mark) != 0;

    public IEnumerable<int> MarkedLines(int mark)
    {
        for (int l = Send(SCI_MARKERNEXT, 0, 1 << mark); l >= 0; l = Send(SCI_MARKERNEXT, l + 1, 1 << mark)) yield return l;
    }

    /// <summary>The document lines on screen.</summary>
    public (int First, int Last) VisibleLines()
    {
        int first = Send(SCI_GETFIRSTVISIBLELINE);
        return (Send(SCI_DOCLINEFROMVISIBLE, first), Send(SCI_DOCLINEFROMVISIBLE, first + Send(SCI_LINESONSCREEN)));
    }

    // ---- Appearance ------------------------------------------------------------------------------------------

    void Setup()
    {
        Send(SCI_SETCODEPAGE, SC_CP_UTF8);
        Send(SCI_SETTECHNOLOGY, SC_TECHNOLOGY_DIRECTWRITE);
        Send(SCI_SETLAYOUTTHREADS, Math.Min(8, Environment.ProcessorCount));
        Send(SCI_SETMODEVENTMASK, SC_MOD_INSERTTEXT | SC_MOD_DELETETEXT);
        Send(SCI_SETCOMMANDEVENTS, 0);
        Send(SCI_USEPOPUP, SC_POPUP_NEVER);
        Send(SCI_SETMULTIPLESELECTION, 1);
        Send(SCI_SETADDITIONALSELECTIONTYPING, 1);
        Send(SCI_SETMULTIPASTE, SC_MULTIPASTE_EACH);
        Send(SCI_SETUNDOSELECTIONHISTORY, SC_UNDO_SELECTION_HISTORY_ENABLED | SC_UNDO_SELECTION_HISTORY_SCROLL);
        Send(SCI_SETSCROLLWIDTHTRACKING, 1);
        Send(SCI_SETSCROLLWIDTH, 1);
        Send(SCI_SETPASTECONVERTENDINGS, 1);
        Send(SCI_AUTOCSETIGNORECASE, 1);
        Send(SCI_AUTOCSETORDER, SC_ORDER_PERFORMSORT);
        Send(SCI_AUTOCSETMAXHEIGHT, 10);
        Send(SCI_AUTOCSETSEPARATOR, '\n');
        Send(SCI_AUTOCSETMULTI, SC_MULTIAUTOC_EACH);
        Send(SCI_AUTOCSETDROPRESTOFWORD, 0);
        // Keys that belong to the shortcut table: Scintilla must not act on them once the user has remapped one.
        foreach (char c in "ACDLTUVXYZ") foreach (int mod in new[] { SCMOD_CTRL, SCMOD_CTRL | SCMOD_SHIFT }) Send(SCI_CLEARCMDKEY, c | mod << 16);
    }

    public void Apply(Settings s, bool largeFile)
    {
        var t = Theme.Current;
        Send(SCI_STYLERESETDEFAULT);
        Send(SCI_STYLESETFONT, STYLE_DEFAULT, s.FontFamily);
        Send(SCI_STYLESETSIZEFRACTIONAL, STYLE_DEFAULT, (nint)(s.FontSize * 100));
        Send(SCI_STYLESETFORE, STYLE_DEFAULT, Theme.Sci(t.Text));
        Send(SCI_STYLESETBACK, STYLE_DEFAULT, Theme.Sci(t.Surface));
        Send(SCI_STYLECLEARALL);
        Languages.Style(this, Doc.Language);
        Send(SCI_STYLESETFORE, STYLE_LINENUMBER, Theme.Sci(t.Muted));
        Send(SCI_STYLESETBACK, STYLE_LINENUMBER, Theme.Sci(t.Surface));
        Send(SCI_STYLESETFORE, STYLE_BRACELIGHT, Theme.Sci(t.Accent));
        Send(SCI_STYLESETBOLD, STYLE_BRACELIGHT, 1);
        Send(SCI_STYLESETFORE, STYLE_BRACEBAD, Theme.Sci(t.Danger));
        Send(SCI_STYLESETFORE, STYLE_INDENTGUIDE, Theme.Sci(t.Whitespace));
        Send(SCI_SETEXTRAASCENT, s.LineSpacing / 2);
        Send(SCI_SETEXTRADESCENT, s.LineSpacing - s.LineSpacing / 2);

        void Element(int e, Color c, byte a = 255) => Send(SCI_SETELEMENTCOLOUR, e, Theme.Sci(c, a));
        Element(SC_ELEMENT_CARET, t.Text);
        Element(SC_ELEMENT_CARET_ADDITIONAL, t.Accent);
        if (s.HighlightLine) Element(SC_ELEMENT_CARET_LINE_BACK, t.CaretLine); else Send(SCI_RESETELEMENTCOLOUR, SC_ELEMENT_CARET_LINE_BACK);
        Send(SCI_SETCARETLINEVISIBLEALWAYS, 1);
        foreach (int e in new[] { SC_ELEMENT_SELECTION_BACK, SC_ELEMENT_SELECTION_ADDITIONAL_BACK, SC_ELEMENT_SELECTION_SECONDARY_BACK }) Element(e, t.Selection);
        Element(SC_ELEMENT_SELECTION_INACTIVE_BACK, t.Selection, 170);
        Element(SC_ELEMENT_SELECTION_INACTIVE_ADDITIONAL_BACK, t.Selection, 170);
        Element(SC_ELEMENT_WHITE_SPACE, t.Whitespace);
        Element(SC_ELEMENT_HIDDEN_LINE, t.Accent, 120);
        Element(SC_ELEMENT_LIST, t.Text);
        Element(SC_ELEMENT_LIST_BACK, t.Raised);
        Element(SC_ELEMENT_LIST_SELECTED, t.OnAccent);
        Element(SC_ELEMENT_LIST_SELECTED_BACK, t.Accent);

        Send(SCI_SETCARETWIDTH, s.CaretWidth);
        Send(SCI_SETCARETPERIOD, s.CaretBlink);
        Send(SCI_SETCARETLINEFRAME, 0);

        Send(SCI_SETMARGINTYPEN, MarginNumbers, SC_MARGIN_NUMBER);
        Send(SCI_SETMARGINTYPEN, MarginMarks, SC_MARGIN_COLOUR);
        Send(SCI_SETMARGINMASKN, MarginMarks, 1 << MarkBookmark | 1 << MarkHidden);
        Send(SCI_SETMARGINSENSITIVEN, MarginMarks, 1);
        Send(SCI_SETMARGINWIDTHN, MarginMarks, s.BookmarkMargin ? 16 : 0);
        Send(SCI_SETMARGINTYPEN, MarginChanges, SC_MARGIN_COLOUR);
        Send(SCI_SETMARGINMASKN, MarginChanges, SC_MASK_HISTORY);
        Send(SCI_SETMARGINWIDTHN, MarginChanges, s.ChangeMargin ? 4 : 0);
        Send(SCI_SETMARGINTYPEN, MarginLine, SC_MARGIN_COLOUR);
        Send(SCI_SETMARGINMASKN, MarginLine, 0);
        Send(SCI_SETMARGINWIDTHN, MarginLine, s.RedMargin ? 1 : 0);
        Send(SCI_SETMARGINBACKN, MarginMarks, Theme.Sci(t.Surface));
        Send(SCI_SETMARGINBACKN, MarginChanges, Theme.Sci(t.Surface));
        Send(SCI_SETMARGINBACKN, MarginLine, Theme.Sci(t.Margin));
        Folding(s.Folding && Doc.Language != null, t);
        Send(SCI_SETMARGINLEFT, 0, 8);
        Send(SCI_SETMARGINRIGHT, 0, 4);

        Send(SCI_MARKERDEFINE, MarkBookmark, SC_MARK_VERTICALBOOKMARK);
        Send(SCI_MARKERSETFORE, MarkBookmark, Theme.Sci(t.Accent));
        Send(SCI_MARKERSETBACK, MarkBookmark, Theme.Sci(t.Accent));
        Send(SCI_MARKERDEFINE, MarkHidden, SC_MARK_ARROWDOWN);
        Send(SCI_MARKERSETFORE, MarkHidden, Theme.Sci(t.Accent));
        Send(SCI_MARKERSETBACK, MarkHidden, Theme.Sci(t.Accent));
        foreach (var (mark, c) in new[] { (SC_MARKNUM_HISTORY_MODIFIED, t.Changed), (SC_MARKNUM_HISTORY_SAVED, t.Saved), (SC_MARKNUM_HISTORY_REVERTED_TO_ORIGIN, t.Accent), (SC_MARKNUM_HISTORY_REVERTED_TO_MODIFIED, t.Changed) })
        {
            Send(SCI_MARKERDEFINE, mark, SC_MARK_FULLRECT);
            Send(SCI_MARKERSETBACK, mark, Theme.Sci(c));
        }

        void Indicator(int i, int style, Color c, int alpha = 70, int outline = 120, bool under = true)
        {
            Send(SCI_INDICSETSTYLE, i, style);
            Send(SCI_INDICSETFORE, i, Theme.Sci(c));
            Send(SCI_INDICSETALPHA, i, alpha);
            Send(SCI_INDICSETOUTLINEALPHA, i, outline);
            Send(SCI_INDICSETUNDER, i, under ? 1 : 0);
        }
        Indicator(IndSmart, INDIC_ROUNDBOX, t.Saved);
        Indicator(IndFind, INDIC_STRAIGHTBOX, t.Danger, 90, 160);
        Indicator(IndUrl, INDIC_PLAIN, t.Accent);
        Send(SCI_INDICSETHOVERFORE, IndUrl, Theme.Sci(t.Accent));
        Send(SCI_INDICSETHOVERSTYLE, IndUrl, INDIC_COMPOSITIONTHICK);
        for (int i = 0; i < 5; i++) Indicator(IndStyle1 + i, INDIC_STRAIGHTBOX, t.Styles[i], 100, 170);

        Send(SCI_SETTABWIDTH, s.TabWidth);
        Send(SCI_SETINDENT, 0);
        Send(SCI_SETUSETABS, s.TabsToSpaces ? 0 : 1);
        Send(SCI_SETBACKSPACEUNINDENTS, s.BackspaceUnindents ? 1 : 0);
        Send(SCI_SETTABINDENTS, 1);
        Send(SCI_SETENDATLASTLINE, s.ScrollPastEnd ? 0 : 1);
        Send(SCI_SETVIRTUALSPACEOPTIONS, SCVS_RECTANGULARSELECTION | (s.VirtualSpace ? SCVS_USERACCESSIBLE : 0));
        Send(SCI_SETWORDCHARS, 0, "_abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789" + new string([.. s.ExtraWordChars.Where(c => c is > ' ' and < '\x7f')]));

        // Wrapping re-measures every line: not on huge files.
        Send(SCI_SETWRAPMODE, s.WordWrap && !largeFile ? SC_WRAP_WORD : SC_WRAP_NONE);
        Send(SCI_SETWRAPINDENTMODE, s.WrapIndent switch { 1 => SC_WRAPINDENT_SAME, 2 => SC_WRAPINDENT_INDENT, _ => SC_WRAPINDENT_FIXED });
        Send(SCI_SETWRAPVISUALFLAGS, s.WrapSymbols ? SC_WRAPVISUALFLAG_END : 0);
        Send(SCI_SETVIEWWS, s.ShowSpaces ? SCWS_VISIBLEALWAYS : SCWS_INVISIBLE);
        Send(SCI_SETWHITESPACESIZE, 2);
        Send(SCI_SETVIEWEOL, s.ShowEol ? 1 : 0);
        Send(SCI_SETINDENTATIONGUIDES, s.IndentGuides ? SC_IV_LOOKBOTH : SC_IV_NONE);
        Representations(s.ShowNonPrinting, s.ShowControl);

        Send(SCI_MULTIEDGECLEARALL);
        Send(SCI_SETEDGEMODE, EDGE_MULTILINE);
        foreach (var part in s.EdgeColumns.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(part, out int col) && col is > 0 and < 10000) Send(SCI_MULTIEDGEADDLINE, col, Theme.Sci(t.Border));

        Send(SCI_AUTOCSETCHOOSESINGLE, 0);
        Send(SCI_AUTOCSETFILLUPS, 0, "");
        Send(SCI_SETZOOM, s.Zoom);
        UpdateNumberMargin(s.LineNumbers, true);

        AllowDarkModeForWindow(Hwnd, t.Dark);
        SetWindowTheme(Hwnd, t.Dark ? "DarkMode_Explorer" : "Explorer", null);
    }

    void Folding(bool on, Theme t)
    {
        Send(SCI_SETMARGINTYPEN, MarginFold, SC_MARGIN_SYMBOL);
        Send(SCI_SETMARGINMASKN, MarginFold, SC_MASK_FOLDERS);
        Send(SCI_SETMARGINSENSITIVEN, MarginFold, 1);
        Send(SCI_SETMARGINWIDTHN, MarginFold, on ? 14 : 0);
        Send(SCI_SETFOLDMARGINCOLOUR, 1, Theme.Sci(t.Surface));
        Send(SCI_SETFOLDMARGINHICOLOUR, 1, Theme.Sci(t.Surface));
        foreach (var (mark, symbol) in new[] { (SC_MARKNUM_FOLDEROPEN, SC_MARK_BOXMINUS), (SC_MARKNUM_FOLDER, SC_MARK_BOXPLUS), (SC_MARKNUM_FOLDERSUB, SC_MARK_VLINE),
            (SC_MARKNUM_FOLDERTAIL, SC_MARK_LCORNER), (SC_MARKNUM_FOLDEREND, SC_MARK_BOXPLUSCONNECTED), (SC_MARKNUM_FOLDEROPENMID, SC_MARK_BOXMINUSCONNECTED), (SC_MARKNUM_FOLDERMIDTAIL, SC_MARK_TCORNER) })
        {
            Send(SCI_MARKERDEFINE, mark, symbol);
            Send(SCI_MARKERSETFORE, mark, Theme.Sci(t.Surface));
            Send(SCI_MARKERSETBACK, mark, Theme.Sci(t.Whitespace));
            Send(SCI_MARKERSETBACKSELECTED, mark, Theme.Sci(t.Accent));
        }
        Send(SCI_MARKERENABLEHIGHLIGHT, on ? 1 : 0); // the block around the caret in the accent color
        Send(SCI_SETAUTOMATICFOLD, SC_AUTOMATICFOLD_SHOW | SC_AUTOMATICFOLD_CLICK | SC_AUTOMATICFOLD_CHANGE);
        Send(SCI_SETFOLDFLAGS, SC_FOLDFLAG_LINEAFTER_CONTRACTED);
        Send(SCI_SETELEMENTCOLOUR, SC_ELEMENT_FOLD_LINE, Theme.Sci(t.Whitespace, 255));
        Send(SCI_FOLDDISPLAYTEXTSETSTYLE, SC_FOLDDISPLAYTEXT_BOXED);
        Send(SCI_SETDEFAULTFOLDDISPLAYTEXT, 0, "\u2026");
        Send(SCI_STYLESETFORE, STYLE_FOLDDISPLAYTEXT, Theme.Sci(t.Muted));
        if (!on) Unfold(); // nothing may stay hidden behind a margin that is gone
    }

    /// <summary>Opens the folded blocks only: lines hidden with View > Hide lines stay hidden.</summary>
    public void Unfold()
    {
        for (int l = Send(SCI_CONTRACTEDFOLDNEXT, 0); l >= 0; l = Send(SCI_CONTRACTEDFOLDNEXT, l + 1)) Send(SCI_FOLDLINE, l, SC_FOLDACTION_EXPAND);
    }

    /// <summary>Folds or unfolds the blocks at one depth (0 = outermost).</summary>
    public void FoldLevel(int level, bool contract)
    {
        Send(SCI_COLOURISE, 0, -1); // fold levels exist only where the text was styled
        for (int line = 0, n = LineCount; line < n; line++)
        {
            int lv = Send(SCI_GETFOLDLEVEL, line);
            if ((lv & SC_FOLDLEVELHEADERFLAG) != 0 && (lv & SC_FOLDLEVELNUMBERMASK) - SC_FOLDLEVELBASE == level)
                Send(SCI_FOLDLINE, line, contract ? SC_FOLDACTION_CONTRACT : SC_FOLDACTION_EXPAND);
        }
        KeepCaretVisible();
    }

    public void FoldAll(bool contract)
    {
        if (contract) Send(SCI_FOLDALL, SC_FOLDACTION_CONTRACT);
        else { Send(SCI_COLOURISE, 0, -1); Unfold(); }
        KeepCaretVisible();
    }

    /// <summary>The block the caret is in.</summary>
    public void FoldCurrent(bool contract)
    {
        int line = CaretLine;
        if ((Send(SCI_GETFOLDLEVEL, line) & SC_FOLDLEVELHEADERFLAG) == 0 || contract && Send(SCI_GETFOLDEXPANDED, line) == 0) line = Send(SCI_GETFOLDPARENT, line);
        if (line < 0) return;
        Send(SCI_FOLDLINE, line, contract ? SC_FOLDACTION_CONTRACT : SC_FOLDACTION_EXPAND);
        KeepCaretVisible();
    }

    /// <summary>A caret inside a folded block would type into hidden text: it goes to the end of the block's first line.</summary>
    void KeepCaretVisible()
    {
        int line = CaretLine, start = line;
        while (line > 0 && Send(SCI_GETLINEVISIBLE, line) == 0) line = Send(SCI_GETFOLDPARENT, line) is var p and >= 0 && p < line ? p : line - 1;
        if (line != start) Send(SCI_GOTOPOS, LineEnd(line));
    }

    int _digits;
    public void UpdateNumberMargin(bool show, bool force = false)
    {
        int digits = Math.Max(3, LineCount.ToString().Length);
        if (digits == _digits && !force) return;
        _digits = digits;
        Send(SCI_SETMARGINWIDTHN, MarginNumbers, show ? Send(SCI_TEXTWIDTH, STYLE_LINENUMBER, new string('9', digits)) + 14 : 0);
    }

    static readonly (int Code, string Name)[] NonPrinting =
    [
        (0xA0, "NBSP"), (0xAD, "SHY"), (0x61C, "ALM"), (0x70F, "SAM"), (0x1680, "OSPM"), (0x180E, "MVS"), (0x2000, "NQSP"), (0x2001, "MQSP"), (0x2002, "ENSP"),
        (0x2003, "EMSP"), (0x2004, "3/MSP"), (0x2005, "4/MSP"), (0x2006, "6/MSP"), (0x2007, "FSP"), (0x2008, "PSP"), (0x2009, "THSP"), (0x200A, "HSP"),
        (0x200B, "ZWSP"), (0x200C, "ZWNJ"), (0x200D, "ZWJ"), (0x200E, "LRM"), (0x200F, "RLM"), (0x202A, "LRE"), (0x202B, "RLE"), (0x202C, "PDF"),
        (0x202D, "LRO"), (0x202E, "RLO"), (0x202F, "NNBSP"), (0x205F, "MMSP"), (0x2060, "WJ"), (0x2061, "(FA)"), (0x2062, "(IT)"), (0x2063, "(IS)"),
        (0x2064, "(IP)"), (0x2066, "LRI"), (0x2067, "RLI"), (0x2068, "FSI"), (0x2069, "PDI"), (0x3000, "IDSP"), (0xFEFF, "ZWNBSP"), (0xFFF9, "IAA"), (0xFFFA, "IAS"), (0xFFFB, "IAT"),
    ];

    void Representations(bool nonPrinting, bool control)
    {
        Send(SCI_CLEARALLREPRESENTATIONS); // back to the defaults, which show control characters
        void Set(int code, string name)
        {
            fixed (byte* k = Encoding.UTF8.GetBytes(char.ConvertFromUtf32(code) + "\0")) Send(SCI_SETREPRESENTATION, (nint)k, name);
        }
        // Line ends as quiet text instead of the default bright blobs.
        foreach (var eol in new[] { "\r\n\0", "\r\0", "\n\0" })
            fixed (byte* k = Encoding.UTF8.GetBytes(eol))
            {
                Send(SCI_SETREPRESENTATIONAPPEARANCE, (nint)k, SC_REPRESENTATION_PLAIN | SC_REPRESENTATION_COLOUR);
                Send(SCI_SETREPRESENTATIONCOLOUR, (nint)k, Theme.Sci(Theme.Current.Whitespace, 255));
            }
        if (nonPrinting) foreach (var (code, name) in NonPrinting) Set(code, name);
        if (!control)
        {
            for (int c = 1; c < 0x20; c++) if (c is not ('\t' or '\n' or '\r')) Set(c, "\u200B");
            foreach (int c in new[] { 0x7F, 0x2028, 0x2029 }) Set(c, "\u200B");
            for (int c = 0x80; c < 0xA0; c++) Set(c, "\u200B");
        }
    }
}

/// <summary>The plain Win32 window that parents Scintilla windows and receives their notifications.</summary>
static unsafe class HostWindow
{
    const string ClassName = "CalepinHost";
    static readonly WndProc Proc = Handle; // keeps the delegate alive for native code
    public static readonly Dictionary<nint, EditorHost> Hosts = []; // before Parking: creating a window already sends messages
    /// <summary>Editors without a pane wait here: Scintilla windows always need a parent.</summary>
    public static readonly nint Parking = Register();
    public static event Action<Editor>? ContextMenu;
    public static event Action<nint, uint, nint>? Mouse;

    static nint Register()
    {
        var c = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Proc, hInstance = GetModuleHandle(null), lpszClassName = ClassName };
        RegisterClassEx(ref c);
        return CreateWindowEx(0, ClassName, null, 0, 0, 0, 10, 10, 0, 0, c.hInstance, 0);
    }

    public static nint Create(nint parent) =>
        CreateWindowEx(0, ClassName, null, 0x40000000 | 0x10000000 | 0x02000000 /* child, visible, clip children */, 0, 0, 10, 10, parent, 0, GetModuleHandle(null), 0);

    static nint Handle(nint hwnd, uint msg, nint w, nint l)
    {
        switch (msg)
        {
            case 0x004E: // WM_NOTIFY
                var n = (SCNotification*)l;
                Editor.FromHwnd(n->hwndFrom)?.Raise(*n);
                return 0;
            case 0x0005: // WM_SIZE
                if (Hosts.TryGetValue(hwnd, out var host)) host.FitEditor();
                return 0;
            case 0x0138: return MapPanel.ZoneBrush; // WM_CTLCOLORSTATIC: the visible zone of the document map
            case 0x0014: return 1; // WM_ERASEBKGND: children cover everything
            case 0x0007: // WM_SETFOCUS
                if (Hosts.TryGetValue(hwnd, out var h) && h.Active != null) SetFocus(h.Active.Hwnd);
                return 0;
            case 0x007B: // WM_CONTEXTMENU
                if (Editor.FromHwnd(w) is { } e) ContextMenu?.Invoke(e);
                return 0;
            case 0x0201 or 0x0202 or 0x0200 or 0x020A: // mouse on the document map
                Mouse?.Invoke(hwnd, msg, l);
                break;
        }
        return DefWindowProc(hwnd, msg, w, l);
    }
}

/// <summary>WPF element that shows one editor at a time.</summary>
public sealed class EditorHost : System.Windows.Interop.HwndHost
{
    nint _window;
    public Editor? Active { get; private set; }
    public nint Window => _window;

    public EditorHost() { Focusable = true; FocusVisualStyle = null; }

    public void Show(Editor? e)
    {
        if (Active == e) return;
        var old = Active;
        Active = e;
        if (_window == 0) return;
        Attach();
        // The new editor is already painted when the old one goes away: no flash.
        if (old != null && GetParent(old.Hwnd) == _window) Park(old);
    }

    static void Park(Editor e) { ShowWindow(e.Hwnd, 0); SetParent(e.Hwnd, HostWindow.Parking); }

    void Attach()
    {
        if (Active == null) return;
        SetParent(Active.Hwnd, _window);
        FitEditor();
        ShowWindow(Active.Hwnd, 5);
    }

    public void FitEditor()
    {
        if (Active == null || !GetClientRect(_window, out var r)) return;
        MoveWindow(Active.Hwnd, 0, 0, r.Right, r.Bottom, true);
    }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        _window = HostWindow.Create(parent.Handle);
        HostWindow.Hosts[_window] = this;
        Attach();
        return new HandleRef(this, _window);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        if (Active != null) Park(Active);
        HostWindow.Hosts.Remove(hwnd.Handle);
        DestroyWindow(hwnd.Handle);
        _window = 0;
    }

    public void FocusEditor() { if (Active != null) SetFocus(Active.Hwnd); }

    /// <summary>
    /// WPF gives the focus back to the host it last knew, e.g. when a dialog closes. A click in an editor bypasses WPF, so that host
    /// can be in the wrong pane: the window decides which editor gets it.
    /// </summary>
    public static Action? FocusReturned;
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); FocusReturned?.Invoke(); }
}
