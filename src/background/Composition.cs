using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class Picture
{
    const int MaxBytes = 32 * 1024 * 1024;
    internal readonly BitmapSource Image;
    internal readonly byte[] Bytes;
    // Fractions of the free space keep left, right and center anchors stable
    // when the user resizes Discord. Scale is relative to "fit inside".
    internal double X = .5, Y = .5, Scale = 1;

    internal Picture(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
            throw new InvalidDataException("Maksymalny rozmiar pliku to 32 MB.");
        using (var stream = new MemoryStream(bytes, false))
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);
            if (!(decoder is PngBitmapDecoder || decoder is JpegBitmapDecoder ||
                  decoder is BmpBitmapDecoder || decoder is GifBitmapDecoder))
                throw new InvalidDataException("Wybierz plik PNG, JPG, GIF lub BMP.");
            BitmapFrame frame = decoder.Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w <= 0 || h <= 0 || (long)w * h > 64000000)
                throw new InvalidDataException("Obraz przekracza 64 megapiksele.");
            var bitmap = new BitmapImage();
            stream.Position = 0;
            bitmap.BeginInit();
            bitmap.StreamSource = stream;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            double factor = Math.Min(4096.0 / Math.Max(w, h), Math.Sqrt(8294400.0 / w / h));
            if (factor < 1)
            {
                if (w >= h) bitmap.DecodePixelWidth = Math.Max(1, (int)(w * factor));
                else bitmap.DecodePixelHeight = Math.Max(1, (int)(h * factor));
            }
            bitmap.EndInit();
            bitmap.Freeze();
            Image = bitmap;
        }
        Bytes = bytes;
    }

    internal static Picture Read(Stream stream, long length)
    {
        if (length < 1 || length > MaxBytes || length > stream.Length - stream.Position)
            throw new InvalidDataException("Nieprawidłowy plik lub rozmiar powyżej 32 MB.");
        var data = new byte[(int)length];
        for (int p = 0, n; p < data.Length; p += n)
        {
            n = stream.Read(data, p, data.Length - p);
            if (n == 0) throw new EndOfStreamException();
        }
        return new Picture(data);
    }

    internal Picture Copy()
    {
        return (Picture)MemberwiseClone();
    }

    Size Fit(Size area)
    {
        double f = Math.Min(area.Width / Image.PixelWidth, area.Height / Image.PixelHeight);
        return new Size(Image.PixelWidth * f, Image.PixelHeight * f);
    }

    internal Rect Bounds(Size area)
    {
        Size size = Fit(area);
        double w = size.Width * Scale, h = size.Height * Scale;
        return new Rect((area.Width - w) * X, (area.Height - h) * Y, w, h);
    }

    // Only the center match draws a guide, and only for the current gesture.
    static double Anchor(double offset, double space, out bool guide)
    {
        guide = false;
        if (space <= .001) return .5;
        double middle = Math.Abs(offset - space / 2);
        if (middle <= 7 && middle < Math.Min(offset, space - offset))
        {
            guide = true;
            return .5;
        }
        if (offset <= 7) return 0;
        if (offset >= space - 7) return 1;
        return offset / space;
    }

    internal void Move(Size area, Rect start, Vector delta, out bool vertical, out bool horizontal)
    {
        X = Anchor(start.X + delta.X, area.Width - start.Width, out vertical);
        Y = Anchor(start.Y + delta.Y, area.Height - start.Height, out horizontal);
    }

    internal void Resize(Size area, Rect start, Vector delta)
    {
        Size fit = Fit(area);
        var diagonal = new Vector(fit.Width, fit.Height);
        double desired = ((start.Width + delta.X) * fit.Width +
                          (start.Height + delta.Y) * fit.Height) / diagonal.LengthSquared;
        double max = Math.Min((area.Width - start.X) / fit.Width, (area.Height - start.Y) / fit.Height);
        double min = Math.Min(.5, 58 / Math.Max(fit.Width, fit.Height));
        Scale = Math.Min(1, Math.Min(max, Math.Max(min, desired)));
        double spaceX = area.Width - fit.Width * Scale, spaceY = area.Height - fit.Height * Scale;
        X = spaceX < .001 ? .5 : Math.Min(1, Math.Max(0, start.X / spaceX));
        Y = spaceY < .001 ? .5 : Math.Min(1, Math.Max(0, start.Y / spaceY));
    }
}

internal sealed class Composition
{
    internal const int Limit = 10;
    const int Magic = 0x01425043; // CPB, format 1
    internal readonly List<Picture> Pictures = new List<Picture>();
    internal double Opacity = .38;

    internal Composition Copy()
    {
        var result = new Composition { Opacity = Opacity };
        foreach (var picture in Pictures) result.Pictures.Add(picture.Copy());
        return result;
    }

    internal void Add(string path)
    {
        if (Pictures.Count >= Limit) throw new InvalidOperationException("Możesz dodać do 10 obrazów.");
        using (var input = File.OpenRead(path))
        {
            Pictures.Add(Picture.Read(input, input.Length));
        }
    }

    internal void Draw(DrawingContext dc, Size area)
    {
        dc.PushOpacity(Opacity);
        foreach (var picture in Pictures) dc.DrawImage(picture.Image, picture.Bounds(area));
        dc.Pop();
    }

    static double Fraction(BinaryReader reader)
    {
        double value = reader.ReadDouble();
        if (!(value >= 0 && value <= 1)) throw new InvalidDataException();
        return value;
    }

    internal static Composition Load(string path)
    {
        var result = new Composition();
        if (!File.Exists(path)) return result;
        Phoenix.Regular(path);
        using (var stream = File.OpenRead(path))
        using (var reader = new BinaryReader(stream))
        {
            if (reader.ReadInt32() != Magic) throw new InvalidDataException();
            int count = reader.ReadByte();
            if (count > Limit) throw new InvalidDataException();
            result.Opacity = Fraction(reader);
            for (int i = 0; i < count; ++i)
            {
                double x = Fraction(reader), y = Fraction(reader), scale = Fraction(reader);
                if (scale == 0) throw new InvalidDataException();
                var picture = Picture.Read(stream, reader.ReadInt32());
                picture.X = x;
                picture.Y = y;
                picture.Scale = scale;
                result.Pictures.Add(picture);
            }
            if (stream.Position != stream.Length) throw new InvalidDataException();
        }
        return result;
    }

    internal void Save(string path)
    {
        if (Pictures.Count > Limit) throw new InvalidDataException();
        string dir = Path.GetDirectoryName(path);
        Directory.CreateDirectory(dir);
        Phoenix.Regular(dir);
        string tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Magic);
                writer.Write((byte)Pictures.Count);
                writer.Write(Opacity);
                foreach (var picture in Pictures)
                {
                    writer.Write(picture.X);
                    writer.Write(picture.Y);
                    writer.Write(picture.Scale);
                    writer.Write(picture.Bytes.Length);
                    writer.Write(picture.Bytes);
                }
                stream.Flush(true);
            }
            if (File.Exists(path))
            {
                Phoenix.Regular(path);
                File.Replace(tmp, path, null);
            }
            else File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
