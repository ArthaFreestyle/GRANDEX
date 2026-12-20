using System.Windows;
using System.Windows.Media;

namespace GRANDEX.Controls;

/// <summary>Properti tambahan yang dibaca style tombol dan chip di Themes/Controls.xaml.</summary>
public static class Ramah
{
    public static readonly DependencyProperty IkonProperty =
        DependencyProperty.RegisterAttached("Ikon", typeof(Geometry), typeof(Ramah));

    public static Geometry? GetIkon(DependencyObject o) => (Geometry?)o.GetValue(IkonProperty);
    public static void SetIkon(DependencyObject o, Geometry? nilai) => o.SetValue(IkonProperty, nilai);

    public static readonly DependencyProperty TerpilihProperty =
        DependencyProperty.RegisterAttached("Terpilih", typeof(bool), typeof(Ramah));

    public static bool GetTerpilih(DependencyObject o) => (bool)o.GetValue(TerpilihProperty);
    public static void SetTerpilih(DependencyObject o, bool nilai) => o.SetValue(TerpilihProperty, nilai);

    public static readonly DependencyProperty RadiusProperty =
        DependencyProperty.RegisterAttached("Radius", typeof(CornerRadius), typeof(Ramah));

    public static CornerRadius GetRadius(DependencyObject o) => (CornerRadius)o.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject o, CornerRadius nilai) => o.SetValue(RadiusProperty, nilai);
}
