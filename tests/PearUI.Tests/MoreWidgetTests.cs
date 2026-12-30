using System.Globalization;
using PearUI.Native;
using PearUI.Widgets;
using Xunit;

namespace PearUI.Tests;

public class MoreWidgetTests
{
    // ---------- notes ----------
    [Theory]
    [InlineData("milk", "milk", null)]
    [InlineData("[ ] milk", "milk", false)]
    [InlineData("[x] milk", "milk", true)]
    [InlineData("[X] milk", "milk", true)]
    [InlineData("[] milk", "milk", false)]
    [InlineData("- [ ] milk", "milk", false)]
    [InlineData("  * [x] milk", "milk", true)]
    [InlineData("[ ]", "", false)]
    [InlineData("[x]y", "[x]y", null)]
    [InlineData("[", "[", null)]
    [InlineData("- milk", "- milk", null)]
    [InlineData("", "", null)]
    public void A_line_with_a_box_can_be_ticked_off(string line, string text, bool? done) => Assert.Equal(new NoteLine(text, done), Assert.Single(NoteText.Lines(line)));

    [Fact]
    public void Ticking_changes_one_line_only()
    {
        string note = "Shop\r\n[ ] milk\r\n[ ] bread";
        string ticked = NoteText.Toggle(note, 1);
        Assert.Equal("Shop\n[x] milk\n[ ] bread", ticked);
        Assert.Equal("Shop\n[ ] milk\n[ ] bread", NoteText.Toggle(ticked, 1));
        Assert.Equal(ticked, NoteText.Toggle(ticked, 0));
        Assert.Equal(ticked, NoteText.Toggle(ticked, 9));
        Assert.Equal("Shop\n[ ] bread", NoteText.WithoutTicked(ticked));
    }

    [Fact]
    public void Enter_goes_on_with_the_list_and_ends_it_on_an_empty_line()
    {
        Assert.Equal(("[ ] milk\n[ ] ", 13), NoteText.Enter("[ ] milk", 8));
        Assert.Equal(("[ ] mi\n[ ] lk", 11), NoteText.Enter("[ ] milk", 6));
        Assert.Equal(("[ ] milk\n", 9), NoteText.Enter("[ ] milk\n[ ] ", 13));
        Assert.Null(NoteText.Enter("milk", 4));
        Assert.Null(NoteText.Enter("[ ] milk", 0));
        Assert.Null(NoteText.Enter("", 0));
    }

    [Fact]
    public void A_new_line_goes_to_the_end()
    {
        Assert.Equal("[ ] ", NoteText.WithNewLine(null));
        Assert.Equal("a\n[ ] ", NoteText.WithNewLine("a\n\n"));
    }

    [Fact]
    public void A_new_note_goes_on_with_the_newest_one_left_behind()
    {
        var files = new[] { ("a", new DateTime(2024, 1, 1)), ("b", new DateTime(2024, 3, 1)), ("c", new DateTime(2024, 2, 1)) };
        Assert.Equal("c", NoteText.Left(files, new HashSet<string> { "b" }));
        Assert.Null(NoteText.Left(files, new HashSet<string> { "a", "b", "c" }));
    }

