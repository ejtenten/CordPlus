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

    [StructLayout(LayoutKind.Sequential)]
    struct Origin
    {
        public int X, Y;
    }

    [DllImport("user32.dll")]
    static extern bool ClientToScreen(IntPtr window, ref Origin point);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr window, out Bounds bounds);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool InvalidateRect(IntPtr window, IntPtr rect, bool erase);
    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr window, int command);

    internal static void CloseApplied(Window dialog)
    {
        var link = new WindowInteropHelper(dialog);
        IntPtr owner = link.Owner;
        // Hand activation back while the foreground dialog still exists.
        // Never restore a client the user minimized or switched away from.
        bool returnFocus = owner != IntPtr.Zero && GetForegroundWindow() == link.Handle && !IsIconic(owner);
        if (returnFocus) SetForegroundWindow(owner);
        dialog.Close();
        if (returnFocus && IsIconic(owner)) ShowWindowAsync(owner, 9); // SW_RESTORE
    }

    // The WPF helper owns the file picker and preview. Its transparent
    // surface follows only Discord's client area, including on a second monitor.
    internal static void FitEditor(Window dialog, IntPtr window)
    {
        Bounds bounds;
        var origin = new Origin();
        if (!GetClientRect(window, out bounds) || !ClientToScreen(window, ref origin)) return;
        var handle = new WindowInteropHelper(dialog).EnsureHandle();
        var transform = HwndSource.FromHwnd(handle).CompositionTarget.TransformFromDevice;
        var position = transform.Transform(new Point(origin.X, origin.Y));
        var size = transform.Transform(new Vector(bounds.Right, bounds.Bottom));
        dialog.Left = position.X;
        dialog.Top = position.Y;
        dialog.Width = size.X;
        dialog.Height = size.Y;
    }

    internal static bool EditorRequested(MemoryMappedViewAccessor view, int next, int last, bool open)
    {
        return (next != last || open) && next != view.ReadInt32(BadgeView.EditorClosed);
    }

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
            try { Update(); }
            catch (Exception ex) { Trace.WriteLine(ex.Message); }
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
        int width = 0, height = 0;
        RenderTargetBitmap bitmap = null;
        if (layout.Pictures.Count > 0)
        {
            width = (int)size.Width;
            height = (int)size.Height;
            var drawing = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
            using (var dc = drawing.RenderOpen()) layout.Draw(dc, size);
            bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
        }
        int length = checked(width * height * 4);
        if (Header + length > target.Capacity) throw new InvalidDataException();
        long previous = target.ReadInt64(0) & ~1L;
        target.Write(0, previous + 1);
        Thread.MemoryBarrier();
        target.Write(8, width);
        target.Write(12, height);
        target.Write(16, window.ToInt64());
        // Copy directly into the shared buffer while the revision is odd.
        if (bitmap != null)
        {
            IntPtr dest = IntPtr.Add(target.SafeMemoryMappedViewHandle.DangerousGetHandle(),
                                    checked((int)target.PointerOffset + Header));
            bitmap.CopyPixels(Int32Rect.Empty, dest, length, width * 4);
        }
        Thread.MemoryBarrier();
        target.Write(0, previous + 2);
    }

    void Update()
    {
        int next = control.ReadInt32(BadgeView.Editor);
        if (!EditorRequested(control, next, request, editor != null))
        {
            if (editor != null) editor.Close();
            request = next;
        }
        bool enabled = control.ReadInt32(BadgeView.Background) == 1;
        if (!enabled)
        {
            if (frame != null) ReleaseFrame();
            if (editor == null && next == request)
            {
                saved = null;
                return;
            }
        }
        IntPtr window = process.MainWindowHandle;
        Bounds bounds;
        if (window == IntPtr.Zero || !GetClientRect(window, out bounds))
        {
            if (editor != null) editor.Close();
            process.Refresh();
            return;
        }
        if (!IsWindowVisible(window))
        {
            if (editor != null) editor.Close();
            request = next;
            return;
        }
        if (editor != null && new WindowInteropHelper(editor).Owner != window) editor.Close();
        if (IsIconic(window) || bounds.Right < 1 || bounds.Bottom < 1) return;
        var client = new Size(bounds.Right, bounds.Bottom);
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
        if (next != request || editor != null)
        {
            if (control.ReadInt64(BadgeView.Preview) != window.ToInt64())
            {
                control.Write(BadgeView.Preview, window.ToInt64());
                InvalidateRect(window, IntPtr.Zero, false);
            }
            ClientLayout panels;
            if (!ClientLayout.TryRead(control, window, client, out panels))
                panels = ClientLayout.Estimate(client, GetDpiForWindow(window) / 96.0);
            if (editor == null)
            {
                var dialog = new BackgroundEditor(saved, panels, layout =>
                {
                    if (control.ReadInt32(BadgeView.EditorClosed) == request) return;
                    layout.Save(file);
                    saved = layout;
                    loadError = false;
                    lastSize = Size.Empty;
                });
                new WindowInteropHelper(dialog).Owner = window;
                FitEditor(dialog, window);
                if (loadError) dialog.Error("Couldn’t load your saved background. Apply a new layout to replace it.");
                dialog.Closed += (s, e) =>
                {
                    editor = null;
                    control.Write(BadgeView.Preview, 0L);
                };
                editor = dialog;
                request = next;
                dialog.Show();
            }
            else
            {
                FitEditor(editor, window);
                editor.SetClientLayout(panels);
                if (next != request) editor.Activate();
            }
            request = next;
        }
        if (!enabled || (size == lastSize && lastWindow == window)) return;
        if (frame == null)
        {
            mapping = MemoryMappedFile.OpenExisting(@"Local\CordPlus.Wallpaper." + process.Id);
            frame = mapping.CreateViewAccessor(0, Capacity);
        }
        Publish(frame, saved, size, window);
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
        lastSize = Size.Empty;
    }

    public void Dispose()
    {
        timer.Stop();
        ReleaseFrame();
    }
}
