using System.Globalization;
using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace Calepin;

public enum SearchMode { Normal, Extended, Regex }

/// <summary>What the user typed in the find panel. Every mode compiles to one .NET regex, so there is a single search path.</summary>
public sealed record SearchQuery(string Text, SearchMode Mode, bool MatchCase, bool WholeWord, bool DotNewline)
{
    public Regex Compile(bool rightToLeft = false)
    {
        var options = RegexOptions.CultureInvariant | RegexOptions.Multiline;
        if (!MatchCase) options |= RegexOptions.IgnoreCase;
        if (DotNewline) options |= RegexOptions.Singleline;
        if (rightToLeft) options |= RegexOptions.RightToLeft;
        string p = Mode switch
        {
            SearchMode.Regex => TranslatePattern(Text, DotNewline),
            SearchMode.Extended => Regex.Escape(Unescape(Text)),
            _ => Regex.Escape(Text),
        };
        if (WholeWord && Mode != SearchMode.Regex) p = $@"(?<!\w){p}(?!\w)";
        return new Regex(p, options, TimeSpan.FromSeconds(10));
    }

    public string Expand(Match m, string replacement) => Mode switch
    {
        SearchMode.Regex => ExpandRegex(m, replacement),
        SearchMode.Extended => Unescape(replacement),
        _ => replacement,
    };

    /// <summary>Bridges the differences between Notepad++'s regex dialect and .NET: line ends in CRLF files, \R, \h and \K.</summary>
    internal static string TranslatePattern(string p, bool dotNewline)
    {
        var sb = new StringBuilder();
        bool inClass = false;
        int keep = -1, depth = 0;
        for (int i = 0; i < p.Length; i++)
        {
            char c = p[i];
            if (c == '\\' && i + 1 < p.Length)
            {
                char n = p[++i];
                if (n == 'h') sb.Append(inClass ? @" \t\u00A0" : @"[ \t\u00A0]");
                else if (n == 'R' && !inClass) sb.Append(@"(?>\r\n|[\n\v\f\r\u0085\u2028\u2029])");
                else if (n == 'K' && !inClass && depth == 0) keep = sb.Length;
                else sb.Append('\\').Append(n);
            }
            else if (inClass)
            {
                if (c == ']') inClass = false;
                sb.Append(c);
            }
            else if (c == '[')
            {
                inClass = true;
                sb.Append(c);
                if (i + 1 < p.Length && p[i + 1] == '^') { sb.Append('^'); i++; }
                if (i + 1 < p.Length && p[i + 1] == ']') { sb.Append(@"\]"); i++; }
            }
            // .NET's $ only knows \n: without this, "x$" never matches in a CRLF file.
            else if (c == '$') sb.Append(@"(?=[\r\n]|\z)(?<!\r(?=\n))");
            else if (c == '^') sb.Append(@"(?<=\A|\n|\r(?!\n))");
            else if (c == '.' && !dotNewline) sb.Append(@"[^\r\n]");
            else
            {
                if (c == '(') depth++;
                if (c == ')') depth--;
                sb.Append(c);
            }
        }
        // A\KB: match B preceded by A.
        return keep > 0 ? $"(?<={sb.ToString(0, keep)}){sb.ToString(keep, sb.Length - keep)}" : sb.ToString();
    }

    /// <summary>\n \r \t \0 \\ \xHH \uHHHH \dDDD \oOOO \bBBBBBBBB, as in Notepad++'s extended mode.</summary>
    public static string Unescape(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 == s.Length) { sb.Append(s[i]); continue; }
            char n = s[++i];
            (int digits, int radix) = n switch { 'x' => (2, 16), 'u' => (4, 16), 'd' => (3, 10), 'o' => (3, 8), 'b' => (8, 2), _ => (0, 0) };
            if (digits > 0 && TryNumber(s, i + 1, digits, radix, out char v))
            {
                sb.Append(v);
                i += digits;
            }
            else sb.Append(n switch { 'n' => "\n", 'r' => "\r", 't' => "\t", '0' => "\0", '\\' => "\\", _ => "\\" + n });
        }
        return sb.ToString();
    }

    static bool TryNumber(string s, int start, int digits, int radix, out char value)
    {
        value = '\0';
        if (start + digits > s.Length) return false;
        int v = 0;
        foreach (char c in s.AsSpan(start, digits))
        {
            int d = char.IsAsciiHexDigit(c) ? Convert.ToInt32(c.ToString(), 16) : 99;
            if (d >= radix) return false;
            v = v * radix + d;
        }
        value = (char)v;
        return true;
    }

    /// <summary>$1 ${1} ${name} $&amp; $$ \1, escapes, and the case operators \U \L \E \u \l.</summary>
    static string ExpandRegex(Match m, string r)
    {
        var sb = new StringBuilder();
        char mode = 'E', next = '\0';
        void Put(string s)
        {
            if (s.Length == 0) return;
            if (mode == 'U') s = s.ToUpper(CultureInfo.CurrentCulture);
            if (mode == 'L') s = s.ToLower(CultureInfo.CurrentCulture);
            if (next != '\0') { s = (next == 'u' ? char.ToUpper(s[0]) : char.ToLower(s[0])) + s[1..]; next = '\0'; }
            sb.Append(s);
        }
        for (int i = 0; i < r.Length; i++)
        {
            char c = r[i];
            char n = i + 1 < r.Length ? r[i + 1] : '\0';
            if (c == '\\' && n != '\0')
            {
                i++;
                if (n is 'x' && TryNumber(r, i + 1, 2, 16, out char x)) { Put(x.ToString()); i += 2; }
                else if (n is 'u' && TryNumber(r, i + 1, 4, 16, out x)) { Put(x.ToString()); i += 4; }
                else if (n is 'U' or 'L' or 'E') mode = n;
                else if (n is 'u' or 'l') next = n;
                else if (n is >= '1' and <= '9') Put(m.Groups[n - '0'].Value);
                else if (n == '0') Put(m.Value);
                else Put(n switch { 'n' => "\n", 'r' => "\r", 't' => "\t", _ => n.ToString() });
            }
            else if (c == '$' && n == '$') { Put("$"); i++; }
            else if (c == '$' && n == '&') { Put(m.Value); i++; }
            else if (c == '$' && char.IsAsciiDigit(n))
            {
                // $12 means group 12 only if it exists, else group 1 followed by "2".
                int digits = i + 2 < r.Length && char.IsAsciiDigit(r[i + 2]) && int.Parse(r.AsSpan(i + 1, 2), CultureInfo.InvariantCulture) < m.Groups.Count ? 2 : 1;
                Put(m.Groups[int.Parse(r.AsSpan(i + 1, digits), CultureInfo.InvariantCulture)].Value);
                i += digits;
            }
            else if (c == '$' && n == '{' && r.IndexOf('}', i) is var close and > 0)
            {
                Put(m.Groups[r[(i + 2)..close]].Value);
                i = close;
            }
            else Put(c.ToString());
        }
        return sb.ToString();
    }

    /// <summary>All matches fully inside [from, to).</summary>
    public static IEnumerable<Match> Matches(Regex regex, string text, int from, int to)
    {
        for (var m = regex.Match(text, from); m.Success && m.Index + m.Length <= to; m = m.NextMatch())
            yield return m;
    }
}

