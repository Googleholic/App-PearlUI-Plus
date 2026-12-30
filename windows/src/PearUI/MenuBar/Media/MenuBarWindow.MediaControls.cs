using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PearUI.Core;
using PearUI.Shell;

namespace PearUI.MenuBar;

/// <summary>Previous, play and next beside the song's name.</summary>
public partial class MenuBarWindow
{
    private GlassIcon _mediaPlay;

    private void InitMediaControls()
    {
        void Add(string glyph, string name, Func<Task> act, bool play = false)
        {
            var icon = new GlassIcon { Text = glyph, Size = play ? 13 : 14 };
            if (play) _mediaPlay = icon;
            var spot = new Border { Child = icon, Width = 20, Height = 20, CornerRadius = new CornerRadius(5), Background = Brushes.Transparent, ToolTip = Loc.T(name) };
            AutomationProperties.SetName(spot, Loc.T(name));
            spot.MouseEnter += (_, _) => spot.SetResourceReference(Border.BackgroundProperty, "Brush.Hover");
            spot.MouseLeave += (_, _) => spot.Background = Brushes.Transparent;
            // Not passed on to the item around it, or a click would open the player as well.
            spot.MouseLeftButtonDown += (_, e) => e.Handled = true;
            spot.MouseLeftButtonUp += async (_, e) =>
            {
                if (_dragMoved) return;
                e.Handled = true;
                try { await act(); } catch (Exception quiet) { ErrorLog.Note(quiet); }
            };
            MediaControls.Children.Add(spot);
        }
        Add("\uE892", "Previous", SystemStatus.MediaPreviousAsync);
        Add("\uE768", "Play or pause", SystemStatus.MediaPlayPauseAsync, play: true);
        Add("\uE893", "Next", SystemStatus.MediaNextAsync);
    }

    private void DressMedia(bool name, bool buttons)
    {
        MediaText.Visibility = name ? Visibility.Visible : Visibility.Collapsed;
        MediaControls.Visibility = buttons ? Visibility.Visible : Visibility.Collapsed;
        MediaControls.Margin = new Thickness(name ? 6 : -4, 0, -4, 0);
        MediaGlyph.Visibility = buttons ? Visibility.Collapsed : Visibility.Visible;   // the button says it already
        MediaGlyph.Margin = new Thickness(0, 0, name ? 6 : 0, 0);
    }
}
