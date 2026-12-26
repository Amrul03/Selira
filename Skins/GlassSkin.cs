using System.Windows;
using System.Windows.Media;

namespace Widget;

/// <summary>Kaca tebal yang bening. Badannya digambar oleh GlassPainter; di sini hanya kilaunya, dan penggantinya.</summary>
internal sealed class GlassSkin(ResourceDictionary colors) : Skin(colors)
{
    private static readonly Color Clear = Color.FromArgb(0, 255, 255, 255);
    private static readonly Brush[] Shadows = new byte[] { 26, 14, 6 }
        .Select(alpha => (Brush)Frozen(new SolidColorBrush(Color.FromArgb(alpha, 8, 14, 30)))).ToArray();

    public override bool IsSeeThrough => true;
    public override double Bounce => 0.1;
    public override SceneBack Scene => base.Scene with { IsGlass = true };

    public override void DrawBehind(DrawingContext drawing, ShellPose pose)
    {
        if (pose.Glass is not { Behind: not null } glass)
        {
            // Yang di belakangnya belum diketahui, atau efek transparan dimatikan di Windows.
            DrawSolid(drawing, pose);
            return;
        }
        if (pose.Openness > 0) glass.Show(drawing, pose.Size, pose.Corners, pose.Pixel, pose.At);
        if (pose.Openness >= 1) return;
        // Garisnya selama mengecil terlalu tipis untuk terlihat seperti kaca, jadi kacanya muncul selama badannya membuka.
        drawing.PushOpacity(1 - pose.Openness);
        DrawSolid(drawing, pose);
        drawing.Pop();
    }

    private void DrawSolid(DrawingContext drawing, ShellPose pose)
    {
        var body = new Rect(pose.Size);
        // Bayangan tipis, supaya tepinya tetap terlihat di latar putih.
        for (var i = 0; i < Shadows.Length; i++)
        {
            var away = (i + 1) * pose.Pixel;
            DrawEdge(drawing, Shadows[i], pose.Pixel, Inside(body, -away, -away, -away, -away), Shrink(pose.Corners, -away));
        }

        var shape = Rounded(body, pose.Corners);
        drawing.DrawGeometry(Paint("Glass"), null, shape);
        if (pose.Openness >= 1) return;
        drawing.PushOpacity((1 - pose.Openness) * Between(0.42, 0.9, pose.Playing));
        drawing.DrawGeometry(Paint("Accent"), null, shape);
        drawing.Pop();
    }

    public override void DrawInFront(DrawingContext drawing, ShellPose pose)
    {
        var body = new Rect(pose.Size);
        var line = Sharp(1, pose);
        DrawEdge(drawing, Paint("Rim"), line, body, pose.Corners);
        if (pose.Glow <= 0) return;
        // Kilau yang menyapu dari kiri ke kanan selama cahayanya menyala.
        var at = Between(-60, pose.Size.Width, pose.Glow);
        var flash = (byte)(110 * 4 * pose.Glow * (1 - pose.Glow));
        if (flash > 0)
        {
            var shine = Blend(new Point(at, 0), new Point(at + 60, 24), (Clear, 0), (Color.FromArgb(flash, 255, 255, 255), 0.5), (Clear, 1));
            drawing.DrawGeometry(shine, null, Rounded(body, pose.Corners));
        }
        drawing.PushOpacity(0.45 * pose.Glow); // Yang di dekat kursor diterangi lebih kuat oleh GlassLight.
        DrawEdge(drawing, Paint("LitRim"), line, body, pose.Corners);
        drawing.Pop();
    }
}
