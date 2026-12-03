using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Doca;

/// <summary>
/// Extra loudness for an output whose own volume Windows can't reach, through Equalizer APO's config.
/// <para>
/// Lucas' Echo Dot ignores Bluetooth absolute volume (QueryHardwareSupport = 0): Windows at 100% is only the
/// digital ceiling, so the Echo's own volume had to go up by its buttons, and stayed loud for Alexa after the
/// PC disconnected. Equalizer APO is installed on that output with a Preamp and the LoudMax limiter after it
/// (peaks held at 0 dB), so the Echo can stay at a medium volume.
/// </para>
/// Only a config Doca wrote (first line "# Gerenciado pelo Doca") is touched; Equalizer APO reloads it on save.
/// The config folder is writable by Users (the installer sets it so its Editor runs unelevated).
/// </summary>
internal static class Boost
{
    public const double Max = 12;
    private const string Marker = "# Gerenciado pelo Doca";
    private static readonly Regex PreampLine = new(@"^Preamp:\s*(-?[\d.,]+)\s*dB", RegexOptions.Multiline | RegexOptions.IgnoreCase);
    private static readonly Regex DeviceLine = new(@"^Device:\s*(.+?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
    private static System.Threading.Timer? pending;

    private static string? ConfigFile()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO");
            return key?.GetValue("ConfigPath") is string dir ? Path.Combine(dir, "config.txt") : null;
        }
        catch { return null; }
    }

    /// <summary>The boost (dB) for this output, or null when Doca doesn't manage one for it.</summary>
    public static double? For(string outputName)
    {
        try
        {
            if (ConfigFile() is not { } file || !File.Exists(file)) return null;
            string text = File.ReadAllText(file);
            if (!text.StartsWith(Marker)) return null;
            var device = DeviceLine.Match(text);
            if (!device.Success || !outputName.Contains(device.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) return null;
            var pre = PreampLine.Match(text);
            return pre.Success && double.TryParse(pre.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double db) ? db : 0;
        }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    /// <summary>Sets the boost; writes are coalesced (a slider drag saves once, 300 ms after it stops).</summary>
    public static void Set(double db)
    {
        db = Math.Clamp(Math.Round(db), 0, Max);
        pending?.Dispose();
        pending = new System.Threading.Timer(_ =>
        {
            try
            {
                if (ConfigFile() is not { } file) return;
                string text = File.ReadAllText(file);
                if (!text.StartsWith(Marker)) return;
                text = PreampLine.Replace(text, $"Preamp: {db.ToString(System.Globalization.CultureInfo.InvariantCulture)} dB", 1);
                File.WriteAllText(file, text);
            }
            catch (Exception ex) { App.Log(ex); }
        }, null, 300, Timeout.Infinite);
    }
}
