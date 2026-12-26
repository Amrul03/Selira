using System.Windows;
using System.Windows.Media;
using Widget.Services;

namespace Widget;

/// <summary>
/// Jendela kayu bertirai. Di luarnya ada langit yang mengikuti cuaca. Selama mengecil yang tersisa hanya batang tirainya dan
/// tali penariknya.
/// </summary>
internal sealed class WindowSkin(ResourceDictionary colors) : Skin(colors)
{
    private const double Wood = 5;
    private const double Sill = 6; // Ambang di bawah jendela.
    private const double Gathered = 13; // Lebar tirai yang sudah terbuka.
    private const double UsualCord = 34;
    private const int Pleats = 4;

    private WeatherPainter? _usualSky; // Selama cuacanya tidak diketahui.

    public override Thickness Frame => new(15, 5, 15, 6);
    public override (Size, Size) Bar => (new Size(48, 6), new Size(58, 7));
    public override (double, double, double) Hang => (UsualCord, 46, 7);
    public override bool HangsDown => true;
    public override SceneBack Scene => base.Scene with { IsSky = true };
    public override (Thickness, Thickness, Thickness) Section => (default, new Thickness(18, 0, 18, 0), new Thickness(0, 2, 0, 0));

    public override void DrawBehind(DrawingContext drawing, ShellPose pose)
    {
        DrawCord(drawing, pose);
        if (pose.Openness < 1) DrawRod(drawing, pose);
        if (pose.Openness <= 0) return;
        drawing.PushOpacity(pose.Openness);
        DrawView(drawing, pose);
        drawing.Pop();
    }

    public override void DrawInFront(DrawingContext drawing, ShellPose pose)
    {
        if (pose.Openness <= 0) return;
        drawing.PushOpacity(pose.Openness);
        var pane = PaneOf(pose);
        drawing.PushClip(Rounded(pane, Shrink(CornersOf(pose), Wood)));
        DrawCurtain(drawing, pose, pane, pane.Left, 1);
        DrawCurtain(drawing, pose, pane, pane.Right, -1);
        drawing.DrawRectangle(Paint("Brass"), null, new Rect(pane.Left, pane.Top, pane.Width, Sharp(2, pose)));
        drawing.Pop();
        if (pose.Glow > 0)
        {
            drawing.PushOpacity(pose.Glow);
            DrawEdge(drawing, Paint("LitWood"), Sharp(1.6, pose), new Rect(pose.Size), CornersOf(pose));
            drawing.Pop();
        }
        drawing.Pop();
    }

    /// <summary>Hanya bagian atas jendelanya yang melengkung; bawahnya duduk di ambang.</summary>
    private static CornerRadius CornersOf(ShellPose pose) =>
        new(pose.Corners.TopLeft, pose.Corners.TopRight, Math.Min(2, pose.Corners.BottomRight), Math.Min(2, pose.Corners.BottomLeft));

    private static Rect PaneOf(ShellPose pose)
    {
        var wood = Sharp(Wood, pose);
        return Inside(new Rect(pose.Size), wood, wood, wood, Sharp(Sill, pose));
    }

