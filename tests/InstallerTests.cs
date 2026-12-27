using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class InstallerTests
{
    static void Check(bool success, string message)
    {
        if (!success)
            throw new Exception(message);
    }

    static void Tick(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static RenderTargetBitmap Render(Grid scene, string name, int dpi = 120)
    {
        scene.Measure(new Size(scene.Width, scene.Height));
        scene.Arrange(new Rect(0, 0, scene.Width, scene.Height));
        scene.UpdateLayout();
        var bitmap = new RenderTargetBitmap(
            (int)(scene.Width * dpi / 96), (int)(scene.Height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(scene);
        if (name != null)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create("build/installer-" + name + ".png")) encoder.Save(file);
        }
        return bitmap;
    }

    static Color Pixel(BitmapSource bitmap, double x, double y)
    {
        var bytes = new byte[4];
        int i = (int)(x * bitmap.DpiX / 96), j = (int)(y * bitmap.DpiY / 96);
        bitmap.CopyPixels(new Int32Rect(i, j, 1, 1), bytes, 4, 0);
        return Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0]);
    }

    static void State(Grid scene, string expected, bool pair, string name)
    {
        Render(scene, name);
        var primary = (Button)scene.FindName("Primary");
        var remove = (Button)scene.FindName("Remove");
        var actions = (StackPanel)scene.FindName("Actions");
        Check(actions.Visibility == Visibility.Visible && (string)primary.Content == expected,
            "Wrong action " + name);
        Check(remove.Visibility == (pair ? Visibility.Visible : Visibility.Collapsed),
            "Wrong secondary action");
        if (expected != "Close")
            Check(((TextBlock)scene.FindName("Detail")).Text == "Save your work first. Discord will restart.",
                "Unexpected description for " + name);
        Point left = primary.TranslatePoint(new Point(), scene);
        var last = pair ? remove : primary;
        Point right = last.TranslatePoint(new Point(last.ActualWidth, 0), scene);
        Check(Math.Abs(left.X + right.X - scene.Width) < 1 && left.Y == 288, "Action placement");
    }

    static void ButtonStates(Grid scene)
    {
        var buttons = new[] { "Primary", "Remove", "Minimize", "CloseWindow" };
        foreach (var state in new[] { "MouseOver", "Pressed", "Normal" })
        {
            foreach (string name in buttons)
                Check(VisualStateManager.GoToState((Button)scene.FindName(name), state, true),
                    "Missing " + name + " " + state);
            Tick(180);
            foreach (int dpi in new[] { 96, 120, 144, 192 })
            {
                var image = Render(scene, dpi == 120 ? state : null, dpi);
                foreach (string name in buttons)
                {
                    var button = (Button)scene.FindName(name);
                    var p = button.TranslatePoint(new Point(), scene);
                    var tint = (Border)button.Template.FindName("Tint", button);
                    double expected = state == "Normal" ? 0 : state == "MouseOver" ? .25 : .5;
                    Check(Math.Abs(tint.Opacity - expected) < .02,
                        name + " " + state + " tint " + tint.Opacity);
                    foreach (double x in new[] { p.X + 1, p.X + button.Width - 2 })
                        foreach (double y in new[] { p.Y + 1, p.Y + button.Height - 2 })
                        {
                            Color c = Pixel(image, x, y);
                            Check(c.A == 255 && c.R > 12 && c.B < 120,
                                "Black or white corner " + name + " " + state);
                        }
                }
            }
        }
    }

    static void CheckTransition()
    {
        var dir = Directory.CreateDirectory(Path.Combine("build", "transition-" + Guid.NewGuid().ToString("N")));
        try
        {
            string root = Path.Combine(dir.FullName, "Discord");
            string first = Directory.CreateDirectory(Path.Combine(root, "phoenix-2.0.1")).FullName;
            byte[] stock = { 1, 2, 3, 4 }, updated = { 4, 3, 2, 1 };
            var profile = new PhoenixProfile(Phoenix.Hash(new MemoryStream(stock)),
                Phoenix.Hash(new MemoryStream(updated)), stream =>
                {
                    stream.Position = 0;
                    stream.Write(updated, 0, updated.Length);
                });
            File.WriteAllBytes(Path.Combine(first, "Discord.exe"), stock);
            var app = new Phoenix(root, new[] { profile });
            File.WriteAllText(app.Launcher, "launcher");
            File.WriteAllText(Path.Combine(root, "launcher_settings.toml"), "distribution = 'phoenix'");
            Directory.CreateDirectory(app.Data);
            app.Change(true, () => {});
            string state = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "install-state")).FullName,
                "phoenix.toml");
            File.WriteAllText(state, "next = '2.0.2'");
            string candidate = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "phoenix-2.0.2")).FullName,
                "Discord.exe");
            int waits = 0, offers = 0;
            UpdateMonitor.FinishTransition(app, ms =>
            {
                Check(ms == 1000, "One-second update check");
                if (++waits == 1) File.WriteAllBytes(candidate, new byte[] { 1, 2 });
                if (waits == 3) File.WriteAllBytes(candidate, stock);
            }, version => ++offers);
            var next = app.Refresh();
            Check(waits == 3 && offers == 0 && next.Installed() &&
                  Phoenix.Hash(next.Original) == profile.Original, "Missing, partial, then complete Phoenix");
            File.WriteAllText(state, "next = '2.0.3'");
            string unknown = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "phoenix-2.0.3")).FullName,
                "Discord.exe");
            File.WriteAllBytes(unknown, new byte[] { 9 });
            waits = 0;
            UpdateMonitor.FinishTransition(next, ms => ++waits, version =>
            {
                Check(version.ToString() == "2.0.3" && waits == 8, "Defer lookup until the last attempt");
                ++offers;
            });
            Check(waits == 8 && offers == 1 && File.ReadAllBytes(unknown)[0] == 9 &&
                  !File.Exists(unknown + ".cordplus-original"), "Unrecognized client remains unchanged");
            File.WriteAllBytes(unknown, new byte[stock.Length]);
            DateTime stamp = File.GetLastWriteTimeUtc(unknown);
            waits = 0;
            UpdateMonitor.FinishTransition(next, ms =>
            {
                if (++waits != 4) return;
                File.WriteAllBytes(unknown, stock);
                File.SetLastWriteTimeUtc(unknown, stamp);
            }, version => ++offers);
            Check(waits == 8 && offers == 1 && next.Refresh().Installed() &&
                  Phoenix.Hash(unknown + ".cordplus-original") == profile.Original,
                "A preallocated download can finish with the same size and timestamp");
            Console.WriteLine("OK  incomplete and preallocated Phoenix, delayed completion and untouched unknown EXE");
        }
        finally { dir.Delete(true); }
    }

    static void CheckRestart()
    {
        int elapsed = 0, polls = 0;
        Action<int> wait = ms => elapsed += ms;
        UpdateMonitor.AfterExit(last => ++polls == 4, wait);
        Check(polls == 4 && elapsed == 3000, "Allow a late launcher transition after Phoenix exits");
        elapsed = polls = 0;
        UpdateMonitor.AfterExit(last => false, wait);
        Check(elapsed == 8000, "Bounded update grace period");
        elapsed = polls = 0;
        Check(Phoenix.WaitForClient(
                  () =>
                  {
                      ++polls;
                      return polls != 1 && polls != 3;
                  },
                  wait) &&
                  polls == 5 && elapsed == 9500,
            "Retry a transient process lookup failure");
        elapsed = polls = 0;
        Check(!Phoenix.WaitForClient(() => ++polls == 1, wait) && elapsed == 20000,
            "An exited client must not confirm setup");
        elapsed = 0;
        Check(!Phoenix.WaitForClient(() => false, wait) && elapsed == 20000, "Bounded restart timeout");
        Console.WriteLine("OK  delayed startup, transient process lookup, exited client and timeout");
    }

    static void Success(Installer view, Installer.Operation operation, string title, string name)
    {
        view.FinishSuccess(operation);
        var scene = view.Scene;
        State(scene, "Close", false, name);
        var heading = (TextBlock)scene.FindName("Heading");
        var message = (TextBlock)scene.FindName("Detail");
        Check(heading.Text == title &&
                  message.Text == "Open CordPlus → Plugins in Discord settings to manage your plugins.",
            "Success copy " + name);
    }

    // Read the file resources directly. ExtractAssociatedIcon may return a cached shell icon.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint PrivateExtractIcons(string file,
        int index,
        int width,
        int height,
        out IntPtr icon,
        IntPtr iconId,
        uint count,
        uint flags);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    static byte[] IconPixels(string path, int size)
    {
        IntPtr handle;
        Check(
            PrivateExtractIcons(Path.GetFullPath(path), 0, size, size, out handle, IntPtr.Zero, 1, 0) == 1 &&
                handle != IntPtr.Zero,
            "Missing icon in " + path);
        try
        {
            using (var icon = System.Drawing.Icon.FromHandle(handle))
            using (var bitmap = icon.ToBitmap())
            using (var stream = new MemoryStream())
            {
                var center = bitmap.GetPixel(size / 2, size / 2);
                Check(bitmap.Width == size && bitmap.Height == size && center.R > 195 && center.G < 105,
                    "Wrong CordPlus icon in " + path + " at " + size + "px");
                bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                return stream.ToArray();
            }
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    static void Notification()
    {
        // Use real HWNDs. Phoenix can still be resizing when the check completes.
        var host = new Window { WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Opacity = 0,
            Left = SystemParameters.WorkArea.Left + 20,
            Top = SystemParameters.WorkArea.Top + 20,
            Width = 480,
            Height = 290 };
        host.Show();
        var client = new System.Windows.Interop.WindowInteropHelper(host).Handle;
        var moving = new UpdateNotice("0.4.2",
            client,
            address =>
            {}) { Opacity = 0 };
        moving.Show();
        foreach (var size in new[] { 0, 60, 25 })
        {
            host.Width = 480 + size;
            host.Height = 290 + size;
            host.Top = SystemParameters.WorkArea.Top + 20 + size;
            Tick(220);
            Check(Math.Abs(moving.Left + moving.Width + 16 - host.Left - host.ActualWidth) < 2 &&
                      Math.Abs(moving.Top + moving.Height + 16 - host.Top - host.ActualHeight) < 2,
                "Follow bottom-right corner of a resizing Discord window");
        }
        moving.Close();
        host.Close();
        foreach (var action in new[] { "Dismiss", "Update", "Timeout" })
        {
            int visits = 0;
            string url = null;
            var popup = new UpdateNotice("0.3.10",
                IntPtr.Zero,
                address =>
                {
                    url = address;
                    ++visits;
                });
            Check(
                !popup.ShowActivated && !popup.ShowInTaskbar && popup.Topmost, "Non-activating notification");
            popup.Opacity = 0; // Test the actual WPF window and clock without showing it to the user.
            bool closed = false;
            var elapsed = new System.Diagnostics.Stopwatch();
            popup.Loaded += (s, e) => elapsed.Start();
            popup.Closed += (s, e) =>
            {
                closed = true;
                elapsed.Stop();
            };
            popup.Show();
            Tick(70);
            var scene = (Grid)popup.Content;
            var x = (Button)scene.FindName("Dismiss");
            var corner = x.TranslatePoint(new Point(), scene);
            Check(corner.X > scene.Width - 40 && corner.Y < 12, "Dismiss position");
            Check(((TextBlock)scene.FindName("Version")).Text == "CordPlus 0.3.10", "Notice version");
            Check(Math.Abs(popup.Left + popup.Width + 16 - SystemParameters.WorkArea.Right) < 2 &&
                      Math.Abs(popup.Top + popup.Height + 16 - SystemParameters.WorkArea.Bottom) < 2,
                "Bottom-right position above taskbar");
            var work = new Rect(-1920, 0, 1920, 1040);
            Check(popup.BottomRight(work, new Rect(-1600, 100, 1200, 800)) ==
                      new Point(-416 - popup.Width, 884 - popup.Height),
                "Inside Discord on a second monitor");
            foreach (var bounds in new[] {
                         Rect.Empty, new Rect(0, 0, 120, 60), new Rect(-1800, 30, 2000, 1200)
                     })
                Check(popup.BottomRight(work, bounds) == new Point(-16 - popup.Width, 1024 - popup.Height),
                    "Missing, tiny or clipped window");
            Check(visits == 0 && !closed, "Unexpected automatic action");
            if (action == "Timeout")
            {
                Tick(5300);
                Check(elapsed.ElapsedMilliseconds >= 4900 && elapsed.ElapsedMilliseconds <= 5350,
                    "Five second timeout");
            }
            else
            {
                if (action == "Update")
                    Render(scene, "notice");
                ((Button)scene.FindName(action)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(elapsed.ElapsedMilliseconds < 1000, "Immediate dismissal");
            }
            Check(closed && !popup.IsVisible, "Notification remained open");
            Check(action == "Update" ? visits == 1 && url == "https://cord.plus/download/" : visits == 0,
                "Only Update may open the download page");
        }
        Console.WriteLine("OK  bottom-right notice, X, fixed browser URL and 5 second timeout");
    }

    [STAThread]
    static void Main(string[] args)
    {
        BadgeTests.Run();
        CheckTransition();
        CheckRestart();
        BackgroundTests.Run();
        foreach (int size in new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 })
            Check(System.Linq.Enumerable.SequenceEqual(
                      IconPixels(@"build\CordPlus.ico", size), IconPixels(args[0], size)),
                "EXE icon mismatch at " + size + "px");
        Console.WriteLine("OK  installer logo at all 10 icon sizes");
        // Render the actual WPF scene offscreen without loading the window or starting setup.
        var view = new Installer(new Phoenix(Path.GetFullPath(@"build\fixture\Discord")));
        Grid scene = view.Scene;
        Check(((TextBlock)scene.FindName("Version")).Text == "v" + Phoenix.Display(Phoenix.VersionNumber),
            "Installer version");
        var heart = (System.Windows.Shapes.Path)scene.FindName("Heart");
        Check(((SolidColorBrush)heart.Fill).Color == Colors.White, "White credit heart");
        Render(scene, "loading");
        view.Ready(Settings.Original);
        State(scene, "Install", false, "install");
        Check(scene.FindName("KeepAfterUpdate") == null, "Automatic maintenance has no checkbox");
        view.Ready("earlier release");
        State(scene, "Update", true, "update");
        view.Ready(Settings.CordPlus);
        State(scene, "Reinstall", true, "reinstall");
        ButtonStates(scene);
        Success(view, Installer.Operation.Install, "CordPlus installed", "success");
        Success(view, Installer.Operation.Update, "CordPlus updated", "updated");
        Success(view, Installer.Operation.Reinstall, "CordPlus reinstalled", "reinstalled");
        view.Finish("Check your installation",
            "The original backup is missing. Run the Discord installer to restore it.");
        State(scene, "Close", false, "error");
        view.Close();

        var current = new PhoenixProfile(Settings101652.Original, Settings101652.CordPlus,
            Settings101652.WriteUI);
        var modern = new Installer(new Phoenix(Path.GetFullPath(@"build\fixture\Discord"), new[] { current }));
        modern.Ready(current.Original);
        State(modern.Scene, "Install", false, "101652-install");
        modern.Ready("earlier release");
        State(modern.Scene, "Update", true, "101652-update");
        modern.Ready(current.CordPlus);
        State(modern.Scene, "Reinstall", true, "101652-reinstall");
        Check(modern.Scene.FindName("BackgroundMode") == null, "No extra installer actions");
        Success(modern, Installer.Operation.Install, "CordPlus installed", "101652-success");
        Success(modern, Installer.Operation.Update, "CordPlus updated", "101652-updated");
        Success(modern, Installer.Operation.Reinstall, "CordPlus reinstalled", "101652-reinstalled");
        modern.Close();

        var other = new Installer(new Phoenix(Path.GetFullPath(@"build\fixture\Discord")));
        var unknown = new UnsupportedPhoenixException(new Version("2.0.200000"));
        other.ShowCompatibility(unknown);
        Check(((TextBlock)other.Scene.FindName("Detail")).Text.Contains("2.0.200000") &&
              (string)((Button)other.Scene.FindName("Primary")).Content == "Close" &&
              ((Button)other.Scene.FindName("Remove")).Visibility == Visibility.Collapsed,
              "Unrecognized Phoenix offers only Close");
        Render(other.Scene, "compatibility");
        Check(other.Scene.FindName("BackgroundMode") == null, "No standalone mode");
        other.Close();

        var motion = new Installer(new Phoenix(Path.GetFullPath(@"build\fixture\Discord")));
        scene = motion.Scene;
        var brand = (StackPanel)scene.FindName("Brand");
        var actions = (StackPanel)scene.FindName("Actions");
        var dots = (StackPanel)scene.FindName("Dots");
        motion.StartMotion();
        var ember = ((Canvas)scene.FindName("Embers")).Children[4];
        Check(brand.Opacity == 0, "Brand should start hidden");
        Tick(260);
        double initialY = ember.RenderTransform.Value.OffsetY;
        Check(brand.Opacity > 0 && brand.Opacity < 1, "Brand fade " + brand.Opacity);
        Check(dots.Children[0].RenderTransform.Value.OffsetY < dots.Children[2].RenderTransform.Value.OffsetY,
            "Staggered dots");
        Tick(470);
        Render(scene, "busy");
        motion.Ready(Settings.CordPlus);
        Tick(160);
        Check(!actions.IsEnabled && actions.Opacity > 0 && actions.Opacity < 1 &&
                  actions.RenderTransform.Value.OffsetY > 0,
            "Action fade and slide");
        Tick(430);
        Render(scene, "installed");
        Check(actions.IsEnabled && actions.Opacity == 1 &&
                  Math.Abs(actions.RenderTransform.Value.OffsetY) < .01,
            "Actions did not settle");
        Check(initialY != ember.RenderTransform.Value.OffsetY, "Static background");
        motion.Close();
        Console.WriteLine("OK  WPF actions, hover/press corners at four DPIs, intro, background and dots");
        Notification();
    }
}
