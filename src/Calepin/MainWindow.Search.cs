using System.Text.RegularExpressions;
using System.Threading;

namespace Calepin;

// Find, replace, mark, find in files, token styles and highlights.
public partial class MainWindow
{
    CancellationTokenSource? _search;

    public void CancelSearch() { _search?.Cancel(); _search = null; }

    CancellationToken NewSearch() { CancelSearch(); _search = new(); return _search.Token; }

    /// <summary>Compiles what is typed, or says what is wrong with it.</summary>
    Regex? Compile(SearchQuery q, bool rightToLeft = false)
    {
        if (q.Text.Length == 0) { FindBar.Say(""); return null; }
        try { return q.Compile(rightToLeft); }
        catch (ArgumentException e) { FindBar.Say("Invalid expression: " + e.Message.Split(" - ")[^1], true); return null; }
    }

    const string TooSlow = "This expression takes too long on this text. Make it more specific.";

    void OpenFind(FindTab tab)
    {
        FindBar.Open(tab, S.FillFind ? E.HasSelection ? E.SelectedText : tab == FindTab.Files ? WordOrSelection() : null : null);
        CaptureScope();
    }

    // ---- Where to search -------------------------------------------------------------------------------------

    (Document Doc, int Version, List<(int From, int To)> Ranges)? _scope;

    /// <summary>Remembers the selection for "in selection": moving between matches changes it.</summary>
    public void CaptureScope() => _scope = E.HasSelection ? (Doc!, Doc!.TextVersion, [.. E.Selections().Where(s => s.End > s.Start).Select(s => (E.ToIndex(s.Start), E.ToIndex(s.End)))]) : null;

    List<(int From, int To)> Scope(Document d)
    {
        if (!FindBar.SelectionOnly) return [(0, d.Editor.Text.Length)];
        if (_scope is not { } s || s.Doc != d || s.Version != d.TextVersion) { if (d != Doc) return []; CaptureScope(); }
        return _scope?.Ranges ?? [];
    }

    List<Match> FindAll(Document d, Regex r)
    {
        var text = d.Editor.Text;
        return [.. Scope(d).SelectMany(s => SearchQuery.Matches(r, text, s.From, s.To))];
    }

    /// <summary>Byte ranges of matches. They come in order, so each one counts on from the previous.</summary>
    static List<(int Start, int End)> ToBytes(string text, List<Match> matches)
    {
        var list = new List<(int, int)>(matches.Count);
        int index = 0, pos = 0;
        foreach (var m in matches)
        {
            pos += Encoding.UTF8.GetByteCount(text.AsSpan(index, m.Index - index));
            int end = pos + Encoding.UTF8.GetByteCount(m.ValueSpan);
            list.Add((pos, end));
            (index, pos) = (m.Index + m.Length, end);
        }
        return list;
    }

    // ---- Find ------------------------------------------------------------------------------------------------

    /// <summary>"3 of 12", counted in the background while the user types.</summary>
    public async void CountMatches()
    {
        if (Doc == null || FindBar.Tab == FindTab.Files) return;
        var r = Compile(FindBar.Query);
        if (r == null) return;
        var stop = NewSearch();
        var text = E.Text;
        var ranges = Scope(Doc);
        int at = E.ToIndex(E.SelStart), length = E.ToIndex(E.SelEnd) - at;
        try
        {
            var (count, current) = await Task.Run(() =>
            {
                int n = 0, here = 0;
                foreach (var (from, to) in ranges)
                    foreach (var m in SearchQuery.Matches(r, text, from, to))
                    {
                        stop.ThrowIfCancellationRequested();
                        n++;
                        if (m.Index == at && m.Length == length) here = n;
                    }
                return (n, here);
            }, stop);
            if (!stop.IsCancellationRequested) FindBar.Say(count == 0 ? "No match" : current > 0 ? $"{current:N0} of {count:N0}" : $"{count:N0} match{(count == 1 ? "" : "es")}", count == 0);
        }
        catch (OperationCanceledException) { }
        catch (RegexMatchTimeoutException) { FindBar.Say(TooSlow, true); }
    }

