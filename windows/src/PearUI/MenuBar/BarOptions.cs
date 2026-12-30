namespace PearUI.Core;

/// <summary>Settings of the menu bar's own additions, kept apart from Settings.cs so upstream changes merge easily.</summary>
public partial class AppSettings
{
    /// <summary>More link types status items may open, such as "myapp". Only in settings.json; empty for most people.</summary>
    public List<string> ExternalItemLinkTypes { get; set; } = new();

    /// <summary>Do Not Disturb while a call uses the microphone or the camera.</summary>
    public bool AutoFocus { get; set; }
    /// <summary>The apps that count as a call, separated by commas.</summary>
    public string AutoFocusApps { get; set; } = PearUI.ControlCenter.AutoFocusPolicy.DefaultApps;
    /// <summary>Do Not Disturb is on because of a call: it has to go off again, also after a restart.</summary>
    public bool AutoFocusTurnedOn { get; set; }

    /// <summary>The VPN's shield. Only there with Private Internet Access on this PC.</summary>
    public bool MenuBarShowVpn { get; set; } = true;

    /// <summary>Status items that moved out of the right side: the item's key, and "left" or "center". Not in it: right.</summary>
    public Dictionary<string, string> MenuBarZones { get; set; } = new();
    /// <summary>Previous, play and next beside the song's name in the bar.</summary>
    public bool MenuBarMediaControls { get; set; } = true;
    /// <summary>The temperature in the bar, for the city of the Weather widget. Off by default: it asks the internet once an hour.</summary>
    public bool MenuBarShowWeather { get; set; }
    /// <summary>The player's bars and its edge move with the sound.</summary>
    public bool MediaBars { get; set; } = true;
    /// <summary>Timed lyrics in the player. Off by default: the song's name goes to lrclib.net.</summary>
    public bool MediaLyrics { get; set; }

    /// <summary>The bar, Dock and widgets go out of sight while nobody uses the PC, and move by a pixel now and then. Off until switched on.</summary>
    public bool OledCare { get; set; }
    public int OledCareMinutes { get; set; } = 5;
}
