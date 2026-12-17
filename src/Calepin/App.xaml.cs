using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Windows.Threading;

namespace Calepin;

/// <summary>Command line, with Notepad++'s switch names.</summary>
public sealed class Args
{
    public List<string> Files = [];
    public int Line = -1, Column = -1, Position = -1;
    public bool ReadOnly, Monitor, NewInstance, NoSession, OnTop, OpenFolders;
    public string? Session;

    public const string Help =
        """
        Calepin.exe [options] [file ...]

        -n<line>            go to that line
        -c<column>          go to that column
        -p<position>        go to that character position
        -ro                 open the files read-only
        -monitor            follow the files as they grow (tail -f)
        -multiInst          open a separate window, outside the session
        -nosession          do not restore the previous session
        -openSession        the file is a saved session: open what it lists
        -openFoldersAsWorkspace   show the given folders in the folder panel
        -alwaysOnTop        keep the window above the others
        """;

    public static Args Parse(IEnumerable<string> args, string folder)
    {
        var a = new Args();
        bool session = false;
        foreach (var s in args)
        {
            if (Value(s, "-n", out int n)) a.Line = n;
            else if (Value(s, "-c", out n)) a.Column = n;
            else if (Value(s, "-p", out n)) a.Position = n;
            else switch (s)
            {
                case "-ro": a.ReadOnly = true; break;
                case "-monitor": a.Monitor = true; break;
                case "-multiInst": a.NewInstance = true; break;
                case "-nosession": a.NoSession = true; break;
                case "-alwaysOnTop": a.OnTop = true; break;
                case "-openSession": session = true; break;
                case "-openFoldersAsWorkspace": a.OpenFolders = true; break;
                default:
                    try
                    {
                        var path = Path.GetFullPath(s, folder);
                        if (!s.StartsWith('-') || File.Exists(path)) a.Files.Add(path); // unknown switches are ignored
                    }
                    catch (ArgumentException) { } // not a path
                    break;
            }
        }
        if (session && a.Files.Count > 0) { a.Session = a.Files[0]; a.Files.Clear(); }
        return a;
    }

    static bool Value(string s, string name, out int n)
    {
        n = 0;
        return s.StartsWith(name, StringComparison.Ordinal) && s.Length > 2 && int.TryParse(s.AsSpan(2), out n);
    }
}

public partial class App : Application
{
    static readonly string InstanceName = $"Calepin-{Environment.UserName}-{Process.GetCurrentProcess().SessionId}";
    static Mutex? _mutex;
    /// <summary>The self-test wants the resources without the startup.</summary>
    internal static bool UnderTest;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (UnderTest) return;
        // Second half of "save as administrator": copies the prepared file over the protected one, then leaves.
        if (e.Args is ["--elevated-copy", var from, var to])
        {
            try { Files.WriteInPlace(to, File.ReadAllBytes(from)); Shutdown(0); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Shutdown(1); }
            return;
        }

        var args = Args.Parse(e.Args, Environment.CurrentDirectory);
        bool primary = false;
        if (!args.NewInstance)
        {
            _mutex = new Mutex(true, @"Local\" + InstanceName, out primary);
            if (!primary && !Settings.Current.NewInstance && SendToRunning(e.Args)) { Shutdown(0); return; }
        }

        DispatcherUnhandledException += OnCrash;
        Theme.Load(Settings.Current.Theme);
        var window = new MainWindow(primary, args);
        MainWindow = window;
        window.Show();
        if (primary) _ = Listen(window);
    }

    static bool SendToRunning(string[] args)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(4000);
            Native.AllowSetForegroundWindow(-1);
            JsonSerializer.Serialize(pipe, (string[])[Environment.CurrentDirectory, .. args]);
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { return false; } // e.g. the other one runs as administrator
    }

    static async Task Listen(MainWindow window)
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(InstanceName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync();
                if (await JsonSerializer.DeserializeAsync<string[]>(pipe) is [var folder, .. var rest]) window.OpenFromOutside(Args.Parse(rest, folder));
            }
            catch (Exception e) when (e is IOException or JsonException) { await Task.Delay(200); }
            catch (UnauthorizedAccessException) { return; } // the name is taken: this window just does not receive files
        }
    }

    bool _crashed;
    void OnCrash(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (_crashed) return; // one report at a time
        _crashed = true;
        try
        {
            (MainWindow as MainWindow)?.SaveSession();
            var log = Path.Combine(Settings.Folder, "error.log");
            Directory.CreateDirectory(Settings.Folder);
            File.AppendAllText(log, $"{DateTime.Now:s} {About.Version}\n{e.Exception}\n\n");
            Dialog.Tell(MainWindow, "Something went wrong", $"Calepin hit an unexpected error and will try to continue. Unsaved text was backed up.\n\n{e.Exception.Message}\n\nDetails: {log}");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        finally { _crashed = false; }
    }

    void OnTabClose(object sender, RoutedEventArgs e)
    {
        var b = (FrameworkElement)sender;
        for (DependencyObject? o = b; o != null; o = VisualTreeHelper.GetParent(o)) if (o is Pane p) { p.OnCloseClick((Document)b.DataContext); return; }
    }
}