    public bool FindNext(bool forward) => FindNext(forward, FindBar.Query, true);

    bool FindNext(bool forward, SearchQuery q, bool remember)
    {
        var r = Compile(q, !forward && q.Mode != SearchMode.Regex);
        if (r == null) return false;
        if (remember) FindBar.Remember();
        var e = E;
        var text = e.Text;
        try
        {
            int from = e.ToIndex(forward ? e.SelEnd : e.SelStart);
            bool wrapped = false;
            var m = Step(from);
            if (m == null && S.WrapAround) { wrapped = true; m = Step(forward ? 0 : text.Length); }
            if (m == null) { FindBar.Say("No match", true); return false; }
            int start = e.ToByte(m.Index);
            e.Select(start, start + Encoding.UTF8.GetByteCount(m.ValueSpan));
            if (wrapped) FindBar.Say(forward ? "Continued from the top" : "Continued from the end");
            else if (FindBar.IsVisible) FindBar.Retry();
            return true;
        }
        catch (RegexMatchTimeoutException) { FindBar.Say(TooSlow, true); return false; }

        Match? Step(int at)
        {
            if (forward)
            {
                var m = r.Match(text, at);
                if (m.Success && m.Length == 0 && m.Index == at && !e.HasSelection && at < text.Length && at > 0) m = r.Match(text, at + 1); // e.g. "^": do not stay on the same one
                return m.Success ? m : null;
            }
            if (r.RightToLeft) { var m = r.Match(text, at); return m.Success ? m : null; }
            // A regular expression means something else right to left: take the last match before the caret.
            Match? last = null;
            for (var m = r.Match(text); m.Success && m.Index + m.Length <= at && (m.Length > 0 || m.Index < at); m = m.NextMatch()) last = m;
            return last;
        }
    }

    void RepeatFind(bool forward)
    {
        if (FindBar.Query.Text.Length == 0) OpenFind(FindTab.Find); else FindNext(forward);
    }

    /// <summary>Takes the word under the caret as the new search.</summary>
    void SelectAndFind(bool forward)
    {
        var w = WordOrSelection();
        if (w.Length == 0) return;
        FindBar.What.Text = w;
        FindNext(forward, new(w, SearchMode.Normal, S.MatchCase, S.WholeWord, false), true);
    }

    /// <summary>Same, without touching the find panel.</summary>
    void VolatileFind(bool forward)
    {
        var w = WordOrSelection();
        if (w.Length > 0) FindNext(forward, new(w, SearchMode.Normal, false, false, false), false);
    }

    public void SelectAllMatches()
    {
        if (Compile(FindBar.Query) is not { } r) return;
        try
        {
            var found = FindAll(Doc!, r);
            if (found.Count == 0) { FindBar.Say("No match", true); return; }
            if (found.Count > 100_000) { FindBar.Say($"{found.Count:N0} matches are too many to select", true); return; }
            E.SetSelections(ToBytes(E.Text, found));
            FocusEditor();
        }
        catch (RegexMatchTimeoutException) { FindBar.Say(TooSlow, true); }
    }

    public void FindAllIn(IEnumerable<Document> docs)
    {
        var q = FindBar.Query;
        if (Compile(q) is not { } r) return;
        FindBar.Remember();
        try
        {
            var hits = new List<Hit>();
            var list = docs.ToList();
            foreach (var d in list)
                if (EnsureLoaded(d)) hits.AddRange(FileSearch.ToHits(list.Count == 1 ? FindAll(d, r) : SearchQuery.Matches(r, d.Editor.Text, 0, int.MaxValue), d.Editor.Text, d.Path, d));
            ShowHits(q.Text, hits);
        }
        catch (RegexMatchTimeoutException) { FindBar.Say(TooSlow, true); }
    }

