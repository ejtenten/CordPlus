using System;
using System.IO;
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

    T Find<T>(string name) where T : FrameworkElement
    {
        return (T)Scene.FindName(name);
    }

    internal BackgroundEditor(Composition current, double aspect, Action<Composition> commit)
    {
        save = commit;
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
        var opacity = Find<Slider>("OpacityControl");
        opacity.Value = draft.Opacity * 100;
        opacity.ValueChanged += (s, e) =>
        {
            draft.Opacity = Math.Round(opacity.Value) / 100;
            Find<TextBlock>("Percent").Text = Math.Round(opacity.Value) + "%";
            Preview.InvalidateVisual();
        };
        KeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape) Close();
            if (e.Key == Key.Delete && !Preview.IsMouseCaptured) Preview.Remove();
        };
        Refresh();
        FitWindow();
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
            Multiselect = true, Title = "Dodaj obrazy do tła",
            Filter = "Obrazy (*.png, *.jpg, *.jpeg, *.gif, *.bmp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp"
        };
        if (dialog.ShowDialog(this) == true) AddFiles(dialog.FileNames);
    }

    internal void AddFiles(string[] paths)
    {
        string error = null;
        int previous = draft.Pictures.Count;
        foreach (var path in paths)
        {
            if (draft.Pictures.Count == Composition.Limit)
            {
                error = "Dodano 10 obrazów. Pozostałe pliki pominięto.";
                break;
            }
            try { draft.Add(path); }
            catch (Exception ex)
            {
                error = ex is InvalidDataException ? ex.Message : "Nie można wczytać obrazu. Sprawdź format pliku.";
            }
        }
        if (previous != draft.Pictures.Count) Preview.Select(draft.Pictures[draft.Pictures.Count - 1]);
        if (error != null) Error(error);
    }

    internal void Error(string text)
    {
        var message = Find<TextBlock>("Message");
        message.Foreground = Brushes.LightSalmon;
        message.Text = text;
    }

    void Refresh()
    {
        int count = draft.Pictures.Count;
        bool full = count == Composition.Limit;
        Find<TextBlock>("Count").Text = count + " / " + Composition.Limit;
        Find<TextBlock>("Empty").Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Find<TextBlock>("Hint").Text = count == 0 ? "Obrazy są przechowywane tylko na tym komputerze." :
            "Przesuń obraz lub przeciągnij jego prawy dolny róg, aby zmienić rozmiar.";
        Find<Button>("Browse").IsEnabled = !full;
        Find<TextBlock>("UploadLabel").Text = full ? "Limit 10 obrazów" : "Wybierz obrazy";
        Find<TextBlock>("DropLabel").Text = full ? " · Usuń obraz, aby dodać kolejny" : " lub upuść je tutaj";
        Find<TextBlock>("Percent").Text = Math.Round(draft.Opacity * 100) + "%";
        Find<TextBlock>("Message").Text = "PNG, JPG, GIF (pierwsza klatka) lub BMP  ·  Do 32 MB na plik";
        Find<TextBlock>("Message").Foreground = Brushes.Silver;
        var strip = Find<StackPanel>("Thumbnails");
        strip.Children.Clear();
        foreach (var picture in draft.Pictures)
        {
            var item = new Button {
                Width = 41, Height = 36, Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "Wybierz i przenieś na wierzch",
                Content = new Border {
                    Width = 41, Height = 36, CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(2),
                    BorderBrush = picture == Preview.Selected ? Brushes.LightSteelBlue : Brushes.Transparent,
                    Background = new ImageBrush(picture.Image) { Stretch = Stretch.UniformToFill }
                }
            };
            item.Click += (s, e) => Preview.Select(picture);
            strip.Children.Add(item);
        }
    }

    void Apply()
    {
        try { save(draft); }
        catch (Exception)
        {
            Error("Nie udało się zapisać tła. Sprawdź miejsce na dysku i spróbuj ponownie.");
            return;
        }
        Close();
    }
}
