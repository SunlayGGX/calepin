using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;

namespace Calepin;

/// <summary>An open file or an untitled text. It can be shown in both panes at once: one editor per pane, same text.</summary>
public sealed class Document : INotifyPropertyChanged
{
    static int _untitled;

    public readonly Editor?[] Editors = new Editor?[2];
    public Editor Editor => Editors[0] ?? Editors[1] ?? throw new InvalidOperationException("Document not loaded");
    public bool Loaded => Editors[0] != null || Editors[1] != null;

    /// <summary>State from the last session, until the tab is first shown.</summary>
    public SessionDoc? Pending;

    public string? Path { get; private set; }
    public string Name { get; private set; }
    public TextFormat Format = TextFormat.Utf8;
    /// <summary>Colors and folding; null for plain text.</summary>
    public Language? Language;
    /// <summary>Picked in the Language menu: kept when the file gets another name.</summary>
    public bool LanguageChosen;
    public bool Lossy, LargeFile, FileReadOnly, UserReadOnly;
    public DateTime DiskTime;
    public long DiskSize;
    public int TextVersion;

    /// <summary>Snapshot of unsaved text, and the text version it holds.</summary>
    public string? Backup;
    public int BackupVersion = -1;
    /// <summary>A big snapshot being written in the background.</summary>
    public Task? BackupTask;

    public Document(string? path, string? name = null)
    {
        Path = path;
        Name = path != null ? System.IO.Path.GetFileName(path) : name ?? $"Untitled {++_untitled}";
        if (path == null && name?.StartsWith("Untitled ") == true && int.TryParse(name[9..], out int n)) _untitled = Math.Max(_untitled, n);
    }

    public void SetPath(string path) { Path = path; Name = System.IO.Path.GetFileName(path); Refresh(); }
    public void SetName(string name) { Name = name; Refresh(); }

    // ---- What the tab shows ----------------------------------------------------------------------------------

    bool _dirty, _pinned, _monitoring;
    int _color;
    public bool Dirty { get => _dirty; set { if (_dirty != value) { _dirty = value; Refresh(); } } }
    public bool Pinned { get => _pinned; set { _pinned = value; Refresh(); } }
    public bool Monitoring { get => _monitoring; set { _monitoring = value; Refresh(); } }
    public int ColorIndex { get => _color; set { _color = value; Refresh(); } }
    public Brush? ColorBrush => _color is > 0 and <= 5 ? (Brush)Application.Current.Resources["Tab" + _color] : Brushes.Transparent;
    public bool Locked => UserReadOnly || FileReadOnly || Lossy;
    /// <summary>Segoe Fluent glyph: eye, lock or nothing.</summary>
    public string Glyph => Monitoring ? "\uE7B3" : Locked ? "\uE72E" : "";
    public string Tip => (Path ?? Name + " (never saved)") + (Dirty ? "\nUnsaved changes" : "") + (Locked ? "\nRead-only" : "");
    /// <summary>For screen readers.</summary>
    public string Spoken => Name + (Dirty ? ", unsaved" : "") + (Locked ? ", read-only" : "");

    public event PropertyChangedEventHandler? PropertyChanged;
    public void Refresh() => PropertyChanged?.Invoke(this, new(null));

    public void ApplyReadOnly() { if (Loaded) Editor.ReadOnly = Locked || Monitoring; Refresh(); }

    /// <summary>Nothing to lose by closing this.</summary>
    public bool IsBlank => Path == null && !Dirty && Loaded && Editor.Length == 0;
}

/// <summary>A tab strip above an editor. The window has two; the second is hidden until a tab moves there.</summary>
public sealed class Pane : DockPanel
{
    public readonly int Index;
    public readonly ObservableCollection<Document> Docs = [];
    public readonly EditorHost Host = new();
    public readonly ListBox Tabs;
    readonly ScrollViewer _scroll;
    Point? _press;
    Document? _dragged;

    public event Action<Pane>? ActiveChanged, NewRequested;
    public event Action<Pane, Document>? CloseRequested, MenuRequested;
    /// <summary>Tab dropped outside this pane's strip, at a screen position.</summary>
    public event Action<Pane, Document, Point>? DraggedOut;

    public Document? Active { get => (Document?)Tabs.SelectedItem; set => Tabs.SelectedItem = value; }

