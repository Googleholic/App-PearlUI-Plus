namespace PearUI.Core;

/// <summary>Settings of the snap zones and of what the window buttons do on top of upstream's.</summary>
public partial class AppSettings
{
    /// <summary>Hold a key while dragging a window: the screen shows its zones, and the window takes the one it is dropped on.</summary>
    public bool SnapZones { get; set; }
    /// <summary>"Shift", "Ctrl", "Alt", or "Auto": Shift, and Ctrl while PowerToys' FancyZones is running, which uses Shift itself.</summary>
    public string SnapZonesKey { get; set; } = "Auto";
    public List<PearUI.Zones.ZoneLayout> ZoneLayouts { get; set; } = new();
    /// <summary>Display (see WindowPlacing.Screens), or a monitor model, and the id of its layout.</summary>
    public Dictionary<string, string> ZoneScreens { get; set; } = new();

    /// <summary>Resting on the green button offers places for the window.</summary>
    public bool ZoomMenu { get; set; } = true;
    /// <summary>Dialogs get the window buttons too.</summary>
    public bool WindowControlsDialogs { get; set; } = true;
}
