using PearUI.Settings;
using Xunit;

namespace PearUI.Tests;

public class SettingsSearchTests
{
    [Fact]
    public void The_name_counts_more_than_the_explanation_and_the_page()
    {
        int name = SettingsMatch.Score("clock", "Show the clock in the middle", "", "Menu Bar");
        int more = SettingsMatch.Score("clock", "Show seconds", "Beside the clock.", "Menu Bar");
        int place = SettingsMatch.Score("clock", "Show seconds", "", "Clock");
        Assert.True(name > more && more > place && place > 0);
        Assert.True(SettingsMatch.Score("show", "Show seconds", "", "") > SettingsMatch.Score("seconds", "Show seconds", "", ""));
    }

    [Theory]
    [InlineData("dock size", "Icon size", "", "Dock", true)]
    [InlineData("dock size", "Icon size", "", "Menu Bar", false)]
    [InlineData("ze", "Icon size", "", "", true)]
    [InlineData("z", "Icon size", "", "", false)]
    [InlineData("", "Icon size", "", "", false)]
    [InlineData("  ", "Icon size", "", "", false)]
    [InlineData("SIZE", "Icon size", null, null, true)]
    public void Every_word_has_to_be_somewhere(string typed, string name, string more, string place, bool found) => Assert.Equal(found, SettingsMatch.Score(typed, name, more, place) > 0);

    private sealed class Some
    {
        public bool DockAllDisplays { get; set; } = true;
        public double DockIconSize { get; set; } = 48;
        public double DockCornerRadius { get; set; } = -1;
        public bool DockMagnification { get; set; } = true;
        public double DockMagnifiedSize { get; set; } = 80;
        public bool DockAutoHide { get; set; } = true;
        public bool DockShowRunningApps { get; set; } = true;
        public bool DockBadges { get; set; } = true;
        public bool DockMinimizedWindows { get; set; } = true;
        public bool DockShowMissionControl { get; set; }
        public bool DockVolumeWheel { get; set; } = true;
        public string Pinned { get; set; } = "";
    }

    [Fact]
    public void Reset_puts_only_the_pages_own_settings_back()
    {
        var s = new Some { DockIconSize = 90, DockAutoHide = false, Pinned = "mine" };
        SectionDefaults.Reset("Dock", s);
        Assert.Equal((48.0, true, "mine"), (s.DockIconSize, s.DockAutoHide, s.Pinned));
        SectionDefaults.Reset("No such page", s);
    }

    /// <summary>A setting that was renamed would make Reset fail: each name has to be in the app's own source.</summary>
    [Fact]
    public void Every_name_is_a_real_setting()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !Directory.Exists(Path.Combine(folder.FullName, "src", "PearUI"))) folder = folder.Parent;
        Assert.NotNull(folder);
        string source = string.Join("\n", Directory.EnumerateFiles(Path.Combine(folder.FullName, "src", "PearUI"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)).Select(File.ReadAllText).Where(t => t.Contains("class AppSettings")));
        Assert.All(SectionDefaults.Pages.Values.SelectMany(n => n), n => Assert.Contains(" " + n + " { get; set; }", source));
    }
}
