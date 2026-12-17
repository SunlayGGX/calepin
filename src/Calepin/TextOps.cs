using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Calepin;

/// <summary>Pure text transformations behind the Edit menu. No editor, no UI: everything here is unit tested.</summary>
public static class TextOps
{
    // ---- Case -------------------------------------------------------------------------------------------------

    public static string Upper(string s) => s.ToUpper(CultureInfo.CurrentCulture);
    public static string Lower(string s) => s.ToLower(CultureInfo.CurrentCulture);

    /// <summary>First letter of every word up. The rest goes down, unless <paramref name="blend"/> keeps it.</summary>
    public static string Proper(string s, bool blend)
    {
        var a = s.ToCharArray();
        bool inWord = false;
        for (int i = 0; i < a.Length; i++)
        {
            if (!inWord) a[i] = char.ToUpper(a[i]);
            else if (!blend) a[i] = char.ToLower(a[i]);
            // An apostrophe between letters stays inside the word ("don't" is not "Don'T").
            inWord = char.IsLetterOrDigit(a[i]) || (inWord && a[i] is '\'' or '’' && i + 1 < a.Length && char.IsLetter(a[i + 1]));
        }
        return new string(a);
    }

    public static string Sentence(string s, bool blend)
    {
        var a = s.ToCharArray();
        bool start = true;
        for (int i = 0; i < a.Length; i++)
        {
            char next = i + 1 < a.Length ? a[i + 1] : '\0';
            if (char.IsLetterOrDigit(a[i]))
            {
                if (start) a[i] = char.ToUpper(a[i]);
                else if (!blend) a[i] = char.ToLower(a[i]);
                start = false;
            }
            else if (a[i] is '.' or '!' or '?') start = next == '\0' || char.IsWhiteSpace(next);
            // A blank line starts a new paragraph.
            else if (a[i] == '\n' && next is '\n' or '\r' || a[i] == '\r' && next == '\r') start = true;
        }
        return new string(a);
    }

    public static string Invert(string s) => Map(s, c => char.IsUpper(c) ? char.ToLower(c) : char.ToUpper(c));
    public static string RandomCase(string s) => Map(s, c => Random.Shared.Next(2) == 0 ? char.ToLower(c) : char.ToUpper(c));

