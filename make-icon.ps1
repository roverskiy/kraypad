# Рисует src\app.ico: стеклянная плитка с тачпадом и светящимся краем. Нужен только при смене значка.
param([string]$Out = "$PSScriptRoot\src\app.ico", [string]$Preview = '')
Add-Type -AssemblyName PresentationCore, WindowsBase
$code = @'
using System; using System.IO; using System.Collections.Generic; using System.Windows; using System.Windows.Media; using System.Windows.Media.Imaging;
public static class IconArt {
  static Color C(uint v) { return Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v); }
  static Brush L(Point a, Point b, params object[] s) { var g = new LinearGradientBrush { StartPoint = a, EndPoint = b }; for (int i = 0; i < s.Length; i += 2) g.GradientStops.Add(new GradientStop(C((uint)s[i + 1]), Convert.ToDouble(s[i]))); return g; }
  static Brush R(Point c, double r, params object[] s) { var g = new RadialGradientBrush { Center = c, GradientOrigin = c, RadiusX = r, RadiusY = r }; for (int i = 0; i < s.Length; i += 2) g.GradientStops.Add(new GradientStop(C((uint)s[i + 1]), Convert.ToDouble(s[i]))); return g; }
  public static BitmapSource Draw(int px) {
    var v = new DrawingVisual();
    using (DrawingContext g = v.RenderOpen()) {
      g.PushTransform(new ScaleTransform(px / 64.0, px / 64.0));
      bool small = px <= 24;
      double m = small ? 1 : 3, s = 64 - 2 * m, rad = small ? 15 : 14.5;
      var tile = new Rect(m, m, s, s);
      g.DrawRoundedRectangle(L(new Point(0.1, 0), new Point(0.85, 1), 0.0, 0xFF62D6FFu, 0.45, 0xFF1C8CF0u, 1.0, 0xFF0B3FA8u), null, tile, rad, rad);
      g.PushClip(new RectangleGeometry(tile, rad, rad));
      g.DrawEllipse(R(new Point(0.5, 0.5), 0.5, 0.0, 0x8CB9F3FFu, 1.0, 0x00B9F3FFu), null, new Point(14, 6), 34, 26);
      g.Pop();
      if (small) {
        // Мелкий размер: без тонких кромок, иначе всё сливается.
        g.DrawRoundedRectangle(new SolidColorBrush(C(0x59FFFFFF)), null, new Rect(8, 13, 48, 38), 8, 8);
        g.DrawRoundedRectangle(Brushes.White, null, new Rect(44, 13, 12, 38), 6, 6);
      } else {
        var pad = new Rect(9, 14.5, 46, 35);
        g.DrawRoundedRectangle(new SolidColorBrush(C(0x33041C5A)), null, new Rect(9, 17, 46, 35), 8.5, 8.5);
        g.DrawRoundedRectangle(L(new Point(0, 0), new Point(0.7, 1), 0.0, 0x80FFFFFFu, 1.0, 0x33FFFFFFu), new Pen(L(new Point(0, 0), new Point(1, 1), 0.0, 0xE6FFFFFFu, 0.5, 0x33FFFFFFu, 1.0, 0x8CFFFFFFu), 1), pad, 8.5, 8.5);
        // Светящийся край
        g.PushClip(new RectangleGeometry(pad, 8.5, 8.5));
        g.DrawEllipse(R(new Point(0.5, 0.5), 0.5, 0.0, 0xD9FFFFFFu, 0.45, 0x66E8F7FFu, 1.0, 0x00E8F7FFu), null, new Point(50, 32), 21, 30);
        g.Pop();
        g.DrawRoundedRectangle(L(new Point(0, 0), new Point(0, 1), 0.0, 0xFFFFFFFFu, 1.0, 0xFFE3F3FFu), null, new Rect(44.8, 18.3, 6.4, 27.4), 3.2, 3.2);
        // Блик по кромке плитки
        var rim = new Rect(m + 0.4, m + 0.4, s - 0.8, s - 0.8);
        g.DrawRoundedRectangle(null, new Pen(L(new Point(0, 0), new Point(1, 1), 0.0, 0xD9FFFFFFu, 0.35, 0x1AFFFFFFu, 0.7, 0x0DFFFFFFu, 1.0, 0x66FFFFFFu), 0.8), rim, rad - 0.4, rad - 0.4);
      }
    }
    var b = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32); b.Render(v); return b;
  }
  public static byte[] Png(BitmapSource b) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); var m = new MemoryStream(); e.Save(m); return m.ToArray(); }
  public static void Ico(string path, int[] sizes) {
    var img = new List<byte[]>(); foreach (int s in sizes) img.Add(Png(Draw(s)));
    using (var w = new BinaryWriter(File.Create(path))) { w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length); int off = 6 + 16 * sizes.Length;
      for (int i = 0; i < sizes.Length; i++) { w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)32); w.Write(img[i].Length); w.Write(off); off += img[i].Length; }
      foreach (byte[] b in img) w.Write(b); } }
  public static void Sheet(string path, int[] sizes) {
    var v = new DrawingVisual(); using (var g = v.RenderOpen()) { for (int k = 0; k < 2; k++) { g.DrawRectangle(new SolidColorBrush(k == 0 ? C(0xFF1C1C1C) : C(0xFFEFF3F9)), null, new Rect(0, k * 280, 760, 280)); double x = 12; foreach (int s in sizes) { g.DrawImage(Draw(s), new Rect(x, k * 280 + 12, s, s)); x += s + 14; } g.DrawImage(Draw(20), new Rect(x - 270 + 0, k * 280 + 0, 0, 0)); } }
    var b = new RenderTargetBitmap(760, 560, 96, 96, PixelFormats.Pbgra32); b.Render(v); File.WriteAllBytes(path, Png(b)); }
}
'@
Add-Type -TypeDefinition $code -ReferencedAssemblies PresentationCore, WindowsBase, System.Xaml
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
[IconArt]::Ico($Out, $sizes)
if ($Preview) { [IconArt]::Sheet($Preview, $sizes) }
