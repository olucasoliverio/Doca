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
