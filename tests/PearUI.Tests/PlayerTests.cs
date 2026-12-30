using PearUI.MenuBar;
using Xunit;

namespace PearUI.Tests;

public class PlayerTests
{
    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("MSEdge", "Microsoft Edge")]
    [InlineData("308046B0AF4A39CB", "Firefox")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    [InlineData("Brave.ABC123", "Brave")]
    [InlineData("", "")]
    public void A_player_has_a_readable_name(string id, string name) => Assert.Equal(name, PlayerNames.Readable(id));

    [Theory]
    [InlineData("Spotify.exe", @"C:\Apps\Spotify.exe", "Spotify", true)]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", @"C:\Program Files\WindowsApps\SpotifyAB.SpotifyMusic_1.2_x64__zpdnekdrzrea0\Spotify.exe", "", true)]
    [InlineData("Chrome", @"C:\Apps\chrome.exe", "Google Chrome", true)]
    [InlineData("Brave.ABC123", @"C:\Apps\brave.exe", "Brave Browser", true)]
    [InlineData("Spotify.exe", @"C:\Apps\chrome.exe", "Google Chrome", false)]
    [InlineData("", @"C:\Apps\chrome.exe", "", false)]
    public void Its_sound_is_found_in_the_mixer(string id, string exe, string mixer, bool same) => Assert.Equal(same, PlayerNames.IsSame(id, exe, mixer));

    [Fact]
    public void A_low_note_lifts_a_low_bar_and_a_high_note_a_high_one()
    {
        int Loudest(double hz)
        {
            var wave = new float[2048];
            for (int i = 0; i < wave.Length; i++) wave[i] = (float)(0.1 * Math.Sin(2 * Math.PI * hz * i / 48000));
            var bars = new float[40];
            SoundMath.Bands(wave, 48000, bars);
            Assert.All(bars, b => Assert.InRange(b, 0f, 1f));
            return Array.IndexOf(bars, bars.Max());
        }
        int low = Loudest(100), mid = Loudest(1000), high = Loudest(8000);
        Assert.True(low < mid && mid < high, $"{low} {mid} {high}");
    }

    [Fact]
    public void Silence_leaves_every_bar_down()
    {
        var bars = new float[40];
        SoundMath.Bands(new float[2048], 48000, bars);
        Assert.All(bars, b => Assert.Equal(0, b));
        Assert.Throws<ArgumentException>(() => SoundMath.Bands(new float[1000], 48000, bars));
    }

    [Fact]
    public void Bars_look_the_same_at_any_refresh_rate()
    {
        float slow = SoundMath.Follow(0, 1, 0.032f), fast = SoundMath.Follow(SoundMath.Follow(0, 1, 0.016f), 1, 0.016f);
        Assert.Equal(slow, fast, 3);
        Assert.True(SoundMath.Follow(0, 1, 0.016) > 1 - SoundMath.Follow(1, 0, 0.016));   // up faster than down
    }

    [Fact]
    public void Timed_lyrics_are_read()
    {
        var lines = LyricsText.Parse("[ar:Somebody]\n[00:12.50]Second\n[00:05]First\n[00:20.5][00:30.125]Twice\n[00:40.00]<00:40.10>Word <00:41.00>by word\nno time");
        Assert.Equal(new[] { "First", "Second", "Twice", "Twice", "Word by word" }, lines.Select(l => l.Text));
        Assert.Equal(TimeSpan.FromSeconds(12.5), lines[1].At);
        Assert.Equal(TimeSpan.FromSeconds(30.125), lines[3].At);
        Assert.Equal(-1, LyricsText.IndexAt(lines, TimeSpan.FromSeconds(4)));
        Assert.Equal(1, LyricsText.IndexAt(lines, TimeSpan.FromSeconds(19)));
        Assert.Equal(4, LyricsText.IndexAt(lines, TimeSpan.FromHours(1)));
        Assert.Empty(LyricsText.Parse(null));
    }

    [Fact]
    public void An_offset_makes_the_words_come_sooner() => Assert.Equal(TimeSpan.FromSeconds(9.5), LyricsText.Parse("[offset:+500]\n[00:10.00]Line")[0].At);

    [Theory]
    [InlineData("Artist - Song (Official Video)", "ArtistVEVO", "Song", "Artist")]
    [InlineData("Song", "Artist - Topic", "Song", "Artist")]
    [InlineData("Song - Live", "Artist", "Song - Live", "Artist")]
    [InlineData("Song (Part 2)", "Artist", "Song (Part 2)", "Artist")]
    [InlineData("Artist - Song", "", "Song", "Artist")]
    public void A_videos_title_becomes_a_song(string title, string by, string song, string artist) => Assert.Equal((song, artist), LyricsText.Clean(title, by));
}
