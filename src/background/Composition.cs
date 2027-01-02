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
    internal readonly GifPlayback Animation;
    internal readonly byte[] Bytes;
    internal double? IndividualOpacity;
    // Fractions of the free space keep left, right and center anchors stable
    // when the user resizes Discord. Scale is relative to "fit inside".
    internal double X = .5, Y = .5, Scale = 1;
    // Free resizing tracks both window dimensions. Zero means natural aspect.
    internal double WidthFraction, HeightFraction;
    internal enum Edge : byte { None, Left, Right }
    internal Edge Pinned;
    const double Snap = 7, DividerSnap = 10;

    internal Picture(byte[] bytes, int remainingGifPixels = BackgroundSession.MaxPixels)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
            throw new InvalidDataException("Each file must be 5 MB or smaller.");
        Bytes = bytes;
        if (bytes.Length >= 3 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F')
        {
            Animation = new GifPlayback(bytes, remainingGifPixels);
            Image = Animation.Image;
            return;
        }
        int w, h;
        using (var stream = new MemoryStream(bytes, false))
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);
            if (!(decoder is PngBitmapDecoder || decoder is JpegBitmapDecoder || decoder is BmpBitmapDecoder))
                throw new NotSupportedException();
            BitmapFrame frame = decoder.Frames[0];
            w = frame.PixelWidth;
            h = frame.PixelHeight;
            if (w <= 0 || h <= 0 || (long)w * h > 64000000)
                throw new InvalidDataException("This image exceeds 64 megapixels.");
        }
        try { Image = Decode(w, h, BitmapCreateOptions.None); }
        catch (ArgumentException)
        {
            // WPF can fail while reading color contexts from malformed EXIF
            // even when the image pixels are intact.
            Image = Decode(w, h, BitmapCreateOptions.IgnoreColorProfile);
        }
    }

    BitmapSource Decode(int w, int h, BitmapCreateOptions options)
    {
        using (var stream = new MemoryStream(Bytes, false))
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = stream;
            bitmap.CreateOptions = options;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            double factor = Math.Min(4096.0 / Math.Max(w, h), Math.Sqrt(8294400.0 / w / h));
            if (factor < 1)
            {
                if (w >= h) bitmap.DecodePixelWidth = Math.Max(1, (int)(w * factor));
                else bitmap.DecodePixelHeight = Math.Max(1, (int)(h * factor));
            }
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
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

    internal Rect Bounds(Size area, ClientLayout panels)
    {
        Size size = Fit(area);
        double w = WidthFraction > 0 ? area.Width * WidthFraction : size.Width * Scale;
        double h = HeightFraction > 0 ? area.Height * HeightFraction : size.Height * Scale;
        double x = (area.Width - w) * X, y = (area.Height - h) * Y;
        // Keep the opposite edge in window coordinates. Never write the live
        // width back to the draft, even if the divider moves past that edge.
        if (Pinned != Edge.None)
        {
            double divider = panels.ChatDivider(area.Width);
            if (Pinned == Edge.Left)
            {
                w = Math.Max(0, x + w - divider);
                x = divider;
            }
            else w = Math.Max(0, divider - x);
        }
        return new Rect(x, y, w, h);
    }

    static double Anchor(double offset, double space, double length, out double? guide)
    {
        guide = null;
        if (space <= .001) return .5;
        double middle = Math.Abs(offset - space / 2);
        if (middle <= Snap && middle < Math.Min(offset, space - offset))
        {
            guide = length / 2;
            return .5;
        }
        if (offset <= Snap) return 0;
        if (offset >= space - Snap) return 1;
        return offset / space;
    }

    internal void Move(Size area, ClientLayout panels, Rect start, Vector delta,
                       out double? vertical, out double? horizontal)
    {
        double space = area.Width - start.Width, left = start.X + delta.X;
        X = Anchor(left, space, area.Width, out vertical);
        Y = Anchor(start.Y + delta.Y, area.Height - start.Height, area.Height, out horizontal);
        double divider = panels.ChatDivider(area.Width);
        double toLeft = Math.Abs(left - divider), toRight = Math.Abs(left + start.Width - divider);
        double closest = Math.Min(toLeft, toRight);
        double other = Math.Min(Math.Abs(left - space / 2), Math.Min(Math.Abs(left), Math.Abs(left - space)));
        double target = toLeft <= toRight ? divider : divider - start.Width;
        Pinned = Edge.None;
        if (space > .001 && divider > 0 && target >= -.001 && target <= space + .001 &&
            closest <= DividerSnap && closest <= other + .001)
        {
            X = Math.Max(0, Math.Min(1, target / space));
            Pinned = toLeft <= toRight ? Edge.Left : Edge.Right;
            vertical = divider;
        }
        if (WidthFraction > 0 || Pinned != Edge.None)
        {
            WidthFraction = Math.Min(1, start.Width / area.Width);
            HeightFraction = Math.Min(1, start.Height / area.Height);
        }
    }

    internal void Resize(Size area, ClientLayout panels, Rect start, Vector delta, bool keepAspect,
                         out double? vertical, out double? horizontal)
    {
        double maxW = area.Width - start.X, maxH = area.Height - start.Y;
        double w = start.Width + delta.X, h = start.Height + delta.Y;
        if (keepAspect)
        {
            // Project onto the source diagonal, even after a previous stretch.
            Size fit = Fit(area);
            var diagonal = new Vector(fit.Width, fit.Height);
            double desired = (w * fit.Width + h * fit.Height) / diagonal.LengthSquared;
            double max = Math.Min(maxW / fit.Width, maxH / fit.Height);
            double min = Math.Min(.5, 58 / Math.Max(fit.Width, fit.Height));
            Scale = Math.Min(1, Math.Min(max, Math.Max(min, desired)));
            WidthFraction = HeightFraction = 0;
            w = fit.Width * Scale;
            h = fit.Height * Scale;
        }
        else
        {
            // A server rail can be less than 15 DIPs in a scaled-down preview.
            w = Math.Min(maxW, Math.Max(Math.Min(8, start.Width), w));
            h = Math.Min(maxH, Math.Max(Math.Min(8, start.Height), h));
            Scale = 1;
        }
        vertical = horizontal = null;
        double divider = panels.ChatDivider(area.Width);
        Pinned = Edge.None;
        if (divider > 0 && Math.Abs(start.X - divider) < .001)
            Pinned = Edge.Left;
        else if (!keepAspect && divider - start.X >= Math.Min(8, start.Width) &&
                 Math.Abs(start.X + w - divider) <= DividerSnap)
        {
            Pinned = Edge.Right;
            w = divider - start.X;
        }
        if (Pinned != Edge.None) vertical = divider;
        if (!keepAspect || Pinned != Edge.None)
        {
            WidthFraction = Math.Min(1, w / area.Width);
            HeightFraction = Math.Min(1, h / area.Height);
        }
        double spaceX = area.Width - w, spaceY = area.Height - h;
        X = spaceX < .001 ? .5 : Math.Min(1, Math.Max(0, start.X / spaceX));
        Y = spaceY < .001 ? .5 : Math.Min(1, Math.Max(0, start.Y / spaceY));
    }
}

