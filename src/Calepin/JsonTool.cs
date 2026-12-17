namespace Calepin;

/// <summary>Tools > JSON. Works on text, valid or not: formatting only changes the white space between tokens.</summary>
public static class JsonTool
{
    /// <param name="Index">UTF-16 index in the checked text.</param>
    public sealed record Issue(int Index, int Length, string Message);

    public static string Format(string s, string indent, string eol) => Rewrite(s, indent, eol, true);

    /// <summary>One line, except after // comments, which need their line end.</summary>
    public static string Compact(string s, string eol) => Rewrite(s, "", eol, false);

    static string Rewrite(string s, string indent, string eol, bool pretty)
    {
        var sb = new StringBuilder(s.Length + (pretty ? s.Length / 2 : 0));
        int depth = 0;
        bool owed = false, newlineBefore = false; // owed: the next token starts a new line
        void Line()
        {
            if (!pretty) return;
            sb.Append(eol);
            for (int d = 0; d < depth; d++) sb.Append(indent);
        }
        for (int i = 0; i < s.Length;)
        {
            char c = s[i];
            if (c is ' ' or '\t' or '\r' or '\n') { newlineBefore |= c == '\n'; i++; continue; }
            int end;
            if (c == '/' && i + 1 < s.Length && s[i + 1] is '/' or '*')
            {
                bool line = s[i + 1] == '/';
                end = line ? IndexOfLineEnd(s, i) : s.IndexOf("*/", i + 2, StringComparison.Ordinal) is var e and >= 0 ? e + 2 : s.Length;
                if (!newlineBefore && sb.Length > 0) sb.Append(' '); // stays at the end of its line
                else if (sb.Length > 0) { Line(); owed = false; }
                sb.Append(s, i, end - i);
                if (line) { if (pretty) owed = true; else sb.Append(eol); }
                else if (newlineBefore) owed = true;
            }
            else
            {
                if (c is '}' or ']')
                {
                    owed = false;
                    depth = Math.Max(0, depth - 1);
                    if (sb.Length > 0) Line();
                    sb.Append(c);
                    end = i + 1;
                    if (depth == 0) owed = true; // JSON Lines: one value per line
                }
                else
                {
                    if (owed) { Line(); owed = false; }
                    if (c is '{' or '[')
                    {
                        sb.Append(c);
                        end = i + 1;
                        int next = end;
                        while (next < s.Length && s[next] is ' ' or '\t' or '\r' or '\n') next++;
                        if (next < s.Length && s[next] == (c == '{' ? '}' : ']')) { sb.Append(s[next]); end = next + 1; if (depth == 0) owed = true; }
                        else { depth++; owed = true; }
                    }
                    else if (c == ',') { sb.Append(','); end = i + 1; owed = true; }
                    else if (c == ':') { sb.Append(pretty ? ": " : ":"); end = i + 1; }
                    else
                    {
                        end = c is '"' or '\'' ? StringEnd(s, i) : WordEnd(s, i);
                        sb.Append(s, i, end - i);
                    }
                }
            }
            newlineBefore = false;
            i = end;
        }
        return sb.ToString();
    }

    static int IndexOfLineEnd(string s, int from) => s.AsSpan(from).IndexOfAny('\r', '\n') is var n and >= 0 ? from + n : s.Length;

    /// <summary>After the closing quote; an unclosed string stops at its line end.</summary>
    static int StringEnd(string s, int start)
    {
        char q = s[start];
        for (int i = start + 1; i < s.Length; i++)
        {
            if (s[i] == '\\') i++;
            else if (s[i] == q) return i + 1;
            else if (s[i] is '\r' or '\n') return i;
        }
        return s.Length;
    }

    static int WordEnd(string s, int start)
    {
        int i = start;
        while (i < s.Length && s[i] is not (' ' or '\t' or '\r' or '\n' or '{' or '}' or '[' or ']' or ',' or ':' or '"' or '\'') && !(s[i] == '/' && i + 1 < s.Length && s[i + 1] is '/' or '*')) i++;
        return Math.Max(i, start + 1);
    }

    // ---- Check -----------------------------------------------------------------------------------------------

    /// <summary>Every problem it can find: it goes on after most of them, as a reader would.</summary>
    public static List<Issue> Check(string s) => new Checker(s).Run();

    sealed class Checker(string s)
    {
        const int MaxDepth = 1000, MaxIssues = 1000;
        readonly List<Issue> _issues = [];
        int _i;

        void Add(int index, int length, string message) { if (_issues.Count < MaxIssues) _issues.Add(new(index, Math.Max(1, length), message)); }

        public List<Issue> Run()
        {
            Space();
            if (_i >= s.Length) { Add(0, 0, "Empty: JSON needs a value"); return _issues; }
            Value(0);
            Space();
            if (_i < s.Length) Add(_i, 1, "Text after the end of the JSON value");
            return _issues;
        }

        bool Stop => _issues.Count >= MaxIssues;

