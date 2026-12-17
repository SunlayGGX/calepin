using System.Runtime.InteropServices;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Calepin;

public static class Native
{
    public delegate nint WndProc(nint hwnd, uint msg, nint w, nint l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASSEX
    {
        public int cbSize; public uint style; public WndProc lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; public nint hIconSm;
    }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT Monitor, Work; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SCNotification
    {
        public nint hwndFrom, idFrom; public uint code;
        public nint position; public int ch, modifiers, modificationType; public nint text, length, linesAdded; public int message;
        public nint wParam, lParam, line; public int foldLevelNow, foldLevelPrev, margin, listType, x, y, token;
        public nint annotationLinesAdded; public int updated, listCompletionMethod, characterSource;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RangeToFormat { public nint hdc, hdcTarget; public RECT rc, rcPage; public nint cpMin, cpMax; }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern nint LoadLibrary(string path);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandle(string? name);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint CreateWindowEx(uint ex, string cls, string? name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint DefWindowProc(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] public static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint SendMessage(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] public static extern nint SetParent(nint hwnd, nint parent);
    [DllImport("user32")] public static extern nint GetParent(nint hwnd);
    [DllImport("user32")] public static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32")] public static extern bool MoveWindow(nint hwnd, int x, int y, int w, int h, bool repaint);
    [DllImport("user32")] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] public static extern bool GetClientRect(nint hwnd, out RECT r);
    [DllImport("user32")] public static extern nint SetFocus(nint hwnd);
    [DllImport("user32")] public static extern nint GetFocus();
    [DllImport("user32")] public static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32")] public static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] public static extern bool IsZoomed(nint hwnd);
    [DllImport("user32")] public static extern bool EnableWindow(nint hwnd, bool enable);
    [DllImport("user32")] public static extern nint SetCapture(nint hwnd);
    [DllImport("user32")] public static extern bool ReleaseCapture();
    [DllImport("user32")] public static extern short GetKeyState(int vk);
    [DllImport("user32")] public static extern bool TranslateMessage(ref System.Windows.Interop.MSG m);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint DispatchMessage(ref System.Windows.Interop.MSG m);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] public static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32")] public static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32")] public static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport("user32")] public static extern int FillRect(nint hdc, ref RECT r, nint brush);
    [DllImport("gdi32")] public static extern nint CreateSolidBrush(int color);
    [DllImport("gdi32")] public static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] public static extern int GetDeviceCaps(nint hdc, int index);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint GetProp(nint hwnd, string name);
    [DllImport("user32")] public static extern bool AddClipboardFormatListener(nint hwnd);
    [DllImport("user32")] public static extern bool RemoveClipboardFormatListener(nint hwnd);
    [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] public static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(nint mon, ref MONITORINFO mi);
    [DllImport("ole32")] public static extern int RegisterDragDrop(nint hwnd, IOleDropTarget target);
    [DllImport("ole32")] public static extern int RevokeDragDrop(nint hwnd);
    [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(nint hwnd, string? app, string? ids);
    // Undocumented but stable since Windows 10 1903, and what Notepad++ and Explorer use for dark scroll bars and menus.
    [DllImport("uxtheme", EntryPoint = "#133")] public static extern bool AllowDarkModeForWindow(nint hwnd, bool allow);
    [DllImport("uxtheme", EntryPoint = "#135")] public static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme", EntryPoint = "#136")] public static extern void FlushMenuThemes();

    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public nint hwnd; public uint wFunc; public string pFrom; public string? pTo; public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted; public nint hNameMappings; public string? lpszProgressTitle;
    }

    public static bool MoveToRecycleBin(string path)
    {
        // FO_DELETE; FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING (warn if it cannot be recycled).
        var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = path + "\0\0", fFlags = 0x40 | 0x10 | 0x4000 };
        return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted && !File.Exists(path);
    }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IOleDropTarget
    {
        [PreserveSig] int DragEnter(IDataObject data, int keys, long pt, ref int effect);
        [PreserveSig] int DragOver(int keys, long pt, ref int effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(IDataObject data, int keys, long pt, ref int effect);
    }

    /// <summary>Takes file drops on an editor and leaves text drag and drop to Scintilla.</summary>
    public sealed class FileDropTarget(IOleDropTarget inner, Action<string[]> dropped) : IOleDropTarget
    {
        bool _files;
        static string[]? Files(IDataObject data) => new System.Windows.DataObject(data).GetData(System.Windows.DataFormats.FileDrop) as string[];

        public int DragEnter(IDataObject data, int keys, long pt, ref int effect)
        {
            _files = new System.Windows.DataObject(data).GetDataPresent(System.Windows.DataFormats.FileDrop);
            if (!_files) return inner.DragEnter(data, keys, pt, ref effect);
            effect = 1;
            return 0;
        }
        public int DragOver(int keys, long pt, ref int effect)
        {
            if (!_files) return inner.DragOver(keys, pt, ref effect);
            effect = 1;
            return 0;
        }
        public int DragLeave() => _files ? 0 : inner.DragLeave();
        public int Drop(IDataObject data, int keys, long pt, ref int effect)
        {
            if (!_files) return inner.Drop(data, keys, pt, ref effect);
            effect = 1;
            if (Files(data) is { } files) dropped(files);
            return 0;
        }
    }
}