    void ShowHits(string what, List<Hit> hits)
    {
        int files = hits.Select(h => (h.Path, h.Doc)).Distinct().Count();
        Results.Show($"\"{what}\": {hits.Count:N0} match{(hits.Count == 1 ? "" : "es")} in {files:N0} file{(files == 1 ? "" : "s")}", hits);
        ShowResults(true);
        FindBar.Say(hits.Count == 0 ? "No match" : $"{hits.Count:N0} found", hits.Count == 0);
    }

    public void GoToHit(Hit h)
    {
        if (h.Doc != null && AllDocs.Contains(h.Doc)) Activate(h.Doc, false);
        else if (h.Path == null || !Open(h.Path)) return;
        if (h.Line < 0) { FocusEditor(); return; }
        int line = Math.Min(h.Line, E.LineCount - 1);
        var text = E.Line(line);
        int start = E.LineStart(line) + Encoding.UTF8.GetByteCount(text.AsSpan(0, Math.Min(h.Column, text.Length)));
        int end = E.Send(SCI_POSITIONRELATIVECODEUNITS, start, h.Length);
        E.Select(start, end > 0 ? end : start);
    }

    // ---- Replace ---------------------------------------------------------------------------------------------

    bool Editable(Document d)
    {
        if (!d.Editor.ReadOnly) return true;
        FindBar.Say($"{d.Name} is read-only", true);
        return false;
    }

    public void ReplaceOne()
    {
        var q = FindBar.Query;
        if (Compile(q) is not { } r || !Editable(Doc!)) return;
        try
        {
            var e = E;
            int at = e.ToIndex(e.SelStart), length = e.ToIndex(e.SelEnd) - at;
            // Replace only what is a match right now; otherwise this press just finds the next one.
            if (r.Match(e.Text, at) is { Success: true } m && m.Index == at && m.Length == length)
            {
                var with = q.Expand(m, FindBar.Replacement);
                int start = e.SelStart;
                e.Edit(() => e.Replace(start, e.SelEnd, with));
                e.Send(SCI_GOTOPOS, start + Encoding.UTF8.GetByteCount(with));
            }
            FindNext(true, q, true);
        }
        catch (RegexMatchTimeoutException) { FindBar.Say(TooSlow, true); }
    }

    public void ReplaceAllIn(IEnumerable<Document> docs, bool confirm = false)
    {
        var q = FindBar.Query;
        if (Compile(q) is not { } r) return;
        var list = docs.ToList();
        if (confirm && Dialog.Ask(this, "Replace in all open files", $"Replace \"{q.Text}\" with \"{FindBar.Replacement}\" in {list.Count:N0} open files? Each file keeps its own undo.", "Replace all", "Cancel") != 0) return;
        FindBar.Remember();
        try
        {
            int count = 0, files = 0;
            foreach (var d in list)
            {
                if (!EnsureLoaded(d) || !Editable(d)) continue;
                int n = ReplaceAll(d, q, r, FindBar.Replacement);
                count += n;
                if (n > 0) files++;
            }
            FindBar.Say(count == 0 ? "No match" : $"{count:N0} replaced" + (list.Count > 1 ? $" in {files:N0} files" : ""), count == 0);
        }
        catch (RegexMatchTimeoutException) { FindBar.Say(TooSlow, true); }
    }

    /// <summary>Edits match by match, from the end, so that bookmarks, marks and the change history stay where they belong.</summary>
    int ReplaceAll(Document d, SearchQuery q, Regex r, string with)
    {
        var e = d.Editor;
        var text = e.Text;
        var found = FindAll(d, r);
        if (found.Count == 0) return 0;
        var at = ToBytes(text, found);
        var news = found.Select(m => q.Expand(m, with)).ToList();
        // One change event for all of it, not one per match.
        foreach (var x in d.Editors) x?.Send(SCI_SETMODEVENTMASK, 0);
        try
        {
            e.Edit(() => { for (int i = found.Count - 1; i >= 0; i--) e.Replace(at[i].Start, at[i].End, news[i]); });
        }
        finally
        {
            foreach (var x in d.Editors) x?.Send(SCI_SETMODEVENTMASK, SC_MOD_INSERTTEXT | SC_MOD_DELETETEXT);
            d.TextVersion++;
        }
        if (_scope is { } s && s.Doc == d)
        {
            // Keep "in selection" on the same block, with its new size.
            int grown = 0, k = 0;
            var ranges = new List<(int, int)>();
            foreach (var (from, to) in s.Ranges)
            {
                int before = grown;
                for (; k < found.Count && found[k].Index + found[k].Length <= to; k++) grown += news[k].Length - found[k].Length;
                ranges.Add((from + before, to + grown));
            }
            _scope = (d, d.TextVersion, ranges);
        }
        return found.Count;
    }

