using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace GlassMini;

public class State
{
    public bool Glass { get; set; }
    public bool Eco { get; set; } = true;
    public List<string> Urls { get; set; } = new();
}

public partial class MainWindow : Window
{
    private class Tab
    {
        public WebView2 View = new();
        public Button Header = new() { Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 4, 0) };
        public DateTime Hidden = DateTime.UtcNow;
    }

    private const string Home = "https://duckduckgo.com/";
    private static readonly string Dir = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"))
        ? Path.Combine(AppContext.BaseDirectory, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlassMini");
    private readonly State _s = Load();
    private readonly List<Tab> _tabs = new();
    private Tab? _current;
    private CoreWebView2Environment? _env;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly ListBox _suggest = new() { Background = new SolidColorBrush(Color.FromRgb(42, 47, 64)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Focusable = false };
    private readonly Popup _popup = new() { StaysOpen = false };
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _sleeper = new() { Interval = TimeSpan.FromSeconds(15) };

    public MainWindow()
    {
        InitializeComponent();
        _popup.Child = _suggest;
        _popup.PlacementTarget = Bar;
        _suggest.PreviewMouseLeftButtonUp += (_, _) => { if (_suggest.SelectedItem is string q) Go(q); };
        _typing.Tick += async (_, _) => await SuggestAsync();
        _sleeper.Tick += async (_, _) => await SleepAsync(false);
        StateChanged += async (_, _) => { if (WindowState == WindowState.Minimized && _s.Eco) await SleepAsync(true); else Wake(_current); };
        PreviewKeyDown += Keys;
        Closing += (_, _) => Save();
        Loaded += async (_, _) => await StartAsync();
        ApplyLook();
    }

    private static State Load()
    {
        try { return JsonSerializer.Deserialize<State>(File.ReadAllText(Path.Combine(Dir, "state.json"))) ?? new(); }
        catch { return new(); }
    }

    private void Save()
    {
        _s.Urls = _tabs.Select(t => t.View.Source?.ToString() ?? Home).ToList();
        try { Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "state.json"), JsonSerializer.Serialize(_s)); } catch { }
    }

    private async Task StartAsync()
    {
        try
        {
            var options = new CoreWebView2EnvironmentOptions("--process-per-site --renderer-process-limit=4 --disable-background-networking");
            _env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Dir, "web"), options);
            var urls = _s.Urls.ToList();
            if (urls.Count == 0) urls.Add(Home);
            foreach (var u in urls) await AddAsync(u);
        }
        catch (Exception ex) { MessageBox.Show("Nie można uruchomić WebView2 (zainstaluj Microsoft Edge WebView2 Runtime).\n" + ex.Message); Close(); }
    }

    private async Task<Tab> AddAsync(string? url)
    {
        var t = new Tab();
        t.Header.Content = "Nowa karta";
        t.Header.Click += (_, _) => Select(t);
        t.Header.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(t); };
        _tabs.Add(t);
        Tabs.Children.Add(t.Header);
        t.Header.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        Web.Children.Add(t.View);
        Select(t);
        await t.View.EnsureCoreWebView2Async(_env);
        var cw = t.View.CoreWebView2;
        cw.Profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.Strict;
        cw.DocumentTitleChanged += (_, _) => t.Header.Content = new TextBlock { Text = cw.DocumentTitle, MaxWidth = 160, TextTrimming = TextTrimming.CharacterEllipsis };
        cw.SourceChanged += (_, _) => { if (t == _current && !Address.IsKeyboardFocused) Address.Text = cw.Source; };
        cw.ContainsFullScreenElementChanged += (_, _) => Fullscreen(cw.ContainsFullScreenElement);
        cw.WindowCloseRequested += (_, _) => CloseTab(t);
        // Okna logowania muszą zachować połączenie ze stroną, która je otworzyła.
        cw.NewWindowRequested += async (_, e) =>
        {
            var d = e.GetDeferral();
            try { e.NewWindow = (await AddAsync(null)).View.CoreWebView2; e.Handled = true; }
            finally { d.Complete(); }
        };
        if (url != null) cw.Navigate(url);
        return t;
    }

    private void Select(Tab t)
    {
        if (_current != null && _current != t) _current.Hidden = DateTime.UtcNow;
        _current = t;
        foreach (var x in _tabs)
        {
            x.View.Visibility = x == t ? Visibility.Visible : Visibility.Collapsed;
            x.Header.Background = new SolidColorBrush(x == t ? Color.FromRgb(70, 82, 120) : Color.FromRgb(34, 38, 52));
        }
        Wake(t);
        Address.Text = t.View.Source?.ToString() ?? "";
        _popup.IsOpen = false;
    }

    private void CloseTab(Tab t)
    {
        var i = _tabs.IndexOf(t);
        if (i < 0) return;
        if (_tabs.Count == 1) { Close(); return; }
        _tabs.Remove(t);
        Tabs.Children.Remove(t.Header);
        Web.Children.Remove(t.View);
        t.View.Dispose();
        if (_current == t) Select(_tabs[Math.Min(i, _tabs.Count - 1)]);
    }

    private static void Wake(Tab? t)
    {
        if (t?.View.CoreWebView2 is not { } cw) return;
        t.View.Visibility = Visibility.Visible;
        if (cw.IsSuspended) cw.Resume();
        cw.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
    }

    // Usypia karty w tle. Na baterii szybciej. Karty grające dźwięk zostają.
    private async Task SleepAsync(bool all)
    {
        if (!_s.Eco) return;
        var battery = SystemParameters.PowerLineStatus == PowerLineStatus.Offline;
        var after = TimeSpan.FromSeconds(battery ? 30 : 180);
        foreach (var t in _tabs.ToList())
        {
            if ((!all && (t == _current || DateTime.UtcNow - t.Hidden < after)) || t.View.CoreWebView2 is not { } cw) continue;
            try
            {
                if (cw.IsDocumentPlayingAudio || cw.IsSuspended) continue;
                if (t == _current) t.View.Visibility = Visibility.Collapsed;
                cw.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
                await cw.TrySuspendAsync();
            }
            catch { }
        }
        if (_current != null && WindowState != WindowState.Minimized) { _current.View.Visibility = Visibility.Visible; Wake(_current); }
    }

    private void ApplyLook()
    {
        DockPanel.SetDock(Bars, _s.Glass ? Dock.Bottom : Dock.Top);
        Bar.Margin = _s.Glass ? new Thickness(120, 6, 120, 8) : new Thickness(8, 6, 8, 6);
        Background = new SolidColorBrush(_s.Glass ? Color.FromRgb(36, 44, 70) : Color.FromRgb(23, 26, 36));
        _popup.Placement = _s.Glass ? PlacementMode.Top : PlacementMode.Bottom;
        Eco.Content = _s.Eco ? "Eko: wł." : "Eko: wył.";
        if (_s.Eco) _sleeper.Start(); else _sleeper.Stop();
    }

    private void Fullscreen(bool on)
    {
        Bars.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        WindowStyle = on ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        if (on) { WindowState = WindowState.Normal; WindowState = WindowState.Maximized; }
    }

    private void Go(string text)
    {
        text = text.Trim();
        _popup.IsOpen = false;
        _typing.Stop();
        if (text.Length == 0 || _current?.View.CoreWebView2 is not { } cw) return;
        var url = text.StartsWith("http://") || text.StartsWith("https://") ? text
            : text.Contains('.') && !text.Contains(' ') ? "https://" + text
            : Home + "?q=" + Uri.EscapeDataString(text);
        try { cw.Navigate(url); } catch (ArgumentException) { cw.Navigate(Home + "?q=" + Uri.EscapeDataString(text)); }
        _current.View.Focus();
    }

    private async Task SuggestAsync()
    {
        _typing.Stop();
        var q = Address.Text;
        if (q.Length < 2 || q.Contains("://") || !Address.IsKeyboardFocused) return;
        try
        {
            var json = await Http.GetStringAsync("https://duckduckgo.com/ac/?type=list&q=" + Uri.EscapeDataString(q));
            using var doc = JsonDocument.Parse(json);
            if (Address.Text != q) return;
            _suggest.ItemsSource = doc.RootElement[1].EnumerateArray().Select(x => x.GetString()).Take(6).ToList();
            _suggest.Width = Bar.ActualWidth;
            _popup.IsOpen = _suggest.Items.Count > 0;
        }
        catch { }
    }

    private void AddressChanged(object s, TextChangedEventArgs e) { _typing.Stop(); if (Address.IsKeyboardFocused) _typing.Start(); }
    private void AddressKey(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Go(_suggest.SelectedItem as string is { } pick && _popup.IsOpen ? pick : Address.Text);
        else if (e.Key == Key.Escape) _popup.IsOpen = false;
    }

    private void Keys(object s, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.T) NewTab(s, e);
        else if (e.Key == Key.W && _current != null) CloseTab(_current);
        else if (e.Key == Key.L) { Address.Focus(); Address.SelectAll(); }
        else return;
        e.Handled = true;
    }

    private async void NewTab(object s, RoutedEventArgs e) { if (_env != null) { await AddAsync(Home); Address.Focus(); Address.SelectAll(); } }
    private void Back(object s, RoutedEventArgs e) { if (_current?.View.CanGoBack == true) _current.View.GoBack(); }
    private void Forward(object s, RoutedEventArgs e) { if (_current?.View.CanGoForward == true) _current.View.GoForward(); }
    private void Reload(object s, RoutedEventArgs e) => _current?.View.CoreWebView2?.Reload();
    private void ToggleStyle(object s, RoutedEventArgs e) { _s.Glass = !_s.Glass; ApplyLook(); }
    private void ToggleEco(object s, RoutedEventArgs e) { _s.Eco = !_s.Eco; ApplyLook(); }
}
