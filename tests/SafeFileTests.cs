using System.IO;
using Xunit;

namespace Doca.Tests;

/// <summary>The settings must survive anything that can happen to config.json. Runs in a temporary folder.</summary>
public sealed class SafeFileTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("doca-tests-").FullName;
    private readonly List<Exception> log = new();
    private string File_ => Path.Combine(dir, "config.json");

    public void Dispose() => Directory.Delete(dir, recursive: true);

    private double? IconSize() => SafeFile.Read(File_, DocaConfig.Parse, log.Add)?.IconSize;
    private void Save(int size) => SafeFile.Write(File_, $$"""{ "IconSize": {{size}} }""");

    [Fact]
    public void Reads_back_what_was_written_and_leaves_no_temporary_file()
    {
        Save(40);
        Save(50);
        Assert.Equal(50, IconSize());
        Assert.Equal(new[] { "config.json", "config.json.bak" }, Directory.GetFiles(dir).Select(Path.GetFileName).Order());
        Assert.Empty(log);
    }

    [Theory]
    [InlineData("")]                    // what a shutdown left behind on 30/11/2026
    [InlineData("\0\0\0\0")]            // what NTFS leaves after a power cut
    [InlineData("{ \"IconSize\": 5")]   // cut in half
    [InlineData("null")]
    public void Damaged_file_falls_back_to_the_backup(string damaged)
    {
        Save(40);
        Save(50);
        File.WriteAllText(File_, damaged);
        Assert.Equal(40, IconSize());
        Assert.NotEmpty(log);
        Assert.Equal(damaged, File.ReadAllText(SafeFile.DamagedOf(File_)));
    }

    [Fact]
    public void Saving_after_a_recovery_keeps_the_good_backup()
    {
        Save(40);
        Save(50);
        File.WriteAllText(File_, "");
        IconSize();
        Save(60);
        Assert.Equal(60, IconSize());
        Assert.Contains("40", File.ReadAllText(SafeFile.BackupOf(File_)));
    }

    [Fact]
    public void Missing_file_uses_the_backup()
    {
        Save(40);
        Save(50);
        File.Delete(File_);
        Assert.Equal(40, IconSize());
    }

    [Fact]
    public void Nothing_on_disk_is_a_first_run()
    {
        Assert.Null(IconSize());
        Assert.Empty(log);
    }

    [Fact]
    public async Task A_file_held_for_a_moment_is_not_damaged()
    {
        Save(50);
        var held = new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.None);
        var release = Task.Run(async () => { await Task.Delay(150); held.Dispose(); });
        Assert.Equal(50, IconSize());
        await release;
        Assert.False(File.Exists(SafeFile.DamagedOf(File_)));
    }
}
