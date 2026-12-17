namespace Calepin;

// Languages (colors and folding) and the JSON tools.
public partial class MainWindow
{
    /// <summary>Colors and folding for a document, in all its views.</summary>
    /// <param name="chosen">Picked by the user: a new file name does not change it.</param>
    void SetLanguage(Document d, Language? l, bool chosen)
    {
        d.LanguageChosen = chosen;
        d.Language = l;
        if (!d.Loaded) return;
        foreach (var e in d.Editors) e?.Unfold();
        Languages.Attach(d.Editor, l);
        foreach (var e in d.Editors) e?.Apply(S, d.LargeFile);
        Map.Restyle();
        UpdateStatus();
    }

    /// <summary>After a rename: a .txt that becomes .json gets colors, unless the user picked a language.</summary>
    void Redetect(Document d)
    {
        if (d.LanguageChosen || d.LargeFile) return;
        var l = Languages.Detect(d.Path ?? d.Name, d.Editor.Bytes(0, Math.Min(d.Editor.Length, 200)));
        if (l != d.Language) SetLanguage(d, l, false);
    }

    void PickLanguage(Language? l) => SetLanguage(Doc!, l, true);

    // ---- JSON ------------------------------------------------------------------------------------------------

    /// <summary>The selection, or the whole text.</summary>
    void RewriteJson(bool pretty)
    {
        var e = E;
        if (e.ReadOnly) return;
        bool sel = e.HasSelection && e.Send(SCI_GETSELECTIONS) == 1;
        int from = sel ? e.SelStart : 0, to = sel ? e.SelEnd : e.Length;
        var text = e.GetRange(from, to);
        var result = pretty ? JsonTool.Format(text, S.TabsToSpaces ? new string(' ', S.TabWidth) : "\t", e.Eol) : JsonTool.Compact(text, e.Eol);
        if (result == text) return;
        e.Edit(() => e.Replace(from, to, result));
        if (sel) e.Send(SCI_SETSEL, from, from + Encoding.UTF8.GetByteCount(result));
        else e.GoTo(0);
        if (Doc!.Language == null && !Doc.LanguageChosen && !Doc.LargeFile) SetLanguage(Doc, Languages.Find("JSON"), false);
    }

    /// <summary>Lists the problems in the results panel, like a search.</summary>
    void CheckJson()
    {
        var e = E;
        var d = Doc!;
        var text = e.Text;
        var issues = JsonTool.Check(text);
        var hits = new List<Hit>(issues.Count);
        int index = 0, pos = 0, line = -1, column = 0;
        foreach (var x in issues.OrderBy(x => x.Index))
        {
            pos += Encoding.UTF8.GetByteCount(text.AsSpan(index, x.Index - index));
            int l = e.LineOf(pos);
            column = l == line ? column + (x.Index - index) : Encoding.UTF8.GetCharCount(e.Bytes(e.LineStart(l), pos));
            (line, index) = (l, x.Index);
            // A minified file is one huge line: only the part around the problem is shown.
            int back = Math.Min(column, 60), end = e.Send(SCI_POSITIONRELATIVECODEUNITS, pos, 200);
            if (end <= 0 || end > e.LineEnd(l)) end = e.LineEnd(l);
            var label = x.Message + "   ";
            hits.Add(new Hit(d.Path, d, l, column, x.Length, label + e.GetRange(e.Send(SCI_POSITIONRELATIVECODEUNITS, pos, -back), Math.Max(end, pos)), label.Length + back));
        }
        Results.Show(issues.Count == 0 ? $"JSON check: no problem in {d.Name}" : $"JSON check: {issues.Count:N0} problem{(issues.Count == 1 ? "" : "s")}{(issues.Count >= 1000 ? " (first 1,000)" : "")}", hits);
        ShowResults(true);
        if (hits.Count > 0) GoToHit(hits[0]);
    }
}
