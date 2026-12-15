using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    bool importing, closed;

    T Find<T>(string name) where T : FrameworkElement
    {
        return (T)Scene.FindName(name);
    }

    internal BackgroundEditor(Composition current, double aspect, Action<Composition> commit)
    {
        save = commit;
        Closed += (s, e) => closed = true;
        draft = current.Copy();
        using (var stream = typeof(BackgroundEditor).Assembly.GetManifestResourceStream("CordPlus.Background"))
            Scene = (Grid)XamlReader.Load(stream);
        Title = "ImageBackground · CordPlus";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Preview = new DiscordPreview(draft, Refresh);
        Preview.Width = Math.Min(802, 535 * aspect);
        Preview.Height = Preview.Width / aspect;
        Preview.Clip = new RectangleGeometry(new Rect(0, 0, Preview.Width, Preview.Height), 8, 8);
        Find<Border>("PreviewHost").Child = Preview;
        Find<Grid>("Header").MouseLeftButtonDown += (s, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
        };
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
        if (current.SkippedLargeFiles)
            Error("Files over 5 MB were skipped. Applying this layout will remove them from your background.");
        FitWindow();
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
        opacity.Value = Math.Round(draft.OpacityFor(Preview.Selected) * 100);
        opacity.ValueChanged += OpacityChanged;
        percent.Text = opacity.IsEnabled ? opacity.Value + "%" : "—";
    }

    void OpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!opacity.IsEnabled) return;
        double value = Math.Round(e.NewValue);
        if (draft.SyncOpacity) draft.Opacity = value / 100;
        else Preview.Selected.IndividualOpacity = value / 100;
        percent.Text = value + "%";
        Preview.InvalidateVisual();
    }

    void FitWindow()
    {
        Scene.Measure(new Size(Scene.Width, double.PositiveInfinity));
        Rect work = SystemParameters.WorkArea;
        double scale = Math.Min(1, Math.Min((work.Width - 24) / Scene.Width,
                                             (work.Height - 24) / Scene.DesiredSize.Height));
        Width = Math.Ceiling(Scene.Width * scale);
        Height = Math.Ceiling(Scene.DesiredSize.Height * scale);
        Content = new Viewbox { Child = Scene, Stretch = Stretch.Uniform };
    }

    void Browse()
    {
        var dialog = new OpenFileDialog {
            Multiselect = true, Title = "Add background images",
            Filter = "Images (*.png, *.jpg, *.jpeg, *.gif, *.bmp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp"
        };
        if (dialog.ShowDialog(this) == true) AddFiles(dialog.FileNames);
    }

    internal async void AddFiles(string[] paths)
    {
        if (importing || closed) return;
        string error = null;
        int previous = draft.Pictures.Count;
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
                if (GifImport.Candidate(bytes))
                {
                    importing = true;
                    Find<Grid>("DropArea").IsEnabled = false;
                    Find<Button>("Clear").IsEnabled = Find<Button>("Apply").IsEnabled = false;
                    Find<TextBlock>("UploadLabel").Text = "Optimizing GIF…";
                    Find<TextBlock>("DropLabel").Text = "";
                    bytes = await Task.Run(() => GifImport.Compress(bytes));
                    if (closed) return;
                }
                draft.Pictures.Add(new Picture(bytes));
            }
            catch (Exception ex)
            {
                error = ex is InvalidDataException ? ex.Message : "Couldn’t load the image. Choose a PNG, JPG, GIF or BMP file.";
            }
        }
        if (importing)
        {
            importing = false;
            Find<Grid>("DropArea").IsEnabled = true;
            Find<Button>("Clear").IsEnabled = Find<Button>("Apply").IsEnabled = true;
            Refresh();
        }
        if (previous != draft.Pictures.Count && draft.Pictures.Count != 0)
            Preview.Select(draft.Pictures[draft.Pictures.Count - 1]);
        if (error != null) Error(error);
    }

    internal void Error(string text)
    {
        Find<TextBlock>("Message").Text = text;
    }

    internal void Advance(long now, ref int wait, bool appliedFrameChanged = false)
    {
        if (draft.Advance(now, ref wait) || appliedFrameChanged) Preview.InvalidateVisual();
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
        Close();
    }
}
