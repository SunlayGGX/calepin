using System.Runtime.InteropServices;

namespace Calepin;

/// <summary>A file encoding: code page plus byte order mark.</summary>
public sealed record TextFormat(string Name, Encoding Encoding, bool Bom)
{
    [DllImport("kernel32")] static extern int GetACP();

    static TextFormat()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // With the "Use Unicode UTF-8" Windows option the ANSI code page is UTF-8 itself: use Western instead.
        int acp = GetACP();
        Ansi = new("ANSI", Strict(acp == 65001 ? 1252 : acp), false);
        Main = [Ansi, Utf8, Utf8Bom, Utf16Le, Utf16Be];
        CharacterSets =
        [
            ("Arabic", Sets((28596, "ISO 8859-6"), (720, "OEM 720"), (1256, "Windows-1256"))),
            ("Baltic", Sets((28594, "ISO 8859-4"), (28603, "ISO 8859-13"), (775, "OEM 775"), (1257, "Windows-1257"))),
            ("Central European", Sets((28592, "ISO 8859-2"), (852, "OEM 852"), (1250, "Windows-1250"))),
            ("Chinese", Sets((950, "Big5 (Traditional)"), (936, "GB2312 (Simplified)"), (54936, "GB18030"))),
            ("Cyrillic", Sets((28595, "ISO 8859-5"), (20866, "KOI8-R"), (21866, "KOI8-U"), (10007, "Macintosh"), (855, "OEM 855"), (866, "OEM 866"), (1251, "Windows-1251"))),
            ("Greek", Sets((28597, "ISO 8859-7"), (737, "OEM 737"), (869, "OEM 869"), (1253, "Windows-1253"))),
            ("Hebrew", Sets((28598, "ISO 8859-8"), (862, "OEM 862"), (1255, "Windows-1255"))),
            ("Japanese", Sets((932, "Shift-JIS"), (51932, "EUC-JP"))),
            ("Korean", Sets((949, "Windows-949"), (51949, "EUC-KR"))),
            ("Nordic", Sets((861, "OEM 861: Icelandic"), (865, "OEM 865: Nordic"))),
            ("Thai", Sets((874, "TIS-620"))),
            ("Turkish", Sets((28593, "ISO 8859-3"), (28599, "ISO 8859-9"), (857, "OEM 857"), (1254, "Windows-1254"))),
            ("Vietnamese", Sets((1258, "Windows-1258"))),
            ("Western European", Sets((28591, "ISO 8859-1"), (28605, "ISO 8859-15"), (850, "OEM 850"), (858, "OEM 858"), (860, "OEM 860: Portuguese"), (863, "OEM 863: French"), (437, "OEM-US"), (1252, "Windows-1252"))),
        ];
    }

    static Encoding Strict(int codePage) => Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
    static TextFormat[] Sets(params (int Cp, string Name)[] list) => [.. list.Select(x => new TextFormat(x.Name, Strict(x.Cp), false))];

    public static readonly TextFormat Utf8 = new("UTF-8", new UTF8Encoding(false), false);
    public static readonly TextFormat Utf8Bom = new("UTF-8 BOM", new UTF8Encoding(true), true);
    public static readonly TextFormat Utf16Le = new("UTF-16 LE BOM", new UnicodeEncoding(false, true), true);
    public static readonly TextFormat Utf16Be = new("UTF-16 BE BOM", new UnicodeEncoding(true, true), true);
    public static readonly TextFormat Utf16LeNoBom = new("UTF-16 LE", new UnicodeEncoding(false, false), false);
    public static readonly TextFormat Utf16BeNoBom = new("UTF-16 BE", new UnicodeEncoding(true, false), false);
    public static readonly TextFormat Ansi;
    public static readonly TextFormat[] Main;
    public static readonly (string Group, TextFormat[] Items)[] CharacterSets;

    public static TextFormat ByName(string? name) =>
        Main.Concat([Utf16LeNoBom, Utf16BeNoBom]).Concat(CharacterSets.SelectMany(g => g.Items)).FirstOrDefault(f => f.Name == name) ?? Utf8;

    public static TextFormat? FromBom(ReadOnlySpan<byte> b) =>
        b.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? Utf8Bom
        : b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) ? Utf16Le
        : b.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) ? Utf16Be : null;

    /// <summary>UTF-16 without a BOM: Latin text has a zero in almost every other byte, always on the same side.</summary>
    public static TextFormat? GuessUtf16(ReadOnlySpan<byte> b)
    {
        b = b[..(Math.Min(b.Length, 4096) & ~1)];
        if (b.Length < 4) return null;
        int even = 0, odd = 0;
        for (int i = 0; i < b.Length; i += 2) { if (b[i] == 0) even++; if (b[i + 1] == 0) odd++; }
        double pairs = b.Length / 2;
        return odd > pairs * 0.7 && even < pairs * 0.05 ? Utf16LeNoBom : even > pairs * 0.7 && odd < pairs * 0.05 ? Utf16BeNoBom : null;
    }

    public static TextFormat Detect(ReadOnlySpan<byte> b) =>
        FromBom(b) ?? GuessUtf16(b) ?? (System.Text.Unicode.Utf8.IsValid(b) ? Utf8 : Ansi);

    static int BomLength(ReadOnlySpan<byte> b, Encoding e) =>
        FromBom(b) is { } f && f.Encoding.CodePage == e.CodePage ? f.Encoding.Preamble.Length : 0;

    /// <summary>File bytes to UTF-8. <paramref name="lossy"/> means saving back would not reproduce the file.</summary>
    public byte[] ToUtf8(byte[] file, out bool lossy)
    {
        int skip = BomLength(file, Encoding);
        var body = file.AsSpan(skip);
        if (Encoding is UTF8Encoding)
        {
            lossy = !System.Text.Unicode.Utf8.IsValid(body);
            if (!lossy) return skip == 0 ? file : body.ToArray();
            return Encoding.UTF8.GetBytes(Encoding.GetString(body));
        }
        var text = Encoding.GetString(body);
        try { lossy = !Encoding.GetBytes(text).AsSpan().SequenceEqual(body); }
        catch (EncoderFallbackException) { lossy = true; }
        return Encoding.UTF8.GetBytes(text);
    }

    public string Decode(byte[] file) => Encoding.GetString(file.AsSpan(BomLength(file, Encoding)));

    /// <summary>UTF-8 to file bytes. Throws <see cref="EncoderFallbackException"/> when a character does not exist in this encoding.</summary>
    public byte[] FromUtf8(byte[] utf8)
    {
        if (this == Utf8) return utf8;
        var body = Encoding is UTF8Encoding ? utf8 : Encoding.GetBytes(Encoding.UTF8.GetString(utf8));
        return Bom ? [.. Encoding.Preamble, .. body] : body;
    }
}
