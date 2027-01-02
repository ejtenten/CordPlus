using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// The saved layout and its editable copy share this clock and bitmap on the
// background STA. WIC supplies local rectangles, not composited GIF frames.
internal sealed class GifPlayback
{
    // Round up because the dispatcher uses whole milliseconds.
    internal const int MinInterval = (1000 + 60 - 1) / 60;
    internal const int MaxFrames = 4096;
    readonly GifBitmapDecoder decoder;
    internal readonly WriteableBitmap Image;
    readonly int[] canvas;
    int[] patch, previous;
    // Cache native palette indices instead of expanded 32-bit images.
    // Saved and draft layouts run on the same STA and share playback objects.
    internal const int CacheLimit = 128 * 1024 * 1024;
    [ThreadStatic] static List<WeakReference> owners;
    internal int CachedBytes { get; private set; }
    internal int Decodes { get; private set; }
    sealed class Tile
    {
        internal int X, Y, Width, Height, Delay, Mode;
        internal byte[] Indices;
        internal int[] Palette;
    }
    readonly Tile[] cache;
    byte[] scratch;

    bool Reserve(int bytes)
    {
        int left = CacheLimit;
        for (int i = owners.Count - 1; i >= 0; --i)
        {
            var owner = owners[i].Target as GifPlayback;
            if (owner == null) owners.RemoveAt(i);
            else left -= owner.CachedBytes;
        }
        if (bytes > left) return false;
        CachedBytes += bytes;
        return true;
    }

    internal int Index { get { return index; } }

    internal void CopyTo(IntPtr dest, int pitch)
    {
        int width = Image.PixelWidth;
        if (pitch == width) Marshal.Copy(canvas, 0, dest, canvas.Length);
        else for (int y = 0; y < Image.PixelHeight; ++y)
            Marshal.Copy(canvas, y * width, IntPtr.Add(dest, y * pitch * 4), width);
    }

    Int32Rect last;
    int index, disposal, delay;
    long due = -1;
    internal bool Animated { get { return decoder.Frames.Count > 1 && due != long.MaxValue; } }

