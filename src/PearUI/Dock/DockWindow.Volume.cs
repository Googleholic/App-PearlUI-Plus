using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PearUI.Core;
using PearUI.MenuBar;
using PearUI.Native;

namespace PearUI.Dock;

/// <summary>The mouse wheel over a running app changes that app's volume, with the level in the icon's name tip. Nothing happens for an app without sound.</summary>
public partial class DockWindow
{
    private static readonly TimeSpan LevelStays = TimeSpan.FromSeconds(1.2);

    private double _wheelRest;
    private int _wheelWaiting;      // percents not yet passed on
    private bool _wheelBusy;
    private string _levelKey;       // the item whose level shows
    private int _level;
    private DateTime _levelUntil = DateTime.MinValue;
    private string _soundKey;       // the item these belong to
    private List<AppAudioSession> _sounds;
    private DateTime _soundsAt = DateTime.MinValue;
    private StackPanel _levelBar;
    private ColumnDefinition _levelFull, _levelEmpty;

    private void OnVolumeWheel(object sender, MouseWheelEventArgs e)
    {
        if (!S.DockVolumeWheel || _concealed || _menuOpen || _dragKey != null) return;
        if (ItemAtX(e.GetPosition(Surface).X) is not { Kind: Kind.App, Running: { } app } it) return;
        e.Handled = true;
        if (it.Key != _soundKey) { _soundKey = it.Key; _sounds = null; _wheelRest = 0; _wheelWaiting = 0; }
        _wheelWaiting += VolumeWheel.Percents(e.Delta, ref _wheelRest);
        if (_wheelWaiting != 0 && !_wheelBusy) TurnVolume(it.Key, app);
    }

    /// <summary>Asking the mixer takes a moment, so not on the UI thread; what the wheel does meanwhile is added up.</summary>
    private async void TurnVolume(string key, RunningApp app)
    {
        _wheelBusy = true;
        try
        {
            while (_wheelWaiting != 0 && key == _soundKey)
            {
                int by = _wheelWaiting;
                _wheelWaiting = 0;
                var known = DateTime.UtcNow - _soundsAt < TimeSpan.FromSeconds(3) ? _sounds : null;
                var (exe, name, id) = (app.ExePath, app.Name, app.Aumid);
                var (sounds, level) = await Task.Run(() =>
                {
                    var mine = known ?? AppAudio.GetSessions().Where(s => VolumeWheel.Same(exe, name, s.ExePath, s.Name) || PlayerNames.IsSame(id, s.ExePath, s.Name)).ToList();
                    if (mine.Count == 0) return (mine, -1);
                    int next = VolumeWheel.Next(mine[0].Volume, by);
                    // Up also ends "muted"; down leaves it as it is.
                    foreach (var s in mine) if (by > 0) s.Volume = next / 100f; else s.SetVolumeQuietly(next / 100f);
                    return (mine, next);
                });
                if (key != _soundKey) break;
                (_sounds, _soundsAt) = (sounds, DateTime.UtcNow);
                if (level < 0) { _wheelWaiting = 0; break; }
                ShowLevel(key, level);
            }
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
        finally { _wheelBusy = false; }
        // The pointer went on to another icon while this one was busy.
        if (_wheelWaiting != 0 && _items.FirstOrDefault(i => i.Key == _soundKey) is { Kind: Kind.App, Running: { } other }) TurnVolume(_soundKey, other);
    }

    private void ShowLevel(string key, int level)
    {
        if (!IsVisible) return;
        (_levelKey, _level, _levelUntil) = (key, level, DateTime.UtcNow + LevelStays);
        _hoverSince = DateTime.UtcNow + LevelStays;   // the windows' previews wait until the level is gone
        if (_preview != null) ClosePreview();
        StartRendering(LevelStays.TotalSeconds + 0.2);   // it goes away by itself: see LevelInTip
    }

    /// <summary>Puts the level under the name in the name tip while it shows, and takes it away afterwards.</summary>
    private void LevelInTip(Item hovered)
    {
        bool show = hovered.Key == _levelKey && DateTime.UtcNow < _levelUntil;
        if (!show)
        {
            if (_levelBar?.Children.Count > 1) _levelBar.Children[1].Visibility = Visibility.Collapsed;
            return;
        }
        if (_levelBar == null)
        {
            var parts = new Grid();
            parts.ColumnDefinitions.Add(_levelFull = new ColumnDefinition());
            parts.ColumnDefinitions.Add(_levelEmpty = new ColumnDefinition());
            var full = new Border { CornerRadius = new CornerRadius(2) };
            full.SetResourceReference(Border.BackgroundProperty, "Brush.Text");
            parts.Children.Add(full);
            var track = new Border { Height = 4, MinWidth = 72, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 4, 0, 3), Child = parts };
            track.SetResourceReference(Border.BackgroundProperty, "Brush.SliderTrack");
            _levelBar = new StackPanel();
            NameTip.Child = _levelBar;
            _levelBar.Children.Add(NameTipText);
            _levelBar.Children.Add(track);
        }
        _levelBar.Children[1].Visibility = Visibility.Visible;
        _levelFull.Width = new GridLength(_level, GridUnitType.Star);
        _levelEmpty.Width = new GridLength(100 - _level, GridUnitType.Star);
        NameTipText.Text += "  " + _level + "%";
    }
}