internal sealed class Composition
{
    internal const int Limit = 10;
    internal bool Animated { get { return Pictures.Exists(p => p.Animation != null && p.Animation.Animated); } }
    internal const double DefaultOpacity = .30;
    const int SharedFormat = 0x01425043, LayerFormat = 0x02425043, StretchFormat = 0x03425043;
    const int PanelFormat = 0x04425043;
    internal bool FollowsPanels { get { return Pictures.Exists(p => p.Pinned != Picture.Edge.None); } }
    internal readonly List<Picture> Pictures = new List<Picture>();
    internal bool SkippedFiles;
    // Keep legacy CPB units. New slider anchors 5, 50 and 100 correspond
    // to 5, 30 and 60 on the original scale.
    internal double Opacity = DefaultOpacity;
    internal bool SyncOpacity { get; private set; }

    internal Composition()
    {
        SyncOpacity = true;
    }

    internal Picture DecodeLayer(byte[] bytes)
    {
        // A 5 MB encoded GIF can still need multiple full canvas buffers.
        int remaining = 2 * BackgroundSession.MaxPixels;
        foreach (var picture in Pictures)
            if (picture.Animation != null) remaining -= picture.Image.PixelWidth * picture.Image.PixelHeight;
        return new Picture(bytes, remaining);
    }

    internal static double SliderPercent(double stored)
    {
        double percent = stored < .30 ? 5 + (stored - .05) * 180 : stored * 100 / .60;
        return Math.Max(5, Math.Min(100, 5 * Math.Round(percent / 5, MidpointRounding.AwayFromZero)));
    }

    internal static double FromSlider(double percent)
    {
        return percent < 50 ? .05 + (percent - 5) / 180 : percent * .60 / 100;
    }

