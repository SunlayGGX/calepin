// Self-test: pure logic first, then the real command table on a window that is never shown.
//   Calepin.Tests.exe              safe on a desktop: no visible window, clipboard untouched
//   Calepin.Tests.exe --clipboard  adds the commands that use the clipboard (run it in a VM)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using Calepin;
using static Calepin.Sci;

static class Program
{
    static int _ok, _bad;

    static void Eq<T>(T actual, T expected, string what)
    {
        if (EqualityComparer<T>.Default.Equals(actual, expected)) { _ok++; return; }
        _bad++;
        static string Show(object? o) => o is string s ? "\"" + s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\"" : o?.ToString() ?? "null";
        Console.WriteLine($"FAIL {what}\n  expected {Show(expected)}\n  got      {Show(actual)}");
    }
    static void True(bool b, string what) => Eq(b, true, what);

    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var temp = Directory.CreateTempSubdirectory("calepin-test").FullName;
        Environment.SetEnvironmentVariable("CALEPIN_DATA", Path.Combine(temp, "data"));
        try
        {
            Text();
            SearchLogic();
            Encodings();
            FilesOnDisk(temp);
            UpdateFeed();
            Keys();
            Json();
            LanguageTable();
            Window(temp, args.Contains("--clipboard"));
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
        Console.WriteLine($"{_ok} passed, {_bad} failed");
        return _bad == 0 ? 0 : 1;
    }

    // ---- Pure logic ------------------------------------------------------------------------------------------

    static void Text()
    {
        Eq(TextOps.Proper("hello wORLD, don't stop", false), "Hello World, Don't Stop", "proper");
        Eq(TextOps.Proper("hello wORLD", true), "Hello WORLD", "proper blend");
        Eq(TextOps.Sentence("HELLO THERE. how ARE you? fine.\r\n\r\nnew para 3.5 x", false), "Hello there. How are you? Fine.\r\n\r\nNew para 3.5 x", "sentence");
        Eq(TextOps.Sentence("hello WORLD. ok", true), "Hello WORLD. Ok", "sentence blend");
        Eq(TextOps.Invert("aBc É"), "AbC é", "invert");
        Eq(TextOps.RandomCase("abcdef").ToLowerInvariant(), "abcdef", "random keeps letters");
        Eq(TextOps.Redact("ab\r\nc😀", '█'), "██\r\n██", "redact keeps line ends, one mark per emoji");

        string Sort(string s, TextOps.Sort k, bool desc = false) => string.Join(",", TextOps.SortLines(s.Split(','), k, desc));
        Eq(Sort("b,B,a,A", TextOps.Sort.Ordinal), "A,B,a,b", "sort ordinal");
        Eq(Sort("b,B,a,A", TextOps.Sort.IgnoreCase), "a,A,b,B", "sort ignore case is stable");
        Eq(Sort("10,9,-5,-30,007", TextOps.Sort.Integer), "-30,-5,007,9,10", "sort integers with negatives");
        Eq(Sort("file10,file9,file1", TextOps.Sort.Integer), "file1,file9,file10", "natural order");
        Eq(Sort("99999999999999999999999,3", TextOps.Sort.Integer), "3,99999999999999999999999", "huge integers");
        Eq(Sort("x 2.5,x 10.25,x 2.05", TextOps.Sort.DecimalDot, true), "x 10.25,x 2.5,x 2.05", "decimals, dot, descending");
        Eq(string.Join(";", TextOps.SortLines(["2,5", "10,1", "2,05"], TextOps.Sort.DecimalComma, false)), "2,05;2,5;10,1", "decimals, comma");
        Eq(Sort("ccc,a,bb", TextOps.Sort.Length), "a,bb,ccc", "sort by length");

        Eq(string.Join("|", TextOps.SplitLines(["the quick brown fox"], 9)), "the quick|brown fox", "split at spaces");
        Eq(string.Join("|", TextOps.SplitLines(["abcdefghij"], 4)), "abcd|efgh|ij", "split long word");
        Eq(TextOps.JoinLines(["a  ", "  b", "", "c"]), "a b c", "join");
        Eq(TextOps.TabsToSpaces("a\tb\t", 4), "a   b   ", "tabs to spaces follows tab stops");
        Eq(TextOps.SpacesToTabs("        a b    c", 4, false), "\t\ta b\t   c", "spaces to tabs, all");
        Eq(TextOps.SpacesToTabs("abc d", 4, false), "abc d", "a single space is not a tab");
        Eq(TextOps.SpacesToTabs("      a    b", 4, true), "\t  a    b", "spaces to tabs, leading");
        Eq(TextOps.TabsToSpaces(TextOps.SpacesToTabs("    x   y  z", 4, false), 4), "    x   y  z", "spaces/tabs round trip");
        Eq(string.Join(",", TextOps.Numbers(8, 1, 1, 4, 10, '0', false)), "08,09,10,11", "numbers, zeros");
        Eq(string.Join(",", TextOps.Numbers(1, -1, 2, 5, 10, '0', false)), "01,01,00,00,-1", "numbers, repeat and negative");
        Eq(string.Join(",", TextOps.Numbers(9, 1, 1, 3, 16, ' ', true)), "9,A,B", "numbers, hex");
        Eq(string.Join(",", TextOps.Numbers(long.MaxValue, 1, 1, 2, 10, '\0', false)), "9223372036854775807,9223372036854775808", "numbers do not overflow");
        Eq(TextOps.CountWords("It's one-two, 3 été_x"), 5, "word count");
        Eq(TextOps.DetectEol("a\r\nb\nc\r\n"u8), SC_EOL_CRLF, "majority line end");
        Eq(TextOps.DetectEol("abc"u8), null, "no line end");
        Eq(string.Join(",", TextOps.CompletionWords("alpha Alps al 9alp été", "al", "", true)), "alpha,Alps", "completion words");
    }

