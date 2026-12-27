using Xunit;

namespace Doca.Tests;

public class WatchdogTests
{
    [Theory]
    [InlineData(1073807364, false, nameof(Watchdog.End.Session))] // the code seen in the log at every shutdown
    [InlineData(-1, true, nameof(Watchdog.End.Session))]
    [InlineData(1, false, nameof(Watchdog.End.Killed))]
    [InlineData(-1, false, nameof(Watchdog.End.Crash))]
    [InlineData(unchecked((int)0xC0000005), false, nameof(Watchdog.End.Crash))]
    public void Tells_a_crash_from_a_shutdown(int code, bool shuttingDown, string expected) =>
        Assert.Equal(expected, Watchdog.Judge(code, shuttingDown).ToString());
}

public class CalculatorTests
{
    [Theory]
    [InlineData("2+2", "= 4")]
    [InlineData("2*3,5", "= 7")]
    [InlineData("2.5*2", "= 5")]
    [InlineData("1.500,50+1", "= 1.501,5")]
    [InlineData("10/4", "= 2,5")]
    [InlineData("(1+2)*3", "= 9")]
    [InlineData("10%3", "= 1")]
    [InlineData("3000000000+1", "= 3.000.000.001")]
    [InlineData("100000*100000", "= 10.000.000.000")]
    public void Calculates(string typed, string shown) => Assert.Equal(shown, SpotlightWindow.Calculate(typed)?.Name);

    [Theory]
    [InlineData("42")]
    [InlineData("chrome")]
    [InlineData("2+")]
    [InlineData("1/0")]
    [InlineData("-5")]
    public void Ignores_what_is_not_a_calculation(string typed) => Assert.Null(SpotlightWindow.Calculate(typed));
}

public class JumpListTests
{
    /// <summary>File names Windows itself gives to the lists of these apps.</summary>
    [Theory]
    [InlineData("Microsoft.Windows.Explorer", "f01b4d95cf55d32a")]
    [InlineData(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\notepad.exe", "9b9cdc69c1c24e2b")]
    public void Finds_the_file_of_an_app(string appId, string file) => Assert.Equal(file, JumpLists.Hash(appId));
}

public class TabOrderTests
{
    [Fact]
    public void The_old_default_order_becomes_the_new_one_once()
    {
        var cfg = new DocaConfig { IslandTabs = new(DocaConfig.OldDefaultTabs) };
        cfg.RegroupTabs();
        Assert.Equal(DocaConfig.DefaultTabs, cfg.IslandTabs);
        // Put back by hand afterwards: it stays.
        cfg.IslandTabs = new(DocaConfig.OldDefaultTabs);
        cfg.RegroupTabs();
        Assert.Equal(DocaConfig.OldDefaultTabs, cfg.IslandTabs);
    }

    [Fact]
    public void An_order_chosen_by_hand_stays()
    {
        var cfg = new DocaConfig { IslandTabs = new() { "Música", "Início" } };
        cfg.RegroupTabs();
        Assert.Equal(new[] { "Música", "Início" }, cfg.IslandTabs);
    }

    [Fact]
    public void No_tab_is_lost_in_the_new_order() => Assert.Equal(DocaConfig.OldDefaultTabs.Order(), DocaConfig.DefaultTabs.Order());
}

public class SpotlightTests
{
    [Theory]
    [InlineData("timer 10", 600)]
    [InlineData("timer 90", 5400)]
    [InlineData("timer 90s", 90)]
    [InlineData("timer 1h30", 5400)]
    [InlineData("timer 2 min 30", 150)]
    [InlineData("timer 10 minutos", 600)]
    [InlineData("10 min", 600)]
    [InlineData("2h", 7200)]
    public void Reads_a_timer(string q, int seconds) => Assert.Equal(seconds, SpotlightSources.ParseTimer(q)?.TotalSeconds);

    [Theory]
    [InlineData("")]
    [InlineData("timer")]
    [InlineData("timer 0")]
    [InlineData("timer 99h")]
    [InlineData("10")]
    [InlineData("10 m")]
    [InlineData("7 mico")]
    [InlineData("90 dias")]
    [InlineData("timeramente 3")]
    public void Ignores_what_is_not_a_timer(string q) => Assert.Null(SpotlightSources.ParseTimer(q));

    [Theory]
    [InlineData("volume 30", 30)]
    [InlineData("vol 5%", 5)]
    [InlineData("volume 0", 0)]
    [InlineData("volume 101", null)]
    [InlineData("volume", null)]
    public void Reads_a_volume(string q, int? percent) => Assert.Equal(percent, SpotlightSources.ParseVolume(q));

    [Fact]
    public void Spells_the_time() => Assert.Equal("1 h 30 min", SpotlightSources.Spell(TimeSpan.FromMinutes(90)));

    [Theory]
    [InlineData("Relatório - Google Chrome", "Google Chrome", "Relatório")]
    [InlineData("Google Chrome", "Google Chrome", "Google Chrome")]
    [InlineData("a - b", "Code", "a - b")]
    public void Drops_the_app_name_from_titles(string title, string app, string shown) => Assert.Equal(shown, SpotlightSources.TrimAppName(title, app));

    [Fact]
    public void Index_search_only_carries_letters_and_digits()
    {
        Assert.Equal("\"nota*\" AND \"fiscal*\"", SpotlightSources.IndexCondition("nota' fiscal\")"));
        Assert.Null(SpotlightSources.IndexCondition("ab"));
        Assert.Null(SpotlightSources.IndexCondition("'\")"));
    }

    [Theory]
    [InlineData(@"C:\p\node_modules\a.ts", true)]
    [InlineData(@"C:\Users\x\.git\config", true)]
    [InlineData(@"C:\Users\x\Documents\binario.pdf", false)]
    public void Skips_folders_programs_fill(string path, bool noise) => Assert.Equal(noise, SpotlightSources.IsNoise(path));

    [Theory]
    [InlineData("file:C:/Users/x/Nota fiscal.pdf", @"C:\Users\x\Nota fiscal.pdf")]
    [InlineData("file://servidor/pasta/a.txt", @"\\servidor\pasta\a.txt")]
    [InlineData("mapi://caixa/1", null)]
    public void Turns_an_index_address_into_a_path(string url, string? path) => Assert.Equal(path, SpotlightSources.IndexedPath(url));

    [Fact]
    public void Ranks_matches()
    {
        int M(string name, string q) => SpotlightWindow.Match(name, "", q);
        Assert.True(M("Chrome", "chr") > M("Google Chrome", "chr"));
        Assert.True(M("Google Chrome", "chr") > M("Synchro", "chr"));
        Assert.True(M("Relatório de vendas", "vendas rel") > 0);
        Assert.Equal(0, M("Relatório", "vendas"));
    }
}
