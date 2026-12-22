// Lethe icon: a night river in a squircle. Three waves fade as they flow down (what Lethe forgets);
// one bright dot floats above them (the memory it keeps). In the tray the dot shows the drive's status.
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class Art {
  static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
  public static readonly Color Memory = Color.White;

  public static void Draw(Graphics g, float s, Color dot) {
    g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    var r = new RectangleF(s * 0.04f, s * 0.04f, s * 0.92f, s * 0.92f);
    using (var p = Round(r, s * 0.23f)) {
      using (var b = new LinearGradientBrush(r, C(0x2B3D66), C(0x0A1024), 90f)) g.FillPath(b, p);
      if (s >= 32) using (var pen = new Pen(Color.FromArgb(46, 255, 255, 255), s / 128f)) g.DrawPath(pen, p);   // light on the material's edge
    }
    float x0 = s * 0.24f, x1 = s * 0.76f, amp = s * 0.035f, w = s * 0.062f;
    int[] alpha = { 240, 135, 55 }; float[] ys = { 0.56f, 0.68f, 0.80f };
    for (int i = 0; i < 3; i++)
      using (var pen = new Pen(Color.FromArgb(alpha[i], 0x8E, 0xE3, 0xFF), w) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
        var pts = new PointF[9];
        for (int k = 0; k < 9; k++) { float t = k / 8f; pts[k] = new PointF(x0 + (x1 - x0) * t, s * ys[i] + (float)System.Math.Sin(t * System.Math.PI * 2) * amp); }
        g.DrawCurve(pen, pts, 0.5f);
      }
    float d = s * 0.18f, cx = s * 0.5f, cy = s * 0.29f;
    for (int i = 3; i >= 1; i--) {
      float gr = d * (1 + i * 0.32f);
      using (var b = new SolidBrush(Color.FromArgb(26, dot))) g.FillEllipse(b, cx - gr / 2, cy - gr / 2, gr, gr);
    }
    using (var b = new SolidBrush(dot)) g.FillEllipse(b, cx - d / 2, cy - d / 2, d, d);
  }

  public static Bitmap Render(int size, Color dot) {
    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.Transparent); Draw(g, size, dot); }
    return bmp;
  }

  // --make-icon <dir>: writes lethe.ico (PNG frames 16-256) and icon.png (512) for the build and the README.
  public static void WriteAssets(string dir) {
    Directory.CreateDirectory(dir);
    int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
    var pngs = new List<byte[]>();
    foreach (var z in sizes) using (var bmp = Render(z, Memory)) using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); pngs.Add(ms.ToArray()); }
    using (var fs = File.Create(Path.Combine(dir, "lethe.ico"))) using (var w = new BinaryWriter(fs)) {
      w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
      int off = 6 + 16 * sizes.Length;
      for (int i = 0; i < sizes.Length; i++) {
        byte z = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
        w.Write(z); w.Write(z); w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
        w.Write(pngs[i].Length); w.Write(off); off += pngs[i].Length;
      }
      foreach (var p in pngs) w.Write(p);
    }
    using (var big = Render(512, Memory)) big.Save(Path.Combine(dir, "icon.png"), ImageFormat.Png);
  }

  public static GraphicsPath Round(RectangleF r, float rad) {
    var p = new GraphicsPath(); float d = System.Math.Min(rad * 2, System.Math.Min(r.Width, r.Height));
    if (d <= 0) { p.AddRectangle(r); return p; }
    p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
    p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
  }
}