    private void DrawView(DrawingContext drawing, ShellPose pose)
    {
        var whole = new Rect(pose.Size);
        var pane = PaneOf(pose);
        var pixel = pose.Pixel;
        var corners = CornersOf(pose);

        var view = new DrawingGroup();
        using (var inside = view.Open())
        {
            inside.PushTransform(new TranslateTransform(pane.Left, pane.Top));
            var sky = pose.Sky ?? (_usualSky ??= new WeatherPainter(new SkyMix(0.3), Scene.IsLight, Scene));
            sky.Show(inside, pane.Size, pixel, pose.SkyTime, pose.SkyFlow);
            inside.Pop();
            // Bayangan kusen di atas kacanya.
            var shade = new Rect(pane.Left, pane.Top, pane.Width, Math.Min(9, pane.Height));
            inside.DrawRectangle(Blend(shade.TopLeft, shade.BottomLeft, (Color.FromArgb(70, 20, 24, 40), 0), (Color.FromArgb(0, 20, 24, 40), 1)), null, shade);
        }
        // Digambar dulu, lalu sudutnya ditutup kusennya. Memotongnya dengan lengkungan jauh lebih berat.
        foreach (var part in PartsOf(pane, corners.TopLeft, pixel))
        {
            drawing.PushClip(new RectangleGeometry(part));
            drawing.DrawDrawing(view);
            drawing.Pop();
        }
        drawing.DrawGeometry(Paint("Wood"), null, new CombinedGeometry(GeometryCombineMode.Exclude, Rounded(whole, corners), Rounded(pane, Shrink(corners, Wood))));

        DrawEdge(drawing, Paint("WoodLine"), pixel, Inside(pane, -pixel, -pixel, -pixel, -pixel), Shrink(corners, Wood - pixel));
        DrawEdge(drawing, Paint("WoodShine"), pixel, whole, corners);

        // Ambangnya sedikit lebih lebar dari jendelanya.
        var sill = new Rect(-3, pose.Size.Height - Sharp(Sill, pose) + pixel, pose.Size.Width + 6, Sharp(Sill, pose) - pixel);
        drawing.DrawRoundedRectangle(Paint("Sill"), null, sill, 1.5, 1.5);
        drawing.DrawRectangle(Paint("WoodShine"), null, new Rect(sill.Left + 1, sill.Top, sill.Width - 2, pixel));
    }

    /// <summary>
    /// Pojok atasnya dilewati, karena pada sudut yang sangat melengkung akan keluar dari kusennya. Selebar 0,29 kali
    /// lengkungan dalamnya, pojok itu seluruhnya ada di balik kayu.
    /// </summary>
    private static Rect[] PartsOf(Rect pane, double corner, double pixel)
    {
        var cut = Math.Min(pane.Height, Math.Floor(Math.Max(0, corner - Wood) * 0.29 / pixel) * pixel);
        return [Inside(pane, cut, 0, cut, pane.Height - cut), Inside(pane, 0, cut, 0, 0)];
    }

    /// <summary>Lipatannya selalu sama banyak, jadi merapat sendiri saat tirainya dibuka.</summary>
    private void DrawCurtain(DrawingContext drawing, ShellPose pose, Rect pane, double side, int inward)
    {
        var width = Math.Max(5, Between(Gathered, pane.Width / 2 + 1, pose.Curtain));
        // Kalau jendelanya tinggi, tirai yang terbuka diikat di tengah.
        var tied = Math.Clamp(1 - 3 * pose.Curtain, 0, 1) * Math.Clamp((pane.Height - 70) / 60, 0, 1);
        var tie = pane.Top + pane.Height * 0.58;
        double X(double share) => side + inward * width * share;

        var cloth = new StreamGeometry();
        using (var path = cloth.Open())
        {
            path.BeginFigure(new Point(side, pane.Top), isFilled: true, isClosed: true);
            path.LineTo(new Point(X(1 + 0.12 * tied), pane.Top), isStroked: true, isSmoothJoin: false);
            path.BezierTo(new Point(X(1 + 0.12 * tied), pane.Top + pane.Height * 0.32), new Point(X(1 - 0.36 * tied), tie - pane.Height * 0.14),
                new Point(X(1 - 0.36 * tied), tie), isStroked: true, isSmoothJoin: false);
            path.BezierTo(new Point(X(1 - 0.3 * tied), tie + pane.Height * 0.08), new Point(X(1), tie + pane.Height * 0.16),
                new Point(X(1), pane.Bottom), isStroked: true, isSmoothJoin: false);
            path.LineTo(new Point(side, pane.Bottom), isStroked: true, isSmoothJoin: false);
        }
        cloth.Freeze();

        var pleats = Blend(new Point(side, 0), new Point(X(1.0 / Pleats / 2), 0), (Tone("CurtainLight"), 0), (Tone("CurtainMiddle"), 0.45), (Tone("CurtainDark"), 1));
        pleats.SpreadMethod = GradientSpreadMethod.Reflect;
        drawing.DrawGeometry(pleats, null, cloth);
        drawing.DrawGeometry(Blend(pane.TopLeft, new Point(pane.Left, pane.Top + 12), (Color.FromArgb(95, 40, 12, 6), 0), (Color.FromArgb(0, 40, 12, 6), 1)), null, cloth);
        // Bayangan tirainya di kaca.
        var shade = Blend(new Point(X(1), 0), new Point(X(1) + inward * 5, 0), (Color.FromArgb(50, 20, 16, 30), 0), (Color.FromArgb(0, 20, 16, 30), 1));
        drawing.DrawRectangle(shade, null, new Rect(new Point(X(1), pane.Top), new Point(X(1) + inward * 5, pane.Bottom)));
        if (tied < 0.5) return;
        drawing.DrawRectangle(Paint("Brass"), null, new Rect(new Point(side, tie - 1.6), new Point(X(1 - 0.34 * tied), tie + 1.6)));
    }

