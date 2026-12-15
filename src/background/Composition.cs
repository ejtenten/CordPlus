using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class Picture
{
    internal const int MaxBytes = 5 * 1024 * 1024;
    internal readonly BitmapSource Image;
    internal readonly byte[] Bytes;
    internal readonly GifPlayback Animation;
    internal double? IndividualOpacity;
    // Fractions of the free space keep left, right and center anchors stable
    // when the user resizes Discord. Scale is relative to "fit inside".
    internal double X = .5, Y = .5, Scale = 1;

    internal Picture(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
            throw new InvalidDataException("Each file must be 5 MB or smaller.");
        Bytes = bytes;
        if (GifImport.IsGif(bytes))
        {
            // WIC reads subsequent frames on demand from the original bytes.
            Animation = new GifPlayback(bytes);
            Image = Animation.Image;
            return;
        }
        using (var stream = new MemoryStream(bytes, false))
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);
            if (!(decoder is PngBitmapDecoder || decoder is JpegBitmapDecoder || decoder is BmpBitmapDecoder))
                throw new InvalidDataException("Choose a PNG, JPG, GIF or BMP file.");
            BitmapFrame frame = decoder.Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w <= 0 || h <= 0 || (long)w * h > 64000000)
                throw new InvalidDataException("This image exceeds 64 megapixels.");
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
    }

    internal static byte[] ReadBytes(Stream stream, long length)
    {
        if (length < 1 || length > MaxBytes || length > stream.Length - stream.Position)
            throw new InvalidDataException("Choose a valid image up to 5 MB.");
        var data = new byte[(int)length];
        for (int p = 0, n; p < data.Length; p += n)
        {
            n = stream.Read(data, p, data.Length - p);
            if (n == 0) throw new EndOfStreamException();
        }
        return data;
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
    internal const double DefaultOpacity = .30;
    const int SharedFormat = 0x01425043, LayerFormat = 0x02425043;
    internal readonly List<Picture> Pictures = new List<Picture>();
    internal bool SkippedLargeFiles;
    // Keep the displayed slider fraction in CPB, including older layouts.
    internal double Opacity = DefaultOpacity;
    internal bool SyncOpacity { get; private set; }

    internal Composition()
    {
        SyncOpacity = true;
    }

    internal double OpacityFor(Picture picture)
    {
        return SyncOpacity || picture == null ? Opacity : picture.IndividualOpacity ?? Opacity;
    }

    internal void SetSync(bool enabled, Picture selected)
    {
        if (enabled == SyncOpacity) return;
        if (enabled)
        {
            // Remember even the untouched layers before changing their shared fallback.
            foreach (var picture in Pictures)
                if (!picture.IndividualOpacity.HasValue) picture.IndividualOpacity = Opacity;
            Opacity = OpacityFor(selected);
        }
        SyncOpacity = enabled;
    }

    internal double EffectiveOpacity(Picture picture = null)
    {
        return Math.Max(.01, Math.Min(.5, OpacityFor(picture) / 2));
    }

    internal Composition Copy()
    {
        var result = new Composition { Opacity = Opacity, SyncOpacity = SyncOpacity };
        foreach (var picture in Pictures) result.Pictures.Add(picture.Copy());
        return result;
    }

    internal void Draw(DrawingContext dc, Size area)
    {
        // Keep the original group opacity for synced layouts, including overlaps.
        if (SyncOpacity) dc.PushOpacity(EffectiveOpacity());
        foreach (var picture in Pictures)
        {
            if (!SyncOpacity) dc.PushOpacity(EffectiveOpacity(picture));
            dc.DrawImage(picture.Image, picture.Bounds(area));
            if (!SyncOpacity) dc.Pop();
        }
        if (SyncOpacity) dc.Pop();
    }

    internal bool Advance(long now, ref int wait)
    {
        bool changed = false;
        foreach (var picture in Pictures)
            if (picture.Animation != null) changed |= picture.Animation.Advance(now, ref wait);
        return changed;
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
            int format = reader.ReadInt32();
            if (format != SharedFormat && format != LayerFormat) throw new InvalidDataException();
            int count = reader.ReadByte();
            if (count > Limit) throw new InvalidDataException();
            result.Opacity = Math.Max(.01, Fraction(reader));
            if (format == LayerFormat) result.SyncOpacity = reader.ReadBoolean();
            for (int i = 0; i < count; ++i)
            {
                double x = Fraction(reader), y = Fraction(reader), scale = Fraction(reader);
                if (scale == 0) throw new InvalidDataException();
                double individual = format == LayerFormat ? Fraction(reader) : 0;
                int length = reader.ReadInt32();
                // Earlier files could contain larger entries. Keep the
                // other pictures usable and leave the original CPB untouched.
                if (length > Picture.MaxBytes && length <= 32 * 1024 * 1024 &&
                    length <= stream.Length - stream.Position)
                {
                    stream.Position += length;
                    result.SkippedLargeFiles = true;
                    continue;
                }
                var picture = new Picture(Picture.ReadBytes(stream, length));
                picture.X = x;
                picture.Y = y;
                picture.Scale = scale;
                if (individual > 0) picture.IndividualOpacity = Math.Max(.01, individual);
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
                // Continue writing CPB1 until the layout needs individual opacity.
                bool layers = !SyncOpacity || Pictures.Exists(p => p.IndividualOpacity.HasValue);
                writer.Write(layers ? LayerFormat : SharedFormat);
                writer.Write((byte)Pictures.Count);
                writer.Write(Opacity);
                if (layers) writer.Write(SyncOpacity);
                foreach (var picture in Pictures)
                {
                    writer.Write(picture.X);
                    writer.Write(picture.Y);
                    writer.Write(picture.Scale);
                    if (layers) writer.Write(picture.IndividualOpacity ?? 0);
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
