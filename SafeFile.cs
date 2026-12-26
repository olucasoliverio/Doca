using System.IO;
using System.Text;

namespace Doca;

/// <summary>
/// Settings file that survives a crash or a power cut in the middle of a save. File.WriteAllText empties the
/// file before writing, so a PC turned off at that moment left a blank config.json; the next start then took the
/// defaults and saved them over everything (it happened on 30/11/2026). Here the new content goes to a temporary
/// file, is flushed to the disk, and only then takes the place of the old one, which is kept as ".bak".
/// </summary>
internal static class SafeFile
{
    public static string BackupOf(string path) => path + ".bak";
    /// <summary>Where unreadable content is kept, for whoever wants to rescue something from it by hand.</summary>
    public static string DamagedOf(string path) => path + ".danificado";

    public static void Write(string path, string text)
    {
        // The watchdog may be saving at the same time as a dying Doca: each process has its own temporary file.
        string temp = $"{path}.{Environment.ProcessId}.tmp";
        try
        {
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(new UTF8Encoding(false).GetBytes(text));
                // Without this, the rename can reach the disk before the content does: an empty file again.
                fs.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(temp, path, BackupOf(path), ignoreMetadataErrors: true);
            else File.Move(temp, path);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Reads the file, or its backup when the file is missing or unreadable. Null when neither can be used.
    /// A file that exists but can't be used is set aside, never overwritten: that also keeps the next
    /// <see cref="Write"/> from turning it into the backup.
    /// </summary>
    public static T? Read<T>(string path, Func<string, T?> parse, Action<Exception> log) where T : class
    {
        if (File.Exists(path))
        {
            if (TryRead(path, parse, log) is { } value) return value;
            try { File.Move(path, DamagedOf(path), overwrite: true); }
            catch (Exception ex) { log(ex); }
        }
        return File.Exists(BackupOf(path)) ? TryRead(BackupOf(path), parse, log) : null;
    }

    private static T? TryRead<T>(string path, Func<string, T?> parse, Action<Exception> log) where T : class
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return parse(File.ReadAllText(path)) ?? throw new InvalidDataException($"{path}: sem conteúdo.");
            }
            // Held for a moment by an antivirus or a backup program: that is not a damaged file.
            catch (Exception ex) when (ex is IOException and not FileNotFoundException && attempt < 5) { Thread.Sleep(100); }
            catch (Exception ex) { log(ex); return null; }
        }
    }
}
