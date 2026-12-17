using System.Globalization;

namespace Calepin;

// Everything behind the Edit menu that touches the text.
public partial class MainWindow
{
    static readonly (char Open, char Close)[] Braces = [('(', ')'), ('[', ']'), ('{', '}')];

    // ---- Building blocks -------------------------------------------------------------------------------------

    public void Insert(string text)
    {
        E.Edit(() => ReplaceSelections(E.Selections().Select(_ => text).ToList(), select: false));
        FocusEditor();
    }

    /// <summary>One replacement per selection, in document order.</summary>
    static void ReplaceSelections(Editor e, List<(int Start, int End)> sel, IReadOnlyList<string> texts, bool select)
    {
        var after = new List<(int, int)>();
        int shift = 0;
        for (int i = 0; i < sel.Count; i++)
        {
            int start = sel[i].Start + shift, bytes = Encoding.UTF8.GetByteCount(texts[i]);
            e.Replace(start, sel[i].End + shift, texts[i]);
            shift += bytes - (sel[i].End - sel[i].Start);
            after.Add(select ? (start, start + bytes) : (start + bytes, start + bytes));
        }
        e.SetSelections(after);
    }

    void ReplaceSelections(IReadOnlyList<string> texts, bool select) => ReplaceSelections(E, E.Selections(), texts, select);

    /// <summary>Rewrites every selection, or the word at each caret.</summary>
    void MapText(Func<string, string> f)
    {
        var e = E;
        var sel = e.Selections().Select(s => s.Start != s.End ? s : (e.Send(SCI_WORDSTARTPOSITION, s.Start, 1), e.Send(SCI_WORDENDPOSITION, s.Start, 1))).Distinct().ToList();
        e.Edit(() => ReplaceSelections(e, sel, sel.Select(s => f(e.GetRange(s.Item1, s.Item2))).ToList(), true));
    }

    /// <summary>The lines touched by the selection, or all of them. The empty line after a final line end is left out.</summary>
    (int First, int Last) TargetLines(bool wholeIfEmpty = true)
    {
        var e = E;
        int first = 0, last = e.LineCount - 1;
        if (e.HasSelection || !wholeIfEmpty)
        {
            var sel = e.Selections();
            first = e.LineOf(sel[0].Start);
            last = e.LineOf(sel[^1].End);
            if (last > first && sel.Count == 1 && sel[0].End == e.LineStart(last)) last--; // selection that stops at the start of a line
        }
        else if (last > 0 && e.LineStart(last) == e.Length) last--;
        return (first, last);
    }

    /// <summary>Rewrites lines as a block. Nothing changes, not even the undo history, when the result is the same.</summary>
    void MapLines(Func<List<string>, IEnumerable<string>> f, bool wholeIfEmpty = true)
    {
        var e = E;
        var (first, last) = TargetLines(wholeIfEmpty);
        int from = e.LineStart(first), to = e.LineEnd(last), caret = e.CaretLine, column = e.Send(SCI_GETCOLUMN, e.Caret);
        bool selected = e.HasSelection;
        var before = e.GetRange(from, to);
        var lines = f(TextOps.Lines(before)).ToList();
        var after = string.Join(e.Eol, lines);
        if (after == before) return;
        bool removeLine = lines.Count == 0 && last + 1 < e.LineCount; // no lines left: their last line end goes too
        e.Edit(() => e.Replace(from, removeLine ? e.LineStart(last + 1) : to, after));
        if (selected) e.Send(SCI_SETSEL, from, from + Encoding.UTF8.GetByteCount(after));
        else e.Send(SCI_GOTOPOS, e.Send(SCI_FINDCOLUMN, Math.Min(caret, e.LineCount - 1), column));
    }

    void EachLine(Func<string, string> f) => MapLines(l => l.Select(f));

    // ---- Lines -----------------------------------------------------------------------------------------------

    void Sort(TextOps.Sort kind, bool descending)
    {
        var e = E;
        Func<string, string>? key = null;
        if (e.IsRectangular && e.HasSelection)
        {
            // Column selection: compare only that column.
            int a = e.Send(SCI_GETCOLUMN, e.Selections()[0].Start), b = a;
            foreach (var s in e.Selections()) { a = Math.Min(a, e.Send(SCI_GETCOLUMN, s.Start)); b = Math.Max(b, e.Send(SCI_GETCOLUMN, s.End)); }
            int tab = S.TabWidth;
            key = l => { l = TextOps.TabsToSpaces(l, tab); return l[Math.Min(a, l.Length)..Math.Min(b, l.Length)]; };
        }
        MapLines(l => TextOps.SortLines(l, kind, descending, key));
    }

