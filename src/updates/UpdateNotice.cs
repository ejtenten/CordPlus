using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

internal sealed class UpdateNotice : Window
{
    internal const string DownloadPage = "https://cord.plus/download/";
    static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(5);
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = Lifetime };
    readonly DispatcherTimer follow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
    readonly IntPtr client;
    readonly Grid scene;

    internal static void OpenPage(string address)
    {
        using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }))
        {
        }
    }

    internal UpdateNotice(string version, IntPtr clientWindow, Action<string> openPage)
    {
        client = clientWindow;
        using (var stream = typeof(UpdateNotice).Assembly.GetManifestResourceStream("CordPlus.Notice"))
            scene = (Grid)XamlReader.Load(stream);
        Title = "CordPlus update available";
        Width = scene.Width;
        Height = scene.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        Content = scene;
        ((Image)scene.FindName("Logo")).Source = Installer.ImageResource("CordPlus.Logo");
        var detail = (TextBlock)scene.FindName("Version");
        detail.Text = "CordPlus " + version;
        ((Button)scene.FindName("Dismiss")).Click += (s, e) => Close();
        ((Button)scene.FindName("Update")).Click += (s, e) =>
        {
            try
            {
                openPage(DownloadPage);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                detail.Text = "Visit cord.plus/download/";
                return;
            }
            Close();
        };
        KeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
        timer.Tick += (s, e) => Close();
        follow.Tick += (s, e) => PlaceNotice();
        Closed += (s, e) =>
        {
            timer.Stop();
            follow.Stop();
        };
        Loaded += (s, e) =>
        {
            PlaceNotice();
            if (client != IntPtr.Zero)
                follow.Start();
            var bar = (Border)scene.FindName("Remaining");
            bar.RenderTransform.BeginAnimation(
                ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0, Lifetime));
            timer.Start();
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Bounds
    {
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr window, out Bounds bounds);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        PlaceNotice();
    }

    void PlaceNotice()
    {
        // Anchor to the visible part of Discord, above the Windows taskbar.
        var area = System.Windows.Forms.Screen.FromHandle(client).WorkingArea;
        var transform = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
        var work = new Rect(transform.Transform(new Point(area.Left, area.Top)),
            transform.Transform(new Point(area.Right, area.Bottom)));
        Bounds bounds;
        var window = Rect.Empty;
        if (client != IntPtr.Zero && GetWindowRect(client, out bounds))
        {
            window = new Rect(transform.Transform(new Point(bounds.Left, bounds.Top)),
                transform.Transform(new Point(bounds.Right, bounds.Bottom)));
        }
        var position = BottomRight(work, window);
        if (Left != position.X)
            Left = position.X;
        if (Top != position.Y)
            Top = position.Y;
    }

    internal Point BottomRight(Rect work, Rect window)
    {
        const double inset = 16;
        window.Intersect(work);
        if (window.Width < Width + 2 * inset || window.Height < Height + 2 * inset)
            window = work;
        return new Point(Math.Max(work.Left, window.Right - Width - inset),
            Math.Max(work.Top, window.Bottom - Height - inset));
    }
}
