using System.Data;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Doca;

/// <summary>One Spotlight result. Id is stable across sessions (usage counts are keyed by it).</summary>
internal sealed record SpotlightItem(string Id, string Name, string Detail, string? IconSource, string? Glyph, string Keywords, Action Run)
{
    /// <summary>What Enter does, shown on the selected row.</summary>
    public string Verb { get; init; } = "Enter abre";
    /// <summary>Whether opening it counts as a habit. Windows, files and copied text don't: they would pile up in the config.</summary>
    public bool Counted { get; init; } = true;
    /// <summary>A copied item: running it pastes into the app that was in use.</summary>
    public ClipEntry? Clip { get; init; }
}

/// <summary>
/// macOS Spotlight on Alt+Space: a centered glass search box that opens apps, Settings pages and
/// system actions, switches windows, finds files and copied items, runs short commands and does quick math
/// (<see cref="SpotlightSources"/>). Keyboard only: ↑/↓, Enter, Esc.
/// </summary>
internal sealed class SpotlightWindow : Window
{
    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";
    private const int MaxResults = 8;
    private static readonly Brush selectedBrush = Look.AccentFillBrush;
    private static readonly Brush hoverBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)));

    private static SpotlightWindow? current;
    private static List<SpotlightItem>? apps;
    private static bool loadingApps;

    private readonly DocaConfig cfg;
    private readonly TextBox box;
    private readonly StackPanel list = new();
    private readonly Border divider;
    private readonly List<Border> rows = new(); // the list also holds headings
    private readonly IntPtr previous; // the window in use before Spotlight: copied items are pasted there
    private List<SpotlightItem> results = new();
    private List<SpotlightItem> indexed = new();
    private List<SpotlightItem>? commands;
    private readonly DispatcherTimer indexDelay = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private int selected = -1;
    private bool closing;

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static void Toggle(DocaConfig cfg)
    {
        if (current != null) { current.Dismiss(); return; }
        LoadAppsAsync(); // refreshed on every open so newly installed apps show up
        SpotlightSources.LoadRecentAsync(() => current?.Refresh());
        current = new SpotlightWindow(cfg, Native.GetForegroundWindow());
        current.Show();
        current.Activate();
        current.box.Focus();
    }

    private SpotlightWindow(DocaConfig cfg, IntPtr previous)
    {
        this.cfg = cfg;
        this.previous = previous;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.Height;
        Width = 640;
        Left = Top = -20000;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily(cfg.Font);
        Foreground = Brushes.White;
        UseLayoutRounding = true;
        // Small text (result rows) snaps to pixels like the menu bar; Ideal mode looks soft at 11–15 px.
        // The big search text keeps Ideal, where Display mode's hinting would make it uneven.
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        var display = new FontFamily("Segoe UI Variable Display, Segoe UI");

        // Plain (non-Fluent) TextBox: the Fluent template draws its own field and focus underline,
        // but here the whole window is the field.
        // "Variable Display" is the optical size Segoe UI ships for large text; the window font
        // ("Variable Text") is cut for 9–14 px and looks wide and heavy at 24.
        box = new TextBox
        {
            FontSize = Look.Large, FontFamily = display, Foreground = Brushes.White, CaretBrush = Brushes.White, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0),
            SelectionBrush = selectedBrush,
        };
        TextOptions.SetTextFormattingMode(box, TextFormattingMode.Ideal);
        var placeholder = new TextBlock
        {
            Text = "Pesquisar apps, janelas, arquivos, comandos…", FontSize = Look.Large, FontFamily = display, Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Margin = new Thickness(2, 0, 0, 0),
        };
        TextOptions.SetTextFormattingMode(placeholder, TextFormattingMode.Ideal);
        var field = new Grid();
        field.Children.Add(placeholder);
        field.Children.Add(box);

        var search = new DockPanel { Margin = new Thickness(18, 12, 18, 12) };
        var lens = new TextBlock { Text = "", FontFamily = new FontFamily(IconFont), FontSize = 22, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 14, 0) };
        DockPanel.SetDock(lens, Dock.Left);
        search.Children.Add(lens);
        search.Children.Add(field);

        divider = new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), Visibility = Visibility.Collapsed };
        // Hidden until there are results: its margin alone would push the search field 7 px off center.
        list.Margin = new Thickness(8, 6, 8, 8);
        list.Visibility = Visibility.Collapsed;
        var body = new StackPanel();
        body.Children.Add(search);
        body.Children.Add(divider);
        body.Children.Add(list);
        Content = new Border { Child = body, Background = Look.PanelBrush };

        box.TextChanged += (_, _) =>
        {
            placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            indexed = new();
            Search();
            indexDelay.Stop();
            indexDelay.Start();
        };
        indexDelay.Tick += (_, _) => { indexDelay.Stop(); SearchIndex(); };
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Dismiss();
        Closing += (_, _) => { closing = true; indexDelay.Stop(); if (current == this) current = null; };
        SourceInitialized += (_, _) => MakeGlass();
        SizeChanged += (_, _) => Place();
        Search();
    }

    /// <summary>Rounded, with the island's near-black: acrylic alone turned into a flat gray slab over dark windows.</summary>
    private void MakeGlass()
    {
        IntPtr h = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
        var m = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        Native.DwmExtendFrameIntoClientArea(h, ref m);
        int dark = 1, round = 2 /* DWMWCP_ROUND */, acrylic = 3 /* DWMSBT_TRANSIENTWINDOW */;
        Native.DwmSetWindowAttribute(h, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        Native.DwmSetWindowAttribute(h, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        Native.DwmSetWindowAttribute(h, 38 /* DWMWA_SYSTEMBACKDROP_TYPE */, ref acrylic, sizeof(int));
        int border = Look.PanelBorder.R | Look.PanelBorder.G << 8 | Look.PanelBorder.B << 16; // COLORREF
        Native.DwmSetWindowAttribute(h, 34 /* DWMWA_BORDER_COLOR */, ref border, sizeof(int));
        long ex = (Native.ExStyle(h) | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW;
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>
    /// Centered on the monitor under the mouse, with the search box at a fixed height: the window grows
    /// downward as results come in instead of jumping around.
    /// </summary>
    private void Place()
    {
        IntPtr h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero || !Native.GetWindowRect(h, out var r)) return;
        Native.GetCursorPos(out var pt);
        var mon = Native.MonitorInfo(Native.MonitorFromPoint(pt, 2 /* MONITOR_DEFAULTTONEAREST */));
        int x = mon.Bounds.Left + (mon.Bounds.Width - r.Width) / 2;
        int y = mon.Bounds.Top + mon.Bounds.Height / 4;
        Native.SetWindowPos(h, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private void Dismiss()
    {
        if (closing) return;
        closing = true;
        if (current == this) current = null;
        Close();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                if (box.Text.Length > 0) box.Clear(); else Dismiss();
                break;
            case Key.Down:
                Select(selected + 1);
                break;
            case Key.Up:
                Select(selected < 0 ? results.Count - 1 : selected - 1);
                break;
            case Key.Enter:
                if (selected >= 0 && selected < results.Count) Run(results[selected]);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    #region Results

    private void Search()
    {
        string raw = box.Text.Trim(), q = Normalize(raw);
        if (q.Length == 0) { Suggest(); return; }
        Show(Rank(raw, q), 0);
    }

    /// <summary>
    /// Before typing: the apps opened most from here, then recent files. Nothing starts selected, so an
    /// Enter pressed too early doesn't open something by accident.
    /// </summary>
    private void Suggest()
    {
        var habits = (apps ?? new()).Concat(BuiltIns())
            .Where(it => cfg.SpotlightUsage.GetValueOrDefault(it.Id) > 0)
            .OrderByDescending(it => cfg.SpotlightUsage[it.Id])
            .Take(4).ToList();
        Show(habits.Concat(SpotlightSources.Recent.Take(MaxResults - 1 - habits.Count)).ToList(), -1, habits.Count);
    }

    /// <param name="habits">With suggestions: how many of the first items are frequent apps (the rest are recent files).</param>
    private void Show(List<SpotlightItem> items, int select, int habits = -1)
    {
        results = items;
        list.Children.Clear();
        rows.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            if (habits >= 0 && (i == 0 || i == habits)) list.Children.Add(Heading(i < habits ? "Mais usados" : "Arquivos recentes"));
            var row = BuildRow(items[i], i);
            rows.Add(row);
            list.Children.Add(row);
        }
        divider.Visibility = list.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        selected = -1;
        if (select >= 0) Select(select);
    }

    private static TextBlock Heading(string text) =>
        new() { Text = text, FontSize = Look.Small, Opacity = 0.6, Margin = new Thickness(10, 6, 0, 4) };

    /// <summary>
    /// A source arrived late (apps, recent files, index): searches again keeping the chosen row. The first row
    /// is only kept with <paramref name="keepFirst"/> (it was selected by itself, and a better match may come).
    /// </summary>
    private void Refresh(bool keepFirst = false)
    {
        if (closing) return;
        var chosen = selected >= (keepFirst ? 0 : 1) && selected < results.Count ? results[selected] : null;
        Search();
        // Copied items share an id; the name tells them apart.
        int again = chosen == null ? -1 : results.FindIndex(r => r.Id == chosen.Id && r.Name == chosen.Name);
        if (again > 0) Select(again);
    }

    private async void SearchIndex()
    {
        string typed = box.Text;
        var found = await SpotlightSources.IndexedAsync(typed);
        if (closing || box.Text != typed || found.Count == 0) return;
        indexed = found;
        // An Enter already on its way must open what was on screen, unless that was only the web fallback.
        Refresh(keepFirst: results.Count > 0 && results[0].Id != "web");
    }

    private List<SpotlightItem> Rank(string raw, string q)
    {
        var found = new List<SpotlightItem>();
        if (Calculate(raw) is { } calc) found.Add(calc);
        if (SpotlightSources.Typed(cfg, q) is { } typed) found.Add(typed);
        commands ??= SpotlightSources.Commands(cfg);

        IEnumerable<(SpotlightItem it, int score)> Best(IEnumerable<SpotlightItem> items, int bonus, int max) => items
            .Select(it => (it, score: Match(it.Name, it.Keywords, q)))
            .Where(x => x.score > 0)
            .Select(x => (x.it, score: x.score + bonus + Math.Min(cfg.SpotlightUsage.GetValueOrDefault(x.it.Id), 10) * 2))
            .OrderByDescending(x => x.score).ThenBy(x => x.it.Name.Length)
            .Take(max);

        // Each kind has a ceiling, or one of them (files, usually) would take the whole list.
        var candidates = Best((apps ?? new()).Concat(BuiltIns()), 0, MaxResults)
            .Concat(Best(commands.Where(c => found.All(f => f.Name != c.Name)), 0, 4))
            .Concat(Best(SpotlightSources.Windows(), 5, 3))
            // Below anything matched by name: a file called "chrome-…" must not take Chrome's place.
            // Files opened lately come before the rest of the index.
            .Concat(Best(SpotlightSources.Recent, 0, 3).Select(x => (x.it, 35 + x.score / 25))
                .Concat(Best(indexed, 0, 3).Select(x => (x.it, 30 + x.score / 25)))
                .DistinctBy(x => x.it.Id).Take(3))
            .Concat(SpotlightSources.Copied(q).Select(c => (c, 32)));
        found.AddRange(candidates
            .OrderByDescending(x => x.Item2)
            .Take(MaxResults - 2 - found.Count)
            .Select(x => x.Item1));

        string text = raw;
        found.Add(new SpotlightItem("web", $"Pesquisar “{text}” na web", "Navegador padrão", null, "", "",
            () => Shell.Open("https://www.google.com/search?q=" + Uri.EscapeDataString(text))) { Counted = false });
        found.Add(new SpotlightItem("files", $"Procurar arquivos com “{text}”", "Explorador de Arquivos", null, "", "",
            () => Shell.Open("explorer.exe", "\"search-ms:query=" + Uri.EscapeDataString(text) + "\"")) { Counted = false });
        return found;
    }

    /// <summary>
    /// Accent-insensitive: name prefix beats word prefix beats initials ("vsc" → Visual Studio Code)
    /// beats substring beats keywords. Several words match in any order when each starts a word.
    /// </summary>
    internal static int Match(string text, string keywords, string q)
    {
        string name = Normalize(text);
        var words = name.Split(new[] { ' ', '-', '_', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        var typed = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return name == q ? 100
             : name.StartsWith(q) ? 80
             : words.Any(w => w.StartsWith(q)) ? 60
             : typed.Length > 1 && typed.All(t => words.Any(w => w.StartsWith(t))) ? 55
             : q.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(q) ? 50
             : name.Contains(q) ? 40
             : Normalize(keywords).Split(' ').Any(k => k.StartsWith(q)) ? 30
             : 0;
    }

    internal static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private Border BuildRow(SpotlightItem it, int index)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        if (it.Clip?.Thumb is { } thumb)
        {
            g.Children.Add(new Image { Source = thumb, Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Left });
        }
        else if (it.IconSource != null)
        {
            var img = new Image { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Left };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Shell.RequestIcon(it.IconSource, src => img.Source = src, 64);
            g.Children.Add(img);
        }
        else
        {
            g.Children.Add(new TextBlock { Text = it.Glyph, FontFamily = new FontFamily(IconFont), FontSize = 20, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        }

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = it.Name, FontSize = Look.Title, TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(new TextBlock { Text = it.Detail, FontSize = Look.Small, Opacity = 0.65, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(texts, 1);
        g.Children.Add(texts);
        // Shown on the selected row only (Select): the keyboard is the way through this list.
        var enter = new TextBlock { Text = it.Verb, FontSize = Look.Small, Opacity = 0.85, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 2, 0), Visibility = Visibility.Hidden };
        Grid.SetColumn(enter, 2);
        g.Children.Add(enter);

        var row = new Border { Child = g, Padding = new Thickness(10, 7, 10, 7), CornerRadius = new CornerRadius(Look.RadiusControl), Background = Brushes.Transparent };
        row.MouseEnter += (_, _) => { if (index != selected) row.Background = hoverBrush; };
        row.MouseLeave += (_, _) => { if (index != selected) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonUp += (_, _) => Run(it);
        return row;
    }

    private void Select(int index)
    {
        if (results.Count == 0) return;
        selected = (index + results.Count) % results.Count;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            row.Background = i == selected ? selectedBrush : Brushes.Transparent;
            var cells = ((Grid)row.Child).Children;
            cells[^1].Visibility = i == selected ? Visibility.Visible : Visibility.Hidden;
        }
    }

    private void Run(SpotlightItem it)
    {
        if (it.Clip != null) { Paste(it.Clip); return; }
        if (it.Counted)
        {
            cfg.SpotlightUsage[it.Id] = cfg.SpotlightUsage.GetValueOrDefault(it.Id) + 1;
            cfg.Save();
        }
        Dismiss();
        try { it.Run(); } catch (Exception ex) { App.Log(ex); }
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    /// <summary>
    /// Copies the item and presses Ctrl+V in the window that was in use. Spotlight stays open until the keys
    /// are up: with Enter still down, its auto-repeat would land in that window and could send a half-written
    /// message. If focus didn't go back there, nothing is typed and the island says to paste by hand.
    /// </summary>
    private async void Paste(ClipEntry e)
    {
        if (pasting) return;
        pasting = true;
        for (int i = 0; i < 200 && new[] { 0x0D /* Enter */, 0x10 /* Shift */, 0x11 /* Ctrl */, 0x12 /* Alt */ }.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0); i++)
            await Task.Delay(10);
        if (closing) return; // dismissed meanwhile
        ClipboardHistory.Copy(e);
        Dismiss();
        Native.GetWindowThreadProcessId(previous, out uint pid);
        bool usable = previous != IntPtr.Zero && pid != Environment.ProcessId && WindowTracker.IsAppWindow(previous);
        if (usable)
        {
            Shell.Focus(previous);
            for (int i = 0; i < 30 && Native.GetForegroundWindow() != previous; i++) await Task.Delay(10);
            await Task.Delay(40); // the app gives focus back to its own text field
        }
        if (usable && Native.GetForegroundWindow() == previous) Shell.SendKeys(0x11, 0x56);
        else Island.Notify(new StatusActivity(ExtraGlyphs.Done, "Copiado", "Cole com Ctrl+V", true));
    }

    private bool pasting;

    #endregion

    #region Sources

    /// <summary>
    /// "2*3,5" → 7. With a comma, it is the decimal separator and dots group thousands (pt-BR);
    /// without one, a dot is the decimal point ("2.5"). Enter copies the result.
    /// </summary>
    internal static SpotlightItem? Calculate(string raw)
    {
        if (raw.Length < 2 || !raw.Any(char.IsDigit) || raw.Any(c => !"0123456789.,+-*/()% ".Contains(c))) return null;
        if (!raw.Skip(1).Any(c => "+-*/%".Contains(c))) return null;
        try
        {
            string expr = raw.Contains(',') ? raw.Replace(".", "").Replace(',', '.') : raw;
            object v;
            try { v = new DataTable().Compute(expr, null); }
            // Whole numbers are 32-bit there: "100000*100000" overflows. Decimals are not, but they have no "%".
            catch (OverflowException) { v = new DataTable().Compute(System.Text.RegularExpressions.Regex.Replace(expr, @"(?<![\d.])\d+(?![\d.])", "$0.0"), null); }
            double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
            if (double.IsNaN(d) || double.IsInfinity(d)) return null;
            string text = d.ToString("#,##0.##########", CultureInfo.GetCultureInfo("pt-BR"));
            return new SpotlightItem("calc", "= " + text, "Resultado da conta", null, "", "", () => Clipboard.SetText(text)) { Verb = "Enter copia", Counted = false };
        }
        catch { return null; }
    }

    private static List<SpotlightItem>? builtIns;

    private static List<SpotlightItem> BuiltIns() => builtIns ??= new()
    {
        Setting("Wi-Fi", "network-wifi", "rede internet wireless"),
        Setting("Bluetooth e dispositivos", "bluetooth", "fone mouse teclado"),
        Setting("Som", "sound", "audio volume microfone saida"),
        Setting("Tela", "display", "monitor resolucao brilho escala"),
        Setting("Plano de fundo", "personalization-background", "papel parede wallpaper personalizacao"),
        Setting("Cores", "colors", "tema escuro modo"),
        Setting("Aplicativos instalados", "appsfeatures", "desinstalar programas"),
        Setting("Aplicativos padrão", "defaultapps", "navegador abrir com"),
        Setting("Aplicativos de inicialização", "startupapps", "iniciar com o windows"),
        Setting("Windows Update", "windowsupdate", "atualizacoes atualizar"),
        Setting("Energia e bateria", "powersleep", "suspensao desligar tela"),
        Setting("Mouse", "mousetouchpad", "cursor ponteiro"),
        Setting("Idioma e região", "regionlanguage", "teclado layout abnt"),
        Setting("Data e hora", "dateandtime", "relogio fuso"),
        Setting("Notificações", "notifications", "nao perturbe"),
        Setting("Armazenamento", "storagesense", "disco espaco limpeza"),
        Setting("Impressoras e scanners", "printers", "imprimir"),
        Setting("Privacidade e segurança", "privacy", "permissoes camera localizacao"),
        Setting("Rede e Internet", "network", "ethernet vpn proxy"),
        Setting("Configurações", "", "sistema preferencias"),
        Action("Bloquear tela", "lock", "", "travar sair", () => Native.LockWorkStation()),
        Action("Suspender", "sleep", "", "dormir", () => Native.SetSuspendState(false, false, false)),
        Action("Gerenciador de Tarefas", "taskmgr", "", "processos task manager", () => Shell.Open("taskmgr.exe")),
        Action("Lixeira", "trash", "", "apagados excluidos", () => Shell.Open("explorer.exe", "shell:RecycleBinFolder")),
        Action("Preferências do Doca", "doca-settings", "", "dock barra", App.ShowSettings),
    };

    private static SpotlightItem Setting(string name, string page, string keywords) =>
        new("ms-settings:" + page, name, "Configurações do Windows", null, "", keywords, () => Shell.Open("ms-settings:" + page));

    private static SpotlightItem Action(string name, string id, string glyph, string keywords, Action run) =>
        new("action:" + id, name, "Sistema", null, glyph, keywords, run);

    /// <summary>
    /// Everything in the Start menu's "All apps" (shell:AppsFolder): desktop and Store apps alike, each
    /// launched by its parsing name. Enumerating takes ~100–300 ms of COM, so it runs off the UI thread
    /// and the open window re-runs its search when the list arrives.
    /// </summary>
    private static void LoadAppsAsync()
    {
        if (loadingApps) return;
        loadingApps = true;
        var t = new Thread(() =>
        {
            var found = new List<SpotlightItem>();
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                dynamic sh = Activator.CreateInstance(type!)!;
                dynamic folder = sh.NameSpace("shell:AppsFolder");
                dynamic items = folder.Items();
                int n = items.Count;
                for (int i = 0; i < n; i++)
                {
                    dynamic item = items.Item(i);
                    string name = item.Name, path = item.Path;
                    Marshal.ReleaseComObject(item);
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path) || IsClutter(name, path)) continue;
                    string parsing = @"shell:AppsFolder\" + path;
                    found.Add(new SpotlightItem("app:" + path.ToLowerInvariant(), name, "Aplicativo", parsing, null, "",
                        () => Shell.OpenAumid(path)));
                }
                Marshal.ReleaseComObject(items);
                Marshal.ReleaseComObject(folder);
                Marshal.ReleaseComObject(sh);
            }
            catch (Exception ex) { App.Log(ex); }

            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                loadingApps = false;
                if (found.Count == 0) return;
                apps = found.GroupBy(a => a.Id).Select(g => g.First()).ToList();
                current?.Refresh();
            });
        }) { IsBackground = true, Name = "Doca.SpotlightApps" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>Start menu folders also hold uninstallers, readmes and web links nobody searches for.</summary>
    private static bool IsClutter(string name, string path)
    {
        string n = name.ToLowerInvariant(), p = path.ToLowerInvariant();
        return n.Contains("uninstall") || n.Contains("desinstalar") || n.StartsWith("readme") || n.Contains("leia-me")
            || p.EndsWith(".url") || p.EndsWith(".chm") || p.EndsWith(".txt") || p.EndsWith(".pdf") || p.EndsWith(".html") || p.StartsWith("http");
    }

    #endregion
}

/// <summary>Alt+Space opens Spotlight (taking it from the window system menu, like PowerToys Run does).</summary>
internal static class SpotlightHotkey
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);

    private const int WM_HOTKEY = 0x312, Id = 1;
    private const uint MOD_ALT = 0x1, MOD_NOREPEAT = 0x4000, VK_SPACE = 0x20;

    private static HwndSource? sink;

    public static void Start(DocaConfig cfg)
    {
        Stop();
        if (!cfg.Spotlight) return;
        sink = new HwndSource(new HwndSourceParameters("Doca.Spotlight") { Width = 0, Height = 0, WindowStyle = 0 });
        sink.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            // Receiving the hotkey grants this process foreground rights, so Activate() works.
            if (msg == WM_HOTKEY) { SpotlightWindow.Toggle(cfg); handled = true; }
            return IntPtr.Zero;
        });
        if (!RegisterHotKey(sink.Handle, Id, MOD_ALT | MOD_NOREPEAT, VK_SPACE))
            App.Log(new InvalidOperationException("Atalho Alt+Espaço já está em uso por outro programa."));
    }

    public static void Stop()
    {
        if (sink == null) return;
        UnregisterHotKey(sink.Handle, Id);
        sink.Dispose();
        sink = null;
    }
}