    private void DrawRod(DrawingContext drawing, ShellPose pose)
    {
        var rod = new Rect(pose.Size);
        drawing.DrawGeometry(Paint("Wood"), null, Rounded(rod, pose.Corners));
        drawing.DrawRectangle(Paint("WoodShine"), null, new Rect(rod.Left + 4, rod.Top + pose.Pixel, Math.Max(0, rod.Width - 8), pose.Pixel));
        // Kenop di kedua ujungnya.
        var knob = Math.Min(4.6, rod.Height * 0.78);
        foreach (var x in new[] { rod.Left, rod.Right }) drawing.DrawEllipse(Paint("Brass"), null, new Point(x, rod.Top + rod.Height / 2), knob, knob);
    }

    private void DrawCord(DrawingContext drawing, ShellPose pose)
    {
        if (pose.HangLength <= 0) return;
        var middle = pose.Size.Width * pose.HangAt;
        var root = pose.Size.Height;
        var end = root + pose.HangLength;
        if (pose.Openness < 0.5) drawing.DrawRectangle(Touchable, null, new Rect(middle - 24, root, 48, pose.HangLength + 4));

        drawing.PushTransform(new RotateTransform(pose.Swing, middle, root));
        var scale = Math.Clamp(pose.HangLength / UsualCord, 0.42, 1.1);
        var (tassel, bead) = (15 * scale, 5.5 * scale);
        var cord = Sharp(2, pose);
        drawing.DrawRectangle(Paint("Cord"), null, new Rect(new Point(middle - cord / 2, root - 3), new Point(middle + cord / 2, end - tassel)));

        var (top, neck, hem) = (end - tassel, 3.4 * scale, 7 * scale);
        var threads = new StreamGeometry();
        using (var path = threads.Open())
        {
            path.BeginFigure(new Point(middle - neck, top), isFilled: true, isClosed: true);
            path.LineTo(new Point(middle + neck, top), isStroked: true, isSmoothJoin: false);
            path.QuadraticBezierTo(new Point(middle + hem, top + tassel * 0.35), new Point(middle + hem, end), isStroked: true, isSmoothJoin: false);
            path.LineTo(new Point(middle - hem, end), isStroked: true, isSmoothJoin: false);
            path.QuadraticBezierTo(new Point(middle - hem, top + tassel * 0.35), new Point(middle - neck, top), isStroked: true, isSmoothJoin: false);
        }
        threads.Freeze();
        // Pudar selama tidak ada lagu, menyala selama ada.
        var strands = Blend(new Point(middle, 0), new Point(middle + 1.7 * scale, 0), (Tone("CurtainLight"), 0), (Tone("CurtainDark"), 1));
        strands.SpreadMethod = GradientSpreadMethod.Reflect;
        drawing.DrawGeometry(Paint("PlainThread"), null, threads);
        drawing.PushOpacity(Math.Max(pose.Playing, pose.Openness));
        drawing.DrawGeometry(strands, null, threads);
        drawing.Pop();
        drawing.DrawRectangle(Paint("Brass"), null, new Rect(middle - neck * 1.25, top + tassel * 0.2, neck * 2.5, Sharp(1.6 * scale, pose)));
        drawing.DrawEllipse(Paint("Brass"), null, new Point(middle, top - bead * 0.3), bead * 0.85, bead * 0.7);
        drawing.Pop();
    }

    private Color Tone(string name) => ((SolidColorBrush)Paint(name)).Color;
}