    // ---- Find and replace in files ---------------------------------------------------------------------------

    public async void FindInFiles(string folder, string filters, string? replacement)
    {
        if (_search != null && FindBar.FindFilesButton.Tag != null) { CancelSearch(); return; } // the button says "Stop"
        var q = FindBar.Query;
        if (Compile(q) is not { } r) return;
        folder = Environment.ExpandEnvironmentVariables(folder.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) { FindBar.Say("This folder does not exist", true); return; }
        bool replace = replacement != null;
        if (replace && Dialog.Ask(this, "Replace in files", $"Replace \"{q.Text}\" with \"{replacement}\" in every {filters} file of\n{folder}{(S.SearchSubfolders ? "\nand its subfolders" : "")}?\n\nFiles that are not open are written directly: this cannot be undone.", "Replace in files", "Cancel") != 0) return;
        FindBar.Remember();

        // Open files are searched as they are on screen, unsaved changes included.
        var open = AllDocs.Where(d => d.Loaded && d.Path != null).ToDictionary(d => d.Path!, d => (Doc: d, Text: d.Editor.Text), StringComparer.OrdinalIgnoreCase);
        var stop = NewSearch();
        var token = _search;
        FindBar.FindFilesButton.Content = "Stop";
        FindBar.FindFilesButton.Tag = this;
        var progress = new Progress<string>(s => { if (!stop.IsCancellationRequested) FindBar.Say(s); });
        var hits = new List<Hit>();
        var touchedOpen = new List<Document>();
        var problems = new List<string>();
        int files = 0, replaced = 0, changed = 0, binary = 0;
        bool slow = false;
        try
        {
            await Task.Run(() =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                foreach (var path in FileSearch.Enumerate(folder, filters, S.SearchSubfolders, S.SearchHidden))
                {
                    if (stop.IsCancellationRequested) return;
                    files++;
                    if (clock.ElapsedMilliseconds > 150) { ((IProgress<string>)progress).Report($"{files:N0} files, {hits.Count + replaced:N0} found"); clock.Restart(); }
                    try
                    {
                        if (open.TryGetValue(path, out var o))
                        {
                            var found = SearchQuery.Matches(r, o.Text, 0, o.Text.Length);
                            if (!replace) hits.AddRange(FileSearch.ToHits(found, o.Text, path, o.Doc));
                            else if (found.Any()) touchedOpen.Add(o.Doc);
                            continue;
                        }
                        if (new FileInfo(path).Length > 512L << 20) { problems.Add($"{path}: larger than 512 MB, skipped"); continue; }
                        var bytes = Files.Read(path);
                        if (FileSearch.LooksBinary(bytes)) { binary++; continue; }
                        var format = TextFormat.Detect(bytes);
                        var text = format.Decode(bytes);
                        if (!replace) { hits.AddRange(FileSearch.ToHits(SearchQuery.Matches(r, text, 0, text.Length), text, path, null)); continue; }
                        int n = 0;
                        var result = r.Replace(text, m => { n++; return q.Expand(m, replacement!); });
                        if (n == 0) continue;
                        format.ToUtf8(bytes, out bool lossy);
                        if (lossy) { problems.Add($"{path}: has bytes that are not valid {format.Name}, left unchanged"); continue; }
                        Files.WriteInPlace(path, format.FromUtf8(Encoding.UTF8.GetBytes(result)));
                        replaced += n;
                        changed++;
                    }
                    catch (RegexMatchTimeoutException) { slow = true; return; }
                    catch (EncoderFallbackException) { problems.Add($"{path}: its encoding cannot store the new text, left unchanged"); }
                    catch (Exception e) when (Files.IsFileError(e)) { problems.Add($"{path}: {e.Message}"); }
                }
            }, CancellationToken.None);

            foreach (var d in touchedOpen)
            {
                if (!AllDocs.Contains(d) || !Editable(d)) continue;
                bool clean = !d.Dirty;
                int from = replaced;
                // The whole file, whatever "in selection" says.
                var e = d.Editor;
                var found = SearchQuery.Matches(r, e.Text, 0, e.Text.Length).ToList();
                var at = ToBytes(e.Text, found);
                var news = found.Select(m => q.Expand(m, replacement!)).ToList();
                e.Edit(() => { for (int i = found.Count - 1; i >= 0; i--) e.Replace(at[i].Start, at[i].End, news[i]); });
                replaced += found.Count;
                if (replaced > from) changed++;
                if (clean) Save(d);
            }
        }
        finally
        {
            FindBar.FindFilesButton.Content = "Find all";
            FindBar.FindFilesButton.Tag = null;
            if (_search == token) _search = null;
        }
        var skipped = binary > 0 ? $", {binary:N0} binary files skipped" : "";
        if (replace) FindBar.Say($"{replaced:N0} replaced in {changed:N0} files{skipped}" + (stop.IsCancellationRequested ? " before you stopped it" : ""));
        else
        {
            ShowHits(q.Text, hits);
            FindBar.Say($"{hits.Count:N0} found, {files:N0} files searched{skipped}" + (stop.IsCancellationRequested ? " before you stopped it" : ""), hits.Count == 0);
        }
        if (slow) FindBar.Say(TooSlow, true);
        if (problems.Count > 0) Dialog.Tell(this, "Some files were skipped", string.Join("\n", problems.Take(12)) + (problems.Count > 12 ? $"\nand {problems.Count - 12:N0} more" : ""));
    }

    // ---- Marks and token styles ------------------------------------------------------------------------------

    public void MarkAll()
    {
        if (Compile(FindBar.Query) is not { } r) return;
        FindBar.Remember();
        if (S.PurgeMarks) ClearMarks();
        try
        {
            var at = ToBytes(E.Text, FindAll(Doc!, r));
            foreach (var (start, end) in at)
            {
                E.Fill(Editor.IndFind, start, end);
                if (S.MarkLines) for (int l = E.LineOf(start); l <= E.LineOf(end); l++) if (!E.HasMark(l, Editor.MarkBookmark)) E.Send(SCI_MARKERADD, l, Editor.MarkBookmark);
            }
            FindBar.Say(at.Count == 0 ? "No match" : $"{at.Count:N0} marked", at.Count == 0);
        }
        catch (RegexMatchTimeoutException) { FindBar.Say(TooSlow, true); }
    }

    public void ClearMarks()
    {
        E.Clear(Editor.IndFind);
        if (S.MarkLines) E.Send(SCI_MARKERDELETEALL, Editor.MarkBookmark);
    }

    void StyleToken(int style, bool all)
    {
        var what = WordOrSelection();
        if (what.Length == 0) return;
        int indicator = Editor.IndStyle1 + style;
        if (!all)
        {
            int from = E.HasSelection ? E.SelStart : E.Send(SCI_WORDSTARTPOSITION, E.Caret, 1);
            E.Fill(indicator, from, from + Encoding.UTF8.GetByteCount(what));
            return;
        }
        bool word = S.SmartWholeWord && what.All(c => char.IsLetterOrDigit(c) || c == '_');
        var r = new SearchQuery(what, SearchMode.Normal, S.SmartCase, word, false).Compile();
        foreach (var (start, end) in ToBytes(E.Text, [.. SearchQuery.Matches(r, E.Text, 0, E.Text.Length)])) E.Fill(indicator, start, end);
    }

    void ClearStyle(int? style)
    {
        for (int i = 0; i < 5; i++) if (style == null || style == i) E.Clear(Editor.IndStyle1 + i);
    }

    void JumpToStyle(int indicator, bool down)
    {
        var all = E.Ranges(indicator);
        if (all.Count == 0) return;
        int at = E.SelStart;
        var next = down ? all.Where(x => x.Start > at).DefaultIfEmpty(all[0]).First() : all.Where(x => x.Start < at).DefaultIfEmpty(all[^1]).Last();
        E.Select(next.Start, next.End);
    }

    public void CopyStyled(params int[] indicators)
    {
        var text = indicators.SelectMany(E.Ranges).OrderBy(x => x.Start).Select(x => E.GetRange(x.Start, x.End)).ToList();
        ClipText.Set(string.Join("\r\n", text));
        FindBar.Say(text.Count == 0 ? "Nothing is marked" : $"{text.Count:N0} copied", text.Count == 0);
    }

    void FindCharRange()
    {
        var d = new CharRangeDialog(this);
        d.ShowDialog();
        if (d.Range is not { } range) return;
        var text = E.Text;
        int from = Math.Min(text.Length, E.ToIndex(E.SelEnd));
        for (int n = 0; n < text.Length; n++)
        {
            int i = (from + n) % text.Length;
            if (text[i] < range.From || text[i] > range.To || text[i] is '\r' or '\n' || char.IsLowSurrogate(text[i])) continue;
            int start = E.ToByte(i);
            E.Select(start, E.Send(SCI_POSITIONAFTER, start));
            FindBar.Open(FindTab.Find, null);
            FindBar.UseRegex.IsChecked = true;
            S.SearchMode = SearchMode.Regex;
            FindBar.What.Text = $"[\\u{range.From:X4}-\\u{range.To:X4}]";
            return;
        }
        Dialog.Tell(this, "Find characters in range", "There is no such character in this text.");
    }

    // ---- Live highlights (visible lines only, so the size of the file does not matter) -----------------------

    readonly Dictionary<Editor, (int, int, int, int, int)> _highlighted = [];

    void UpdateHighlights(Editor e)
    {
        if (e.Doc.LargeFile || e.Doc.Editors[0] != e && e.Doc.Editors[1] != e) return;
        var (first, last) = e.VisibleLines();
        int from = e.LineStart(first), to = Math.Min(e.LineEnd(last), from + 400_000), a = e.SelStart, b = e.SelEnd;
        // Filling an indicator raises the notification that brings us here: stop when nothing moved.
        var state = (e.Version, from, to, a, b);
        if (_highlighted.TryGetValue(e, out var old) && old == state && !_restyle) return;
        _highlighted[e] = state;
        if (to < e.LineEnd(last)) to = e.Send(SCI_POSITIONBEFORE, to);
        var text = e.GetRange(from, to);

        e.Clear(Editor.IndUrl);
        if (S.ClickableLinks)
            foreach (var (start, end) in Links(text))
            {
                int p = from + Encoding.UTF8.GetByteCount(text.AsSpan(0, start));
                e.Fill(Editor.IndUrl, p, p + Encoding.UTF8.GetByteCount(text.AsSpan(start, end - start)));
            }

        e.Clear(Editor.IndSmart);
        if (!S.SmartHighlight || a == b || b - a > 200 || e.Send(SCI_GETSELECTIONS) != 1) return;
        var word = e.GetRange(a, b);
        if (!word.All(c => char.IsLetterOrDigit(c) || c == '_' || S.ExtraWordChars.Contains(c))) return;
        if (S.SmartWholeWord && e.Send(SCI_ISRANGEWORD, a, b) == 0) return;
        var r = new SearchQuery(word, SearchMode.Normal, S.SmartCase, S.SmartWholeWord, false).Compile();
        foreach (var (start, end) in ToBytes(text, [.. SearchQuery.Matches(r, text, 0, text.Length)]))
            if (from + start != a) e.Fill(Editor.IndSmart, from + start, from + end);
    }

    bool _restyle;
    void RefreshHighlights() { _restyle = true; UpdateHighlights(E); _restyle = false; }
}