    void InsertLine(bool above)
    {
        int line = E.CaretLine;
        E.Edit(() =>
        {
            int at = above ? E.LineStart(line) : E.LineEnd(line);
            E.Replace(at, at, E.Eol);
        });
        E.GoTo(E.LineStart(above ? line : line + 1));
    }

    void SplitLines()
    {
        int width = S.EdgeColumns.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, out int n) ? n : 0).FirstOrDefault(n => n > 1);
        if (width == 0)
        {
            // No edge set: the visible width, as in Notepad++.
            int margins = Enumerable.Range(0, 4).Sum(i => E.Send(SCI_GETMARGINWIDTHN, i)) + 12;
            double pixels = P.Host.ActualWidth * VisualTreeHelper.GetDpi(this).DpiScaleX - margins;
            width = Math.Max(10, (int)(pixels * 10 / Math.Max(1, E.Send(SCI_TEXTWIDTH, STYLE_DEFAULT, "nnnnnnnnnn"))));
        }
        MapLines(l => TextOps.SplitLines(l, width), wholeIfEmpty: false);
    }

    void JoinLines()
    {
        var (first, last) = TargetLines(false);
        if (first == last && last + 1 < E.LineCount) E.Send(SCI_SETSEL, E.LineStart(first), E.LineEnd(last + 1));
        MapLines(l => [TextOps.JoinLines(l)], wholeIfEmpty: false);
    }

    void ConvertEol(int mode)
    {
        E.Edit(() => E.Send(SCI_CONVERTEOLS, mode));
        E.Send(SCI_SETEOLMODE, mode);
        if (!_formatDirty.Contains(Doc!) && !Doc!.IsBlank) Doc.Dirty = E.Send(SCI_GETMODIFY) != 0;
        UpdateStatus();
    }

    // ---- Insert, copy, paste ---------------------------------------------------------------------------------

    void InsertDate(string format)
    {
        try { Insert(DateTime.Now.ToString(format, CultureInfo.CurrentCulture)); }
        catch (FormatException) { Dialog.Tell(this, "Date format", $"\"{format}\" is not a valid format. Change it in Preferences > Editing."); }
    }

    void CutOrCopy(bool cut)
    {
        if (!E.HasSelection && S.CopyLineWithoutSelection) E.Send(cut ? SCI_CUTALLOWLINE : SCI_COPYALLOWLINE);
        else if (E.HasSelection) E.Send(cut ? SCI_CUT : SCI_COPY);
    }

    void PasteFormat(string format)
    {
        var text = Clipboard.GetData(format) switch
        {
            string s => s,
            MemoryStream m => Encoding.UTF8.GetString(m.ToArray()).TrimEnd('\0'),
            _ => null,
        };
        if (text == null) Dialog.Tell(this, "Paste special", $"The clipboard has no {(format == DataFormats.Html ? "HTML" : "RTF")} content.");
        else Insert(text);
    }

    const string BinaryFormat = "Calepin Binary";

    /// <summary>Text with NUL characters: other programs stop reading at the first one, so the bytes travel in their own format.</summary>
    void CopyBinary(bool cut)
    {
        if (!E.HasSelection) return;
        var text = E.SelectedText;
        var data = new DataObject();
        data.SetText(text);
        data.SetData(BinaryFormat, Encoding.UTF8.GetBytes(text));
        try { Clipboard.SetDataObject(data, true); } catch (System.Runtime.InteropServices.COMException) { return; }
        if (cut) E.Send(SCI_CLEAR);
    }

    void PasteBinary() => Insert(Clipboard.GetData(BinaryFormat) is byte[] b ? Encoding.UTF8.GetString(b) : ClipText.Get());

    // ---- On selection ----------------------------------------------------------------------------------------

    string WordOrSelection()
    {
        if (E.HasSelection) return E.SelectedText;
        return E.GetRange(E.Send(SCI_WORDSTARTPOSITION, E.Caret, 1), E.Send(SCI_WORDENDPOSITION, E.Caret, 1));
    }

    void OpenSelection(bool folder)
    {
        var path = E.SelectedText.Trim().Trim('"');
        if (path.Length == 0) return;
        try { path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path), Path.GetDirectoryName(Doc!.Path) ?? Environment.CurrentDirectory); }
        catch (ArgumentException) { return; }
        if (File.Exists(path) || Directory.Exists(path)) { if (folder || Directory.Exists(path)) ShowInExplorer(path); else Open(path); }
        else Dialog.Tell(this, "Not found", path);
    }

    void SearchOnline()
    {
        var what = WordOrSelection().Trim();
        if (what.Length > 0) About.Open(S.SearchEngine.Replace("{0}", Uri.EscapeDataString(what.Length > 500 ? what[..500] : what)));
    }

    // ---- Begin/End select ------------------------------------------------------------------------------------

    int _selectFrom = -1;
    bool _selectColumn;

    void BeginEndSelect(bool column)
    {
        if (_selectFrom < 0 || _selectColumn != column) { _selectFrom = E.Caret; _selectColumn = column; return; }
        int from = Math.Min(_selectFrom, E.Length), to = E.Caret;
        _selectFrom = -1;
        if (!column) { E.Send(SCI_SETSEL, from, to); return; }
        E.Send(SCI_SETRECTANGULARSELECTIONANCHOR, from);
        E.Send(SCI_SETRECTANGULARSELECTIONCARET, to);
    }

    // ---- Column editor ---------------------------------------------------------------------------------------

    void ColumnEditor()
    {
        var d = new ColumnDialog(this);
        d.ShowDialog();
        if (d.Result == null) return;
        var e = E;
        e.Edit(() =>
        {
            if (e.Send(SCI_GETSELECTIONS) > 1 || e.IsRectangular)
            {
                // Make virtual space real first, or short lines would get the text too far left.
                var sel = e.Selections();
                for (int i = 0; i < e.Send(SCI_GETSELECTIONS); i++)
                {
                    int space = e.Send(SCI_GETSELECTIONNSTARTVIRTUALSPACE, i);
                    if (space == 0) continue;
                    int at = e.Send(SCI_GETSELECTIONNSTART, i), k = sel.FindIndex(x => x.Start == at);
                    sel[k] = (at, at - space); // negative length marks missing spaces
                }
                var texts = d.Result(sel.Count);
                ReplaceSelections(e, sel.Select(s => s.End < s.Start ? (s.Start, s.Start) : s).ToList(), sel.Select((s, i) => s.End < s.Start ? new string(' ', s.Start - s.End) + texts[i] : texts[i]).ToList(), false);
                return;
            }
            int line = e.CaretLine, column = e.Send(SCI_GETCOLUMN, e.Caret), last = e.LineCount - 1;
            if (last > line && e.LineStart(last) == e.Length) last--;
            var rows = d.Result(last - line + 1);
            for (int l = last; l >= line; l--)
            {
                int at = e.Send(SCI_FINDCOLUMN, l, column), missing = column - e.Send(SCI_GETCOLUMN, at);
                e.Replace(at, at, new string(' ', Math.Max(0, missing)) + rows[l - line]);
            }
        });
        FocusEditor();
    }

    // ---- Multi-select ----------------------------------------------------------------------------------------

    void MultiSelect(bool all, bool matchCase, bool word)
    {
        if (!E.HasSelection) { E.Send(SCI_SETSEL, E.Send(SCI_WORDSTARTPOSITION, E.Caret, 1), E.Send(SCI_WORDENDPOSITION, E.Caret, 1)); if (!all) return; }
        E.Send(SCI_TARGETWHOLEDOCUMENT);
        E.Send(SCI_SETSEARCHFLAGS, (matchCase ? SCFIND_MATCHCASE : 0) | (word ? SCFIND_WHOLEWORD : 0));
        E.Send(all ? SCI_MULTIPLESELECTADDEACH : SCI_MULTIPLESELECTADDNEXT);
        _lastMulti = (matchCase, word);
        UpdateStatus();
    }

    (bool Case, bool Word) _lastMulti;

    void UndoMultiSelect() { if (E.Send(SCI_GETSELECTIONS) is > 1 and var n) E.Send(SCI_DROPSELECTIONN, n - 1); }

    void SkipMultiSelect()
    {
        int n = E.Send(SCI_GETSELECTIONS);
        MultiSelect(false, _lastMulti.Case, _lastMulti.Word);
        if (E.Send(SCI_GETSELECTIONS) > n) E.Send(SCI_DROPSELECTIONN, n - 1);
    }

    // ---- Typing: indentation, pairs, completion --------------------------------------------------------------

    void OnCharAdded(Editor e, int ch)
    {
        bool single = e.Send(SCI_GETSELECTIONS) == 1;
        if (ch is '\n' or '\r')
        {
            if (S.AutoIndent && single && e.Send(SCI_GETEOLMODE) is var eol && (ch == '\n' || eol == SC_EOL_CR)) KeepIndent(e);
            return;
        }
        if (single && S.AutoPairs.Length > 0) AutoPair(e, (char)ch);
        if (S.AutoComplete && !e.Doc.LargeFile && single && e.Send(SCI_AUTOCACTIVE) == 0)
        {
            int start = e.Send(SCI_WORDSTARTPOSITION, e.Caret, 1);
            if (e.Caret - start > 0 && e.Send(SCI_COUNTCHARACTERS, start, e.Caret) >= S.CompleteFrom) CompleteWord(e, quiet: true);
        }
    }

    static void KeepIndent(Editor e)
    {
        int line = e.CaretLine;
        if (line == 0) return;
        var indent = new string([.. e.Line(line - 1).TakeWhile(c => c is ' ' or '\t')]);
        if (indent.Length == 0) return;
        e.Replace(e.Caret, e.Caret, indent);
        e.Send(SCI_GOTOPOS, e.Caret + indent.Length);
    }

    /// <summary>Pairs are written together, e.g. ()[]«». Typing the closing one steps over it.</summary>
    static void AutoPair(Editor e, char c)
    {
        int pos = e.Caret;
        string pairs = S.AutoPairs;
        for (int i = 0; i + 1 < pairs.Length; i += 2)
        {
            char open = pairs[i], close = pairs[i + 1];
            if (c != open && c != close) continue;
            string next = e.GetRange(pos, e.Send(SCI_POSITIONAFTER, pos));
            if (c == close && next == close.ToString() && _pairAt == (e, pos - Encoding.UTF8.GetByteCount(next)))
            {
                e.Replace(pos, pos + Encoding.UTF8.GetByteCount(next), "");
                _pairAt = default;
                return;
            }
            if (c != open) continue;
            // Not in front of a word, and a quote not right after one: that is an apostrophe.
            if (next.Length > 0 && char.IsLetterOrDigit(next[0])) return;
            int own = e.Send(SCI_POSITIONBEFORE, pos);
            if (open == close && own > 0 && e.GetRange(e.Send(SCI_POSITIONBEFORE, own), own) is { Length: > 0 } p && char.IsLetterOrDigit(p[0])) return;
            e.Replace(pos, pos, close.ToString());
            e.Send(SCI_GOTOPOS, pos);
            _pairAt = (e, pos);
            return;
        }
        if (_pairAt.Editor == e) _pairAt.Pos += Encoding.UTF8.GetByteCount(c.ToString());
    }
    static (Editor? Editor, int Pos) _pairAt;

    void CompleteWord(Editor e, bool quiet)
    {
        int start = e.Send(SCI_WORDSTARTPOSITION, e.Caret, 1);
        var prefix = e.GetRange(start, e.Caret);
        if (prefix.Length == 0) return;
        // shortcut: in big files only the megabyte around the caret is searched, so that typing stays instant.
        int from = e.Send(SCI_POSITIONBEFORE, Math.Max(0, e.Caret - 1_000_000)), to = e.Send(SCI_POSITIONAFTER, Math.Min(e.Length, e.Caret + 1_000_000));
        var words = TextOps.CompletionWords(e.GetRange(from, start) + " " + e.GetRange(e.Send(SCI_WORDENDPOSITION, e.Caret, 1), to), prefix, S.ExtraWordChars, S.CompleteIgnoreNumbers);
        if (words.Count == 0) return;
        if (!quiet && words.Count == 1) { e.Replace(start, e.Caret, words[0]); e.Send(SCI_GOTOPOS, start + Encoding.UTF8.GetByteCount(words[0])); return; }
        e.Send(SCI_AUTOCSHOW, e.Caret - start, string.Join('\n', words.Take(500)));
    }

    void CompletePath()
    {
        var e = E;
        var before = e.GetRange(e.LineStart(e.CaretLine), e.Caret);
        // The longest tail of the line that starts like a path: C:\..., \\server\..., %VAR%\..., .\...
        var m = System.Text.RegularExpressions.Regex.Match(before, @"(?:[A-Za-z]:[\\/]|\\\\|%\w+%[\\/]|\.{1,2}[\\/])[^""<>|*?\r\n]*$");
        if (!m.Success) return;
        int cut = m.Value.LastIndexOfAny(['\\', '/']);
        string folder = m.Value[..(cut + 1)], start = m.Value[(cut + 1)..];
        try
        {
            var dir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(folder), Path.GetDirectoryName(Doc!.Path) ?? Environment.CurrentDirectory);
            var names = new DirectoryInfo(dir).EnumerateFileSystemInfos(start + "*").Take(500).Select(f => f is DirectoryInfo ? f.Name + "\\" : f.Name).ToList();
            if (names.Count > 0) e.Send(SCI_AUTOCSHOW, Encoding.UTF8.GetByteCount(start), string.Join('\n', names));
        }
        catch (Exception x) when (Files.IsFileError(x)) { }
    }

    static void OnCompletionPicked(Editor e, Native.SCNotification n)
    {
        // Enter or Tab can be reserved for their normal meaning.
        if (n.listCompletionMethod == SC_AC_NEWLINE && !S.CompleteWithEnter) { e.Send(SCI_AUTOCCANCEL); e.Send(SCI_NEWLINE); }
        if (n.listCompletionMethod == SC_AC_TAB && !S.CompleteWithTab) { e.Send(SCI_AUTOCCANCEL); e.Send(SCI_TAB); }
    }

    // ---- Braces, links, margin -------------------------------------------------------------------------------

    static int BraceAt(Editor e)
    {
        foreach (int p in new[] { e.Caret - 1, e.Caret }) if (p >= 0 && (char)e.Send(SCI_GETCHARAT, p) is '(' or ')' or '[' or ']' or '{' or '}') return p;
        return -1;
    }

    static void MatchBraces(Editor e)
    {
        if (!S.BraceHighlight || e.Doc.LargeFile) return;
        int at = BraceAt(e);
        if (at < 0) { e.Send(SCI_BRACEHIGHLIGHT, -1, -1); return; }
        int other = e.Send(SCI_BRACEMATCH, at);
        if (other < 0) e.Send(SCI_BRACEBADLIGHT, at); else e.Send(SCI_BRACEHIGHLIGHT, at, other);
    }

    void GoToBrace(bool select)
    {
        int at = BraceAt(E), other = at < 0 ? -1 : E.Send(SCI_BRACEMATCH, at);
        if (!select)
        {
            if (other >= 0) E.GoTo(other);
            return;
        }
        if (other < 0)
        {
            // Not on a brace: the innermost pair around the caret.
            (at, other) = (-1, -1);
            for (int p = E.Caret - 1; p >= 0 && at < 0; p--)
                if (Braces.Any(b => b.Open == (char)E.Send(SCI_GETCHARAT, p)) && E.Send(SCI_BRACEMATCH, p) is var q && q >= E.Caret) (at, other) = (p, q);
            if (at < 0) return;
        }
        E.Select(Math.Min(at, other) + 1, Math.Max(at, other));
    }

    static readonly System.Text.RegularExpressions.Regex Link = new(@"\b(?:https?|ftp)://[^\s<>""'`{}|\\^]+|\bmailto:[^\s<>""']+|\bwww\.[^\s<>""'`{}|\\^]+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static IEnumerable<(int Start, int End)> Links(string text)
    {
        foreach (System.Text.RegularExpressions.Match m in Link.Matches(text))
        {
            // Sentence punctuation after a link is not part of it; a closing bracket only if it was opened inside.
            var v = m.Value.TrimEnd('.', ',', ';', ':', '!', '?');
            while (v.EndsWith(')') && v.Count(c => c == ')') > v.Count(c => c == '(')) v = v[..^1].TrimEnd('.', ',', ';', ':');
            yield return (m.Index, m.Index + v.Length);
        }
    }

    string? LinkAtCaret()
    {
        if (E.Send(SCI_INDICATORVALUEAT, Editor.IndUrl, E.Caret) == 0) return null;
        var link = E.GetRange(E.Send(SCI_INDICATORSTART, Editor.IndUrl, E.Caret), E.Send(SCI_INDICATOREND, Editor.IndUrl, E.Caret));
        return link.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + link : link;
    }

    void OnDoubleClick(Editor e, int pos)
    {
        if (!S.ClickableLinks || pos < 0 || e.Send(SCI_INDICATORVALUEAT, Editor.IndUrl, pos) == 0) return;
        e.Send(SCI_SETSEL, pos, pos);
        // Only web and mail schemes reach this point: the pattern has no file: or program links.
        if (LinkAtCaret() is { } link) Dispatcher.BeginInvoke(() => About.Open(link));
    }

    void OnMarginClick(Editor e, int pos)
    {
        int line = e.LineOf(pos);
        if (e.HasMark(line, Editor.MarkHidden)) ShowHidden(e, line);
        else ToggleBookmark(e, line);
    }
}
