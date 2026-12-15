using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// WIC exposes individual GIF rectangles, not a sequence of complete pictures.
// Keep a single canvas per GIF, shared by the draft, thumbnails and wallpaper
// on the same STA. Never allocate a full-size bitmap for every frame.
internal sealed class GifPlayback
{
    readonly GifBitmapDecoder decoder;
    readonly int width, height, sourceWidth, sourceHeight;
    readonly int[] canvas;
    int[] pixels, previous;
    int index, disposal, delay;
    long next = -1;
    Int32Rect last;
    bool stopped;
    internal bool Playing { get { return !stopped; } }
    internal readonly WriteableBitmap Image;

    internal GifPlayback(byte[] bytes)
    {
        sourceWidth = BitConverter.ToUInt16(bytes, 6);
        sourceHeight = BitConverter.ToUInt16(bytes, 8);
        if (sourceWidth == 0 || sourceHeight == 0 || (long)sourceWidth * sourceHeight > 64000000)
            throw new InvalidDataException("Invalid GIF size. The maximum is 64 megapixels.");
        decoder = new GifBitmapDecoder(new MemoryStream(bytes, false),
            BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        stopped = decoder.Frames.Count == 1;
        double scale = Math.Min(1, Math.Min(4096.0 / Math.Max(sourceWidth, sourceHeight),
            Math.Sqrt((stopped ? 8294400.0 : 2073600.0) / sourceWidth / sourceHeight)));
        width = Math.Max(1, (int)Math.Round(sourceWidth * scale));
        height = Math.Max(1, (int)Math.Round(sourceHeight * scale));
        canvas = new int[width * height];
        Image = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
        Draw(0);
        Present();
    }

    static int Read(BitmapMetadata metadata, string path)
    {
        return metadata == null ? 0 : Convert.ToInt32(metadata.GetQuery(path));
    }

    void DisposeFrame()
    {
        if (disposal == 3) Array.Copy(previous, canvas, canvas.Length);
        else if (disposal == 2)
            for (int y = last.Y; y < last.Y + last.Height; y++)
                Array.Clear(canvas, y * width + last.X, last.Width);
    }

    void Draw(int frameIndex)
    {
        BitmapFrame frame = decoder.Frames[frameIndex];
        var metadata = frame.Metadata as BitmapMetadata;
        int left = Read(metadata, "/imgdesc/Left"), top = Read(metadata, "/imgdesc/Top");
        int w = frame.PixelWidth, h = frame.PixelHeight;
        if (left + w > sourceWidth || top + h > sourceHeight)
            throw new InvalidDataException("A GIF frame extends beyond the image.");
        int centiseconds = Read(metadata, "/grctlext/Delay");
        delay = centiseconds == 0 ? 100 : Math.Max(20, centiseconds * 10);
        disposal = Read(metadata, "/grctlext/Disposal");
        if (disposal == 3)
        {
            if (previous == null) previous = new int[canvas.Length];
            Array.Copy(canvas, previous, canvas.Length);
        }
        // Map both edges to the same grid, including when a large GIF was
        // downsampled. Each GIF pixel is either opaque or fully transparent.
        int x0 = (int)Math.Round((double)left * width / sourceWidth);
        int y0 = (int)Math.Round((double)top * height / sourceHeight);
        int x1 = (int)Math.Round((double)(left + w) * width / sourceWidth);
        int y1 = (int)Math.Round((double)(top + h) * height / sourceHeight);
        last = new Int32Rect(x0, y0, x1 - x0, y1 - y0);
        if (last.Width == 0 || last.Height == 0) return;
        var source = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
        // Decode in bounded strips so even a large compressed GIF cannot
        // force one source-sized buffer per frame.
        int rows = Math.Min(h, Math.Max(1, 262144 / w));
        if (pixels == null || pixels.Length < w * rows) pixels = new int[w * rows];
        int start = -rows;
        for (int y = 0; y < last.Height; ++y)
        {
            int sy = h == last.Height ? y : (int)((long)y * h / last.Height);
            if (sy >= start + rows)
            {
                start = sy;
                source.CopyPixels(new Int32Rect(0, start, w, Math.Min(rows, h - start)), pixels, w * 4, 0);
            }
            int dest = (y0 + y) * width + x0, row = (sy - start) * w;
            for (int x = 0; x < last.Width; ++x)
            {
                int sx = w == last.Width ? x : (int)((long)x * w / last.Width);
                int color = pixels[row + sx];
                if (color != 0) canvas[dest + x] = color;
            }
        }
    }

    void Present()
    {
        Image.WritePixels(new Int32Rect(0, 0, width, height), canvas, width * 4, 0);
    }

    internal bool Advance(long now, ref int wait)
    {
        if (stopped) return false;
        if (next < 0) next = now + delay;
        bool changed = false;
        try
        {
            // Use absolute deadlines. After a long pause (e.g. minimized)
            // don't spend unbounded time decoding missed frames.
            for (int i = 0; i < 4 && now >= next; i++)
            {
                index = (index + 1) % decoder.Frames.Count;
                if (index == 0) Array.Clear(canvas, 0, canvas.Length);
                else DisposeFrame();
                Draw(index);
                changed = true;
                next += delay;
            }
            if (changed) Present();
            if (now >= next) next = now + delay;
            wait = Math.Min(wait, (int)(next - now));
            return changed;
        }
        catch (Exception ex)
        {
            // A corrupt late frame must not stop other animations or the editor.
            System.Diagnostics.Trace.WriteLine(ex.Message);
            stopped = true;
            return false;
        }
    }
}
