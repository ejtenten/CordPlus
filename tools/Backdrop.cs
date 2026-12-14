using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

class Backdrop
{
    const int W = 1376, H = 896;
    static double[,] grid = new double[256, 256];
    static double Noise(double x, double y)
    {
        x += 512;
        y += 512;
        int i = (int)x, j = (int)y;
        x -= i;
        y -= j;
        x = x * x * (3 - 2 * x);
        y = y * y * (3 - 2 * y);
        int a = i & 255, b = (i + 1) & 255, c = j & 255, d = (j + 1) & 255;
        return (grid[a, c] * (1 - x) + grid[b, c] * x) * (1 - y) +
               (grid[a, d] * (1 - x) + grid[b, d] * x) * y;
    }
    static double Sq(double x)
    {
        return x * x;
    }
    static double Glow(double x, double y)
    {
        return Math.Exp(-x * x - y * y);
    }
    static double Flame(double x, double y)
    {
        var a = Noise(6 * x, 2.8 * y);
        var b = Noise(11 * x + 4 * a, 5 * y + 12);
        var c = Noise(36 * x + 2 * b + 2 * a, 8 * y + 5);
        var f = 0.28 * a + 0.135 * b + 0.045 * c;
        double h = y + .048 * a + .035 * b;
        double u = x + .3 * y + .09 * a + .028 * b;
        return (0.65 + f) * Glow((u - .52) / .64, (y + .08) / .19) +
               (.82 + .55 * b) * Glow((u - .62) / .28, (h + .05) / .12) +
               (.92 + .4 * a) * Glow((u - .90) / .084, (h - .105) / .053) +
               (.50 + .3 * c) * Glow((u - .903) / .038, (h - .113) / .02) +
               (.79 + .6 * c) * Glow((u - .861) / .065, (h - .154) / .094) +
               (.61 + .45 * b) * Glow((x + .05 * b - .19) / .07, (h - .07) / .106) +
               (.63 + .3 * c) * Glow((x - .3 * y + .06 * a + .03 * b - .18) / .047, (h - .14) / .07);
    }
    static byte Byte(double x)
    {
        return (byte)Math.Max(0, Math.Min(255, x));
    }
    static void Main()
    {
        var random = new Random(3425);
        for (int i = 0; i < 256; i++)
            for (int j = 0; j < 256; j++)
                grid[i, j] = random.NextDouble() * 2 - 1;
        var pixels = new byte[W * H * 3];
        Parallel.For(0,
            H,
            j =>
            {
                var n = new Random(1042 + j);
                for (int i = 0; i < W; i++)
                {
                    double x = (i + .5) / W, y = (j + .5) / H;
                    double u = x - .5, v = y - .48;
                    double a = Noise(4 * x - 1, 4 * y), b = Noise(9 * x + 2 * a, 6 * y + 8);
                    double smoke = .5 * a + .28 * b + .14 * Noise(24 * x + 2 * b, 12 * y);
                    double t = Flame(x, y) + .87 * Flame(1.09 - x + .2 * (1 - y), 1 - y + .04);
                    double baseGlow = .18 * Glow(u / .76, v / .56) + .24 * Glow(u / .52, (y - .16) / .27) +
                                      .23 * Glow((x - .32) / .5, (y - .99) / .26) + .058 * smoke;
                    double halo = Glow(u / .134, (y - .32) / .193);
                    double light = Math.Max(0, t);
                    double grain = (n.NextDouble() + n.NextDouble() - 1) * 4.5;
                    double r = 22 + baseGlow * 145 + halo * 50 + 233 * (1 - Math.Exp(-light * 1.4)) + grain;
                    double g = 5 + baseGlow * 23 + halo * 3 + 12 * light + 56 * Math.Pow(light, 1.8) + grain;
                    double bl = 12 + baseGlow * 21 + halo * 1 + 6 * light + 9 * Sq(light) + grain;
                    var pos = (j * W + i) * 3;
                    pixels[pos] = Byte(bl);
                    pixels[pos + 1] = Byte(g);
                    pixels[pos + 2] = Byte(r);
                }
            });
        using (var bmp = new Bitmap(W, H, PixelFormat.Format24bppRgb))
        {
            var buf = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, bmp.PixelFormat);
            Marshal.Copy(pixels, 0, buf.Scan0, pixels.Length);
            bmp.UnlockBits(buf);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                for (int i = 0; i < 69; i++)
                {
                    var x = (float)random.NextDouble() * W;
                    var y = (float)random.NextDouble() * H;
                    if (Math.Abs(x / W - .5) < .225 && y / H > .12 && y / H < .95)
                        continue;
                    float size = (float)random.NextDouble() * 2.2f + .6f;
                    var alpha = (int)(random.NextDouble() * 98) + 28;
                    for (int k = 7; k > 0; k--)
                        using (var brush = new SolidBrush(
                                   Color.FromArgb(k == 1 ? alpha : alpha / (4 * k), 255, 136, 68)))
                        {
                            float r = size * k;
                            g.FillEllipse(brush, x - r, y - r, 2 * r, 2 * r);
                        }
                }
            }
            var quality = new EncoderParameters(1);
            quality.Param[0] = new EncoderParameter(Encoder.Quality, 96L);
            bmp.Save("assets/Phoenix.jpg",
                Array.Find(ImageCodecInfo.GetImageEncoders(), c => c.MimeType == "image/jpeg"),
                quality);
        }
    }
}