    static void SearchLogic()
    {
        static string Replace(string text, string find, string with, SearchMode mode = SearchMode.Regex, bool mc = true, bool ww = false, bool dot = false)
        {
            var q = new SearchQuery(find, mode, mc, ww, dot);
            return q.Compile().Replace(text, m => q.Expand(m, with));
        }
        static int Count(string text, string find, SearchMode mode = SearchMode.Regex, bool mc = true, bool ww = false, bool dot = false) =>
            new SearchQuery(find, mode, mc, ww, dot).Compile().Count(text);

        Eq(Count("a.b a.B axb", "a.b", SearchMode.Normal, mc: false), 2, "normal mode is literal");
        Eq(Count("cat concat cat_ cat", "cat", SearchMode.Normal, ww: true), 2, "whole word");
        Eq(Replace("a\tb", "\\t", "\\n", SearchMode.Extended), "a\nb", "extended");
        Eq(SearchQuery.Unescape(@"\x41\u00e9\d065\o101\b01000001\\n\q"), "AéAAA\\n\\q", "extended escapes");
        Eq(Count("one\r\ntwo\r\nthree", "e$"), 2, "$ in CRLF text");
        Eq(Count("one\r\ntwo\r\n", "^"), 3, "^ matches once per line");
        Eq(Count("\r\n\r\n", "^$"), 3, "empty lines in CRLF text");
        Eq(Count("ab\r\ncd", "b.c"), 0, ". stops at line ends");
        Eq(Count("ab\r\ncd", "b..c", dot: true), 1, ". over line ends when asked");
        Eq(Count("a\r\nb\nc\rd", @"\R"), 3, @"\R");
        Eq(Replace("key=value", @"key=\Kvalue", "X"), "key=X", @"\K");
        Eq(Replace("john smith", @"(\w+) (\w+)", @"\U$2\E, \u$1"), "SMITH, John", "case operators");
        Eq(Replace("ab", "(a)(b)", @"$2\1${1}$&$$"), "baaab$", "groups");
        Eq(Replace("2024-05", @"(?<y>\d+)-(?<m>\d+)", "${m}/${y}"), "05/2024", "named groups");
        Eq(Replace("a", "(a)", "$12"), "a2", "$12 without group 12");
        Eq(Count("x]y", "[]x]"), 2, "bracket first in a class");
        Eq(Count("a.b$", @"[.$]"), 2, "class content is left alone");

        var text = "first\r\nsecond x\r\nthird x x";
        var hits = FileSearch.ToHits(new SearchQuery("x", SearchMode.Normal, true, false, false).Compile().Matches(text), text, "f", null);
        Eq(string.Join(" ", hits.Select(h => $"{h.Line}:{h.Column}")), "1:7 2:6 2:8", "hit positions");
        Eq(hits[0].Before + "[" + hits[0].Match + "]" + hits[0].After, "second [x]", "hit display");
        hits = FileSearch.ToHits(new SearchQuery(@"\r\n", SearchMode.Extended, true, false, false).Compile().Matches(text), text, "f", null);
        Eq(string.Join(" ", hits.Select(h => $"{h.Line}:{h.Column}")), "0:5 1:8", "line end hits");
        hits = FileSearch.ToHits(new SearchQuery(@"\n", SearchMode.Extended, true, false, false).Compile().Matches(text), text, "f", null);
        Eq(string.Join(" ", hits.Select(h => $"{h.Line}:{h.Column}")), "0:6 1:9", "second half of a line end");
    }

    static void Encodings()
    {
        Eq(TextFormat.Detect("plain"u8), TextFormat.Utf8, "ASCII is UTF-8");
        Eq(TextFormat.Detect("é"u8), TextFormat.Utf8, "valid UTF-8");
        Eq(TextFormat.Detect([0x63, 0xE9]), TextFormat.Ansi, "invalid UTF-8 is ANSI");
        Eq(TextFormat.Detect(Encoding.Unicode.GetBytes("hello world")), TextFormat.Utf16LeNoBom, "UTF-16 without BOM");
        Eq(TextFormat.Detect([]), TextFormat.Utf8, "empty file");
        foreach (var f in TextFormat.Main.Concat([TextFormat.Utf16LeNoBom, TextFormat.Utf16BeNoBom]))
        {
            var bytes = f.FromUtf8("Été\r\nàç"u8.ToArray());
            var back = f.ToUtf8(bytes, out bool lossy);
            Eq(Encoding.UTF8.GetString(back) + lossy, "Été\r\nàçFalse", f.Name + " round trip");
            if (f != TextFormat.Ansi) Eq(TextFormat.Detect(f.FromUtf8("Some text, été"u8.ToArray())), f, f.Name + " detected");
        }
        True(TextFormat.CharacterSets.SelectMany(g => g.Items).All(f => f.FromUtf8("abc 123"u8.ToArray()).Length == 7), "every character set loads");
        // Every byte value survives a load and save in every single-byte set that can hold it, and the rest is flagged.
        foreach (var f in TextFormat.CharacterSets.SelectMany(g => g.Items).Where(f => f.Encoding.IsSingleByte))
        {
            var all = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            var utf8 = f.ToUtf8(all, out bool lossy);
            if (!lossy) True(f.FromUtf8(utf8).SequenceEqual(all), f.Name + " keeps all 256 bytes");
        }
        bool threw = false;
        try { TextFormat.ByName("ISO 8859-1").FromUtf8("€"u8.ToArray()); } catch (EncoderFallbackException) { threw = true; }
        True(threw, "a character that does not fit is an error, not a ?");
        TextFormat.Utf8.ToUtf8([0x61, 0xFF, 0x62], out bool bad);
        True(bad, "invalid bytes forced as UTF-8 are flagged");
    }

