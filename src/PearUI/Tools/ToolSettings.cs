namespace PearUI.Core;

/// <summary>Settings → Shortcuts → Tools. Everything is off until switched on, and no tool has a key until one is chosen.</summary>
public partial class AppSettings
{
    public bool ToolColorPicker { get; set; }
    /// <summary>What a click copies: "hex", "rgb" or "hsl".</summary>
    public string ToolColorFormat { get; set; } = "hex";
    public bool ToolRuler { get; set; }
    public bool ToolKeepAwake { get; set; }
    /// <summary>The screen stays on too, not only the PC.</summary>
    public bool ToolKeepAwakeScreen { get; set; } = true;
    public bool ToolAlwaysOnTop { get; set; }
    public bool ToolGrabMove { get; set; }
    /// <summary>The key to hold: "alt" or "win".</summary>
    public string ToolGrabKey { get; set; } = "alt";
    public bool ToolPastePlain { get; set; }
}
