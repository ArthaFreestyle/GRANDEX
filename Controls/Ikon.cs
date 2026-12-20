using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GRANDEX.Controls;

/// <summary>Ikon garis (Lucide, kisi 24px). Warnanya mengikuti Foreground.</summary>
public class Ikon : Control
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(Ikon));

    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }
}
