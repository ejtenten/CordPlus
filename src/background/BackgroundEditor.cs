using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

internal sealed class BackgroundEditor : Window
{
    internal readonly Grid Scene;
    internal readonly DiscordPreview Preview;
    readonly Composition draft;
    readonly Action<Composition> save;
    const int ThumbnailWidth = 36, ThumbnailGap = 5;
    readonly Slider opacity;
    readonly CheckBox sync;
    readonly TextBlock percent;
    int startIndex;
    double startX;

    T Find<T>(string name) where T : FrameworkElement
    {
        return (T)Scene.FindName(name);
    }

    internal BackgroundEditor(Composition current, ClientLayout layout, Action<Composition> commit)
    {
        save = commit;
        draft = current.Copy();
        foreach (var picture in draft.Pictures)
            if (picture.Animation != null) picture.Animation.SyncImage();
        using (var stream = typeof(BackgroundEditor).Assembly.GetManifestResourceStream("CordPlus.Background"))
            Scene = (Grid)XamlReader.Load(stream);
        Title = "ImageBackground · CordPlus";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0));
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SourceInitialized += (s, e) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(LockPosition);
        Preview = new DiscordPreview(draft, Refresh);
        PreviewMouseLeftButtonDown += (s, e) =>
        {
            if (Mouse.Captured == null && CloseOutside(e.GetPosition(Scene))) e.Handled = true;
        };
        Find<Border>("PreviewHost").Child = Preview;
        Find<Button>("CloseEditor").Click += (s, e) => Close();
        Find<Button>("Cancel").Click += (s, e) => Close();
        Find<Button>("Apply").Click += (s, e) => Apply();
        Find<Button>("Browse").Click += (s, e) => Browse();
        var strip = Find<StackPanel>("Thumbnails");
        strip.MouseMove += (s, e) =>
        {
            if (!strip.IsMouseCaptured) return;
            if (e.LeftButton != MouseButtonState.Pressed) strip.ReleaseMouseCapture();
            else DragThumbnail(e.GetPosition(strip).X);
        };
        strip.MouseLeftButtonUp += (s, e) =>
        {
            if (strip.IsMouseCaptured) strip.ReleaseMouseCapture();
        };
        var drop = Find<Grid>("DropArea");
        drop.DragOver += (s, e) =>
        {
            e.Effects = draft.Pictures.Count < Composition.Limit && e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy : DragDropEffects.None;
            Find<System.Windows.Shapes.Rectangle>("DropFrame").Opacity = .6;
            e.Handled = true;
        };
        drop.DragLeave += (s, e) => Find<System.Windows.Shapes.Rectangle>("DropFrame").Opacity = 1;
        drop.Drop += (s, e) =>
        {
            Find<System.Windows.Shapes.Rectangle>("DropFrame").Opacity = 1;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null) AddFiles(files);
            e.Handled = true;
        };
        opacity = Find<Slider>("OpacityControl");
        percent = Find<TextBlock>("Percent");
        sync = Find<CheckBox>("SyncOpacity");
        sync.IsChecked = draft.SyncOpacity;
        sync.Checked += SyncChanged;
        sync.Unchecked += SyncChanged;
        Find<Button>("Clear").Click += (s, e) =>
        {
            draft.Pictures.Clear();
            draft.Opacity = Composition.DefaultOpacity;
            Preview.ClearGuides();
            Preview.Select(null);
            sync.IsChecked = true;
        };
        KeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape) Close();
            if (e.Key == Key.Delete && !Preview.IsMouseCaptured) Preview.Remove();
        };
        Refresh();
        if (current.SkippedFiles)
            Error("Invalid or oversized files were skipped. Apply will remove them from this layout.");
        Content = new Viewbox {
            Child = Scene, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12)
        };
        SetClientLayout(layout);
    }

    internal bool CloseOutside(Point position)
    {
        if (new Rect(Scene.RenderSize).Contains(position)) return false;
        Close();
        return true;
    }

    // Block the system menu's Move command as well as title-bar dragging.
    static IntPtr LockPosition(IntPtr hwnd, int message, IntPtr command, IntPtr data, ref bool handled)
    {
        if (message == 0x0112 && (command.ToInt64() & 0xfff0) == 0xf010) handled = true;
        return IntPtr.Zero;
    }

    void SyncChanged(object sender, RoutedEventArgs e)
    {
        draft.SetSync(sync.IsChecked == true, Preview.Selected);
        RefreshOpacity();
        Preview.InvalidateVisual();
    }

    void RefreshOpacity()
    {
        opacity.IsEnabled = draft.SyncOpacity || Preview.Selected != null;
        // Selecting a layer reads its value without writing a new override.
        opacity.ValueChanged -= OpacityChanged;
        opacity.Value = Composition.SliderPercent(draft.OpacityFor(Preview.Selected));
        opacity.ValueChanged += OpacityChanged;
        percent.Text = opacity.IsEnabled ? opacity.Value + "%" : "—";
    }

    void OpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!opacity.IsEnabled) return;
        double value = 5 * Math.Round(e.NewValue / 5, MidpointRounding.AwayFromZero);
        if (value != e.NewValue)
        {
            opacity.Value = value;
            return;
        }
        if (draft.SyncOpacity) draft.Opacity = Composition.FromSlider(value);
        else Preview.Selected.IndividualOpacity = Composition.FromSlider(value);
        percent.Text = value + "%";
        Preview.InvalidateVisual();
    }

    internal void SetClientLayout(ClientLayout layout)
    {
        if (Preview.IsMouseCaptured || Preview.Client.Equals(layout)) return;
        Preview.Client = layout;
        Preview.InvalidateVisual();
        Find<TextBlock>("Estimate").Visibility = layout.Measured ? Visibility.Collapsed : Visibility.Visible;
        double aspect = layout.Size.Width / layout.Size.Height;
        double width = Math.Min(802, 535 * aspect), height = width / aspect;
        if (Preview.Width == width && Preview.Height == height) return;
        Preview.Width = width;
        Preview.Height = height;
        Preview.Clip = new RectangleGeometry(new Rect(0, 0, width, height), 8, 8);
    }

    void Browse()
    {
        var dialog = new OpenFileDialog {
            Multiselect = true, Title = "Add background images",
            Filter = "Images (*.png, *.jpg, *.jpeg, *.bmp, *.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif"
        };
        if (dialog.ShowDialog(this) == true) AddFiles(dialog.FileNames);
    }

    internal void AddFiles(string[] paths)
    {
        string error = null;
        Picture added = null;
        foreach (var path in paths)
        {
            if (draft.Pictures.Count == Composition.Limit)
            {
                error = "You can add up to 10 images. Extra files were skipped.";
                break;
            }
            try
            {
                byte[] bytes;
                using (var input = File.OpenRead(path))
                    bytes = Picture.ReadBytes(input, input.Length);
                added = draft.DecodeLayer(bytes);
                draft.Pictures.Add(added);
            }
            catch (Exception ex)
            {
                error = ex is InvalidDataException ? ex.Message : "Couldn’t load the image. Choose a PNG, JPG, BMP or GIF file.";
            }
        }
        if (added != null) Preview.Select(added);
        if (error != null) Error(error);
    }

    internal bool Animate(long now, ref long next, bool backgroundChanged)
    {
        bool changed = draft.Advance(now, ref next);
        if (changed || backgroundChanged) Preview.InvalidateVisual();
        return changed;
    }

    internal void Error(string text)
    {
        Find<TextBlock>("Message").Text = text;
    }

    internal void SelectThumbnail(Picture picture, double x)
    {
        startIndex = draft.Pictures.IndexOf(picture);
        startX = x;
        Preview.Select(picture, true);
    }

    internal void DragThumbnail(double x)
    {
        // Measure from the initial press, even when the strip rebuilds
        // after a swap. Cross half a slot before changing the order.
        int offset = (int)Math.Round((x - startX) / (ThumbnailWidth + ThumbnailGap));
        Preview.MoveLayer(startIndex + offset);
    }

    void Refresh()
    {
        RenderOptions.SetBitmapScalingMode(Preview, draft.Animated ? BitmapScalingMode.Linear : BitmapScalingMode.HighQuality);
        int count = draft.Pictures.Count;
        bool full = count == Composition.Limit;
        Find<TextBlock>("Count").Text = count + " / " + Composition.Limit;
        Find<TextBlock>("Empty").Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Find<Button>("Browse").IsEnabled = !full;
        Find<TextBlock>("UploadLabel").Text = full ? "10 image limit reached" : "Choose images";
        Find<TextBlock>("DropLabel").Text = full ? " · Remove an image to add another" : " or drop them here";
        RefreshOpacity();
        Find<TextBlock>("Message").Text = "";
        var strip = Find<StackPanel>("Thumbnails");
        strip.Children.Clear();
        foreach (var picture in draft.Pictures)
        {
            var item = new Button {
                Width = ThumbnailWidth, Height = 36, Margin = new Thickness(0, 0, ThumbnailGap, 0),
                ToolTip = "Click to select. Drag left or right to reorder.",
                Content = new Border {
                    Width = ThumbnailWidth, Height = 36, CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(2),
                    BorderBrush = picture == Preview.Selected ? Brushes.LightSteelBlue : Brushes.Transparent,
                    Background = new ImageBrush(picture.Image) { Stretch = Stretch.UniformToFill }
                }
            };
            item.PreviewMouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                double x = e.GetPosition(strip).X;
                // Capture on the stable strip, not a button replaced by Refresh.
                strip.CaptureMouse();
                SelectThumbnail(picture, x);
            };
            item.Click += (s, e) => Preview.Select(picture, true);
            strip.Children.Add(item);
        }
    }

    void Apply()
    {
        try { save(draft); }
        catch (Exception)
        {
            Error("Couldn’t save your background. Check your free disk space and try again.");
            return;
        }
        BackgroundSession.CloseApplied(this);
    }
}
