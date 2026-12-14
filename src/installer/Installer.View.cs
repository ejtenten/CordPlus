using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed partial class Installer
{
    internal Grid Scene { get; private set; }
    Button primary, remove, closeButton;
    StackPanel actions, dots;
    TextBlock heading, detail;

    internal static BitmapImage ImageResource(string name)
    {
        using (var stream = typeof(Installer).Assembly.GetManifestResourceStream(name))
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
    }

    void CreateView()
    {
        using (var stream = typeof(Installer).Assembly.GetManifestResourceStream("CordPlus.View")) Scene =
            (Grid)XamlReader.Load(stream);

        Title = "CordPlus";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(48, 10, 15));
        double scale = Math.Min(1,
            Math.Min(SystemParameters.WorkArea.Width / Scene.Width,
                SystemParameters.WorkArea.Height / Scene.Height));
        Width = Scene.Width * scale;
        Height = Scene.Height * scale;
        Content = new Viewbox { Child = Scene };
        Icon = ImageResource("CordPlus.Logo");
        ((Image)Scene.FindName("Logo")).Source = Icon;
        ((Image)Scene.FindName("Backdrop")).Source = ImageResource("CordPlus.Backdrop");
        ((TextBlock)Scene.FindName("Version")).Text = "v" + Phoenix.Display(Phoenix.VersionNumber);
        primary = (Button)Scene.FindName("Primary");
        remove = (Button)Scene.FindName("Remove");
        closeButton = (Button)Scene.FindName("CloseWindow");
        actions = (StackPanel)Scene.FindName("Actions");
        dots = (StackPanel)Scene.FindName("Dots");
        heading = (TextBlock)Scene.FindName("Heading");
        detail = (TextBlock)Scene.FindName("Detail");
        ((Button)Scene.FindName("Minimize")).Click += (s, e) => WindowState = WindowState.Minimized;
        closeButton.Click += (s, e) => Close();
        MouseLeftButtonDown += (s, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        };
        KeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape && !applying)
                Close();
        };
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        int round = 2;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
    }
}
