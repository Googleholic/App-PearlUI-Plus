using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PearUI.Core;
using PearUI.Native;
using PearUI.Shell;
using Windows.Media;

namespace PearUI.MenuBar;

/// <summary>
/// The player under the now-playing item: a tab for each program that plays, the cover, the song's place with the sound standing on it,
/// the controls, that program's own volume and, if switched on, the words.
/// </summary>
public sealed class MediaPopup : BarPopup
{
    private const string PlayGlyph = "\uE768", PauseGlyph = "\uE769", PreviousGlyph = "\uE892", NextGlyph = "\uE893", MusicGlyph = "\uE8D6",
        ShuffleGlyph = "\uE8B1", RepeatGlyph = "\uE8EE", RepeatOneGlyph = "\uE8ED";
    private const int MostPlayers = 4;

    private readonly Image _art = new() { Stretch = Stretch.UniformToFill };
    private readonly GlassIcon _artGlyph = new() { Text = MusicGlyph, Size = 28, Opacity = 0.5 };
    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _artist = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.8 };
    private readonly TextBlock _album = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.5 };
    private readonly TextBlock _pos = new() { FontSize = 11, Opacity = 0.6 };
    private readonly TextBlock _dur = new() { FontSize = 11, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly SoundSeekBar _bar = new();
    private readonly GlassIcon _playGlyph = new() { Size = 20 };
    private readonly GlassIcon _repeatGlyph = new() { Text = RepeatGlyph, Size = 16 };
    private readonly Button _prev, _play, _next, _shuffle, _repeat;
    private readonly UniformGrid _players = new() { Rows = 1, Margin = new Thickness(0, 0, 0, 14), Visibility = Visibility.Collapsed };
    private readonly StackPanel _sound = new() { Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _soundName = new() { FontSize = 12, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 5), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly LyricsView _lyrics = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly Border _edge = new() { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1.6), IsHitTestVisible = false, Opacity = 0 };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private TimeSpan _position, _duration;
    private DateTime _stamp = DateTime.UtcNow, _polled = DateTime.UtcNow;
    private bool _playing, _over;
    private MediaModes _modes;
    private string _playersShown, _soundOf, _song;

    public MediaPopup() : base(360)
    {
        _bar.Sought += async (f, letGo) =>
        {
            _position = TimeSpan.FromTicks((long)(_duration.Ticks * f));
            _stamp = DateTime.UtcNow;
            ShowPlace();
            if (letGo) await Try(() => SystemStatus.MediaSeekAsync(_position));
        };
        _bar.Beat += low => _edge.Opacity = 0.9 * low;

        // Cover art
        var artBox = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 14, 0) };
        artBox.SetResourceReference(Border.BackgroundProperty, "Brush.Track");
        artBox.Child = _artGlyph;
        var artRoom = new Grid();
        artRoom.Children.Add(artBox);
        _art.Width = _art.Height = 72;
        _art.HorizontalAlignment = HorizontalAlignment.Left;
        _art.Clip = new RectangleGeometry(new Rect(0, 0, 72, 72), 12, 12);
        artRoom.Children.Add(_art);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(_title);
        texts.Children.Add(_artist);
        texts.Children.Add(_album);
        var head = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(artRoom);
        Grid.SetColumn(texts, 1);
        head.Children.Add(texts);

        var times = new Grid();
        times.Children.Add(_pos);
        times.Children.Add(_dur);

        _shuffle = IconButton(new GlassIcon { Text = ShuffleGlyph, Size = 16 }, 40, "Shuffle", async () => await SystemStatus.MediaShuffleAsync(!(_modes?.Shuffle ?? false)));
        _prev = IconButton(new GlassIcon { Text = PreviousGlyph, Size = 22 }, 46, "Previous", SystemStatus.MediaPreviousAsync);
        var circle = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Child = _playGlyph };
        circle.SetResourceReference(Border.BackgroundProperty, "Brush.Track");
        _play = IconButton(circle, 58, "Play", SystemStatus.MediaPlayPauseAsync);
        _next = IconButton(new GlassIcon { Text = NextGlyph, Size = 22 }, 46, "Next", SystemStatus.MediaNextAsync);
        _repeat = IconButton(_repeatGlyph, 40, "Repeat", async () => await SystemStatus.MediaRepeatAsync(_modes?.Repeat switch
        {
            MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track,
            MediaPlaybackAutoRepeatMode.Track => MediaPlaybackAutoRepeatMode.None,
            _ => MediaPlaybackAutoRepeatMode.List,
        }));
        // The same number of buttons, equally wide, on both sides: play stays in the exact middle.
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        foreach (var b in new[] { _shuffle, _prev, _play, _next, _repeat }) controls.Children.Add(b);

        _sound.Children.Add(_soundName);
        _lyrics.Chosen += async at => { _position = at; _stamp = DateTime.UtcNow; ShowPlace(); await Try(() => SystemStatus.MediaSeekAsync(at)); };

        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        foreach (UIElement part in new UIElement[] { _players, head, _bar, times, controls, _sound, _lyrics }) root.Children.Add(part);
        var all = new Grid();
        all.Children.Add(root);
        all.Children.Add(_edge);
        Content = all;

        _tick.Tick += (_, _) => Tick();
        Closed += (_, _) =>
        {
            _over = true;
            _tick.Stop();
            _bar.End();
            SystemStatus.MediaChanged -= OnMediaChanged;
            SystemStatus.ChosenPlayer = null;
        };
        UseGlassColours();
        ApplyDetail(null, null);
    }

    private static async Task Try(Func<Task> what) { try { await what(); } catch (Exception quiet) { ErrorLog.Note(quiet); } }

    private Button IconButton(FrameworkElement icon, double width, string name, Func<Task> click)
    {
        var b = new Button
        {
            Content = icon, Width = width, Height = 52, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Cursor = Cursors.Hand, Focusable = false, Template = FlatTemplate(), ToolTip = Loc.T(name),
        };
        AutomationProperties.SetName(b, Loc.T(name));
        b.SetResourceReference(ForegroundProperty, "Brush.Text");
        b.Click += async (_, _) => { await Try(click); await Task.Delay(150); await PollAsync(); };
        return b;
    }

    private static ControlTemplate FlatTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        // A filled (transparent) border makes the whole button area clickable, not just the glyph's pixels.
        var bg = new FrameworkElementFactory(typeof(Border));
        bg.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bg.AppendChild(cp);
        t.VisualTree = bg;
        return t;
    }

    private void OnMediaChanged() => Dispatcher.BeginInvoke(async () => { if (!_over && !_bar.Dragging) await PollAsync(); });

    protected override async void OnShown()
    {
        SystemStatus.MediaChanged += OnMediaChanged;
        await PollAsync();
        if (IsVisible) _tick.Start();   // closed meanwhile: nothing would ever stop it
    }

    private async Task PollAsync()
    {
        _polled = DateTime.UtcNow;
        try
        {
            var players = await SystemStatus.GetPlayersAsync();
            if (SystemStatus.ChosenPlayer != null && players.All(p => p.AppId != SystemStatus.ChosenPlayer)) SystemStatus.ChosenPlayer = null;   // it was closed
            var modes = await SystemStatus.GetMediaModesAsync();
            var detail = await SystemStatus.GetMediaDetailAsync();
            if (_over) return;
            ShowPlayers(players, modes?.AppId);
            ApplyDetail(detail, modes);
            ShowSound(modes?.AppId);
            Fit();
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
    }

    // ---------- the players ----------
    private static string NameOf(string appId) =>
        AppCatalog.Instance.Apps.FirstOrDefault(a => string.Equals(a.Aumid, appId, StringComparison.OrdinalIgnoreCase))?.Name ?? PlayerNames.Readable(appId);

    private void ShowPlayers(List<PlayerApp> players, string current)
    {
        var shown = players.OrderByDescending(p => p.AppId == current).Take(MostPlayers).OrderBy(p => players.IndexOf(p)).ToList();
        string sig = current + "\n" + string.Join("\n", shown.Select(p => p.AppId + p.Playing));
        if (sig == _playersShown) return;
        _playersShown = sig;
        _players.Children.Clear();
        _players.Visibility = shown.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (shown.Count < 2) return;
        foreach (var player in shown)
        {
            bool here = player.AppId == current;
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            if (player.Playing) line.Children.Add(new GlassIcon { Text = PlayGlyph, Size = 10, Margin = new Thickness(0, 0, 5, 0) });
            line.Children.Add(new TextBlock { Text = NameOf(player.AppId), FontSize = 12, FontWeight = here ? FontWeights.SemiBold : FontWeights.Normal, MaxWidth = 300 / shown.Count - 34, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var tab = new Border { Child = line, CornerRadius = new CornerRadius(13), Height = 26, Margin = new Thickness(2, 0, 2, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent, Opacity = here ? 1 : 0.7, ToolTip = NameOf(player.AppId) };
            if (here) tab.SetResourceReference(Border.BackgroundProperty, "Brush.Track");
            tab.MouseLeftButtonUp += async (_, _) => { SystemStatus.ChosenPlayer = player.AppId; await PollAsync(); };
            _players.Children.Add(tab);
        }
    }

    /// <summary>The volume of the program that plays. Only there when Windows' mixer has it.</summary>
    private void ShowSound(string appId)
    {
        if (appId == _soundOf && _sound.Visibility == Visibility.Visible || !_playing && appId == _soundOf) return;
        _soundOf = appId;
        while (_sound.Children.Count > 1) _sound.Children.RemoveAt(1);
        string name = appId == null ? null : NameOf(appId);
        var session = appId == null ? null : AppAudio.GetSessions().FirstOrDefault(s => PlayerNames.IsSame(appId, s.ExePath, s.Name) || s.Name == name);
        _sound.Visibility = session == null ? Visibility.Collapsed : Visibility.Visible;
        if (session == null) return;
        _soundName.Text = Loc.F("{0} volume", name);
        var slider = new PillSlider();
        AutomationProperties.SetName(slider, _soundName.Text);
        _ = new SoundSlider(slider, () => session.Volume, (v, unmute) => { if (unmute) session.Volume = v; else session.SetVolumeQuietly(v); }, () => session.Muted, m => session.Muted = m);
        _sound.Children.Add(slider);
    }

    // ---------- the song ----------
    private void ApplyDetail(MediaDetail d, MediaModes modes)
    {
        bool has = d != null && !string.IsNullOrWhiteSpace(d.Title);
        _title.Text = has ? d.Title : Loc.T("Not Playing");
        _artist.Text = has ? d.Artist ?? "" : "";
        _artist.Visibility = string.IsNullOrWhiteSpace(_artist.Text) ? Visibility.Collapsed : Visibility.Visible;
        _album.Text = has ? d.Album ?? "" : "";
        _album.Visibility = string.IsNullOrWhiteSpace(_album.Text) ? Visibility.Collapsed : Visibility.Visible;
        _art.Source = has ? d.Art : null;
        UseGlassColours();   // the theme can have changed
        _playing = has && d.Playing;
        _playGlyph.Text = _playing ? PauseGlyph : PlayGlyph;
        string act = Loc.T(_playing ? "Pause" : "Play");
        _play.ToolTip = act;
        AutomationProperties.SetName(_play, act);
        _bar.CanSeek = has && d.CanSeek && d.Duration > TimeSpan.Zero;
        _bar.Listening = _playing;
        if (!_bar.Dragging) { _position = has ? d.Position : TimeSpan.Zero; _stamp = DateTime.UtcNow; }
        _duration = has ? d.Duration : TimeSpan.Zero;
        _prev.IsEnabled = has && d.CanPrevious;
        _next.IsEnabled = has && d.CanNext;
        foreach (var b in new[] { _prev, _next }) b.Opacity = b.IsEnabled ? 1 : 0.3;

        _modes = modes;
        bool any = modes is { CanShuffle: true } or { CanRepeat: true };
        Mode(_shuffle, any, modes?.CanShuffle ?? false, modes?.Shuffle ?? false);
        Mode(_repeat, any, modes?.CanRepeat ?? false, modes != null && modes.Repeat != MediaPlaybackAutoRepeatMode.None);
        _repeatGlyph.Text = modes?.Repeat == MediaPlaybackAutoRepeatMode.Track ? RepeatOneGlyph : RepeatGlyph;
        ShowPlace();

        string song = has ? string.Join("\n", d.Title, d.Artist, (int)d.Duration.TotalSeconds) : null;
        if (song == _song) return;
        _song = song;
        _ = LoadLyricsAsync(song, d);
    }

    /// <summary>Not there when the player has neither; when it has one of them, the other keeps its room so that play stays in the middle.</summary>
    private static void Mode(Button b, bool any, bool can, bool on)
    {
        b.Visibility = !any ? Visibility.Collapsed : can ? Visibility.Visible : Visibility.Hidden;
        b.Opacity = on ? 1 : 0.4;
    }

    private async Task LoadLyricsAsync(string song, MediaDetail d)
    {
        _lyrics.Show(null);
        if (song != null && SettingsStore.Current.MediaLyrics)
        {
            var lines = await LyricsService.FindAsync(d.Title, d.Artist, d.Album, d.Duration);
            if (_over || song != _song) return;   // the next song came first
            _lyrics.Show(lines);
        }
        _tick.Interval = TimeSpan.FromMilliseconds(_lyrics.HasLines ? 120 : 500);   // the words have to be on time
        Fit();
        ShowPlace();
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        if (_playing && !_bar.Dragging)
        {
            _position += now - _stamp;
            if (_duration > TimeSpan.Zero && _position > _duration) _position = _duration;
        }
        _stamp = now;
        ShowPlace();
        if (now - _polled > TimeSpan.FromSeconds(3) && !_bar.Dragging) _ = PollAsync();   // some players don't say when they jump
    }

    private void ShowPlace()
    {
        if (!_bar.Dragging) _bar.Fraction = _duration > TimeSpan.Zero ? _position.TotalSeconds / _duration.TotalSeconds : 0;
        _pos.Text = Format(_position);
        _dur.Text = _duration > TimeSpan.Zero ? Format(_duration) : "";
        _lyrics.Follow(_position);
    }

    private static string Format(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    /// <summary>The same colours as every other glass control: the text's for what is filled, the slider's track for the rest, and light on the edge.</summary>
    private void UseGlassColours()
    {
        _bar.Faint = TryFindResource("Brush.SliderTrack") as Brush ?? Brushes.Gray;
        _bar.Ink = TryFindResource("Brush.Text") as Brush ?? Brushes.White;
        _edge.BorderBrush = EdgeLight;
        _bar.InvalidateVisual();
    }

    /// <summary>Light on the rim of the glass: strongest at two opposite corners, as on the Liquid Glass around it.</summary>
    private static readonly Brush EdgeLight = MakeEdgeLight();
    private static Brush MakeEdgeLight()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        foreach (var (at, a) in new[] { (0.0, (byte)0xE0), (0.4, (byte)0x40), (0.6, (byte)0x40), (1.0, (byte)0xC0) }) b.GradientStops.Add(new GradientStop(Color.FromArgb(a, 255, 255, 255), at));
        b.Freeze();
        return b;
    }
}
