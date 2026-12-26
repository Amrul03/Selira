using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Widget;

/// <summary>
/// Menggulir sesuai besarnya gerakan. Bawaan WPF bergeser satu langkah penuh untuk setiap kejadian, padahal touchpad
/// mengirim banyak gerakan kecil, sehingga daftarnya meluncur terlalu cepat.
/// </summary>
internal static class WheelScrolling
{
    private const double LineHeight = 16; // Tinggi satu baris gulir di WPF.

    /// <summary>Berlaku untuk semua daftar dan jendela di aplikasi ini.</summary>
    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.MouseWheelEvent, new MouseWheelEventHandler(Scroll));

    private static void Scroll(object sender, MouseWheelEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        if (viewer.ScrollableHeight <= 0) return;

        var lines = SystemParameters.WheelScrollLines; // -1 berarti satu halaman setiap langkah.
        var step = lines < 0 ? viewer.ViewportHeight : lines * LineHeight;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset - step * e.Delta / Mouse.MouseWheelDeltaForOneLine);
        viewer.UpdateLayout(); // Supaya gerakan berikutnya dihitung dari letak yang baru.
        e.Handled = true;
    }
}