    public static string Redact(string s, char with)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s) if (!char.IsLowSurrogate(c)) sb.Append(c is '\r' or '\n' ? c : with);
        return sb.ToString();
    }

    static string Map(string s, Func<char, char> f) => string.Create(s.Length, (s, f), static (d, x) =>
    {
        for (int i = 0; i < d.Length; i++) d[i] = x.f(x.s[i]);
    });

    // ---- Lines -----------------------------------------------------------------------------------------------

    public static IEnumerable<string> RemoveConsecutiveDuplicates(IEnumerable<string> lines)
    {
        string? previous = null;
        foreach (var l in lines)
        {
            if (l != previous) yield return l;
            previous = l;
        }
    }

    public static IEnumerable<string> Shuffle(IEnumerable<string> lines)
    {
        var a = lines.ToArray();
        Random.Shared.Shuffle(a);
        return a;
    }

    public enum Sort { Ordinal, IgnoreCase, Locale, Length, Integer, DecimalComma, DecimalDot }

    /// <summary>Stable sort. <paramref name="key"/> picks the part of the line to compare (column selection), or the whole line.</summary>
    public static IEnumerable<string> SortLines(IEnumerable<string> source, Sort kind, bool descending, Func<string, string>? key = null)
    {
        var lines = source.Select(l => (line: l, key: key == null ? l : key(l))).ToList();
        IEnumerable<string> By<T>(Func<string, T> k, IComparer<T> c) =>
            (descending ? lines.OrderByDescending(l => k(l.key), c) : lines.OrderBy(l => k(l.key), c)).Select(l => l.line);

        static BigInteger? Integer(string k) =>
            BigInteger.TryParse(k.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

        switch (kind)
        {
            case Sort.IgnoreCase: return By(k => k, StringComparer.OrdinalIgnoreCase);
            case Sort.Locale: return By(k => k, StringComparer.CurrentCulture);
            case Sort.Length: return By(k => k.Length, Comparer<int>.Default);
            case Sort.Integer:
                // Pure integers compare by value (negatives included); mixed text falls back to natural order.
                return lines.All(l => l.key.Trim() == "" || Integer(l.key) != null)
                    ? By(Integer, Comparer<BigInteger?>.Default)
                    : By(k => k, StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering));
            case Sort.DecimalComma:
            case Sort.DecimalDot:
                var number = new Regex(kind == Sort.DecimalDot ? @"[-+]?(?:\d+(?:\.\d+)?|\.\d+)" : @"[-+]?(?:\d+(?:,\d+)?|,\d+)");
                return By(k => number.Match(k) is { Success: true } m
                    ? double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture) : double.NaN, Comparer<double>.Default);
            default: return By(k => k, StringComparer.Ordinal);
        }
    }

    /// <summary>Re-flows each line to at most <paramref name="width"/> characters, breaking at spaces when possible.</summary>
    public static IEnumerable<string> SplitLines(IEnumerable<string> lines, int width)
    {
        width = Math.Max(2, width);
        foreach (var line in lines)
        {
            var rest = line;
            while (rest.Length > width)
            {
                int space = rest.LastIndexOf(' ', width);
                int cut = space > 0 ? space : char.IsLowSurrogate(rest[width]) ? width - 1 : width;
                yield return rest[..cut];
                rest = rest[(space > 0 ? cut + 1 : cut)..];
            }
            yield return rest;
        }
    }

    public static string JoinLines(IEnumerable<string> lines) =>
        string.Join(" ", lines.Select((l, i) => i == 0 ? l.TrimEnd() : l.Trim()).Where(l => l.Length > 0));

    // ---- Blanks ----------------------------------------------------------------------------------------------

    static readonly char[] Blanks = [' ', '\t'];
    public static string TrimEnd(string l) => l.TrimEnd(Blanks);
    public static string TrimStart(string l) => l.TrimStart(Blanks);
    public static string TrimBoth(string l) => l.Trim(Blanks);

    public static string TabsToSpaces(string line, int tab)
    {
        if (!line.Contains('\t')) return line;
        var sb = new StringBuilder();
        int col = 0;
        foreach (char c in line)
        {
            if (c == '\t') { int n = tab - col % tab; sb.Append(' ', n); col += n; }
            else { sb.Append(c); if (!char.IsLowSurrogate(c)) col++; }
        }
        return sb.ToString();
    }

    /// <summary>Spaces that reach a tab stop become a tab; a single space between words stays.</summary>
    public static string SpacesToTabs(string line, int tab, bool leadingOnly)
    {
        var sb = new StringBuilder();
        int col = 0, run = 0;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == ' ')
            {
                run++;
                col++;
                if (col % tab == 0 && (run > 1 || i + 1 < line.Length && line[i + 1] is ' ' or '\t')) { sb.Append('\t'); run = 0; }
            }
            else if (c == '\t') { run = 0; sb.Append('\t'); col += tab - col % tab; }
            else
            {
                sb.Append(' ', run);
                run = 0;
                if (leadingOnly) return sb.Append(line, i, line.Length - i).ToString();
                sb.Append(c);
                if (!char.IsLowSurrogate(c)) col++;
            }
        }
        return sb.Append(' ', run).ToString();
    }

    // ---- Column editor ---------------------------------------------------------------------------------------

    /// <param name="pad">'0', ' ' or '\0' for no padding.</param>
    public static List<string> Numbers(long first, long step, int repeat, int count, int radix, char pad, bool upper)
    {
        var all = Enumerable.Range(0, count).Select(i =>
        {
            var n = first + (BigInteger)(i / Math.Max(1, repeat)) * step;
            var digits = ToRadix(BigInteger.Abs(n), radix);
            return (sign: n.Sign < 0 ? "-" : "", digits: upper ? digits.ToUpperInvariant() : digits);
        }).ToList();
        int width = all.Count == 0 ? 0 : all.Max(x => x.sign.Length + x.digits.Length);
        return [.. all.Select(x => pad switch
        {
            '0' => x.sign + x.digits.PadLeft(width - x.sign.Length, '0'),
            ' ' => (x.sign + x.digits).PadLeft(width),
            _ => x.sign + x.digits,
        })];
    }

    static string ToRadix(BigInteger n, int radix)
    {
        if (n.IsZero) return "0";
        var sb = new StringBuilder();
        for (; !n.IsZero; n /= radix) sb.Insert(0, "0123456789abcdef"[(int)(n % radix)]);
        return sb.ToString();
    }

    // ---- Misc ------------------------------------------------------------------------------------------------

    /// <summary>Splits on CRLF, LF and CR. "a\n" gives ["a", ""].</summary>
    public static List<string> Lines(string s) => [.. s.Split(["\r\n", "\n", "\r"], StringSplitOptions.None)];

    public static int CountWords(string s)
    {
        int n = 0;
        bool inWord = false;
        foreach (char c in s)
        {
            bool w = char.IsLetterOrDigit(c) || c == '_' || (inWord && c is '\'' or '’');
            if (w && !inWord) n++;
            inWord = w;
        }
        return n;
    }

    /// <summary>The majority line ending of a text, or null when it has none.</summary>
    public static int? DetectEol(ReadOnlySpan<byte> utf8)
    {
        int crlf = 0, cr = 0, lf = 0;
        while (crlf + cr + lf < 1000)
        {
            int i = utf8.IndexOfAny((byte)'\r', (byte)'\n');
            if (i < 0) break;
            if (utf8[i] == '\n') lf++;
            else if (i + 1 < utf8.Length && utf8[i + 1] == '\n') { crlf++; i++; }
            else cr++;
            utf8 = utf8[(i + 1)..];
        }
        if (crlf + cr + lf == 0) return null;
        return crlf >= lf && crlf >= cr ? SC_EOL_CRLF : lf >= cr ? SC_EOL_LF : SC_EOL_CR;
    }

    /// <summary>Distinct words starting with <paramref name="prefix"/>, for word completion.</summary>
    public static List<string> CompletionWords(string text, string prefix, string extraWordChars, bool ignoreNumbers)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_' || extraWordChars.Contains(c);
        for (int i = 0; i < text.Length; i++)
        {
            if (!IsWord(text[i])) continue;
            int start = i;
            while (i < text.Length && IsWord(text[i])) i++;
            var word = text.AsSpan(start, i - start);
            if (word.Length > prefix.Length && word.Length < 200 && word.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && !(ignoreNumbers && char.IsDigit(word[0])))
                found.Add(word.ToString());
        }
        return [.. found.Order(StringComparer.OrdinalIgnoreCase).ThenBy(w => w, StringComparer.Ordinal)];
    }
}