    [Theory]
    [InlineData("0123abcdef", true)]
    [InlineData(@"..\settings", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_plain_id_becomes_a_file_name(string id, bool safe) => Assert.Equal(safe, NoteText.IsSafeId(id));

    // ---------- photos ----------
    [Fact]
    public void Every_photo_comes_once_before_any_comes_again()
    {
        var all = Enumerable.Range(0, 20).Select(i => i + ".jpg").ToList();
        var deck = new PhotoDeck(new Random(1));
        deck.Fill(all);
        string last = null;
        for (int round = 0; round < 5; round++)
        {
            var seen = new List<string>();
            for (int i = 0; i < all.Count; i++) { seen.Add(deck.Next()); Assert.NotEqual(last, seen[^1]); last = seen[^1]; }
            Assert.Equal(all.Order(), seen.Order());
        }
    }

    [Fact]
    public void Photos_that_come_and_go_are_noticed()
    {
        var deck = new PhotoDeck(new Random(1));
        Assert.Null(deck.Next());
        deck.Fill(new[] { "a.jpg" });
        Assert.Equal("a.jpg", deck.Next());
        Assert.Equal("a.jpg", deck.Next());   // the only one
        deck.Fill(new[] { "a.jpg", "b.jpg" });
        Assert.Equal("b.jpg", deck.Next());
        deck.Drop("b.jpg");
        Assert.Equal("a.jpg", deck.Next());
        deck.Fill(Array.Empty<string>());
        Assert.Null(deck.Current);
        Assert.Null(deck.Next());
    }

    [Theory]
    [InlineData("a.JPG", true)]
    [InlineData("a.heic", true)]
    [InlineData("a.mp4", false)]
    [InlineData("jpg", false)]
    [InlineData(null, false)]
    public void Knows_a_picture_by_its_name(string name, bool picture) => Assert.Equal(picture, PhotoDeck.IsPicture(name));

    [Theory]
    [InlineData(6000, 4000, 344, 154, 344)]   // as wide as the box
    [InlineData(4000, 6000, 154, 154, 154)]
    [InlineData(6000, 1000, 154, 154, 924)]   // wide: the height decides
    [InlineData(100, 100, 154, 154, 100)]     // never larger than it is
    [InlineData(0, 0, 154, 154, 154)]
    public void Reads_a_photo_just_large_enough(int w, int h, int boxW, int boxH, int expected) => Assert.Equal(expected, PhotoDeck.DecodeWidth(w, h, boxW, boxH));

    // ---------- calculator ----------
    private static CalculatorPad Pressed(string keys)
    {
        var pad = new CalculatorPad();
        foreach (char c in keys) pad.Press(c.ToString());
        return pad;
    }

    [Theory]
    [InlineData("12+3", "12+3")]
    [InlineData("1+×2", "1×2")]
    [InlineData("3×-2", "3×-2")]
    [InlineData("3×-+2", "3+2")]
    [InlineData("×5", "5")]
    [InlineData("-5", "-5")]
    [InlineData(".5+.5", "0.5+0.5")]
    [InlineData("1.2.3", "1.23")]
    [InlineData("12⌫", "1")]
    [InlineData("12C", "")]
    [InlineData("2+3=", "5")]
    [InlineData("2+3=4", "4")]
    [InlineData("2+3=×4", "5×4")]
    [InlineData("2+3=⌫", "")]
    [InlineData("2+=", "2+")]
    public void The_keys_write_a_sum(string keys, string text) => Assert.Equal(text, Pressed(keys).Text);

    [Fact]
    public void An_answer_can_be_gone_on_with_however_this_country_writes_it()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "en-US", "de-DE", "fr-FR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                Assert.Equal("1234.5", Pressed("2469÷2=").Text);
                Assert.Equal("2469", CalculatorPad.Plain(Pressed("2469÷2=×2").Answer));
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void Remembers_the_last_three_sums()
    {
        var pad = Pressed("1+1=C1+2=C1+3=C1+4=");
        Assert.Equal(new[] { "1+4 = 5", "1+3 = 4", "1+2 = 3" }, pad.Before);
    }

    // ---------- the wheel on the Dock ----------
    [Fact]
    public void A_notch_is_five_percent_and_small_steps_add_up()
    {
        double rest = 0;
        Assert.Equal(5, VolumeWheel.Percents(120, ref rest));
        Assert.Equal(-10, VolumeWheel.Percents(-240, ref rest));
        int sum = 0;
        for (int i = 0; i < 10; i++) sum += VolumeWheel.Percents(12, ref rest);
        Assert.Equal(5, sum);
    }

    [Fact]
    public void Turning_round_forgets_what_was_left()
    {
        double rest = 0;
        Assert.Equal(0, VolumeWheel.Percents(20, ref rest));
        Assert.Equal(-1, VolumeWheel.Percents(-24, ref rest));
    }

    [Theory]
    [InlineData(0.5f, 5, 55)]
    [InlineData(0.98f, 5, 100)]
    [InlineData(0.03f, -5, 0)]
    public void The_volume_stays_between_nothing_and_full(float now, int by, int next) => Assert.Equal(next, VolumeWheel.Next(now, by));

    [Theory]
    [InlineData(@"C:\A\app.exe", "App", @"c:\a\APP.exe", "Something", true)]
    [InlineData(@"C:\A\app.exe", "App", @"C:\B\app.exe", "App", false)]
    [InlineData(null, "App", @"C:\B\app.exe", "app", true)]
    [InlineData(null, null, null, null, false)]
    public void Finds_the_sound_of_an_app(string exe, string name, string mixerExe, string mixerName, bool same) => Assert.Equal(same, VolumeWheel.Same(exe, name, mixerExe, mixerName));
}
