using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Doca;

internal sealed class PinnedApp
{
    public string? Path { get; set; }
    public string? Aumid { get; set; }
    public string? Name { get; set; }
    public string? Arguments { get; set; }

    /// <summary>Target of a .lnk, resolved at load time; used to match running windows.</summary>
    [JsonIgnore] public string? ResolvedPath { get; set; }

    /// <summary>Parsing name used to load this item's icon.</summary>
    [JsonIgnore]
    public string IconSource => Aumid != null ? @"shell:AppsFolder\" + Aumid : ResolvedPath ?? Path ?? "";

    [JsonIgnore]
    public string DisplayName => Name
        ?? (Aumid != null ? Shell.DisplayName(@"shell:AppsFolder\" + Aumid) : null)
        ?? Shell.AppName(ResolvedPath ?? Path ?? "");

    [JsonIgnore]
    public string Key => Aumid != null ? "aumid:" + Aumid.ToLowerInvariant() : Shell.AppKey(ResolvedPath ?? Path ?? "");
}

internal sealed class DocaConfig
{
    public double IconSize { get; set; } = 56;
    public double MaxIconSize { get; set; } = 88;
    public bool Magnification { get; set; } = true;
    public bool AutoHideDock { get; set; } = true;
    public bool DockAllScreens { get; set; } = true;
    public bool WindowPreviews { get; set; } = true;
    public bool ScreenCorners { get; set; } = true;
    public double ScreenCornerRadius { get; set; } = 12;
    public bool AppMenus { get; set; } = true;
    public bool WindowCycleHotkey { get; set; } = true;
    public string WindowCycleModifier { get; set; } = "Alt"; // "Alt" or "Ctrl"
    public bool Spotlight { get; set; } = true;

    /// <summary>How many times each Spotlight result was opened; frequent ones rank first.</summary>
    public Dictionary<string, int> SpotlightUsage { get; set; } = new();
    public double DockOpacity { get; set; } = 0.75;
    public bool HideTaskbar { get; set; } = true;
    public double MenuBarHeight { get; set; } = 28;
    public bool MenuBarAllScreens { get; set; } = true;
    public double MenuBarOpacity { get; set; } = 0.55;
    /// <summary>"Vidro" (light acrylic), "Transparente" (no background, like macOS Tahoe) or "Sólido" (dark, MenuBarOpacity).</summary>
    public string MenuBarStyle { get; set; } = "Transparente";
    /// <summary>Bar detached from the screen edge, with rounded corners.</summary>
    public bool MenuBarFloating { get; set; } = false;
    /// <summary>Tray icons drawn as white silhouettes, like macOS menu bar icons.</summary>
    public bool TrayIconsMonochrome { get; set; } = true;
    /// <summary>In fullscreen (video), resting the pointer on the top edge shows the bar over it, like macOS.</summary>
    public bool MenuBarRevealInFullscreen { get; set; } = true;
    /// <summary>Same for the Dock at the bottom edge.</summary>
    public bool DockRevealInFullscreen { get; set; } = true;
    public bool ShowTrayIcons { get; set; } = true;
    public bool ShowNowPlaying { get; set; } = true;
    /// <summary>iPhone-style pill at the top center: music, volume/brightness, Bluetooth devices. Replaces the bar's music item.</summary>
    public bool DynamicIsland { get; set; } = true;
    /// <summary>No menu bar at all: only the island at the top (clock at rest, tabbed panel on hover).</summary>
    public bool IslandOnly { get; set; } = true;
    /// <summary>Open the island's panel by resting the pointer on it; off: click (the default, so reaching for
    /// browser tabs at the top doesn't pop it open).</summary>
    public bool IslandOpenOnHover { get; set; } = false;
    /// <summary>Standalone island: keep the top strip free so maximized windows (browser tabs) never sit under it.</summary>
    public bool IslandReserveTop { get; set; } = false;
    /// <summary>Standalone island: shrinks into a thin line, letting clicks through, when the pointer comes near from below; the top edge brings it back.</summary>
    public bool IslandYield { get; set; } = true;
    /// <summary>Standalone island: slides to an empty stretch of the active window's top (TitleGap), e.g. past the URL in the address bar.</summary>
    public bool IslandFitGap { get; set; } = true;
    /// <summary>Island tab "Copiados": keeps what is copied (memory only; pinned texts in ClipboardPinned).</summary>
    public bool IslandClipboard { get; set; } = true;
    /// <summary>Island notices: camera/microphone in use, browser downloads.</summary>
    public bool IslandPrivacy { get; set; } = true;
    public bool IslandDownloads { get; set; } = true;
    /// <summary>Files kept on the island's shelf (paths; nothing is copied).</summary>
    public List<string> ShelfFiles { get; set; } = new();
    public List<string> ClipboardPinned { get; set; } = new();
    /// <summary>One island that moves to the monitor under the mouse, instead of one per screen.</summary>
    public bool IslandFollowCursor { get; set; } = false;
    /// <summary>"Pequena", "Média" or "Grande".</summary>
    public string IslandSize { get; set; } = "Média";
    /// <summary>Bottom corner radius of the open panel (DIP).</summary>
    public double IslandCorner { get; set; } = 42;
    /// <summary>Island theme by name (Themes.cs); null = derived from the older IslandColor.</summary>
    public string? IslandTheme { get; set; }
    /// <summary>Island background and accent (sliders, bars, selected tab), "#RRGGBB".</summary>
    public string IslandColor { get; set; } = "#000000";
    public string IslandAccent { get; set; } = "#FFFFFF";
    internal static readonly string[] DefaultTabs = { "Início", "Controles", "Notificações", "Arquivos", "Música", "Calendário", "Bandeja", "Copiados", "Timer" };
    /// <summary>The default order while every tab was a nameless icon, all in one row.</summary>
    internal static readonly string[] OldDefaultTabs = { "Início", "Notificações", "Música", "Calendário", "Controles", "Bandeja", "Arquivos", "Copiados", "Timer" };
    /// <summary>Tabs of the island's panel, in order (the ones left out are hidden). The first four have a place of their own, the rest is under "Mais".</summary>
    public List<string> IslandTabs { get; set; } = new(DefaultTabs);
    /// <summary>The Notificações tab was offered once (added to configs saved before it existed).</summary>
    public bool NotificationsTabAdded { get; set; }
    public bool TabsRegrouped { get; set; }
    /// <summary>Windows notifications (toasts) on the island and in the Notificações tab.</summary>
    public bool IslandNotifications { get; set; } = true;
    /// <summary>Widgets on the panel's home tab, in order.</summary>
    public List<string> IslandWidgets { get; set; } = new() { "Música", "Calendário", "Sistema", "Timer", "Baterias", "Downloads", "Copiados" };
    /// <summary>The Baterias widget was offered once (added to configs saved before it existed).</summary>
    public bool BatteriesWidgetAdded { get; set; }
    /// <summary>Battery of the wireless mouse and headset (2.4 GHz receivers) on the island.</summary>
    public bool IslandPeripherals { get; set; } = true;
    /// <summary>Ctrl+Alt+M mutes every microphone.</summary>
    public bool IslandMicHotkey { get; set; } = true;
    /// <summary>Volume keys handled by Doca, so only the island shows the volume (not Windows' OSD).</summary>
    public bool IslandVolumeKeys { get; set; } = true;
    /// <summary>Coding agents (Claude Code hooks → "Doca.exe --claude …") on the island.</summary>
    public bool IslandAgents { get; set; } = true;
    /// <summary>"Entalhe" (glued to the top edge) or "Ilha" (floating, IslandGap below the edge).</summary>
    public string IslandShape { get; set; } = "Entalhe";
    public double IslandGap { get; set; } = 8;
    /// <summary>What the closed island shows: "Hora", "Data e hora" or "Hora e CPU".</summary>
    public string IslandRestFace { get; set; } = "Hora";
    /// <summary>Panel tab to reopen on, kept across restarts.</summary>
    public string? IslandLastTab { get; set; }
    /// <summary>Keep the island out of screenshots and screen recordings.</summary>
    public bool IslandHideFromCapture { get; set; } = false;
    /// <summary>The playing album's color bleeds into the island.</summary>
    public bool IslandMusicTint { get; set; } = true;
    // Status items also in the Control Center; Bluetooth's icon says little, so it starts off the bar.
    public bool ShowWifi { get; set; } = true;
    public bool ShowBluetooth { get; set; } = false;
    public bool ShowVolume { get; set; } = true;
    public bool ClockShowDate { get; set; } = true;
    public bool ClockShowSeconds { get; set; } = false;
    public string Font { get; set; } = "Segoe UI Variable Text, Segoe UI";
    public List<PinnedApp> Pinned { get; set; } = new();

    /// <summary>Order of tray icons in the menu bar (NotifyIcon identifiers); unknown icons go last.</summary>
    public List<string> TrayOrder { get; set; } = new();

    /// <summary>Tray icons the user collapsed behind the ⌄ button (NotifyIcon identifiers).</summary>
    public List<string> TrayCollapsed { get; set; } = new();

    /// <summary>
    /// Jump List AppID last seen on each Dock item's window. Apps often set it only at runtime (Steam's window
    /// is "Valve.Steam.Client" while its shortcut gives the exe path), so it is kept for when the app is closed.
    /// </summary>
    public Dictionary<string, string> JumpListIds { get; set; } = new();

    /// <summary>Taskbar auto-hide state before Doca changed it; kept on disk so a crash can still restore it.</summary>
    public bool? TaskbarAutoHideBefore { get; set; }

    /// <summary>There was no usable config: the welcome screen opens.</summary>
    [JsonIgnore] public bool FirstRun { get; private set; }

    public static string Dir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Doca");
    public static string FilePath => System.IO.Path.Combine(Dir, "config.json");

    private static readonly JsonSerializerOptions json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>What is on disk (the backup when the file is damaged), or null when there is nothing usable.</summary>
    public static DocaConfig? Read() => SafeFile.Read(FilePath, Parse, App.Log);

    internal static DocaConfig? Parse(string text) => JsonSerializer.Deserialize<DocaConfig>(text, json);

    public static DocaConfig Load()
    {
        var saved = Read();
        var cfg = saved ?? CreateDefault();
        cfg.FirstRun = saved == null;
        foreach (var p in cfg.Pinned) cfg.Resolve(p);
        // Widgets added after a config was saved show up once; removing them afterwards sticks.
        if (!cfg.BatteriesWidgetAdded)
        {
            if (!cfg.IslandWidgets.Contains("Baterias"))
            {
                int at = cfg.IslandWidgets.IndexOf("Timer");
                cfg.IslandWidgets.Insert(at >= 0 ? at + 1 : cfg.IslandWidgets.Count, "Baterias");
            }
            cfg.BatteriesWidgetAdded = true;
        }
        if (!cfg.NotificationsTabAdded)
        {
            if (!cfg.IslandTabs.Contains("Notificações"))
            {
                int at = cfg.IslandTabs.IndexOf("Início");
                cfg.IslandTabs.Insert(at + 1, "Notificações");
            }
            cfg.NotificationsTabAdded = true;
        }
        cfg.RegroupTabs();
        cfg.Save();
        return cfg;
    }

    /// <summary>
    /// Once: whoever never touched the old order gets the new one, where the four tabs used most come first.
    /// An order chosen by hand stays as it is.
    /// </summary>
    internal void RegroupTabs()
    {
        if (TabsRegrouped) return;
        if (IslandTabs.SequenceEqual(OldDefaultTabs)) IslandTabs = new(DefaultTabs);
        TabsRegrouped = true;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            SafeFile.Write(FilePath, JsonSerializer.Serialize(this, json));
        }
        catch (Exception ex) { App.Log(ex); }
    }

    public void Resolve(PinnedApp p)
    {
        if (p.Path != null && p.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            p.ResolvedPath = Shell.ResolveShortcut(p.Path);
        else if (p.Path != null && !File.Exists(p.Path) &&
                 (Shell.UpdatedSquirrelPath(p.Path) ?? Shell.UpdatedPackagedPath(p.Path)) is { } updated)
            p.Path = updated;
    }

    /// <summary>First run: import pinned apps and sizes from MyDockFinder when it is installed.</summary>
    private static DocaConfig CreateDefault()
    {
        var cfg = new DocaConfig();
        string mdf = @"C:\Program Files (x86)\Steam\steamapps\common\MyDockFinder";

        var ini = ReadIni(System.IO.Path.Combine(mdf, "config.ini"));
        if (ini.TryGetValue("normal", out var normal))
        {
            if (normal.TryGetValue("defaultsize", out var s) && double.TryParse(s, out var size)) cfg.IconSize = Math.Clamp(size, 32, 128);
            if (normal.TryGetValue("maxsize", out var m) && double.TryParse(m, out var max)) cfg.MaxIconSize = Math.Clamp(max, cfg.IconSize, 160);
        }

        foreach (var (_, section) in ReadIni(System.IO.Path.Combine(mdf, "ico.ini")))
        {
            if (section.TryGetValue("filepath", out var path) && File.Exists(path))
                cfg.Pinned.Add(new PinnedApp { Path = path, Name = section.GetValueOrDefault("tag") });
        }

        if (cfg.Pinned.Count == 0)
        {
            cfg.Pinned.Add(new PinnedApp { Path = @"C:\Windows\explorer.exe" });
            foreach (var candidate in new[]
            {
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            })
                if (File.Exists(candidate)) { cfg.Pinned.Add(new PinnedApp { Path = candidate }); break; }
            cfg.Pinned.Add(new PinnedApp { Aumid = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel", Name = "Configurações" });
        }
        return cfg;
    }

    private static Dictionary<string, Dictionary<string, string>> ReadIni(string file)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(file)) return result;
        Dictionary<string, string>? cur = null;
        foreach (var raw in File.ReadAllLines(file))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
                result[line[1..^1]] = cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            else if (cur != null && line.IndexOf('=') is int eq and > 0)
                cur[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return result;
    }
}
