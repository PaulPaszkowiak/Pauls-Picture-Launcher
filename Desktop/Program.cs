using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Picture;
namespace Desktop;

public class Prefs
{
    public bool German { get; set; }
    public bool Auto { get; set; } = true;
    public bool Remember { get; set; }
    public bool Sound { get; set; }
    public bool PausePlaying { get; set; } = true;
    public bool Offline { get; set; }
    public int Speed { get; set; } = 1024;
    public int Release { get; set; } = 1;
    public string Last { get; set; } = "";
    public string Path { get; set; } = "";
    public HashSet<string> Favorites { get; set; } = [];
    public HashSet<string> Manual { get; set; } = [];
}
public partial class Shell : Window
{
    readonly string home, settings, sessionFile;
    readonly Local server;
    readonly Client api;
    Library library;
    readonly Prefs prefs;
    Product[] items = [];
    Product selected = null!;
    string? session;
    readonly List<Product> pending = [];
    CancellationTokenSource? cancel;
    Product? active;
    bool paused, closing;
    readonly bool audit;
    readonly Stopwatch startup = Stopwatch.StartNew();
    readonly Dictionary<string, ImageSource> images = [];
    string T(string en, string de) => prefs.German ? de : en;
    string V(int v) => "1." + (v - 1) + ".0";
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--health"))
            return File.Exists(Path.Combine(AppContext.BaseDirectory, "fixtures", "TestProduct.exe")) && typeof(Library).Assembly != null ? 0 : 4;
        var app = new Application();
        using var mutex = new Mutex(true, @"Local\PaulsPictureDemoV01" + (args.Contains("--soak") ? "Soak" : ""), out var owner);
        if (!owner)
            return 2;
        try
        {
            return app.Run(new Shell(args));
        }
        catch (Exception e) { Console.Error.WriteLine(e.GetType().Name); return 1; }
    }
    public Shell(string[] args)
    {
        InitializeComponent();
        audit = args.Contains("--audit") || args.Contains("--soak");
        Title += "   v" + typeof(Shell).Assembly.GetName().Version!.ToString(3);
        var baseDir = AppContext.BaseDirectory;
        string probe = Path.Combine(baseDir, "fixtures");
        if (!Directory.Exists(probe))
            probe = Path.GetFullPath(Path.Combine(baseDir, "../../../../Probe/bin/Release/net10.0-windows"));
        home = audit ? Path.GetFullPath("checks/ui-" + Guid.NewGuid().ToString("N")) : Path.GetFullPath(Environment.GetEnvironmentVariable("PP_LOCAL_HOME") ?? Path.Combine(baseDir, "LocalData"));
        Directory.CreateDirectory(home);
        settings = Path.Combine(home, "settings.json");
        sessionFile = Path.Combine(home, "session");
        try
        {
            prefs = File.Exists(settings) ? JsonSerializer.Deserialize<Prefs>(File.ReadAllText(settings)) ?? new() : new();
        }
        catch (JsonException) { File.Move(settings, settings + "." + Guid.NewGuid().ToString("N") + ".invalid"); prefs = new(); }
        prefs.Release = Math.Clamp(prefs.Release, 1, 3);
        prefs.Speed = Math.Clamp(prefs.Speed, 0, 4096);
        if (string.IsNullOrEmpty(prefs.Path) || !Path.GetFullPath(prefs.Path).StartsWith(Path.GetDirectoryName(home)! + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            prefs.Path = Path.Combine(home, "Products");
        prefs.Favorites ??= [];
        prefs.Manual ??= [];
        server = new Local(probe, home) { Version = prefs.Release };
        api = StartServer();
        library = new(api, server.Anchor, prefs.Path)
        {
            LimitKB = prefs.Speed
        };
        if (prefs.Remember)
            session = server.Restore(sessionFile);
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && active == null)
                GC.Collect(2, GCCollectionMode.Optimized, false);
        };
        Loaded += async (_, _) => await Guard(async () =>
        {
            items = await api.Catalog();
            selected = items.FirstOrDefault(x => x.Id == prefs.Last) ?? items.First();
            Refresh();
            Save();
            if (audit)
            {
                if(args.Contains("--soak")) await Soak(); else await Audit();
                return;
            }
            Automatic();
        });
        Closing += (_, e) => { if (active != null) { closing = true; e.Cancel = true; cancel?.Cancel(); } };
        Closed += (_, _) => { api.Dispose(); Task.Run(async () => await server.DisposeAsync()).GetAwaiter().GetResult(); };
    }
    Client StartServer()
    {
        Task.Run(server.Start).GetAwaiter().GetResult();
        return server.Connect();
    }
    void Save()
    {
        var tmp = settings + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(prefs));
        File.Move(tmp, settings, true);
    }
    async Task Guard(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            Status.Text = T("Operation failed", "Vorgang fehlgeschlagen") + " · " + ex.GetType().Name;
            Detail.Text = T("Check connection, files and storage. Retry via Manage.", "Verbindung, Dateien und Speicher prüfen. Erneut über Verwalten.");
            if (audit)
            {
                File.WriteAllText("audit-error.txt", ex.ToString());
                Application.Current.Shutdown(3);
            }
        }
    }
    void Refresh()
    {
        var p = selected;
        Home.Content = T("Home", "Start");
        Shelf.Content = T("Library", "Bibliothek");
        Queue.Content = T("Downloads", "Downloads") + "  " + (pending.Count + (active != null ? 1 : 0));
        Account.Content = session == null ? T("Sign in", "Anmelden") : T("Demo · Sign out", "Demo · Abmelden");
        ProductsLabel.Text = T("YOUR PRODUCTS", "DEINE PRODUKTE");
        Manage.Content = T("Manage  ▴", "Verwalten  ▴");
        Rail.Children.Clear();
        foreach (var x in items.OrderByDescending(x => prefs.Favorites.Contains(x.Id)))
        {
            var b = new Button { Content = (prefs.Favorites.Contains(x.Id) ? "★ " : "") + x.Title, Height = 57, HorizontalContentAlignment = HorizontalAlignment.Left, Background = x == p ? Brush("#21516B") : Brush("#0C1929") };
            b.Click += (_, _) => Choose(x);
            Rail.Children.Add(b);
        }
        if (!images.ContainsKey(p.Id))
            images[p.Id] = Landscape.Draw(p.Id);
        Art.Source = images[p.Id];
        Badge.Text = $"{p.Kind}      /      {(p.Login ? T("ACCOUNT", "KONTO") : T("FREE", "FREI"))}";
        Headline.Text = p.Title;
        News.Text = p.News;
        Notes.Text = p.Notes;
        NewsLabel.Text = T("LATEST NEWS", "NEUIGKEITEN");
        PatchLabel.Text = "PATCH NOTES    /    " + V(server.Version);
        int v = library.Version(p.Id);
        bool running = library.Running(p.Id);
        State.Text = (prefs.Offline ? "○  Offline" : "●  Localhost") + "     ·     " + (v == 0 ? T("Available", "Verfügbar") : V(v)) + (v > 0 && v < server.Version ? "   →   " + V(server.Version) : "");
        Action.IsEnabled = !running && !(prefs.Offline && (p.Login || v == 0)) && !pending.Contains(p);
        Action.Content = running ? T("RUNNING", "LÄUFT") : active == p ? T("PAUSE", "PAUSE") : pending.Contains(p) ? T("QUEUED", "GEPLANT") : p.Login && session == null ? T("SIGN IN", "ANMELDEN") : File.Exists(PartMarker(p)) ? T("RESUME", "FORTSETZEN") : v == 0 ? T("INSTALL", "INSTALLIEREN") : v < server.Version && !prefs.Offline ? "UPDATE" : p.Kind == "GAME" ? T("PLAY", "SPIELEN") : T("OPEN", "ÖFFNEN");
        if (Sheet.Visibility == Visibility.Visible && Page.Children.Count > 0 && Page.Children[0] is TextBlock heading && heading.Text == "Downloads")
            Downloads();
        if (active == null)
        {
            Bar.Value = 0;
            Status.Text = p.Title + "   /   " + Action.Content;
            Detail.Text = library.Folder(p.Id);
        }
    }
    string PartMarker(Product p) => Path.Combine(home, p.Id + ".pending");
    static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    void Choose(Product x)
    {
        selected = x;
        prefs.Last = x.Id;
        Save();
        Sheet.Visibility = Visibility.Collapsed;
        Refresh();
    }
    void GoHome(object sender, RoutedEventArgs e) => Choose(selected);
    void Panel(string title)
    {
        Sheet.Visibility = Visibility.Visible;
        Page.Children.Clear();
        Label(title, 28);
    }
    void Label(string text, double size = 15) => Page.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Margin = new Thickness(4, 8, 2, 12) });
    void Add(string text, Action f)
    {
        var b = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Left };
        b.Click += async (_, _) => await Guard(() => { f(); return Task.CompletedTask; });
        Page.Children.Add(b);
    }
    void Toggle(string text, bool value, Action<bool> f)
    {
        var b = new CheckBox { Content = text, IsChecked = value };
        b.Click += (_, _) => { f(b.IsChecked == true); Save(); Refresh(); };
        Page.Children.Add(b);
    }
    void ShowLibrary(object? sender = null, RoutedEventArgs? e = null)
    {
        Panel(T("Library", "Bibliothek"));
        foreach (var p in items.OrderByDescending(x => prefs.Favorites.Contains(x.Id)))
        {
            var v = library.Version(p.Id);
            Add($"{p.Title}      /      {p.Kind}      ·      " + (v == 0 ? T("Available", "Verfügbar") : V(v)) + "      →", () => Choose(p));
        }
    }
    void Downloads(object? sender = null, RoutedEventArgs? e = null)
    {
        Panel("Downloads");
        if (active != null)
        {
            Label(active.Title);
            Add("Ⅱ   Pause", () => cancel?.Cancel());
        }
        foreach (var p in pending.ToArray())
            Add(p.Title + T("    ·    Remove from queue", "    ·    Aus Liste nehmen"), () => { pending.Remove(p); Refresh(); Downloads(); });
        foreach (var p in items.Where(p => File.Exists(PartMarker(p)) && p != active && !pending.Contains(p)))
            Add(p.Title + T("    ·    Resume", "    ·    Fortsetzen"), () => Enqueue(p));
        foreach (var p in items.Where(p => File.Exists(PartMarker(p)) && p != active && !pending.Contains(p)))
            Add(p.Title + T("    ·    Cancel download", "    ·    Download abbrechen"), () => { library.CancelPartial(p.Id); File.Delete(PartMarker(p)); Refresh(); Downloads(); });
        if (active == null && pending.Count == 0)
            Label(T("No active downloads", "Keine aktiven Downloads"));
    }
    async void Login(object sender, RoutedEventArgs e) => await Guard(async () =>
    {
        if (prefs.Offline)
            return;
        if (session == null)
        {
            session = await api.SignIn();
            Remember();
        }
        else
        {
            await api.Logout(session);
            session = null;
            File.Delete(sessionFile);
        }
        Refresh();
        Automatic();
    });
    void Remember()
    {
        if (prefs.Remember && session != null)
            Vault.Write(sessionFile, Encoding.UTF8.GetBytes(session + "|" + DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds()));
        else
            File.Delete(sessionFile);
    }
    void Automatic()
    {
        if (!prefs.Auto || prefs.Offline)
            return;
        foreach (var x in items.Where(x => !prefs.Manual.Contains(x.Id) && (!x.Login || session != null) && !library.Running(x.Id) && library.Version(x.Id) > 0 && library.Version(x.Id) < server.Version))
            Enqueue(x);
    }
    async void Act(object sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var p = selected;
        Sheet.Visibility = Visibility.Collapsed;
        if (active == p)
        {
            cancel?.Cancel();
            return;
        }
        if (p.Login && session == null)
        {
            Login(sender, e);
            return;
        }
        if (!prefs.Offline && (library.Version(p.Id) < server.Version || File.Exists(PartMarker(p))))
        {
            Enqueue(p);
            return;
        }
        if (!library.Check(p.Id))
        {
            if (prefs.Offline)
                Status.Text = T("Go online to repair", "Zur Reparatur online gehen");
            else
                Enqueue(p);
            return;
        }
        using var proc = await library.Launch(p, prefs.Offline ? null : session);
        Refresh();
        await proc.WaitForExitAsync();
        Refresh();
        Automatic();
    });
    void Enqueue(Product p)
    {
        if (prefs.Offline || active == p || pending.Contains(p) || library.Running(p.Id))
            return;
        if (p.Login && session == null)
        {
            Status.Text = T("Please sign in", "Bitte anmelden");
            return;
        }
        pending.Add(p);
        Refresh();
        Pump();
    }
    async void Pump()
    {
        if (active != null)
            return;
        while (pending.Count > 0 && !closing)
        {
            active = pending[0];
            pending.RemoveAt(0);
            var x = active;
            paused = false;
            cancel = new();
            var ct = cancel.Token;
            string? failed = null;
            try
            {
                Refresh();
                File.WriteAllText(PartMarker(x), "1");
                var progress = new Progress<Transfer>(t =>
                {
                    if (active != x)
                        return;
                    Bar.Value = 100d * t.Done / t.Total;
                    Status.Text = $"{x.Title}    /    {(t.Stage == "verify" ? T("Verifying", "Prüfen") : T("Downloading", "Download"))}   {Bar.Value:N1} %";
                    Detail.Text = $"{t.Done / 1048576d:N2} / {t.Total / 1048576d:N2} MiB   •   {t.Rate / 1048576:N2} MiB/s   •   {(t.Total - t.Done) / Math.Max(t.Rate, 1):N0} s";
                });
                while (prefs.PausePlaying && items.Any(p => library.Running(p.Id)))
                {
                    Status.Text = T("Waiting for product exit", "Warte auf Programmende");
                    await Task.Delay(500, ct);
                }
                var token = session;
                await Task.Run(() => library.InstallRetry(x.Id, token, progress, ct), ct);
                File.Delete(PartMarker(x));
                if (prefs.Sound)
                    System.Media.SystemSounds.Asterisk.Play();
            }
            catch (OperationCanceledException) { paused = true; }
            catch (Exception ex) { failed = ex.GetType().Name; }
            finally { cancel.Dispose(); cancel = null; active = null; Refresh(); }
            if (failed != null || paused)
                Status.Text = x.Title + "  ·  " + (failed ?? T("Paused", "Pausiert"));
        }
        if (closing)
            Close();
        else if (active == null)
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
    }
    void Options(object sender, RoutedEventArgs e)
    {
        var p = selected;
        Panel(p.Title);
        Toggle(T("Favorite", "Favorit"), prefs.Favorites.Contains(p.Id), on => { if (on) prefs.Favorites.Add(p.Id); else prefs.Favorites.Remove(p.Id); });
        Toggle(T("Automatic updates", "Automatische Updates"), !prefs.Manual.Contains(p.Id), on => { if (on) prefs.Manual.Remove(p.Id); else prefs.Manual.Add(p.Id); });
        Label(library.Folder(p.Id));
        if (library.Version(p.Id) == 0)
            return;
        Add(T("Check files and repair", "Dateien prüfen und reparieren"), () => { Choose(p); if (!library.Check(p.Id)) { if (prefs.Offline) Status.Text = T("Go online to repair", "Zur Reparatur online gehen"); else Enqueue(p); return; } Status.Text = T("Files verified", "Dateien geprüft"); });
        Add(T("Open folder", "Ordner öffnen"), () => Process.Start(new ProcessStartInfo(library.Current(p.Id)!) { UseShellExecute = true }));
        Add(T("Uninstall", "Deinstallieren"), () =>
        {
            if (active == p || pending.Contains(p))
                return;
            if (MessageBox.Show(T("Remove managed product files?", "Verwaltete Produktdateien entfernen?"), p.Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                library.Remove(p.Id);
                File.Delete(PartMarker(p));
                Choose(p);
            }
        });
    }
    void Settings(object? sender = null, RoutedEventArgs? e = null)
    {
        Panel(T("Settings", "Einstellungen"));
        Add("English   /   Deutsch", () => { prefs.German = !prefs.German; Save(); Refresh(); Settings(); });
        Toggle(T("Automatic updates", "Automatische Updates"), prefs.Auto, x => prefs.Auto = x);
        Toggle(T("Remember local session for 8 h", "Lokale Sitzung für 8 h merken"), prefs.Remember, x => { prefs.Remember = x; Remember(); });
        Toggle(T("Completion sound", "Abschlusston"), prefs.Sound, x => prefs.Sound = x);
        Toggle(T("Wait for running products", "Auf laufende Produkte warten"), prefs.PausePlaying, x => prefs.PausePlaying = x);
        if (active == null)
        {
            Toggle(T("Simulate offline mode", "Offline-Modus simulieren"), prefs.Offline, x => prefs.Offline = x);
            Add(T("Simulate next release", "Nächste Version simulieren") + "   →   " + V(Math.Min(3, server.Version + 1)), () => { server.Version = prefs.Release = Math.Min(3, server.Version + 1); Save(); Refresh(); Automatic(); Settings(); });
            Add(T("Product directory", "Produktordner") + "   →", () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog();
                if (dlg.ShowDialog() != true)
                    return;
                var path = Path.GetFullPath(dlg.FolderName);
                if (!path.StartsWith(Path.GetDirectoryName(home)! + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    Label(T("Choose a subfolder of the launcher workspace.", "Unterordner des Launcher-Arbeitsverzeichnisses wählen."));
                    return;
                }
                library = new(api, server.Anchor, prefs.Path = path)
                {
                    LimitKB = prefs.Speed
                };
                Save();
                Refresh();
                Settings();
            });
        }
        Label(library.Root, 13);
        Add(T("Speed limit", "Tempolimit") + "   ·   " + (prefs.Speed == 0 ? "∞" : prefs.Speed + " KiB/s"), () => { library.LimitKB = prefs.Speed = prefs.Speed switch { 1024 => 4096, 4096 => 0, 0 => 256, _ => 1024 }; Save(); Settings(); });
        Label("System", 21);
        Label(Hardware.Report(library.Root));
        Add(T("Copy local diagnostic report", "Lokalen Diagnosebericht kopieren"), () => Clipboard.SetText("Paul’s Picture Preview " + typeof(Shell).Assembly.GetName().Version + "\n" + Hardware.Report(library.Root) + "\n" + string.Join("\n", items.Select(x => x.Id + "  " + library.Version(x.Id)))));
    }
    async Task Soak()
    {
        WindowState = WindowState.Minimized;
        using var proc = Process.GetCurrentProcess();
        var time = Stopwatch.StartNew();
        var log = "soak.csv";
        File.WriteAllText(log,"seconds,privateMiB,cpuMs,handles\n");
        double initial = 0;
        for(int i=0;;i++){
            proc.Refresh();
            double mb = Hardware.PrivateMiB(proc.Handle);
            if(i==1) initial=mb;
            File.AppendAllText(log,FormattableString.Invariant($"{time.Elapsed.TotalSeconds:F2},{mb:F2},{proc.TotalProcessorTime.TotalMilliseconds:F0},{proc.HandleCount}\n"));
            if(time.Elapsed >= TimeSpan.FromHours(2)){
                if(mb<=0 || initial<=0 || mb>initial+24 || mb>100)throw new Exception("soak memory");
                File.WriteAllText("soak.pass","120 min, private working set within limits");
                Close();return;
            }
            await Task.Delay(TimeSpan.FromMinutes(1));
        }
    }
    async Task Audit()
    {
        var ready = startup.ElapsedMilliseconds;
        foreach (var size in new[] { (1200, 710), (830, 570) })
        {
            Width = size.Item1;
            Height = size.Item2;
            await Dispatcher.InvokeAsync(() => UpdateLayout(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(this);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create($"audit-{size.Item1}.png");
            png.Save(stream);
        }
        ShowLibrary();
        Downloads();
        Settings();
        Choose(items[1]);
        Options(this, new());
        Choose(items[0]);
        prefs.German = true;
        Refresh();
        UpdateLayout();
        if (Action.ActualWidth <= 0 || Rail.Children.Count != 3)
            throw new InvalidDataException();
        prefs.German = false;
        Refresh();
        library.LimitKB = 0;
        Enqueue(items[0]);
        Enqueue(items[2]);
        async Task Drain()
        {
            using var timeout = new CancellationTokenSource(15000);
            while (active != null || pending.Count > 0)
                await Task.Delay(50, timeout.Token);
        }
        await Drain();
        if (library.Version("aurora") != 1 || library.Version("tools") != 1)
            throw new Exception("queue");
        server.Version = prefs.Release = 2;
        Automatic();
        await Drain();
        if (library.Version("aurora") != 2 || library.Version("tools") != 2)
            throw new Exception("automatic");
        session = await api.SignIn();
        prefs.Remember = true;
        Remember();
        Save();
        await using (var again = new Local(Directory.Exists(Path.Combine(AppContext.BaseDirectory, "fixtures")) ? Path.Combine(AppContext.BaseDirectory, "fixtures") : Path.GetFullPath("Probe/bin/Release/net10.0-windows"), home))
        {
            await again.Start();
            using var restored = again.Connect();
            if (again.Restore(sessionFile) != session || string.IsNullOrEmpty(await restored.Ticket(session, "summit")))
                throw new Exception("session restore");
            var known = new Library(restored, again.Anchor, prefs.Path);
            if (!known.Check("aurora") || JsonSerializer.Deserialize<Prefs>(File.ReadAllText(settings))?.Remember != true)
                throw new Exception("restart");
        }
        Choose(items[1]);
        Enqueue(selected);
        await Drain();
        if (!library.Check("summit"))
            throw new Exception("protected product");
        await api.Logout(session);
        session = null;
        Remember();
        Choose(items[0]);
        using var proc = Process.GetCurrentProcess();
        async Task<string> Sample()
        {
            await Task.Delay(1000);
            proc.Refresh();
            var cpu = proc.TotalProcessorTime;
            var start = Stopwatch.StartNew();
            await Task.Delay(5000);
            proc.Refresh();
            var use = (proc.TotalProcessorTime - cpu).TotalMilliseconds / start.Elapsed.TotalMilliseconds / Environment.ProcessorCount;
            return $"Private working set {Hardware.PrivateMiB(proc.Handle):N1} MiB · CPU {use:P3} · working set {proc.WorkingSet64 / 1048576d:N1} MiB · private bytes {proc.PrivateMemorySize64 / 1048576d:N1} MiB";
        }
        var normal = await Sample();
        WindowState = WindowState.Minimized;
        var mini = await Sample();
        File.WriteAllText("performance.txt", $"Constructor to loaded catalog {ready} ms\nWindow {normal}\nMinimized {mini}");
        File.WriteAllText("audit.txt", "Restart, session restore, queue, auto update, protected product, language switch · UI initialized · library · downloads · settings · products · " + Hardware.Report(library.Root).Split('\n').Length + " hardware lines");
        Close();
    }
}




