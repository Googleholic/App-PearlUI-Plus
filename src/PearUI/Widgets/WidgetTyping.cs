using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PearUI.Native;
using PearUI.Shell;

namespace PearUI.Widgets;

/// <summary>
/// Typing in a widget. Its window takes the keyboard only while one of its text boxes is in use (a click into the text), and gives it back to the
/// window that had it: with Esc, or by itself when another window is clicked.
/// </summary>
internal sealed class WidgetTyping
{
    private readonly TextBox _box;
    private readonly Action _ended;
    private OverlayWindow _window;
    private IntPtr _before;

    /// <param name="ended">After the last key.</param>
    public WidgetTyping(TextBox box, Action ended)
    {
        (_box, _ended) = (box, ended);
        box.PreviewMouseLeftButtonDown += (_, _) => Begin();
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; End(handBack: true); } };
        box.ContextMenuOpening += (_, e) => e.Handled = true;   // the widget's own menu opens
    }

    public bool Active => _window != null;

    public void Begin()
    {
        if (Active || Window.GetWindow(_box) is not OverlayWindow { IsVisible: true } window) return;
        _window = window;
        _before = Win32.GetForegroundWindow();
        window.NoActivate = false;
        Win32.RemoveExStyle(window.Handle, Win32.WS_EX_NOACTIVATE);
        if (!Win32.SetForegroundWindow(window.Handle)) Win32.ActivateWindow(window.Handle);
        window.Deactivated += OnAway;
        _box.Focus();
        Keyboard.Focus(_box);
    }

    private void OnAway(object sender, EventArgs e) => End(handBack: false);

    public void End(bool handBack)
    {
        if (_window is not { } window) return;
        _window = null;
        window.Deactivated -= OnAway;
        window.NoActivate = true;
        Win32.AddExStyle(window.Handle, Win32.WS_EX_NOACTIVATE);
        Keyboard.ClearFocus();
        if (handBack && _before != window.Handle && Win32.IsWindow(_before) && Win32.GetForegroundWindow() == window.Handle) Win32.SetForegroundWindow(_before);
        _before = IntPtr.Zero;
        _ended?.Invoke();
    }

    /// <summary>A text box without a frame of its own: the widget is the frame.</summary>
    public static TextBox Box(double size)
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(UIElement.FocusableProperty, false);
        var box = new TextBox
        {
            Style = null, FontSize = size, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), MinHeight = 0,
            FocusVisualStyle = null, Template = new ControlTemplate(typeof(TextBox)) { VisualTree = host },
        };
        box.SetResourceReference(Control.ForegroundProperty, "Brush.Text");
        box.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Brush.Text");
        box.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.SelectionBrushProperty, "Brush.Accent");
        return box;
    }
}
