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
    internal const int Header = 40 + Composition.Limit * 48;
    internal const int Capacity = Header + 4 * MaxPixels;
    readonly Process process;
    readonly MemoryMappedViewAccessor control;
    readonly string file;
    const int PollMs = 160;
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    long nextFrame;
    int painting;

    // WPF's dispatcher timer is rounded to the Windows timer tick. Keep one
    // outstanding wakeup, even when the editor or another application is busy.
    sealed class FrameTimer : WaitHandle
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern Microsoft.Win32.SafeHandles.SafeWaitHandle CreateWaitableTimerEx(
            IntPtr attributes, string name, uint flags, uint access);
        [DllImport("kernel32.dll")]
        static extern bool SetWaitableTimer(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,
            ref long due, int period, IntPtr callback, IntPtr state, bool resume);

        internal FrameTimer()
        {
            // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_MODIFY_STATE | SYNCHRONIZE
            SafeWaitHandle = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x100002);
        }

        internal void Wait(long ticks)
        {
            if (ticks <= 0) return;
            long due = -ticks;
            if (!SafeWaitHandle.IsInvalid && SetWaitableTimer(SafeWaitHandle, ref due, 0,
                IntPtr.Zero, IntPtr.Zero, false)) WaitOne();
            else Thread.Sleep((int)Math.Ceiling(ticks / 10000.0));
        }
    }

    RenderTargetBitmap surface;
    long nextUpload;
    MemoryMappedFile mapping;
    MemoryMappedViewAccessor frame;
    BackgroundEditor editor;
    Composition saved;
    int request;
    Size lastSize;
    ClientLayout lastPanels;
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
    }

    void Schedule()
    {
        using (var timer = new FrameTimer())
        {
            Action tick = Tick;
            while (!dispatcher.HasShutdownStarted)
            {
                try { dispatcher.Invoke(tick, DispatcherPriority.Input); }
                catch (OperationCanceledException) { return; }
                timer.Wait(nextFrame * TimeSpan.TicksPerMillisecond - clock.Elapsed.Ticks);
            }
        }
    }

    void Tick()
    {
        nextFrame = clock.ElapsedMilliseconds + PollMs;
        try
        {
            if (process.HasExited)
            {
                if (editor != null) editor.Close();
                dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                return;
            }
            Update(ref nextFrame);
        }
        catch (Exception ex) { Trace.WriteLine(ex.Message); }
    }

    internal static void Run(int pid, MemoryMappedViewAccessor view, string path)
    {
        try
        {
            using (var client = Process.GetProcessById(pid))
            using (var session = new BackgroundSession(client, view, path))
            {
                new Thread(session.Schedule) { IsBackground = true }.Start();
                Dispatcher.Run();
            }
        }
        catch (Exception ex) { Trace.WriteLine(ex.Message); }
    }

    internal static Size Target(int width, int height)
    {
        double scale = Math.Min(1, Math.Min(8192.0 / Math.Max(width, height),
                                             Math.Sqrt((double)MaxPixels / width / height)));
        return new Size(Math.Max(1, Math.Floor(width * scale)), Math.Max(1, Math.Floor(height * scale)));
    }

    // Pack the layers once per saved layout. Placement in the texture is
    // independent of drawing order and window / panel geometry.
    sealed class Atlas
    {
        internal readonly Composition Layout;
        internal readonly int[] X = new int[Composition.Limit], Y = new int[Composition.Limit];
        internal readonly int[] Last = new int[Composition.Limit];
        internal int Width, Height;

        internal Atlas(Composition layout)
        {
            Layout = layout;
            int count = layout.Pictures.Count;
            var order = new int[count];
            int widest = 0;
            for (int i = 0; i < count; ++i)
            {
                order[i] = i;
                Last[i] = -1;
                widest = Math.Max(widest, layout.Pictures[i].Image.PixelWidth);
            }
            Array.Sort(order, (a,b) => layout.Pictures[b].Image.PixelHeight.CompareTo(layout.Pictures[a].Image.PixelHeight));
            int best = MaxPixels + 1;
            var xs = new int[count];
            var ys = new int[count];
            // Every possible row width is a sum of consecutive image widths.
            for (int start = 0; start < count; ++start)
            {
                int limit = 0;
                for (int end = start; end < count; ++end)
                {
                    limit += layout.Pictures[order[end]].Image.PixelWidth;
                    if (limit > 8192) break;
                    if (limit < widest) continue;
                    int x = 0, y = 0, bottom = 0, right = 0;
                    foreach (int i in order)
                    {
                        var image = layout.Pictures[i].Image;
                        if (x + image.PixelWidth > limit) { x = 0; y = bottom; }
                        xs[i] = x;
                        ys[i] = y;
                        x += image.PixelWidth;
                        right = Math.Max(right, x);
                        bottom = Math.Max(bottom, y + image.PixelHeight);
                    }
                    if (bottom > 8192 || right * bottom >= best) continue;
                    best = right * bottom;
                    Width = right;
                    Height = bottom;
                    Array.Copy(xs, X, count);
                    Array.Copy(ys, Y, count);
                }
            }
        }

        internal void Write(MemoryMappedViewAccessor target, IntPtr dest, Size size, ClientLayout panels)
        {
            target.Write(32, Layout.Pictures.Count);
            target.Write(36, Layout.SyncOpacity ? (float)Layout.EffectiveOpacity() : 1f);
            for (int i = 0; i < Layout.Pictures.Count; ++i)
            {
                var picture = Layout.Pictures[i];
                var image = picture.Image;
                Rect r = picture.Bounds(size, panels);
                int p = 40 + i * 48;
                target.Write(p, (float)(r.X / size.Width));
                target.Write(p + 4, (float)(r.Y / size.Height));
                target.Write(p + 8, (float)(r.Width / size.Width));
                target.Write(p + 12, (float)(r.Height / size.Height));
                target.Write(p + 16, (float)X[i]);
                target.Write(p + 20, (float)Y[i]);
                target.Write(p + 24, (float)image.PixelWidth);
                target.Write(p + 28, (float)image.PixelHeight);
                target.Write(p + 32, Layout.SyncOpacity ? 1f : (float)Layout.EffectiveOpacity(picture));
                int index = picture.Animation == null ? 0 : picture.Animation.Index;
                if (Last[i] == index) continue;
                int offset = 4 * (Y[i] * Width + X[i]);
                IntPtr tile = IntPtr.Add(dest, offset);
                if (picture.Animation != null) picture.Animation.CopyTo(tile, Width);
                else
                {
                    BitmapSource source = image;
                    if (image.Format != PixelFormats.Pbgra32)
                        source = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
                    source.CopyPixels(Int32Rect.Empty, tile, Width * Height * 4 - offset, Width * 4);
                }
                Last[i] = index;
            }
        }
    }

    Atlas atlas;

    void Publish(Composition layout, Size size, ClientLayout panels, IntPtr window)
    {
        if (!layout.Animated) atlas = null;
        else if (atlas == null || atlas.Layout != layout) atlas = new Atlas(layout);
        int width = 0, height = 0;
        if (atlas != null && atlas.Width > 0)
        {
            surface = null;
            width = atlas.Width;
            height = atlas.Height;
        }
        else if (layout.Pictures.Count > 0)
        {
            // Preserve full layouts that exceed the bounded texture budget.
            if (atlas != null) size = AnimationSize(layout, size, panels);
            foreach (var picture in layout.Pictures)
                if (picture.Animation != null) picture.Animation.SyncImage();
            width = (int)size.Width;
            height = (int)size.Height;
            var drawing = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(drawing, layout.Animated ? BitmapScalingMode.Linear : BitmapScalingMode.HighQuality);
            using (var dc = drawing.RenderOpen()) layout.Draw(dc, size, panels);
            if (surface == null || surface.PixelWidth != width || surface.PixelHeight != height)
                surface = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            else surface.Clear();
            surface.Render(drawing);
        }
        else surface = null;
        int length = checked(width * height * 4);
        if (Header + length > frame.Capacity) throw new InvalidDataException();
        long previous = frame.ReadInt64(0) & ~1L;
        frame.Write(0, previous + 1);
        Thread.MemoryBarrier();
        frame.Write(8, width);
        frame.Write(12, height);
        frame.Write(16, window.ToInt64());
        IntPtr dest = IntPtr.Add(frame.SafeMemoryMappedViewHandle.DangerousGetHandle(),
                                 checked((int)frame.PointerOffset + Header));
        if (atlas != null && atlas.Width > 0) atlas.Write(frame, dest, size, panels);
        else
        {
            frame.Write(32, 0);
            if (surface != null) surface.CopyPixels(Int32Rect.Empty, dest, length, width * 4);
        }
        Thread.MemoryBarrier();
        frame.Write(0, previous + 2);
    }

    void Update(ref long nextFrame)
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
            lastSize = Size.Empty;
            if (editor != null) editor.Close();
            request = next;
            return;
        }
        if (editor != null && new WindowInteropHelper(editor).Owner != window) editor.Close();
        if (IsIconic(window) || bounds.Right < 1 || bounds.Bottom < 1)
        {
            lastSize = Size.Empty;
            return;
        }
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
        bool editing = next != request || editor != null;
        bool follow = enabled && saved.FollowsPanels;
        var panels = new ClientLayout();
        if (editing || follow)
        {
            if (control.ReadInt64(BadgeView.Preview) != window.ToInt64())
            {
                control.Write(BadgeView.Preview, window.ToInt64());
                InvalidateRect(window, IntPtr.Zero, false);
            }
            if (!ClientLayout.TryRead(control, window, client, out panels))
            {
                // An in-progress write must not flash the estimated layout.
                panels = lastWindow == window && size == lastSize && lastPanels.Measured
                    ? lastPanels : ClientLayout.Estimate(client, GetDpiForWindow(window) / 96.0);
            }
            if (follow) nextFrame = Math.Min(nextFrame, clock.ElapsedMilliseconds + 33);
        }
        if (editing)
        {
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
                    if (!saved.FollowsPanels || control.ReadInt32(BadgeView.Background) != 1)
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
        long now = clock.ElapsedMilliseconds;
        if (now < nextUpload)
        {
            nextFrame = nextUpload;
            return;
        }
        bool changed = enabled && saved.Advance(now, ref nextFrame, editor != null);
        if (editor != null && editor.Animate(now, ref nextFrame, changed))
        {
            nextUpload = now + GifPlayback.MinInterval;
            nextFrame = Math.Max(nextFrame, nextUpload);
        }
        bool moved = follow && panels.ChatDivider(size.Width) != lastPanels.ChatDivider(size.Width);
        if (!enabled || (!changed && !moved && size == lastSize && lastWindow == window)) return;
        if (frame == null)
        {
            mapping = MemoryMappedFile.OpenExisting(@"Local\CordPlus.Wallpaper2." + process.Id);
            frame = mapping.CreateViewAccessor(0, Capacity);
        }
        bool animated = saved.Animated;
        Publish(saved, size, panels, window);
        if (animated)
        {
            // Staggered GIFs share a single upload budget, including after stalls.
            // Rendering and copying are part of the interval.
            nextUpload = now + GifPlayback.MinInterval;
            nextFrame = Math.Max(nextFrame, nextUpload);
        }
        else surface = null;
        lastSize = size;
        lastPanels = panels;
        lastWindow = window;
        InvalidateRect(window, IntPtr.Zero, false);
        if (animated && GetForegroundWindow() != window && Interlocked.CompareExchange(ref painting, 1, 0) == 0)
        {
            // Flush pending paint even when the inactive window gets no input.
            // RDW_UPDATENOW can wait on the owner thread. Never block preview
            // or queue up extra redraws if the client is slow.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (!process.HasExited && !IsIconic(window) && IsWindowVisible(window))
                        RedrawWindow(window, IntPtr.Zero, IntPtr.Zero, 0x100);
                }
                catch (InvalidOperationException) { }
                finally { Interlocked.Exchange(ref painting, 0); }
            });
        }
    }

    [DllImport("user32.dll")]
    static extern bool RedrawWindow(IntPtr window, IntPtr bounds, IntPtr region, uint flags);

    // Let the GPU enlarge the composite when all layers are being upscaled.
    // Retain enough precision for placement even for tiny source images.
    static Size AnimationSize(Composition layout, Size size, ClientLayout panels)
    {
        double scale = 640 / Math.Max(size.Width, size.Height);
        foreach (var picture in layout.Pictures)
        {
            Rect rect = picture.Bounds(size, panels);
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            scale = Math.Max(scale, Math.Max(picture.Image.PixelWidth / rect.Width,
                                             picture.Image.PixelHeight / rect.Height));
        }
        return scale >= 1 ? size : new Size(Math.Ceiling(size.Width * scale), Math.Ceiling(size.Height * scale));
    }

    void ReleaseFrame()
    {
        if (editor == null && frame != null) control.Write(BadgeView.Preview, 0L);
        if (frame != null) frame.Dispose();
        if (mapping != null) mapping.Dispose();
        atlas = null;
        frame = null;
        mapping = null;
        surface = null;
        lastSize = Size.Empty;
    }

    public void Dispose()
    {
        ReleaseFrame();
    }
}
