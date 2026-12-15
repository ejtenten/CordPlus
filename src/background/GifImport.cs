using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Only new imports pass through the encoder. Reopening or moving a saved GIF
// must never resample it again. WIC owns both LZW decoding and encoding.
internal static class GifImport
{
    internal const int PlaybackPixels = 1280 * 720;

    internal static bool IsGif(byte[] bytes)
    {
        return bytes.Length >= 13 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F';
    }

    internal static bool Candidate(byte[] bytes)
    {
        if (!IsGif(bytes)) return false;
        int w = BitConverter.ToUInt16(bytes, 6), h = BitConverter.ToUInt16(bytes, 8);
        return (long)w * h >= 480 * 270 && (long)w * h <= 64000000;
    }

    internal static byte[] Compress(byte[] input)
    {
        try
        {
            using (var stream = new MemoryStream(input, false))
            using (var result = new MemoryStream())
            using (var writer = new BinaryWriter(result))
            {
                var decoder = new GifBitmapDecoder(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                if (decoder.Frames.Count < 2 || decoder.Frames.Count > 500) return input;
                int w = BitConverter.ToUInt16(input, 6), h = BitConverter.ToUInt16(input, 8);
                double scale = Math.Min(.90, Math.Sqrt((double)PlaybackPixels / w / h));
                int width = Math.Max(1, (int)Math.Round(w * scale));
                int height = Math.Max(1, (int)Math.Round(h * scale));
                writer.Write("GIF89a".ToCharArray());
                writer.Write((ushort)width);
                writer.Write((ushort)height);
                // No global palette. Each frame keeps its own indexed colors.
                writer.Write(new byte[] { 0x70, 0, 0, 0x21, 0xff, 11 });
                writer.Write("NETSCAPE2.0".ToCharArray());
                writer.Write(new byte[] { 3, 1, 0, 0, 0 });
                int budget = 40000000;
                foreach (var frame in decoder.Frames)
                {
                    long pixels = (long)frame.PixelWidth * frame.PixelHeight;
                    if (pixels > 8294400 || pixels > budget || frame.Format != PixelFormats.Indexed8)
                        return input;
                    budget -= (int)pixels;
                    if (!WriteFrame(writer, frame, w, h, width, height) || result.Length >= input.Length - 1)
                        return input;
                }
                writer.Write((byte)0x3b);
                return result.ToArray();
            }
        }
        catch (Exception ex)
        {
            // Unsupported GIF variants can still use the bounded playback path.
            System.Diagnostics.Trace.WriteLine(ex.Message);
            return input;
        }
    }

    static int Edge(int value, int source, int target)
    {
        return (int)Math.Round((double)value * target / source);
    }

    static bool WriteFrame(BinaryWriter writer, BitmapFrame frame, int w, int h, int width, int height)
    {
        var meta = frame.Metadata as BitmapMetadata;
        int left = GifPlayback.Read(meta, "/imgdesc/Left"), top = GifPlayback.Read(meta, "/imgdesc/Top");
        int sw = frame.PixelWidth, sh = frame.PixelHeight;
        if (left + sw > w || top + sh > h) return false;
        int x = Edge(left, w, width), y = Edge(top, h, height);
        int dw = Edge(left + sw, w, width) - x, dh = Edge(top + sh, h, height) - y;
        if (dw <= 0 || dh <= 0) return false;

        // Sample pixel centers on the logical screen grid so partial updates
        // stay aligned. Never interpolate palette indices or transparent pixels.
        var source = new byte[sw * sh];
        frame.CopyPixels(source, sw, 0);
        var dest = new byte[dw * dh];
        var columns = new int[dw];
        for (int i = 0; i < dw; ++i)
            columns[i] = Math.Max(0, Math.Min(sw - 1, (int)((x + i + .5) * w / width) - left));
        for (int j = 0; j < dh; ++j)
        {
            int row = Math.Max(0, Math.Min(sh - 1, (int)((y + j + .5) * h / height) - top)) * sw;
            for (int i = 0; i < dw; ++i) dest[j * dw + i] = source[row + columns[i]];
        }
        var image = BitmapSource.Create(dw, dh, 96, 96, PixelFormats.Indexed8, frame.Palette, dest, dw);
        var encoder = new GifBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var stream = new MemoryStream())
        {
            encoder.Save(stream);
            byte[] data = stream.GetBuffer();
            // The WPF encoder discards offsets, disposal and delay. Accept only
            // the standard single-image layout and reuse its palette and LZW.
            if ((data[10] & 128) != 0) return false;
            bool transparent = data[13] == 0x21 && data[14] == 0xf9 && data[15] == 4;
            int start = transparent ? 21 : 13;
            if (data[start] != 0x2c || (data[start + 9] & 128) == 0) return false;
            int disposal = GifPlayback.Read(meta, "/grctlext/Disposal");
            writer.Write(new byte[] { 0x21, 0xf9, 4, (byte)(disposal * 4 + (transparent ? 1 : 0)) });
            writer.Write((ushort)GifPlayback.Read(meta, "/grctlext/Delay"));
            writer.Write(transparent ? data[19] : (byte)0);
            writer.Write((byte)0);
            writer.Write((byte)0x2c);
            writer.Write((ushort)x);
            writer.Write((ushort)y);
            writer.Write(data, start + 5, (int)stream.Length - start - 6);
        }
        return true;
    }
}
