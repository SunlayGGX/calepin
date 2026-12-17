using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using WF = System.Windows.Forms;

namespace Calepin;

/// <summary>Printing through Scintilla's own page formatter, so that paper shows what the screen shows.</summary>
static class Printing
{
    sealed class Owner(nint handle) : WF.IWin32Window { public nint Handle => handle; }

    public static void Print(MainWindow w, Document d, bool ask)
    {
        try
        {
            using var job = Job(d);
            if (ask)
            {
                using var dialog = new WF.PrintDialog { Document = job, UseEXDialog = true, AllowSelection = d.Editor.HasSelection, AllowSomePages = true };
                dialog.PrinterSettings.FromPage = 1;
                dialog.PrinterSettings.ToPage = 9999;
                if (dialog.ShowDialog(new Owner(new WindowInteropHelper(w).Handle)) != WF.DialogResult.OK) return;
            }
            job.Print();
        }
        catch (Exception e) when (e is InvalidPrinterException or System.ComponentModel.Win32Exception or ExternalException) { Dialog.Tell(w, "Could not print", e.Message); }
    }

    public static void Preview(MainWindow w, Document d)
    {
        try
        {
            using var job = Job(d);
            using var dialog = new WF.PrintPreviewDialog { Document = job, Width = 900, Height = 1000, StartPosition = WF.FormStartPosition.CenterScreen, ShowIcon = false };
            dialog.ShowDialog(new Owner(new WindowInteropHelper(w).Handle));
        }
        catch (Exception e) when (e is InvalidPrinterException or System.ComponentModel.Win32Exception or ExternalException) { Dialog.Tell(w, "Could not show the preview", e.Message); }
    }

    static PrintDocument Job(Document d)
    {
        var e = d.Editor;
        var s = Settings.Current;
        var job = new PrintDocument { DocumentName = d.Name };
        int at = 0, end = 0, page = 0;
        job.BeginPrint += (_, _) =>
        {
            (at, end, page) = job.PrinterSettings.PrintRange == PrintRange.Selection ? (e.SelStart, e.SelEnd, 0) : (0, e.Length, 0);
            e.Send(SCI_SETPRINTCOLOURMODE, s.PrintColors ? SC_PRINT_COLOURONWHITE : SC_PRINT_BLACKONWHITE);
            e.Send(SCI_SETPRINTWRAPMODE, SC_WRAP_WORD);
            // Only the line number margin goes on paper.
            for (int i = 1; i < 4; i++) e.Send(SCI_SETMARGINWIDTHN, i, 0);
            if (!s.PrintLineNumbers) e.Send(SCI_SETMARGINWIDTHN, 0, 0);
        };
        job.EndPrint += (_, _) => { e.Send(SCI_FORMATRANGEFULL, 0, 0); e.Apply(s, d.LargeFile); };
        job.PrintPage += (_, a) =>
        {
            bool some = job.PrinterSettings.PrintRange == PrintRange.SomePages;
            int first = some ? job.PrinterSettings.FromPage : 1, last = some ? job.PrinterSettings.ToPage : int.MaxValue;
            // Pages before the first one still have to be laid out to know where it starts.
            do { page++; at = Page(a, e, at, end, page >= first); } while (page < first && at < end);
            if (page >= first)
            {
                Line(a, s.PrintHeader, d, page, a.MarginBounds.Top - 34);
                Line(a, s.PrintFooter, d, page, a.MarginBounds.Bottom + 16);
            }
            a.HasMorePages = at < end && page < last;
        };
        return job;
    }

    static unsafe int Page(PrintPageEventArgs a, Editor e, int from, int to, bool draw)
    {
        var g = a.Graphics!;
        nint hdc = g.GetHdc();
        try
        {
            double x = Native.GetDeviceCaps(hdc, 88) / 100.0, y = Native.GetDeviceCaps(hdc, 90) / 100.0; // device dots per 1/100 inch
            var b = a.MarginBounds;
            var r = new Native.RangeToFormat
            {
                hdc = hdc, hdcTarget = hdc,
                rc = new() { Left = (int)(b.Left * x), Top = (int)(b.Top * y), Right = (int)(b.Right * x), Bottom = (int)(b.Bottom * y) },
                rcPage = new() { Right = (int)(a.PageBounds.Width * x), Bottom = (int)(a.PageBounds.Height * y) },
                cpMin = from, cpMax = to,
            };
            int next = e.Send(SCI_FORMATRANGEFULL, draw ? 1 : 0, (nint)(&r));
            return next > from ? next : to; // never loop on a page that fits nothing
        }
        finally { g.ReleaseHdc(hdc); }
    }

    static void Line(PrintPageEventArgs a, string template, Document d, int page, float top)
    {
        using var font = new System.Drawing.Font("Segoe UI", 8.5f);
        var parts = template.Replace("{name}", d.Name).Replace("{path}", d.Path ?? d.Name).Replace("{page}", page.ToString())
            .Replace("{date}", DateTime.Now.ToShortDateString()).Replace("{time}", DateTime.Now.ToShortTimeString()).Split('|');
        for (int i = 0; i < Math.Min(3, parts.Length); i++)
        {
            using var f = new System.Drawing.StringFormat { Alignment = i switch { 0 => System.Drawing.StringAlignment.Near, 1 => System.Drawing.StringAlignment.Center, _ => System.Drawing.StringAlignment.Far } };
            a.Graphics!.DrawString(parts[i], font, System.Drawing.Brushes.Black, new System.Drawing.RectangleF(a.MarginBounds.Left, top, a.MarginBounds.Width, 20), f);
        }
    }
}
