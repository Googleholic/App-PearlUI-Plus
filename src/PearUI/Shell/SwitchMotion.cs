using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PearUI.Core;

namespace PearUI.Shell;

/// <summary>
/// The knob of a switch slides across and the colour comes in with it. Set by the "Switch" style. Several panels are made anew when one of
/// their switches is used: the new switch then takes over the slide, so it is seen there as well.
/// </summary>
public static class SwitchMotion
{
    private const double Travel = 16;
    private static readonly TimeSpan Length = TimeSpan.FromMilliseconds(220);
    private static (string Name, bool On, long At) _last;

    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(SwitchMotion), new PropertyMetadata(false, Attach));
    public static void SetOn(DependencyObject d, bool value) => d.SetValue(OnProperty, value);
    public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);

    private static void Attach(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not CheckBox box || e.NewValue is not true) return;
        box.Loaded += (_, _) =>
        {
            bool on = box.IsChecked == true;
            bool follows = _last.Name is { Length: > 0 } name && name == NameOf(box) && _last.On == on && Environment.TickCount64 - _last.At < 400;
            if (follows) { _last = default; Place(box, !on); Slide(box); }
            else Place(box, on);
        };
        box.Checked += (_, _) => Changed(box);
        box.Unchecked += (_, _) => Changed(box);
    }

    private static string NameOf(CheckBox box) => AutomationProperties.GetName(box) is { Length: > 0 } name ? name : box.Content as string;

    private static void Changed(CheckBox box)
    {
        if (!box.IsLoaded || !box.IsVisible) { Place(box, box.IsChecked == true); return; }
        _last = (NameOf(box), box.IsChecked == true, Environment.TickCount64);
        Slide(box);
    }

    private static bool Parts(CheckBox box, out TranslateTransform knob, out UIElement light)
    {
        box.ApplyTemplate();
        light = box.Template?.FindName("Light", box) as UIElement;
        knob = (box.Template?.FindName("Knob", box) as UIElement)?.RenderTransform as TranslateTransform;
        if (light == null || knob == null) return false;
        if (!knob.IsFrozen) return true;
        ((UIElement)box.Template.FindName("Knob", box)).RenderTransform = knob = new TranslateTransform(knob.X, 0);   // the template's own cannot be animated
        return true;
    }

    private static void Place(CheckBox box, bool on)
    {
        if (!Parts(box, out var knob, out var light)) return;
        knob.BeginAnimation(TranslateTransform.XProperty, null);
        light.BeginAnimation(UIElement.OpacityProperty, null);
        knob.X = on ? Travel : 0;
        light.Opacity = on ? 1 : 0;
    }

    private static void Slide(CheckBox box)
    {
        if (Motion.Reduced) { Place(box, box.IsChecked == true); return; }
        // What the switch does may take a moment: the slide begins after that, or its first part would be missed.
        Motion.OnNextFrame(() =>
        {
            if (!Parts(box, out var knob, out var light)) return;
            bool on = box.IsChecked == true;
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            knob.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(on ? Travel : 0, Length) { EasingFunction = ease });
            light.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? 1 : 0, Length) { EasingFunction = ease });
        });
    }
}