    public Pane(int index)
    {
        Index = index;
        Tabs = new ListBox { Style = (Style)Application.Current.FindResource("TabStrip"), ItemsSource = Docs };
        System.Windows.Automation.AutomationProperties.SetName(Tabs, index == 0 ? "Open files" : "Open files, second view");
        Tabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource != Tabs || _moving) return;
            ActiveChanged?.Invoke(this);
            if (Active != null) Dispatcher.BeginInvoke(() => { if (Active != null) Tabs.ScrollIntoView(Active); }, DispatcherPriority.Loaded);
        };

        var add = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Content = "\uE710", ToolTip = "New file (Ctrl+N)", Margin = new(2, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(add, "New file");
        add.Click += (_, _) => NewRequested?.Invoke(this);
        _scroll = new ScrollViewer { Content = Tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var strip = new Grid { Height = 36, Background = Brushes.Transparent };
        strip.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Auto) });
        strip.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MinWidth = 36 });
        Grid.SetColumn(add, 1);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        strip.Children.Add(_scroll);
        strip.Children.Add(add);
        // An Auto column never shrinks: cap the strip so that "+" stays visible when tabs overflow.
        strip.SizeChanged += (_, e) => _scroll.MaxWidth = Math.Max(0, e.NewSize.Width - 40);
        SetDock(strip, Dock.Top);
        Children.Add(strip);
        Children.Add(Host);

        strip.PreviewMouseWheel += (_, e) => { _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta); e.Handled = true; };
        strip.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) NewRequested?.Invoke(this); };
        Tabs.PreviewMouseDown += OnDown;
        Tabs.PreviewMouseMove += OnMove;
        Tabs.PreviewMouseUp += OnUp;
        Tabs.LostMouseCapture += (_, _) => { _press = null; _dragged = null; };
    }

    bool _moving;

    /// <summary>The list loses its selection while an item moves: hide that from the window.</summary>
    public void Move(int from, int to)
    {
        var active = Active;
        _moving = true;
        Docs.Move(from, to);
        Active = active;
        _moving = false;
    }

    static Document? Under(object source)
    {
        for (var o = source as DependencyObject; o != null; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
            if (o is ListBoxItem i) return i.DataContext as Document;
        return null;
    }

    static bool OnCloseButton(object source)
    {
        for (var o = source as DependencyObject; o is Visual && o is not ListBoxItem; o = VisualTreeHelper.GetParent(o)) if (o is Button) return true;
        return false;
    }

    void OnDown(object s, MouseButtonEventArgs e)
    {
        if (Under(e.OriginalSource) is not { } doc) return;
        if (e.ChangedButton == MouseButton.Middle) { CloseRequested?.Invoke(this, doc); e.Handled = true; }
        else if (e.ChangedButton == MouseButton.Left && !OnCloseButton(e.OriginalSource)) { _press = e.GetPosition(Tabs); _dragged = doc; }
        else if (e.ChangedButton == MouseButton.Right) { Active = doc; MenuRequested?.Invoke(this, doc); e.Handled = true; }
    }

    void OnMove(object s, MouseEventArgs e)
    {
        if (_press is not { } p || _dragged == null || e.LeftButton != MouseButtonState.Pressed) return;
        var at = e.GetPosition(Tabs);
        if (!Tabs.IsMouseCaptured)
        {
            if (Math.Abs(at.X - p.X) < 8 && Math.Abs(at.Y - p.Y) < 12) return;
            Tabs.CaptureMouse();
            Tabs.Cursor = Cursors.SizeWE;
        }
        // Reorder live; pinned tabs stay together at the start.
        int from = Docs.IndexOf(_dragged);
        for (int i = 0; i < Docs.Count; i++)
        {
            if (i == from || Docs[i].Pinned != _dragged.Pinned || Tabs.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c) continue;
            double left = c.TranslatePoint(new(), Tabs).X, mid = left + c.ActualWidth / 2;
            if (i < from ? at.X < mid && at.X >= left : at.X > mid && at.X <= left + c.ActualWidth) { Move(from, i); break; }
        }
    }

    void OnUp(object s, MouseButtonEventArgs e)
    {
        var doc = _dragged;
        bool dragging = Tabs.IsMouseCaptured && doc != null;
        Tabs.Cursor = null;
        var at = e.GetPosition(this);
        if (dragging) Tabs.ReleaseMouseCapture();
        _press = null;
        _dragged = null;
        if (dragging && (at.Y is < -10 or > 46 || at.X < 0 || at.X > ActualWidth)) DraggedOut?.Invoke(this, doc!, PointToScreen(at));
    }

    public void OnCloseClick(Document d) => CloseRequested?.Invoke(this, d);
}

public sealed class BoolToVisibility : IValueConverter
{
    public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) => value is true ^ p is "not" ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}