        /// <summary>White space and comments, which JSON does not allow.</summary>
        void Space()
        {
            while (_i < s.Length)
            {
                char c = s[_i];
                if (c is ' ' or '\t' or '\r' or '\n') { _i++; continue; }
                if (c == '/' && _i + 1 < s.Length && s[_i + 1] is '/' or '*')
                {
                    int end = s[_i + 1] == '/' ? IndexOfLineEnd(s, _i) : s.IndexOf("*/", _i + 2, StringComparison.Ordinal) is var e and >= 0 ? e + 2 : s.Length;
                    Add(_i, end - _i, "Comments are not allowed in JSON");
                    _i = end;
                    continue;
                }
                return;
            }
        }

        void Value(int depth)
        {
            if (depth > MaxDepth) { Add(_i, 1, "Nested too deep: checking stops here"); _i = s.Length; return; }
            char c = s[_i];
            switch (c)
            {
                case '{': Container(depth, '{', '}'); break;
                case '[': Container(depth, '[', ']'); break;
                case '"' or '\'': String(); break;
                default:
                    if (c == '-' || char.IsAsciiDigit(c)) Number();
                    else if (char.IsLetter(c) || c is '_' or '$' or '+' or '.') Word();
                    else { Add(_i, 1, $"Unexpected '{c}'"); _i++; }
                    break;
            }
        }

        void Container(int depth, char open, char close)
        {
            int start = _i++;
            var keys = open == '{' ? new HashSet<string>(StringComparer.Ordinal) : null;
            Space();
            if (_i < s.Length && s[_i] == close) { _i++; return; }
            while (!Stop)
            {
                if (_i >= s.Length) { Add(start, 1, $"'{open}' is never closed"); return; }
                if (s[_i] == ',') { Add(_i, 1, "Missing value before ','"); _i++; Space(); continue; }
                if (s[_i] is '}' or ']' && s[_i] != close) { Add(_i, 1, $"'{s[_i]}' closes nothing: '{open}' is still open"); _i++; Space(); continue; }
                int before = _i;
                if (keys != null)
                {
                    Key(keys);
                    Space();
                    if (_i < s.Length && s[_i] == ':') { _i++; Space(); }
                    else Add(_i, 1, "Missing ':' after the key");
                    if (_i >= s.Length || s[_i] is ',' or '}') Add(_i, 1, "Missing value");
                    else Value(depth + 1);
                }
                else Value(depth + 1);
                Space();
                if (_i >= s.Length) { Add(start, 1, $"'{open}' is never closed"); return; }
                if (s[_i] == ',')
                {
                    int comma = _i++;
                    Space();
                    if (_i < s.Length && s[_i] == close) { Add(comma, 1, "Trailing comma"); _i++; return; }
                }
                else if (s[_i] == close) { _i++; return; }
                else if (s[_i] is '}' or ']') { Add(_i, 1, $"'{s[_i]}' does not match '{open}' on line {LineOf(start)}"); _i++; return; }
                else Add(_i, 1, "Missing ','");
                if (_i == before) _i++; // never stuck on the same character
            }
        }

        int LineOf(int index) => s.AsSpan(0, index).Count('\n') + 1;

        void Key(HashSet<string> keys)
        {
            int start = _i;
            string name;
            if (s[_i] is '"' or '\'') { String(); name = s[start.._i]; }
            else
            {
                int end = WordEnd(s, _i);
                name = '"' + s[_i..end] + '"';
                Add(_i, end - _i, "Keys need double quotes");
                _i = end;
            }
            if (!keys.Add(name.Trim('\'', '"'))) Add(start, _i - start, $"Duplicate key {name}");
        }

        void String()
        {
            int start = _i;
            char q = s[_i++];
            if (q == '\'') Add(start, StringEnd(s, start) - start, "Strings need double quotes");
            for (; _i < s.Length; _i++)
            {
                char c = s[_i];
                if (c == q) { _i++; return; }
                if (c is '\r' or '\n') break;
                if (c < ' ') Add(_i, 1, "Control character in a string: write it as \\t, \\n or \\u00XX");
                else if (c == '\\')
                {
                    char e = _i + 1 < s.Length ? s[_i + 1] : '\0';
                    if (e == 'u')
                    {
                        if (_i + 5 >= s.Length || s.AsSpan(_i + 2, 4).ContainsAnyExcept("0123456789abcdefABCDEF")) Add(_i, 2, "\\u needs four hexadecimal digits");
                    }
                    else if (e is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't')) Add(_i, 2, $"Unknown escape \\{e}");
                    _i++;
                }
            }
            Add(start, _i - start, "String never closed on its line");
        }

        void Number()
        {
            int start = _i;
            _i = WordEnd(s, _i);
            var text = s.AsSpan(start, _i - start);
            if (!System.Text.RegularExpressions.Regex.IsMatch(text, @"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?$")) Add(start, _i - start, $"Not a valid number: {text}");
        }

        void Word()
        {
            int start = _i;
            _i = WordEnd(s, _i);
            var w = s[start.._i];
            if (w is "true" or "false" or "null") return;
            Add(start, _i - start, w is "True" or "False" or "None" or "TRUE" or "FALSE" or "NULL" or "Null" ? $"Write {w.ToLowerInvariant().Replace("none", "null")} in lower case"
                : w is "NaN" or "Infinity" or "undefined" or "+Infinity" ? $"{w} is not allowed in JSON" : $"Text without quotes: {(w.Length > 40 ? w[..40] + "\u2026" : w)}");
        }
    }
}