    static double NormalizeOpacity(double stored)
    {
        return FromSlider(SliderPercent(stored));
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
        return NormalizeOpacity(OpacityFor(picture)) / 2;
    }

    internal Composition Copy()
    {
        var result = new Composition { Opacity = Opacity, SyncOpacity = SyncOpacity };
        foreach (var picture in Pictures) result.Pictures.Add(picture.Copy());
        return result;
    }

    internal bool Advance(long now, ref long next, bool syncImage = true)
    {
        bool changed = false;
        foreach (var picture in Pictures)
            if (picture.Animation != null) changed |= picture.Animation.Advance(now, ref next, syncImage);
        return changed;
    }

    internal void Draw(DrawingContext dc, Size area, ClientLayout panels)
    {
        // Keep the original group opacity for synced layouts, including overlaps.
        if (SyncOpacity) dc.PushOpacity(EffectiveOpacity());
        foreach (var picture in Pictures)
        {
            if (!SyncOpacity) dc.PushOpacity(EffectiveOpacity(picture));
            Rect bounds = picture.Bounds(area, panels);
            if (bounds.Width > 0 && bounds.Height > 0) dc.DrawImage(picture.Image, bounds);
            if (!SyncOpacity) dc.Pop();
        }
        if (SyncOpacity) dc.Pop();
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
            bool panels = format == PanelFormat, stretch = panels || format == StretchFormat;
            if (format != SharedFormat && format != LayerFormat && !stretch)
                throw new InvalidDataException();
            int count = reader.ReadByte();
            if (count > Limit) throw new InvalidDataException();
            result.Opacity = NormalizeOpacity(Fraction(reader));
            if (format != SharedFormat) result.SyncOpacity = reader.ReadBoolean();
            for (int i = 0; i < count; ++i)
            {
                double x = Fraction(reader), y = Fraction(reader), scale = Fraction(reader);
                if (scale == 0) throw new InvalidDataException();
                double individual = format != SharedFormat ? Fraction(reader) : 0;
                double width = stretch ? Fraction(reader) : 0;
                double height = stretch ? Fraction(reader) : 0;
                if ((width == 0) != (height == 0)) throw new InvalidDataException();
                var pinned = panels ? (Picture.Edge)reader.ReadByte() : Picture.Edge.None;
                if (pinned > Picture.Edge.Right || (pinned != Picture.Edge.None && width == 0))
                    throw new InvalidDataException();
                int length = reader.ReadInt32();
                // Older layouts may contain larger or unsupported images.
                // Keep the remaining layers and leave the CPB untouched until Apply.
                if (length > Picture.MaxBytes && length <= 32 * 1024 * 1024 &&
                    length <= stream.Length - stream.Position)
                {
                    stream.Position += length;
                    result.SkippedFiles = true;
                    continue;
                }
                byte[] bytes = Picture.ReadBytes(stream, length);
                Picture picture;
                try { picture = result.DecodeLayer(bytes); }
                catch (InvalidDataException)
                {
                    result.SkippedFiles = true;
                    continue;
                }
                catch (FileFormatException)
                {
                    result.SkippedFiles = true;
                    continue;
                }
                catch (NotSupportedException)
                {
                    result.SkippedFiles = true;
                    continue;
                }
                picture.X = x;
                picture.Y = y;
                picture.Scale = scale;
                picture.WidthFraction = width;
                picture.HeightFraction = height;
                picture.Pinned = pinned;
                if (individual > 0) picture.IndividualOpacity = NormalizeOpacity(individual);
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
                // Use the oldest format that can represent this layout.
                bool panels = FollowsPanels;
                bool stretch = panels || Pictures.Exists(p => p.WidthFraction > 0);
                bool layers = stretch || !SyncOpacity || Pictures.Exists(p => p.IndividualOpacity.HasValue);
                writer.Write(panels ? PanelFormat : stretch ? StretchFormat : layers ? LayerFormat : SharedFormat);
                writer.Write((byte)Pictures.Count);
                writer.Write(Opacity);
                if (layers) writer.Write(SyncOpacity);
                foreach (var picture in Pictures)
                {
                    writer.Write(picture.X);
                    writer.Write(picture.Y);
                    writer.Write(picture.Scale);
                    if (layers) writer.Write(picture.IndividualOpacity ?? 0);
                    if (stretch)
                    {
                        writer.Write(picture.WidthFraction);
                        writer.Write(picture.HeightFraction);
                    }
                    if (panels) writer.Write((byte)picture.Pinned);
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