/// <param name="LineText">The line, or a window of it around the match when it is very long.</param>
/// <param name="HitStart">Offset of the match inside <paramref name="LineText"/>.</param>
public sealed record Hit(string? Path, Document? Doc, int Line, int Column, int Length, string LineText, int HitStart)
{
    // For the results list.
    public string Number => (Line + 1).ToString("N0", CultureInfo.CurrentCulture);
    public string Before => LineText[..Math.Min(HitStart, LineText.Length)].TrimStart();
    public string Match => LineText[Math.Min(HitStart, LineText.Length)..Math.Min(HitStart + Length, LineText.Length)];
    public string After => LineText[Math.Min(HitStart + Length, LineText.Length)..];
}

public static class FileSearch
{
    /// <summary>Line and column of every match, in one pass over the text.</summary>
    public static List<Hit> ToHits(IEnumerable<Match> matches, string text, string? path, Document? doc)
    {
        var hits = new List<Hit>();
        int line = 0, lineStart = 0;
        foreach (var m in matches)
        {
            while (true)
            {
                int i = text.AsSpan(lineStart, m.Index - lineStart).IndexOfAny('\r', '\n');
                if (i < 0) break;
                i += lineStart;
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    if (i + 1 == m.Index) break; // the match is the \n of this \r\n: still the same line
                    i++;
                }
                line++;
                lineStart = i + 1;
            }
            int end = text.AsSpan(m.Index).IndexOfAny('\r', '\n');
            end = end < 0 ? text.Length : m.Index + end;
            int from = m.Index - lineStart > 120 ? m.Index - 60 : lineStart;
            int to = Math.Min(end, Math.Max(from + 400, m.Index));
            hits.Add(new Hit(path, doc, line, m.Index - lineStart, m.Length, text[from..to], m.Index - from));
        }
        return hits;
    }

    /// <summary>Filters like "*.txt *.md !*.log !\node_modules" (a leading ! excludes, !\name excludes a folder).</summary>
    public static IEnumerable<string> Enumerate(string root, string filters, bool recurse, bool hidden)
    {
        var all = filters.Split([' ', ';'], StringSplitOptions.RemoveEmptyEntries);
        var folders = all.Where(f => f.StartsWith(@"!\") || f.StartsWith(@"!+\")).Select(f => f[(f.IndexOf('\\') + 1)..]).ToArray();
        var exclude = all.Where(f => f[0] == '!' && !f.Contains('\\')).Select(f => f[1..]).ToArray();
        var include = all.Where(f => f[0] != '!').Select(f => f == "*.*" ? "*" : f).ToArray();
        static bool Any(string[] patterns, ReadOnlySpan<char> name)
        {
            foreach (var p in patterns) if (FileSystemName.MatchesSimpleExpression(p, name)) return true;
            return false;
        }
        return new FileSystemEnumerable<string>(root, (ref FileSystemEntry e) => e.ToFullPath(), new EnumerationOptions
        {
            RecurseSubdirectories = recurse,
            IgnoreInaccessible = true,
            AttributesToSkip = hidden ? FileAttributes.None : FileAttributes.Hidden | FileAttributes.System,
        })
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && (include.Length == 0 || Any(include, e.FileName)) && !Any(exclude, e.FileName),
            // Junctions are not followed: they can loop.
            ShouldRecursePredicate = (ref FileSystemEntry e) => !Any(folders, e.FileName) && (e.Attributes & FileAttributes.ReparsePoint) == 0,
        };
    }

    public static bool LooksBinary(ReadOnlySpan<byte> file) => TextFormat.FromBom(file) == null && TextFormat.GuessUtf16(file) == null
        && file[..Math.Min(file.Length, 8192)].Contains((byte)0);
}
