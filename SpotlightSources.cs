using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Doca;

/// <summary>
/// What Spotlight finds besides apps and Settings pages: open windows, recent files, the Windows search
/// index, copied items and typed commands ("timer 10", "volume 30", "fone").
/// </summary>
internal static class SpotlightSources
{
    #region Open windows

    /// <summary>
    /// The title without the app's name at the end ("Relatório - Google Chrome" → "Relatório"): with it,
    /// every Chrome tab matched "chrome" and buried the app itself.
    /// </summary>
    internal static string TrimAppName(string title, string app)
    {
        foreach (var dash in new[] { " - ", " – ", " — " })
            if (title.Length > app.Length + dash.Length && title.EndsWith(dash + app, StringComparison.OrdinalIgnoreCase))
                return title[..^(app.Length + dash.Length)];
        return title;
    }

    public static IEnumerable<SpotlightItem> Windows()
    {
        foreach (var app in App.RunningApps)
            foreach (var h in app.Windows)
            {
                string title = Native.WindowTitle(h);
                if (title.Length == 0) continue;
                yield return new SpotlightItem("win:" + h, TrimAppName(title, app.Name), "Janela aberta · " + app.Name,
                    app.ExePath ?? @"shell:AppsFolder\" + app.Aumid, null, app.Name, () => Shell.Focus(h)) { Verb = "Enter mostra", Counted = false };
            }
    }

    #endregion

    #region Files

    private static List<SpotlightItem> recent = new();
    private static readonly Dictionary<string, (DateTime when, string? target)> links = new(StringComparer.OrdinalIgnoreCase);
    private static bool loadingRecent;

    /// <summary>Recently opened files and folders, newest first (refreshed by <see cref="LoadRecentAsync"/>).</summary>
    public static IReadOnlyList<SpotlightItem> Recent => recent;

    private static SpotlightItem FileItem(string path) =>
        new("file:" + path.ToLowerInvariant(), Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path,
            Path.GetDirectoryName(path) ?? "", path, null, "", () => Shell.Open(path)) { Counted = false };

    /// <summary>
    /// Windows keeps a shortcut per opened item in the Recent folder. Most aren't files at all (Game Bar and
    /// Photos leave links there) and resolve to no path. Reading them takes ~8 ms each, so it runs off the UI
    /// thread and a shortcut already read is only read again when its date changes.
    /// </summary>
    public static void LoadRecentAsync(Action loaded)
    {
        if (loadingRecent) return;
        loadingRecent = true;
        var t = new Thread(() =>
        {
            var found = new List<SpotlightItem>();
            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent)).EnumerateFiles("*.lnk")
                             .OrderByDescending(f => f.LastWriteTimeUtc))
                {
                    if (!links.TryGetValue(f.FullName, out var known) || known.when != f.LastWriteTimeUtc)
                        links[f.FullName] = known = (f.LastWriteTimeUtc, Shell.ResolveShortcut(f.FullName));
                    if (known.target is { } p && seen.Add(p) && (File.Exists(p) || Directory.Exists(p))) found.Add(FileItem(p));
                }
            }
            catch (Exception ex) { App.Log(ex); }
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { loadingRecent = false; recent = found; loaded(); });
        }) { IsBackground = true, Name = "Doca.SpotlightRecent" };
        t.SetApartmentState(ApartmentState.STA); // WScript.Shell
        t.Start();
    }

    /// <summary>
    /// The CONTAINS condition for what was typed: every word must start a word of the file name. Null when
    /// nothing searchable is left; only letters and digits pass, so the text can't break out of the query.
    /// </summary>
    internal static string? IndexCondition(string typed)
    {
        var words = Regex.Matches(typed, @"[\p{L}\p{N}]+").Select(m => m.Value).ToList();
        return words.Sum(w => w.Length) < 3 ? null : string.Join(" AND ", words.Select(w => $"\"{w}*\""));
    }

    /// <summary>Files by name from the Windows search index (~60 ms), newest first. Empty when the index is off.</summary>
    public static Task<List<SpotlightItem>> IndexedAsync(string typed) => Task.Run(() =>
    {
        var found = new List<SpotlightItem>();
        if (IndexCondition(typed) is not { } condition) return found;
        dynamic? con = null, rs = null;
        try
        {
            con = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection")!)!;
            con.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            rs = con.Execute("SELECT TOP 60 System.ItemUrl FROM SystemIndex WHERE SCOPE='file:' AND CONTAINS(System.FileName,'" +
                             condition + "') ORDER BY System.DateModified DESC");
            while (!rs.EOF && found.Count < 5)
            {
                if (rs.Fields.Item(0).Value is string url && IndexedPath(url) is { } path && !IsNoise(path)) found.Add(FileItem(path));
                rs.MoveNext();
            }
        }
        catch (Exception ex) when (ex is COMException or ArgumentNullException) { } // index disabled or rebuilding: the "Procurar arquivos" row is still there
        catch (Exception ex) { App.Log(ex); }
        finally
        {
            if (rs != null) Marshal.ReleaseComObject(rs);
            if (con != null) { try { con.Close(); } catch { } Marshal.ReleaseComObject(con); }
        }
        return found;
    });

    /// <summary>
    /// "file:C:/Users/…" → "C:\Users\…". The index also has a ready-made path (ItemPathDisplay), but it is
    /// translated ("C:\Usuários\…"): such a folder doesn't exist and the file wouldn't open.
    /// </summary>
    internal static string? IndexedPath(string url) =>
        url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? url[5..].Replace('/', '\\') : null;

    /// <summary>Folders programs fill by themselves: their thousands of files drowned the user's own. Shortcuts repeat the apps.</summary>
    internal static bool IsNoise(string path) =>
        Regex.IsMatch(path, @"\\(node_modules|AppData|ProgramData|\.[^\\]+|obj|bin|\$Recycle\.Bin)(\\|$)|\.lnk$", RegexOptions.IgnoreCase);

    #endregion

    #region Copied items

    /// <summary>
    /// Copied items containing the text, or the latest ones for "copiados"/"colar". Only on request: copied
    /// text can be private, so it never shows in the empty box.
    /// </summary>
    public static IEnumerable<SpotlightItem> Copied(string q)
    {
        if (q.Length < 3) return [];
        bool all = q.Length >= 4 && ("copiados".StartsWith(q) || "colar".StartsWith(q));
        return ClipboardHistory.Items
            .Where(e => all || SpotlightWindow.Normalize(e.Text ?? string.Join(" ", e.Files?.Select(Path.GetFileName) ?? [])).Contains(q))
            .Take(all ? 6 : 2)
            .Select(e => new SpotlightItem("clip", Preview(e), e.Pinned ? "Copiado · fixado" : "Copiado", null,
                e.Files != null ? ExtraGlyphs.Folder : e.Image != null ? ExtraGlyphs.Photo : ExtraGlyphs.Clipboard, "", () => { })
            { Verb = "Enter cola", Counted = false, Clip = e });
    }

    private static string Preview(ClipEntry e)
    {
        if (e.Image != null) return $"Imagem {e.Image.PixelWidth} × {e.Image.PixelHeight}";
        if (e.Files != null) return string.Join(", ", e.Files.Select(f => Path.GetFileName(f.TrimEnd('\\'))));
        string text = e.Text ?? "";
        if (text.Length > 300) text = text[..300];
        return string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    #endregion

    #region Commands

    /// <summary>
    /// "timer 10", "timer 1h30", "timer 90s", "timer 2 min 30". Without the word, a unit is required
    /// ("10 min", "2h"): a bare number is not a timer. Expects normalized text (no accents, lower case).
    /// </summary>
    internal static TimeSpan? ParseTimer(string q)
    {
        // (?!\d) keeps the minutes from giving a digit back to the seconds ("90s" read as 9 min 0 s).
        var m = Regex.Match(q, @"^(?<w>timer|cronometro|alarme)?\s*(?:(?<h>\d{1,2})(?!\d)\s*h(?:oras?)?)?\s*(?:(?<m>\d{1,4})(?!\d)\s*(?<mu>m|min|mins|minutos?)?(?![a-z]))?\s*(?:(?<s>\d{1,4})(?!\d)\s*(?:s|seg|segs|segundos?)?)?$");
        if (!m.Success) return null;
        if (!m.Groups["w"].Success && !m.Groups["h"].Success && m.Groups["mu"].Value.Length < 3) return null;
        int N(string g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value) : 0;
        var t = new TimeSpan(N("h"), N("m"), N("s"));
        return t > TimeSpan.Zero && t <= TimeSpan.FromHours(24) ? t : null;
    }

    /// <summary>"volume 30", "vol 30%".</summary>
    internal static int? ParseVolume(string q)
    {
        var m = Regex.Match(q, @"^(?:volume|vol|som)\s*(\d{1,3})\s*%?$");
        return m.Success && int.Parse(m.Groups[1].Value) is <= 100 and var v ? v : null;
    }

    internal static string Spell(TimeSpan t)
    {
        var parts = new List<string>();
        if (t.TotalHours >= 1) parts.Add($"{(int)t.TotalHours} h");
        if (t.Minutes > 0) parts.Add($"{t.Minutes} min");
        if (t.Seconds > 0) parts.Add($"{t.Seconds} s");
        return string.Join(" ", parts);
    }

    /// <summary>The command spelled out by the text itself; shown first.</summary>
    public static SpotlightItem? Typed(DocaConfig cfg, string q)
    {
        // The countdown lives on the island: without it the timer would run unseen.
        if (cfg.DynamicIsland && ParseTimer(q) is { } t) return Timer(t);
        if (ParseVolume(q) is { } v)
            return Command("volume", $"Volume em {v}%", "Som", IslandGlyphs.Volume(v / 100.0, false), "", "Enter ajusta", () => Audio.SetLevel(v / 100f));
        return null;
    }

    private static SpotlightItem Timer(TimeSpan t) =>
        Command("timer", "Timer de " + Spell(t), "Aparece na ilha e avisa no fim", ExtraGlyphs.Timer, "timer cronometro alarme", "Enter inicia", () => IslandTimer.Start(t));

    /// <summary>Commands found by name. Built once per opening: labels follow the current state.</summary>
    public static List<SpotlightItem> Commands(DocaConfig cfg)
    {
        var list = new List<SpotlightItem>();
        if (cfg.DynamicIsland)
        {
            if (IslandTimer.Active)
                list.Add(Command("timer-cancel", "Cancelar timer", "Falta " + Spell(TimeSpan.FromSeconds(Math.Ceiling(IslandTimer.Left.TotalSeconds))), ExtraGlyphs.Cancel, "timer cronometro parar", "Enter cancela", IslandTimer.Cancel));
            foreach (int min in new[] { 5, 10, 25 }) list.Add(Timer(TimeSpan.FromMinutes(min)));
        }

        if (Audio.Get() is { } sound)
            list.Add(Command("mute", sound.muted ? "Reativar som" : "Silenciar som", "Som", IslandGlyphs.Volume(sound.level, !sound.muted), "mudo mutar volume audio", "Enter alterna", Audio.ToggleMute));
        if (Audio.MicMuted() is { } micMuted)
            list.Add(Command("mic", micMuted ? "Ligar microfone" : "Silenciar microfone", "Todos os microfones", micMuted ? ExtraGlyphs.Mic : Glyphs.MicOff, "mudo mutar mic", "Enter alterna", MicMute.Toggle));
        foreach (var o in Audio.Outputs().Where(o => !o.IsDefault))
            list.Add(Command("out", o.Name, "Tocar o som por aqui", IslandGlyphs.Headphones, "som audio saida trocar fone caixa", "Enter troca", () =>
            {
                Audio.SetDefaultOutput(o.Id);
                Island.Notify(new StatusActivity(IslandGlyphs.Headphones, "Saída de som", o.Name, true));
            }));

        if (NowPlaying.HasSession)
        {
            string what = NowPlaying.Artist.Length > 0 ? $"{NowPlaying.Title} · {NowPlaying.Artist}" : NowPlaying.Title;
            list.Add(Command("play", NowPlaying.Playing ? "Pausar música" : "Tocar música", what, NowPlaying.Playing ? ExtraGlyphs.Pause : ExtraGlyphs.Play, "play pause parar continuar video", NowPlaying.Playing ? "Enter pausa" : "Enter toca", NowPlaying.PlayPause));
            if (NowPlaying.CanNext) list.Add(Command("next", "Próxima música", what, "\uE893", "pular avancar faixa next", "Enter pula", NowPlaying.Next));
        }
        return list;
    }

    private static SpotlightItem Command(string id, string name, string detail, string glyph, string keywords, string verb, Action run) =>
        new("cmd:" + id, name, detail, null, glyph, keywords, run) { Verb = verb, Counted = false };

    #endregion
}
