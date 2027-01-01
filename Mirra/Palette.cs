using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Mirra;

internal static class Palette
{
    // Dynamic resources keep open windows and popups in sync without recreating the video host.
    internal static void Apply(bool dark, bool animate = false)
    {
        var resources = Application.Current.Resources;
        Color Tone(string light, string night) => (Color)ColorConverter.ConvertFromString(dark ? night : light);
        var duration = new Duration(System.TimeSpan.FromMilliseconds(190));
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        ColorAnimation Blend(Color from, Color to) => new(from,to,duration) {
            EasingFunction = ease, FillBehavior = FillBehavior.Stop
        };
        void Set(string key, string light, string night)
        {
            var brush = new SolidColorBrush(Tone(light,night));
            if (animate && resources[key] is SolidColorBrush current) {
                // Sample the displayed color so quick switches can reverse mid-fade.
                brush.BeginAnimation(SolidColorBrush.ColorProperty, Blend(current.Color,brush.Color));
            } else brush.Freeze();
            resources[key] = brush;
        }
        Set("CanvasBrush", "#F6F8FD", "#101522");
        Set("Surface", "#FFFFFF", "#1B2335");
        Set("Ink", "#141F3C", "#F1F4FF");
        Set("Muted", "#566783", "#ACBCD8");
        Set("Secondary", "#455674", "#C1CEE6");
        Set("Blue", "#4141E8", "#AEB2FF");
        Set("Brand", "#4141E8", "#5753DD");
        Set("Line", "#DFE5F4", "#333F57");
        Set("FieldLine", "#CDD6ED", "#435474");
        Set("Subtle", "#F0F3FA", "#263147");
        Set("EditBackground", "#EDEFFF", "#30395D");
        Set("Active", "#E3E6FF", "#394482");
        Set("ActiveHover", "#D7DCFF", "#465292");
        Set("AccentLine", "#ABB5FF", "#707ED9");
        Set("Danger", "#B02D54", "#FF99AD");
        Set("DangerSurface", "#FFEBEF", "#45283B");
        Set("StatusText", "#116549", "#82EBCA");
        Set("StatusSurface", "#E6F8F2", "#183B39");
        Set("Caution", "#794515", "#FFD49A");
        Set("CautionSurface", "#FFF2DA", "#463521");
        Set("ToggleOff", "#BDC7D9", "#51617D");
        Set("ScrollThumb", "#CBD4EB", "#4A5C7D");
        Set("BadgeSurface", "#D8FFFFFF", "#C8192035");
        Set("HoverWash", "#19253483", "#18B4BDFF");
        Set("Segment", "#FFFFFF", "#394661");
        Set("ShadeBrush", "#58142146", "#99030913");
        Set("FocusLine", "#6469E5", "#AEB2FF");
        var hero = new LinearGradientBrush { StartPoint = new Point(.12,0), EndPoint = new Point(.97,.58) };
        hero.GradientStops.Add(new(Tone("#EDF2FF","#1D2943"),0));
        hero.GradientStops.Add(new(Tone("#DFEAFF","#213058"),.47));
        hero.GradientStops.Add(new(Tone("#CAD8FF","#303D73"),.79));
        hero.GradientStops.Add(new(Tone("#D9D5FF","#392F67"),1));
        if (animate && resources["HeroBrush"] is LinearGradientBrush previous) {
            for (int i = 0; i < hero.GradientStops.Count; ++i) {
                var stop = hero.GradientStops[i];
                stop.BeginAnimation(GradientStop.ColorProperty,Blend(previous.GradientStops[i].Color,stop.Color));
            }
        } else hero.Freeze();
        resources["HeroBrush"] = hero;
    }
}