    internal GifPlayback(byte[] bytes, int remainingPixels)
    {
        if (bytes.Length < 13) throw new NotSupportedException();
        int width = BitConverter.ToUInt16(bytes, 6), height = BitConverter.ToUInt16(bytes, 8);
        if (width == 0 || height == 0 || width > 8192 || height > 8192 ||
            (long)width * height > BackgroundSession.MaxPixels)
            throw new InvalidDataException("GIFs can be up to 8,294,400 pixels and 8,192 pixels per side.");

        if (width * height > remainingPixels)
            throw new InvalidDataException("GIFs can total up to 16,588,800 pixels. Remove a GIF or use a smaller one.");
        CheckFrames(bytes, width, height);

        // Delay conversion and allocate cache entries only as needed.
        decoder = new GifBitmapDecoder(new MemoryStream(bytes, false),
            BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        Image = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
        canvas = new int[width * height];
        cache = new Tile[decoder.Frames.Count];
        if (owners == null) owners = new List<WeakReference>();
        if (cache.Length > 1) owners.Add(new WeakReference(this));
        Draw(0);
    }

    // A small compressed file can contain thousands of tiny frames or a
    // rectangle far larger than the logical screen. Check before WIC allocates
    // frame objects. Skip extension and image sub-blocks by length.
    static void CheckFrames(byte[] data, int width, int height)
    {
        int pos = 13 + PaletteBytes(data[10]), count = 0;
        while (pos < data.Length)
        {
            int kind = data[pos++];
            if (kind == 0x3b && count > 0) return;
            if (kind == 0x21) ++pos;
            else if (kind == 0x2c && pos + 9 < data.Length)
            {
                if (++count > MaxFrames)
                    throw new InvalidDataException("GIFs can contain up to 4,096 frames.");
                int w = BitConverter.ToUInt16(data, pos + 4), h = BitConverter.ToUInt16(data, pos + 6);
                if (w == 0 || h == 0 || BitConverter.ToUInt16(data, pos) + w > width ||
                    BitConverter.ToUInt16(data, pos + 2) + h > height) break;
                pos += 10 + PaletteBytes(data[pos + 8]); // descriptor, palette, LZW code size
            }
            else break;
            while (pos < data.Length && data[pos] != 0) pos += data[pos] + 1;
            ++pos;
        }
        throw new InvalidDataException("Incomplete or invalid GIF.");
    }

    static int PaletteBytes(byte flags)
    {
        return (flags & 128) == 0 ? 0 : 6 << (flags & 7);
    }

    static int Read(BitmapMetadata metadata, string key)
    {
        return Convert.ToInt32(metadata.GetQuery(key));
    }

    Tile Decode(int frameIndex)
    {
        var frame = decoder.Frames[frameIndex];
        var metadata = (BitmapMetadata)frame.Metadata;
        var tile = new Tile {
            X = Read(metadata, "/imgdesc/Left"), Y = Read(metadata, "/imgdesc/Top"),
            Width = frame.PixelWidth, Height = frame.PixelHeight,
            Delay = Read(metadata, "/grctlext/Delay"), Mode = Read(metadata, "/grctlext/Disposal")
        };
        if (tile.X + tile.Width > Image.PixelWidth || tile.Y + tile.Height > Image.PixelHeight)
            throw new InvalidDataException("GIF frame exceeds its canvas.");
        ++Decodes;
        int count = tile.Width * tile.Height;
        if (frame.Format == PixelFormats.Indexed8 && frame.Palette != null)
        {
            var colors = frame.Palette.Colors;
            tile.Palette = new int[256];
            for (int i = 0; i < colors.Count; ++i)
            {
                var c = colors[i];
                tile.Palette[i] = (255 << 24) | (c.R << 16) | (c.G << 8) | c.B;
            }
            if (Read(metadata, "/grctlext/TransparencyFlag") != 0)
                tile.Palette[Read(metadata, "/grctlext/TransparentColorIndex")] = 0;
            bool keep = cache.Length > 1 && Reserve(count + 1024 + 128);
            if (!keep && (scratch == null || scratch.Length < count)) scratch = new byte[count];
            tile.Indices = keep ? new byte[count] : scratch;
            frame.CopyPixels(tile.Indices, tile.Width, 0);
            if (keep) cache[frameIndex] = tile;
        }
        else
        {
            if (patch == null || patch.Length < count) patch = new int[count];
            var pixels = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
            pixels.CopyPixels(patch, tile.Width * 4, 0);
        }
        return tile;
    }

    bool dirty;

    void Draw(int frameIndex, bool syncImage = true)
    {
        var tile = cache[frameIndex] ?? Decode(frameIndex);
        int x = tile.X, y = tile.Y, w = tile.Width, h = tile.Height, stride = Image.PixelWidth;
        int mode = tile.Mode, duration = tile.Delay;
        if (frameIndex == 0) Array.Clear(canvas, 0, canvas.Length);
        else if (disposal == 2 || disposal == 3)
        {
            for (int row = 0; row < last.Height; ++row)
            {
                int start = (last.Y + row) * stride + last.X;
                if (disposal == 2) Array.Clear(canvas, start, last.Width);
                else Array.Copy(previous, row * last.Width, canvas, start, last.Width);
            }
        }
        if (mode == 3 && (previous == null || previous.Length < w * h)) previous = new int[w * h];
        for (int row = 0; row < h; ++row)
        {
            int start = (y + row) * stride + x;
            if (mode == 3) Array.Copy(canvas, start, previous, row * w, w);
            int offset = row * w;
            var indices = tile.Indices;
            if (indices == null)
            {
                for (int col = 0; col < w; ++col)
                    if (patch[offset + col] != 0) canvas[start + col] = patch[offset + col];
            }
            else
            {
                var palette = tile.Palette;
                for (int col = 0; col < w; ++col)
                {
                    int color = palette[indices[offset + col]];
                    if (color != 0) canvas[start + col] = color;
                }
            }
        }
        dirty = true;
        if (syncImage) SyncImage();
        last = new Int32Rect(x, y, w, h);
        disposal = mode;
        delay = duration == 0 ? 100 : Math.Max(MinInterval, duration * 10);
        index = frameIndex;
    }

    internal void SyncImage()
    {
        if (!dirty) return;
        Image.WritePixels(new Int32Rect(0, 0, Image.PixelWidth, Image.PixelHeight), canvas, Image.PixelWidth * 4, 0);
        dirty = false;
    }

    internal bool Advance(long now, ref long next, bool syncImage = true)
    {
        if (!Animated) return false;
        if (due < 0) due = now + delay;
        bool changed = now >= due;
        if (changed)
        {
            // Always show the next frame, even after a slow render or a long
            // minimize. Skipping by elapsed time can repeatedly land on one frame.
            try { Draw((index + 1) % decoder.Frames.Count, syncImage); }
            catch (Exception ex)
            {
                // A damaged later frame must not stop other animated layers.
                System.Diagnostics.Trace.WriteLine(ex.Message);
                due = long.MaxValue;
                return false;
            }
            due = Math.Max(due + delay, now + MinInterval);
        }
        next = Math.Min(next, due);
        return changed;
    }
}
