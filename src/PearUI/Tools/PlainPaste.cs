using System.IO;
using System.Windows;
using PearUI.Actions;
using PearUI.Core;
using PearUI.Native;
using PearUI.Shell;

namespace PearUI.Tools;

/// <summary>Pastes only the words of what was copied: no fonts, colours or links. The clipboard holds the plain text afterwards.</summary>
internal static class PlainPaste
{
    private const byte Mask = 0xE8;   // a key no keyboard has: Alt or Windows let go after it is not a tap
    private const uint Extended = 1;

    public static async Task<ActionResult> Run()
    {
        var front = Win32.GetForegroundWindow();
        string wrong = await WpfThread.Run(MakePlain);
        if (wrong != null) return ActionResult.Failed(Loc.T(wrong));
        if (Win32.GetForegroundWindow() != front) return ActionResult.Failed(Loc.T("Another window came to the front, so nothing was pasted."));
        LetGo();
        Win32.PressKeys(Keys.Ctrl, (byte)'V');
        return ActionResult.Done();
    }

    /// <summary>What went wrong, or null.</summary>
    private static string MakePlain()
    {
        const string busy = "Another app is using the clipboard. Try again.";
        string text = null;
        bool secret = false;
        if (!Try(() =>
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
            secret = ClipExclusion.ShouldSkip(Clipboard.ContainsData(ClipExclusion.ExcludeFormat), Bytes(ClipExclusion.CanIncludeFormat));
        })) return busy;
        if (string.IsNullOrEmpty(text)) return "There is no text on the clipboard.";
        var data = new DataObject(DataFormats.UnicodeText, text);
        if (secret)   // a password manager asked to keep it out of clipboard histories: that goes for the plain text too
            foreach (string format in new[] { ClipExclusion.ExcludeFormat, ClipExclusion.CanIncludeFormat, "CanUploadToCloudClipboard" })
                data.SetData(format, new MemoryStream(new byte[4]));
        return Put(data) ? null : busy;
    }

    private static byte[] Bytes(string format) => !Clipboard.ContainsData(format) ? null : Clipboard.GetData(format) switch
    {
        byte[] bytes => bytes,
        MemoryStream stream => stream.ToArray(),
        _ => null,
    };

    /// <summary>Puts it on the clipboard. False when another program keeps that to itself. Not on the UI thread: it can take a moment.</summary>
    public static bool Put(DataObject data) => Try(() => Clipboard.SetDataObject(data, true));

    private static bool Try(Action what)
    {
        for (int i = 0; i < 8; i++)
        {
            try { what(); return true; }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or IOException) { Thread.Sleep(40); }
        }
        return false;
    }

    /// <summary>The shortcut's own keys are still held: with Shift or Windows down, Ctrl+V would mean something else.</summary>
    private static void LetGo()
    {
        var held = new byte[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C }.Where(k => WindowPlacing.GetAsyncKeyState(k) < 0).ToList();
        if (held.Any(k => k is 0xA4 or 0xA5 or 0x5B or 0x5C)) Win32.PressKeys(Mask);
        foreach (byte key in held)
            Win32.keybd_event(key, 0, Win32.KEYEVENTF_KEYUP | (key is 0xA3 or 0xA5 or 0x5B or 0x5C ? Extended : 0), UIntPtr.Zero);
    }
}
