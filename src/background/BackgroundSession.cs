using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// Runs on an STA in the existing local client helper. It never sends images
// or paths to the update or presence services.
internal sealed class BackgroundSession : IDisposable
{
    internal const int MaxPixels = 3840 * 2160;
    internal const int Header = 24;
    internal const int Capacity = Header + 4 * MaxPixels;
    readonly Process process;
    readonly MemoryMappedViewAccessor control;
    readonly string file;
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    RenderTargetBitmap surface;
    MemoryMappedFile mapping;
    MemoryMappedViewAccessor frame;
    BackgroundEditor editor;
    Composition saved;
    int request;
    Size lastSize;
    IntPtr lastWindow;
    bool loadError;

    [StructLayout(LayoutKind.Sequential)]
    struct Bounds
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr window, out Bounds bounds);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool InvalidateRect(IntPtr window, IntPtr rect, bool erase);

    BackgroundSession(Process client, MemoryMappedViewAccessor view, string path)
    {
        process = client;
        control = view;
        file = path;
        timer.Tick += (s, e) =>
        {
            if (process.HasExited)
            {
                timer.Stop();
                if (editor != null) editor.Close();
                Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                return;
            }
            long now = clock.ElapsedMilliseconds;
            int wait = 160;
            try { Update(now, ref wait); }
            catch (Exception ex) { Trace.WriteLine(ex.Message); }
            timer.Interval = TimeSpan.FromMilliseconds(Math.Max(8, wait - (clock.ElapsedMilliseconds - now)));
        };
        timer.Start();
    }

    internal static void Run(int pid, MemoryMappedViewAccessor view, string path)
    {
        try
        {
            using (var client = Process.GetProcessById(pid))
            using (var session = new BackgroundSession(client, view, path))
                Dispatcher.Run();
        }
        catch (Exception ex) { Trace.WriteLine(ex.Message); }
    }

    internal static Size Target(int width, int height)
    {
        double scale = Math.Min(1, Math.Min(8192.0 / Math.Max(width, height),
                                             Math.Sqrt((double)MaxPixels / width / height)));
        return new Size(Math.Max(1, Math.Floor(width * scale)), Math.Max(1, Math.Floor(height * scale)));
    }

    internal static void Publish(MemoryMappedViewAccessor target, Composition layout, Size size, IntPtr window)
    {
        RenderTargetBitmap bitmap = null;
        Publish(target, layout, size, window, ref bitmap);
    }

    internal static void Publish(MemoryMappedViewAccessor target, Composition layout, Size size, IntPtr window,
                                 ref RenderTargetBitmap bitmap)
    {
        int width = 0, height = 0;
        if (layout.Pictures.Count > 0)
        {
            width = (int)size.Width;
            height = (int)size.Height;
            var drawing = new DrawingVisual();
            bool animated = layout.Pictures.Exists(p => p.Animation != null && p.Animation.Playing);
            RenderOptions.SetBitmapScalingMode(drawing,
                animated ? BitmapScalingMode.Linear : BitmapScalingMode.HighQuality);
            using (var dc = drawing.RenderOpen()) layout.Draw(dc, size);
            if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
                bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            else bitmap.Clear();
            bitmap.Render(drawing);
        }
        else bitmap = null;
        int length = checked(width * height * 4);
        if (Header + length > target.Capacity) throw new InvalidDataException();
        long previous = target.ReadInt64(0) & ~1L;
        target.Write(0, previous + 1);
        Thread.MemoryBarrier();
        target.Write(8, width);
        target.Write(12, height);
        target.Write(16, window.ToInt64());
        // The view is owned on this STA. Copy directly into its pixel buffer
        // while the revision is odd, without a new full-screen array per GIF tick.
        if (bitmap != null)
        {
            IntPtr dest = IntPtr.Add(target.SafeMemoryMappedViewHandle.DangerousGetHandle(),
                                    checked((int)target.PointerOffset + Header));
            bitmap.CopyPixels(Int32Rect.Empty, dest, length, width * 4);
        }
        Thread.MemoryBarrier();
        target.Write(0, previous + 2);
    }

    void Update(long now, ref int wait)
    {
        int next = control.ReadInt32(BadgeView.Editor);
        bool enabled = control.ReadInt32(BadgeView.Background) == 1;
        if (!enabled && next == request)
        {
            if (frame != null) ReleaseFrame();
            if (editor == null) saved = null;
            else editor.Advance(now, ref wait);
            return;
        }
        IntPtr window = process.MainWindowHandle;
        Bounds bounds;
        if (window == IntPtr.Zero || !GetClientRect(window, out bounds))
        {
            process.Refresh();
            return;
        }
        if (IsIconic(window) || bounds.Right < 1 || bounds.Bottom < 1) return;
        var size = Target(bounds.Right, bounds.Bottom);
        if (saved == null)
        {
            loadError = false;
            try { saved = Composition.Load(file); }
            catch (Exception)
            {
                saved = new Composition();
                loadError = true;
            }
        }
        if (next != request)
        {
            request = next;
            if (editor == null)
            {
                var dialog = new BackgroundEditor(saved, size.Width / size.Height, layout =>
                {
                    layout.Save(file);
                    saved = layout;
                    loadError = false;
                    lastSize = Size.Empty;
                });
                new WindowInteropHelper(dialog).Owner = window;
                if (loadError) dialog.Error("Couldn’t load your saved background. Apply a new layout to replace it.");
                dialog.Closed += (s, e) => editor = null;
                dialog.Show();
                editor = dialog;
            }
            else editor.Activate();
        }
        // Existing pictures share a clock with the draft. Advance applied
        // images first so the preview cannot consume their frame changes.
        bool changed = enabled && saved.Advance(now, ref wait);
        if (editor != null) editor.Advance(now, ref wait, changed);
        if (!enabled || (!changed && size == lastSize && lastWindow == window)) return;
        if (frame == null)
        {
            mapping = MemoryMappedFile.OpenExisting(@"Local\CordPlus.Wallpaper." + process.Id);
            frame = mapping.CreateViewAccessor(0, Capacity);
        }
        Publish(frame, saved, size, window, ref surface);
        if (!saved.Pictures.Exists(p => p.Animation != null && p.Animation.Playing)) surface = null;
        lastSize = size;
        lastWindow = window;
        InvalidateRect(window, IntPtr.Zero, false);
    }

    void ReleaseFrame()
    {
        if (frame != null) frame.Dispose();
        if (mapping != null) mapping.Dispose();
        frame = null;
        mapping = null;
        surface = null;
        lastSize = Size.Empty;
    }

    public void Dispose()
    {
        timer.Stop();
        ReleaseFrame();
    }
}