    static void FilesOnDisk(string temp)
    {
        var root = Path.Combine(temp, "tree");
        foreach (var f in new[] { "a.txt", "b.log", "sub/c.txt", "node_modules/d.txt", "sub/e.md" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, f))!);
            File.WriteAllText(Path.Combine(root, f), "x");
        }
        string List(string filters, bool recurse = true) => string.Join(" ", FileSearch.Enumerate(root, filters, recurse, false).Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Eq(List("*.*"), "a.txt b.log node_modules/d.txt sub/c.txt sub/e.md", "all files");
        Eq(List("*.txt", false), "a.txt", "no subfolders");
        Eq(List(@"*.txt *.md !\node_modules"), "a.txt sub/c.txt sub/e.md", "skipped folder");
        Eq(List("*.* !*.log !*.md"), "a.txt node_modules/d.txt sub/c.txt", "excluded names");
        True(FileSearch.LooksBinary([1, 0, 2, 3, 4, 5]), "binary");
        True(!FileSearch.LooksBinary(Encoding.Unicode.GetBytes("hello")), "UTF-16 is not binary");
    }

    static void UpdateFeed()
    {
        var sha = new string('a', 64);
        string Json(string digest, string name = "Calepin-1.2.3-setup.exe") => $$"""{"tag_name":"v1.2.3","body":"## New\n- **Fast**","assets":[{"name":"{{name}}","browser_download_url":"https://x/y","size":10,"digest":{{digest}}}]}""";
        var r = Updater.Parse(Json($"\"sha256:{sha}\""));
        Eq(r.Version, new Version(1, 2, 3), "release version");
        Eq(r.Sha256, sha, "release checksum");
        Eq(Updater.PlainNotes(r.Notes), "New\n• Fast", "release notes");
        foreach (var (json, what) in new[] { (Json("null"), "no checksum"), (Json($"\"sha256:{sha}\"", "source.zip"), "no installer") })
        {
            bool refused = false;
            try { Updater.Parse(json); } catch (InvalidDataException) { refused = true; }
            True(refused, "release refused: " + what);
        }
    }

    static void Keys()
    {
        foreach (var k in new[] { "Ctrl+N", "Ctrl+Alt+Shift+Enter", "F3", "Ctrl+1", "Ctrl+NumPad1", "Ctrl+PageDown", "Alt+Shift+J" })
        {
            var p = MainWindow.ParseKeys(k);
            True(p != null && MainWindow.ParseKeys(MainWindow.FormatKeys(p.Value.Item1, p.Value.Item2)) == p, "shortcut " + k);
        }
    }

    // ---- The real thing --------------------------------------------------------------------------------------

    static MainWindow W = null!;
    static Editor E => W.E;
    static string Doc => E.Text;
    static bool _trace = Environment.GetCommandLineArgs().Contains("--trace");
    static void Json()
    {
        string F(string s) => JsonTool.Format(s, "  ", "\n");
        Eq(F("{\"a\":[1,2,{}],\"b\":{\"c\":null},\"d\":[]}"), "{\n  \"a\": [\n    1,\n    2,\n    {}\n  ],\n  \"b\": {\n    \"c\": null\n  },\n  \"d\": []\n}", "format");
        Eq(F(F("{\"a\":[1,{\"b\":2}]}")), F("{\"a\":[1,{\"b\":2}]}"), "format twice changes nothing");
        Eq(F("{\"s\":\"a, b: {c}\\\" ]\",\"u\":\"\\u00e9\"}"), "{\n  \"s\": \"a, b: {c}\\\" ]\",\n  \"u\": \"\\u00e9\"\n}", "strings stay as they are");
        Eq(F("{\"a\": 1, // one\n\"b\": 2 /* two */}"), "{\n  \"a\": 1, // one\n  \"b\": 2 /* two */\n}", "comments stay at the end of their line");
        Eq(F("// head\n{\"a\":1}"), "// head\n{\n  \"a\": 1\n}", "comment on its own line");
        Eq(F("{\"a\":1}\n{\"b\":2}"), "{\n  \"a\": 1\n}\n{\n  \"b\": 2\n}", "JSON Lines keep one value per line");
        Eq(F("{\"a\":\"open"), "{\n  \"a\": \"open", "broken JSON is formatted as far as it goes");
        Eq(JsonTool.Compact("{\n  \"a\": [ 1, 2 ],\n  \"b\" : \"x y\"\n}", "\n"), "{\"a\":[1,2],\"b\":\"x y\"}", "compact");
        Eq(JsonTool.Compact("{\"a\": 1, // c\n\"b\": 2}", "\n"), "{\"a\":1, // c\n\"b\":2}", "compact keeps the line end of a // comment");

        string C(string s) => string.Join(" | ", JsonTool.Check(s).Select(i => $"{i.Index}:{i.Message}"));
        Eq(C("{\"a\": [1, 2.5e-3, -0, true, null, \"\\u00e9\\n\"], \"b\": {}}"), "", "valid JSON has no problem");
        Eq(C("{\"a\": 1,}"), "7:Trailing comma", "trailing comma");
        Eq(C("{\"a\": 1 \"b\": 2}"), "8:Missing ','", "missing comma");
        Eq(C("{a: 'x', \"a\": 1}"), "1:Keys need double quotes | 4:Strings need double quotes | 9:Duplicate key \"a\"", "quotes and duplicates");
        Eq(C("[01, NaN, True, .5]"), "1:Not a valid number: 01 | 5:NaN is not allowed in JSON | 10:Write true in lower case | 16:Text without quotes: .5", "bad literals");
        Eq(C("{\"a\": [1, 2}"), "11:'}' does not match '[' on line 1 | 0:'{' is never closed", "mismatched brackets");
        Eq(C("// c\n{\"a\": \"x\\q\"}"), "0:Comments are not allowed in JSON | 13:Unknown escape \\q", "comment and escape");
        Eq(C("{\"a\": \"x\n}"), "6:String never closed on its line", "unclosed string");
        Eq(C(""), "0:Empty: JSON needs a value", "empty");
        Eq(C("1 2"), "2:Text after the end of the JSON value", "two values");
        Eq(JsonTool.Check(new string('[', 5000)).Any(i => i.Message.StartsWith("Nested too deep")), true, "deep nesting stops instead of crashing");
    }

    static void LanguageTable()
    {
        Eq(Languages.All.GroupBy(l => l.Name).Where(g => g.Count() > 1).Select(g => g.Key).FirstOrDefault(), null, "language names are unique");
        Eq(Languages.All.Where(l => !Languages.HasStyles(l.Lexer)).Select(l => l.Name).FirstOrDefault(), null, "every language has colors");
        var files = Languages.All.SelectMany(l => l.Files.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(f => (f: f.ToLowerInvariant(), l.Name)));
        Eq(files.GroupBy(x => x.f).Where(g => g.Count() > 1).Select(g => g.Key + ": " + string.Join(", ", g.Select(x => x.Name))).FirstOrDefault(), null, "each extension has one language");
        string? D(string name, string text = "") => Languages.Detect(name, Encoding.UTF8.GetBytes(text))?.Name;
        Eq(D(@"C:\x\data.JSON"), "JSON", "detect by extension, any case");
        Eq(D("CMakeLists.txt"), "CMake", "detect by file name");
        Eq(D("settings.json.bak"), "JSON", "detect from the inner extension");
        Eq(D("run", "#!/usr/bin/env python3\nprint()"), "Python", "detect from #!");
        Eq(D("deploy", "#!/bin/bash\n"), "Shell", "detect shell");
        Eq(D("page", "\uFEFF<?xml version=\"1.0\"?>"), "XML", "detect XML");
        Eq(D("notes.txt", "{\"a\":1}"), null, "plain text stays plain");
    }

    static void Do(string id) => Trace(W.Commands.FirstOrDefault(c => c.Id == id) ?? throw new Exception("no command " + id)).Run();
    static Command Trace(Command c) { if (_trace) Console.WriteLine(c.Id); return c; }
    static void Set(string text, int from = 0, int? to = null)
    {
        E.Send(SCI_SETREADONLY, 0);
        E.SetText(Encoding.UTF8.GetBytes(text));
        E.Send(SCI_SETSEL, from, to ?? from);
    }
    static void After(string id, string text, string expected, int from = 0, int? to = null) { Set(text, from, to); Do(id); Eq(Doc, expected, id); }
    static void Pump() { var f = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(() => f.Continue = false, DispatcherPriority.ApplicationIdle); Dispatcher.PushFrame(f); }

    static void Window(string temp, bool clipboard)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        App.UnderTest = true;
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        Theme.Load("Light");
        W = new MainWindow(false, new Args());
        W.NewDocument();
        Settings.Current.TabWidth = 4;

        var ids = W.Commands.Where(c => c.Title != "-").ToList();
        Eq(ids.GroupBy(c => c.Id).Where(g => g.Count() > 1).Select(g => g.Key).FirstOrDefault(), null, "command ids are unique");
        var keys = ids.SelectMany(c => MainWindow.KeysOf(c).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(k => (c.Id, k))).ToList();
        Eq(keys.Where(k => MainWindow.ParseKeys(k.k) == null).Select(k => k.ToString()).FirstOrDefault(), null, "every default shortcut parses");
        Eq(keys.GroupBy(k => MainWindow.ParseKeys(k.k)).Where(g => g.Count() > 1).Select(g => string.Join(" / ", g)).FirstOrDefault(), null, "no shortcut is used twice");

        // Case
        After("Edit/Convert case/UPPERCASE", "héllo world", "HÉLLO world", 0, 6);
        After("Edit/Convert case/lowercase", "ABC DEF", "ABC def", 5);
        After("Edit/Convert case/iNVERT cASE", "aB", "Ab", 0, 2);
        // Lines
        After("Edit/Line operations/Duplicate line or selection", "a\r\nb", "a\r\na\r\nb");
        After("Edit/Line operations/Delete line", "a\r\nb", "b");
        After("Edit/Line operations/Swap with line above", "a\r\nb", "b\r\na", 3);
        After("Edit/Line operations/Move up", "a\r\nb\r\nc", "a\r\nc\r\nb", 6);
        After("Edit/Line operations/Move down", "a\r\nb\r\nc", "b\r\na\r\nc", 0);
        After("Edit/Line operations/Join lines", "a\r\n  b\r\nc", "a b\r\nc", 0);
        After("Edit/Line operations/Insert blank line above", "a\r\nb", "a\r\n\r\nb", 3);
        After("Edit/Line operations/Insert blank line below", "a\r\nb", "a\r\n\r\nb", 0);
        After("Edit/Line operations/Remove duplicate lines", "a\r\nb\r\na\r\nb\r\n", "a\r\nb\r\n");
        After("Edit/Line operations/Remove consecutive duplicate lines", "a\r\na\r\nb\r\na", "a\r\nb\r\na");
        After("Edit/Line operations/Remove empty lines", "a\r\n\r\n \r\nb\r\n", "a\r\n \r\nb\r\n");
        After("Edit/Line operations/Remove empty lines (with blanks)", "a\r\n\r\n \r\nb\r\n", "a\r\nb\r\n");
        After("Edit/Line operations/Remove empty lines", "a\r\n\r\n\r\nb", "a\r\nb", 3, 7);
        Settings.Current.EdgeColumns = "9";
        After("Edit/Line operations/Split lines", "the quick brown fox", "the quick\r\nbrown fox", 0, 19);
        Settings.Current.EdgeColumns = "";
        // Sorting
        After("Edit/Sort lines/A to Z, ascending", "c\r\na\r\nb\r\n", "a\r\nb\r\nc\r\n");
        After("Edit/Sort lines/A to Z, descending", "c\r\na\r\nb", "c\r\nb\r\na");
        After("Edit/Sort lines/A to Z, ascending", "z\r\nc\r\na\r\nb", "z\r\na\r\nc\r\nb", 3, 8);
        After("Edit/Sort lines/As integers, ascending", "10\r\n9\r\n-1", "-1\r\n9\r\n10");
        After("Edit/Sort lines/Reverse order", "a\r\nb\r\nc\r\n", "c\r\nb\r\na\r\n");
        Set("a3\r\nb1\r\nc2");
        E.Send(SCI_SETRECTANGULARSELECTIONANCHOR, 1);
        E.Send(SCI_SETRECTANGULARSELECTIONCARET, 10);
        Do("Edit/Sort lines/A to Z, ascending");
        Eq(Doc, "b1\r\nc2\r\na3", "sort by the selected column");
        // Blanks
        After("Edit/Blank operations/Trim trailing space", "a  \r\n b\t", "a\r\n b");
        After("Edit/Blank operations/Trim leading space", "  a \r\n\tb", "a \r\nb");
        After("Edit/Blank operations/Trim leading and trailing space", "  a \r\n\tb ", "a\r\nb");
        After("Edit/Blank operations/Line ends to space", "a\r\nb\r\nc", "a b c");
        After("Edit/Blank operations/Trim both and line ends to space", " a \r\n b ", "a b");
        After("Edit/Blank operations/Tabs to spaces", "\ta", "    a");
        After("Edit/Blank operations/Spaces to tabs (leading)", "    a    b", "\ta    b");
        // Line endings
        After("Edit/Line endings/Unix (LF)", "a\r\nb\r\n", "a\nb\n");
        Eq(E.Eol, "\n", "line end mode follows");
        Do("Edit/Line endings/Windows (CR LF)");
        Eq(Doc, "a\r\nb\r\n", "back to CRLF");
        // On selection, dates
        After("Edit/On selection/Redact with █", "secret x", "██████ x", 0, 6);
        Settings.Current.DateFormat = "'D'yyyy";
        After("Edit/Insert/Date and time (custom)", "", "D" + DateTime.Now.Year);
        // Undo is one step
        Set("b\r\na");
        E.Send(SCI_EMPTYUNDOBUFFER);
        Do("Edit/Sort lines/A to Z, ascending");
        Do("Edit/Undo");
        Eq(Doc, "b\r\na", "one undo step");
        // Begin/End select
        Set("abcdef", 1);
        Do("Edit/Begin/End select");
        E.Send(SCI_GOTOPOS, 4);
        Do("Edit/Begin/End select");
        Eq(E.SelectedText, "bcd", "begin/end select");
        // Multi-select
        Set("foo Foo foobar", 0, 3);
        Do("Edit/Multi-select/All matches/Ignore case and whole word");
        Eq(E.Send(SCI_GETSELECTIONS), 3, "select all matches");
        Set("foo Foo foobar foo", 0, 3);
        Do("Edit/Multi-select/All matches/Match case and whole word");
        Eq(E.Send(SCI_GETSELECTIONS), 2, "select all, case and word");
        Set("foo foo foo", 0, 3);
        Do("Edit/Multi-select/Next match/Ignore case and whole word");
        Eq(E.Send(SCI_GETSELECTIONS), 2, "select next");
        Do("Edit/Multi-select/Skip this one and go to the next");
        Eq(string.Join(" ", E.Selections().Select(s => s.Start)), "0 8", "skip one");
        Do("Edit/Convert case/UPPERCASE");
        Eq(Doc, "FOO foo FOO", "case on several selections");
        Do("Edit/Multi-select/Undo the last one added");
        Eq(E.Send(SCI_GETSELECTIONS), 1, "undo last multi-select");
        // Braces
        Set("a(b[c]d)e", 1);
        Do("Search/Go to matching brace");
        Eq(E.Caret, 7, "matching brace");
        Set("a(b[c]d)e", 3);
        Do("Search/Select all in-between {} [] or ()");
        Eq(E.SelectedText, "c", "select inside braces");
        Set("a(b, c)e", 3);
        Do("Search/Select all in-between {} [] or ()");
        Eq(E.SelectedText, "b, c", "select inside surrounding braces");
        // Bookmarks
        Set("a\r\nb\r\nc\r\nd");
        foreach (int l in new[] { 1, 3 }) E.Send(SCI_MARKERADD, l, Editor.MarkBookmark);
        Do("Search/Bookmarks/Next bookmark");
        Eq(E.CaretLine, 1, "next bookmark");
        Do("Search/Bookmarks/Next bookmark");
        Do("Search/Bookmarks/Next bookmark");
        Eq(E.CaretLine, 1, "bookmarks wrap around");
        Do("Search/Bookmarks/Invert bookmarks");
        Do("Search/Bookmarks/Remove bookmarked lines");
        Eq(Doc, "b\r\nd", "remove bookmarked lines");
        E.Send(SCI_MARKERADD, 1, Editor.MarkBookmark);
        Do("Search/Bookmarks/Remove lines without bookmark");
        Eq(Doc, "d", "remove lines without bookmark");
        Set("a\r\nb");
        E.Send(SCI_MARKERADD, 1, Editor.MarkBookmark);
        Do("Search/Bookmarks/Remove bookmarked lines");
        Eq(Doc, "a", "remove a bookmarked last line");
        // Token styles
        Set("foo bar foo", 0, 3);
        Do("Search/Style all occurrences/Using 1st style");
        Eq(E.Ranges(Editor.IndStyle1).Count, 2, "style all");
        Do("Search/Jump down/1st style");
        Eq(E.SelStart, 8, "jump to style");
        Do("Search/Clear style/Clear all styles");
        Eq(E.Ranges(Editor.IndStyle1).Count, 0, "clear styles");
        // Hidden lines
        Set("a\r\nb\r\nc\r\nd", 3, 7);
        Do("View/Hide lines");
        Eq((E.Send(SCI_GETLINEVISIBLE, 1), E.Send(SCI_GETLINEVISIBLE, 2), E.Send(SCI_GETLINEVISIBLE, 3)), (0, 0, 1), "hide lines");
        Do("View/Show hidden lines");
        Eq(E.Send(SCI_GETLINEVISIBLE, 1), 1, "show hidden lines");

        LanguagesInEditor(temp);
        Finding();
        FilesInEditor(temp);
        EveryViewCommand();
        if (clipboard) ClipboardCommands();
        app.Shutdown();
    }

    static void Search(string what, SearchMode mode = SearchMode.Normal, string with = "", bool matchCase = false)
    {
        var f = W.FindBar;
        Settings.Current.SearchMode = mode;
        (f.What.Text, f.With.Text, f.MatchCase.IsChecked) = (what, with, matchCase);
        f.InSelection.IsChecked = false;
    }

    static void Finding()
    {
        Set("été one ÉTÉ two été");
        Search("été");
        W.FindNext(true);
        Eq((E.SelStart, E.SelEnd), (0, 5), "find first, accents");
        W.FindNext(true);
        Eq(E.SelectedText, "ÉTÉ", "find next ignores case");
        W.FindNext(true);
        W.FindNext(true);
        Eq(E.SelStart, 0, "find wraps around");
        W.FindNext(false);
        Eq(E.SelStart, E.Length - 5, "find previous wraps around");
        Search(@"\w+o\b", SearchMode.Regex);
        E.Send(SCI_GOTOPOS, E.Length);
        W.FindNext(false);
        Eq(E.SelectedText, "two", "regex backwards finds the whole word");

        Search("été", with: "ab", matchCase: true);
        W.ReplaceAllIn([W.Doc!]);
        Eq(Doc, "ab one ÉTÉ two ab", "replace all, match case");
        Do("Edit/Undo");
        Eq(Doc, "été one ÉTÉ two été", "replace all is one undo step");
        Search(@"(\w+) (\w+)", SearchMode.Regex, @"$2 $1");
        W.ReplaceAllIn([W.Doc!]);
        Eq(Doc, "one été two ÉTÉ été", "regex replace all");
        Set("a a a a");
        Search("a", with: "bbb");
        E.Send(SCI_SETSEL, 2, 5);
        W.FindBar.InSelection.IsChecked = true;
        W.CaptureScope();
        W.ReplaceAllIn([W.Doc!]);
        Eq(Doc, "a bbb bbb a", "replace in selection");
        Search("b", with: "c");
        W.FindBar.InSelection.IsChecked = true;
        W.ReplaceAllIn([W.Doc!]);
        Eq(Doc, "a ccc ccc a", "selection scope follows its text");
        Set("aXbXc");
        Search("X", with: "-");
        W.ReplaceOne();
        Eq(Doc, "aXbXc", "first Replace only finds");
        W.ReplaceOne();
        Eq((Doc, E.SelStart), ("a-bXc", 3), "then replaces and moves on");
        Set("l1\r\nl2\r\nl3");
        E.Send(SCI_MARKERADD, 2, Editor.MarkBookmark);
        Search("^", SearchMode.Regex, "> ");
        W.ReplaceAllIn([W.Doc!]);
        Eq(Doc, "> l1\r\n> l2\r\n> l3", "replace empty matches");
        True(E.HasMark(2, Editor.MarkBookmark), "replace all keeps bookmarks");
        Search("$", SearchMode.Regex, ";");
        W.ReplaceAllIn([W.Doc!]);
        Eq(Doc, "> l1;\r\n> l2;\r\n> l3;", "append at every line end");
        Search("l", with: "");
        W.SelectAllMatches();
        Eq(E.Send(SCI_GETSELECTIONS), 3, "a caret per match");
        W.MarkAll();
        Eq(E.Ranges(Editor.IndFind).Count, 3, "mark all");
        W.ClearMarks();
        Search("(", SearchMode.Regex);
        Eq(W.FindNext(true), false, "invalid regex does not throw");
        True(W.FindBar.Message.Text.StartsWith("Invalid expression"), "invalid regex is explained");

        // A big replace must stay fast: 200,000 matches.
        Set(string.Concat(Enumerable.Repeat("foo bar\r\n", 200_000)));
        Search("foo", with: "quux");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        W.ReplaceAllIn([W.Doc!]);
        Eq(E.Length, 200_000 * 10, "big replace");
        Console.WriteLine($"200,000 replacements: {clock.ElapsedMilliseconds} ms");
        True(clock.ElapsedMilliseconds < 5000, "big replace is fast");
    }

    static void FilesInEditor(string temp)
    {
        var path = Path.Combine(temp, "ansi.txt");
        var bytes = new byte[] { 0x63, 0x61, 0x66, 0xE9, 0x0A }; // café in Windows-1252
        File.WriteAllBytes(path, bytes);
        True(W.Open(path), "open");
        Eq((Doc, W.Doc!.Format.Name, E.Eol, W.Doc.Dirty), ("café\n", "ANSI", "\n", false), "ANSI file");
        E.Send(SCI_APPENDTEXT, 1, "x");
        True(W.Doc.Dirty, "typing makes it dirty");
        Do("Edit/Undo");
        True(!W.Doc.Dirty, "undo makes it clean again");
        E.Send(SCI_APPENDTEXT, 1, "x");
        True(W.Save(W.Doc), "save");
        Eq(Convert.ToHexString(File.ReadAllBytes(path)), "636166E90A78", "saved in the same encoding");
        Do("Encoding/Convert to/UTF-16 LE BOM");
        True(W.Doc.Dirty, "conversion makes it dirty");
        W.Save(W.Doc);
        Eq(Convert.ToHexString(File.ReadAllBytes(path)), "FFFE63006100660" + "0E9000A007800", "saved as UTF-16");
        var tabs = W.AllDocs.Count();
        W.Open(path);
        Eq(W.AllDocs.Count(), tabs, "the same file is not opened twice");

        // Shorter content over a longer file leaves nothing behind.
        Files.WriteInPlace(path, "0123456789"u8.ToArray());
        Files.WriteInPlace(path, "abc"u8.ToArray());
        Eq(File.ReadAllText(path), "abc", "overwrite shorter");
        Do("File/Reload from disk");
        Eq(Doc, "abc", "reload");

        // Two views share the text.
        Do("View/Move or clone document/Clone to other view");
        True(W.IsSplit, "clone splits the window");
        E.Send(SCI_APPENDTEXT, 1, "!");
        Eq(W.Doc.Editors[0]!.Text + W.Doc.Editors[1]!.Text, "abc!abc!", "both views show the edit");
        Do("Edit/Undo");
        Do("View/Move or clone document/Move to other view");
        True(!W.IsSplit, "moving a clone back joins the views");
        Eq(Doc, "abc", "text survives the moves");
        Do("View/Move or clone document/Move to other view");
        True(W.IsSplit, "move to other view");
        Eq(Doc, "abc", "text moved");
        Do("View/Two views/Focus the other view");
        Do("View/Move or clone document/Move to other view");

        // Closed editors leave nothing behind for the garbage collector to trip on.
        for (int i = 0; i < 30; i++) { Do("File/New"); Do("File/Close"); }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Pump();

        var log = Path.Combine(temp, "in-files");
        Directory.CreateDirectory(log);
        File.WriteAllText(Path.Combine(log, "one.txt"), "alpha beta alpha");
        File.WriteAllText(Path.Combine(log, "two.txt"), "nothing");
        File.WriteAllBytes(Path.Combine(log, "bin.dat"), [0, 1, 2, 0x61]);
        Search("alpha");
        W.FindInFiles(log, "*.*", null);
        for (int i = 0; i < 200 && W.FindBar.FindFilesButton.Tag != null; i++) { Thread.Sleep(10); Pump(); }
        True(W.FindBar.Message.Text.StartsWith("2 found, 3 files searched, 1 binary"), "find in files: " + W.FindBar.Message.Text);
    }

    static void LanguagesInEditor(string temp)
    {
        var path = Path.Combine(temp, "data.json");
        File.WriteAllText(path, "{\r\n  \"a\": \"x\",\r\n  \"b\": [\r\n    1\r\n  ]\r\n}\r\n");
        True(W.Open(path), "open JSON");
        Eq(W.Doc!.Language?.Name, "JSON", "JSON file gets the JSON language");
        E.Send(SCI_COLOURISE, 0, -1);
        Eq((E.Send(SCI_GETSTYLEAT, 5), E.Send(SCI_GETSTYLEAT, 10), E.Send(SCI_GETSTYLEAT, 30)), (4, 2, 1), "lexer colors key, string, number");
        True((E.Send(SCI_GETFOLDLEVEL, 0) & SC_FOLDLEVELHEADERFLAG) != 0, "braces fold");
        E.Send(SCI_GOTOPOS, 30);
        Do("View/Folding/Fold all");
        Eq((E.Send(SCI_GETLINEVISIBLE, 1), E.CaretLine), (0, 0), "fold all hides the block and brings the caret out");
        Do("View/Folding/Unfold all");
        Eq(E.Send(SCI_GETLINEVISIBLE, 1), 1, "unfold all");
        Do("View/Folding/Fold level/Level 2");
        Eq((E.Send(SCI_GETLINEVISIBLE, 1), E.Send(SCI_GETLINEVISIBLE, 4)), (1, 0), "fold level 2 only");
        Do("View/Folding/Unfold level/Level 2");
        Eq(E.Send(SCI_GETLINEVISIBLE, 4), 1, "unfold level 2");
        // Lines hidden by hand stay hidden when folds open.
        E.Send(SCI_SETSEL, E.LineStart(1), E.LineEnd(1));
        Do("View/Hide lines");
        Do("View/Folding/Unfold all");
        Eq(E.Send(SCI_GETLINEVISIBLE, 1), 0, "unfold all keeps hidden lines hidden");
        Do("View/Show hidden lines");

        Do("Language/P/Python");
        Eq((W.Doc.Language?.Name, W.Doc.LanguageChosen), ("Python", true), "language picked in the menu");
        Do("Language/Normal text");
        E.Send(SCI_COLOURISE, 0, -1);
        Eq((W.Doc.Language, E.Send(SCI_GETSTYLEAT, 10)), ((Language?)null, 0), "normal text has no colors");
        Eq(E.Send(SCI_GETMARGINWIDTHN, 3), 0, "and no fold margin");
        Do("File/Close");

        Do("File/New");
        Set("{\"a\":[1,2],\"b\":{}}");
        Do("Tools/JSON/Format");
        Eq(Doc, "{\r\n\t\"a\": [\r\n\t\t1,\r\n\t\t2\r\n\t],\r\n\t\"b\": {}\r\n}", "format JSON with the document's line ends and tabs");
        Eq(W.Doc.Language?.Name, "JSON", "formatted plain text gets JSON colors");
        Do("Tools/JSON/Compact");
        Eq(Doc, "{\"a\":[1,2],\"b\":{}}", "compact JSON");
        Do("Edit/Undo");
        Do("Edit/Undo");
        Eq(Doc, "{\"a\":[1,2],\"b\":{}}", "each JSON rewrite is one undo step");
        Set("x [1, 2] y", 2, 8);
        Do("Tools/JSON/Format");
        Eq(Doc, "x [\r\n\t1,\r\n\t2\r\n] y", "format the selection only");
        Set("{\"a\": 1,}");
        Do("Tools/JSON/Check");
        Eq((E.SelStart, E.SelEnd), (7, 8), "check selects the first problem");
        E.Send(SCI_SETSAVEPOINT); // closing must not ask to save
        Do("File/Close");
    }

    /// <summary>Commands that only change the view: they must at least run twice without an error.</summary>
    static void EveryViewCommand()
    {
        string[] skip = ["View/Clipboard history" /* needs a real window */, "View/Zoom", "View/Summary...", "View/Monitoring (tail -f)", "View/Full screen", "View/Distraction free", "View/Post-it", "View/Always on top", "View/Move or clone document"];
        foreach (var c in W.Commands.Where(c => c.Title != "-" && (c.Menu.StartsWith("View") || c.Menu.StartsWith("Window")) && !skip.Any(s => c.Id.StartsWith(s)) && !c.Title.Contains("...") && !c.Id.Contains("Recent tab") && !c.Id.Contains("Oldest tab")))
            for (int i = 0; i < 2; i++)
                try { if (c.Enabled?.Invoke() != false) Trace(c).Run(); c.Checked?.Invoke(); Pump(); _ok++; } catch (Exception e) { _bad++; Console.WriteLine($"FAIL {c.Id}: {e.Message}"); }
        Pump();
    }

    static void ClipboardCommands()
    {
        Set("one two", 0, 3);
        Do("Edit/Copy");
        E.Send(SCI_GOTOPOS, 7);
        Do("Edit/Paste");
        Eq(Doc, "one twoone", "copy and paste");
        Set("a\r\nb", 0);
        Do("Edit/Copy");
        Do("Edit/Paste");
        Eq(Doc, "a\r\na\r\nb", "copy the whole line without selection");
        Set("x\0y", 0, 3);
        Do("Edit/Paste special/Copy binary content");
        E.Send(SCI_GOTOPOS, 3);
        Do("Edit/Paste special/Paste binary content");
        Eq(Doc, "x\0yx\0y", "binary copy keeps NUL");
        Set("a\r\nb\r\nc");
        E.Send(SCI_MARKERADD, 0, Editor.MarkBookmark);
        E.Send(SCI_MARKERADD, 2, Editor.MarkBookmark);
        Do("Search/Bookmarks/Copy bookmarked lines");
        Eq(ClipText.Get(), "a\r\nc\r\n", "copy bookmarked lines");
        ClipText.Set("Z");
        Do("Search/Bookmarks/Paste over bookmarked lines");
        Eq(Doc, "Z\r\nb\r\nZ", "paste over bookmarked lines");
        Set("abc", 0, 3);
        Do("Tools/Copy checksum of selection/MD5");
        Eq(ClipText.Get(), "900150983cd24fb0d6963f7d28e17f72", "MD5 of abc");
    }
}
