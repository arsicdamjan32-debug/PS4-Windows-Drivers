// Rebuild the installer and shell art from one geometric mark, using the
// framework compiler and the Windows drawing libraries already used by the panel.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

internal static class Art {
    static Color Ink(int rgb) { return Color.FromArgb(unchecked((int)0xff000000) | rgb); }

    static void Mark(Graphics g, float x, float y, float size) {
        var saved = g.Save();
        g.TranslateTransform(x, y);
        g.ScaleTransform(size / 100, size / 100);
        using (var red = new LinearGradientBrush(new Point(35, 16), new Point(62, 90),
                                                 Ink(0xff5265), Ink(0xde0034))) {
            g.FillPolygon(red, new[] { new Point(33, 17), new Point(56, 17), new Point(42, 63),
                                       new Point(86, 63), new Point(73, 83), new Point(13, 83) });
            g.FillPolygon(red, new[] { new Point(54, 55), new Point(70, 31), new Point(86, 31),
                                       new Point(70, 55) });
        }
        g.Restore(saved);
    }

    static Bitmap Tile(int pixels) {
        var tile = new Bitmap(pixels, pixels);
        using (var g = Graphics.FromImage(tile))
        using (var outline = new GraphicsPath())
        using (var dark = new LinearGradientBrush(new Rectangle(0, 0, 100, 100),
                                                  Ink(0x29292e), Ink(0x08080b), 54f))
        using (var border = new Pen(Ink(0x46464d), 1.5f)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(pixels / 100f, pixels / 100f);
            outline.AddArc(1, 1, 34, 34, 180, 90);
            outline.AddArc(65, 1, 34, 34, 270, 90);
            outline.AddArc(65, 65, 34, 34, 0, 90);
            outline.AddArc(1, 65, 34, 34, 90, 90);
            outline.CloseFigure();
            g.FillPath(dark, outline);
            g.DrawPath(border, outline);
            Mark(g, 0, 0, 100);
        }
        return tile;
    }

    static void Hero(string path) {
        using (var bitmap = new Bitmap(492, 942))
        using (var g = Graphics.FromImage(bitmap))
        using (var background = new LinearGradientBrush(new Rectangle(0, 0, 164, 314),
                                                        Ink(0x1d1d24), Ink(0x09090c), 82f)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(3, 3);
            g.FillRectangle(background, 0, 0, 164, 314);
            // Long traces curve into the diagonal slashes on the dashboard.
            for (int i = 0; i < 35; i++) {
                using (var line = new Pen(Color.FromArgb(20 + i * 6, 255, 35, 63), i % 8 == 0 ? 2.4f : .45f)) {
                    g.DrawBezier(line, -30, 217 + i * 4, 48, 237 + i * 2,
                                 118 + i * 3, 208 + i * 4, 187, 88 + i * 7);
                }
            }
            for (int i = 0; i < 3; i++) {
                int x = i * 31;
                using (var band = new LinearGradientBrush(new Point(27, 352), new Point(176, 182),
                                                          Ink(0x73071b), Ink(0xff3457)))
                    g.FillPolygon(band, new[] { new Point(x, 330), new Point(x + 25, 330),
                                                new Point(x + 113, 199), new Point(x + 88, 199) });
            }
            for (int i = 0; i < 16; i++)
                using (var edge = new Pen(Color.FromArgb(48 - i * 3, 255, 74, 91), i % 6 == 0 ? 2 : .45f))
                    g.DrawLine(edge, -10, i * 5 + 17, 125 + i * 4, -12);
            Mark(g, 33, 43, 98);
            using (var font = new Font("Arial", 17, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var secondary = new Font("Arial", 9, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var light = new SolidBrush(Ink(0xbebec6)))
            using (var center = new StringFormat { Alignment = StringAlignment.Center }) {
                g.DrawString("LIVERPOOL", font, Brushes.White, 82, 141, center);
                g.DrawString("G R A P H I C S", secondary, light, 82, 165, center);
            }
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    // Keep an alpha DIB and a DWORD-aligned AND mask for small shell icons.
    // The Explorer preview at 256px uses a compressed PNG frame.
    static byte[] Frame(int n) {
        using (var image = Tile(n))
        using (var data = new MemoryStream())
        using (var w = new BinaryWriter(data)) {
            if (n == 256) image.Save(data, ImageFormat.Png);
            else {
                w.Write(40); w.Write(n); w.Write(n * 2); w.Write((ushort)1); w.Write((ushort)32);
                w.Write(new byte[24]);
                var mask = new byte[((n + 31) / 32) * 4 * n];
                for (int row = 0; row < n; row++) {
                    for (int x = 0; x < n; x++) {
                        Color c = image.GetPixel(x, n - 1 - row);
                        w.Write(c.ToArgb());
                        if (c.A == 0) mask[row * (mask.Length / n) + x / 8] |= (byte)(128 >> (x % 8));
                    }
                }
                w.Write(mask);
            }
            return data.ToArray();
        }
    }

    static void Main(string[] args) {
        string dir = Directory.CreateDirectory(args[0]).FullName;
        Hero(Path.Combine(dir, "hero.png"));
        using (var tile = Tile(165)) tile.Save(Path.Combine(dir, "small.png"), ImageFormat.Png);
        int[] sizes = {16, 20, 24, 32, 40, 48, 64, 256};
        var frames = Array.ConvertAll(sizes, Frame);
        using (var w = new BinaryWriter(File.Create(Path.Combine(dir, "app.ico")))) {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++) {
                byte n = (byte)(sizes[i] % 256);
                w.Write(n); w.Write(n); w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)32);
                w.Write(frames[i].Length); w.Write(offset);
                offset += frames[i].Length;
            }
            foreach (byte[] frame in frames) w.Write(frame);
        }
    }
}
