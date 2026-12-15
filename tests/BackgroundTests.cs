using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class BackgroundTests
{
    [STAThread]
    static void Main()
    {
        try { Run(); }
        catch (Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 1; }
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
    }

    static void Render(BackgroundEditor editor, string name)
    {
        var scene = editor.Scene;
        scene.UpdateLayout();
        scene.InvalidateMeasure();
        scene.InvalidateArrange();
        scene.Measure(new Size(scene.Width, double.PositiveInfinity));
        scene.Arrange(new Rect(scene.DesiredSize));
        scene.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)scene.Width, (int)Math.Ceiling(scene.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(scene);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create("build/background-" + name + ".png")) encoder.Save(file);
    }

    static void Click(BackgroundEditor editor, string name)
    {
        ((Button)editor.Scene.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static void CheckGif(string path)
    {
        // 3x1, red base, blue middle (restore previous), green right
        // (clear to transparent), then blue left plus transparent middle.
        byte[] gif = {
            71,73,70,56,57,97,3,0,1,0,241,0,0,0,0,0,255,0,0,0,0,255,0,255,0,
            33,249,4,5,4,0,0,0,44,0,0,0,0,3,0,1,0,0,2,3,12,195,20,0,
            33,249,4,13,7,0,0,0,44,1,0,0,0,1,0,1,0,0,2,2,84,1,0,
            33,249,4,9,5,0,0,0,44,2,0,0,0,1,0,1,0,0,2,2,92,1,0,
            33,249,4,5,4,0,0,0,44,0,0,0,0,2,0,1,0,0,2,2,20,81,0,59
        };
        string upload = path + ".gif";
        try
        {
            File.WriteAllBytes(upload, gif);
            using (var file = File.OpenWrite(upload)) file.SetLength(5 * 1024 * 1024 + 1);
            var editor = new BackgroundEditor(new Composition(), 16.0 / 9, value => value.Save(path));
            editor.AddFiles(new[] { upload });
            Check(editor.Preview.Selected == null &&
                ((TextBlock)editor.Scene.FindName("Message")).Text.Contains("5 MB"), "GIF over 5 MB");
            using (var file = File.OpenWrite(upload)) file.SetLength(5 * 1024 * 1024);
            editor.AddFiles(new[] { upload });
            Check(editor.Preview.Selected != null, "Exactly 5 MB is allowed");
            Click(editor, "Clear");
            File.WriteAllBytes(upload, gif);
            editor.AddFiles(new[] { upload });
            int wait = 160;
            editor.Advance(0, ref wait);
            Check(wait == 40, "GIF first delay");
            editor.Advance(40, ref wait);
            var pixels = new int[3];
            editor.Preview.Selected.Image.CopyPixels(pixels, 12, 0);
            Check(pixels[1] == unchecked((int)0xff0000ff), "GIF preview advances");
            Click(editor, "Apply");
            File.Delete(upload);
            var layout = Composition.Load(path);
            Check(layout.Pictures[0].Bytes.Length == gif.Length, "Preserve GIF bytes");
            int red = unchecked((int)0xffff0000), green = unchecked((int)0xff00ff00);
            int blue = unchecked((int)0xff0000ff);
            var expected = new[] {
                new[] {red, red, red}, new[] {red, blue, red},
                new[] {red, red, green}, new[] {blue, red, 0}, new[] {red, red, red}
            };
            int[] deadlines = {0, 40, 110, 160, 200};
            using (var memory = MemoryMappedFile.CreateNew(null, BackgroundSession.Capacity))
            using (var view = memory.CreateViewAccessor())
            {
                RenderTargetBitmap surface = null;
                for (int i = 0; i < deadlines.Length; i++)
                {
                    wait = 160;
                    if (i > 0) Check(!layout.Advance(deadlines[i] - 1, ref wait) && wait == 1, "Early GIF tick");
                    Check(layout.Advance(deadlines[i], ref wait) == (i > 0), "GIF deadline " + i);
                    layout.Pictures[0].Image.CopyPixels(pixels, 12, 0);
                    var last = surface;
                    BackgroundSession.Publish(view, layout, new Size(3, 1), new IntPtr(42), ref surface);
                    Check((last == null || last == surface) && view.ReadInt64(0) == 2 * (i + 1),
                          "Reuse animated render target and publish complete frames");
                    for (int x = 0; x < 3; x++)
                    {
                        Check(pixels[x] == expected[i][x], "GIF composite " + i + " pixel " + x);
                        for (int c = 0; c < 4; c++)
                        {
                            int channel = (pixels[x] >> (8 * c)) & 255;
                            int actual = view.ReadByte(BackgroundSession.Header + 4 * x + c);
                            Check(Math.Abs(actual - channel * .15) <= 1, "Published GIF opacity and disposal");
                        }
                    }
                }
            }
        }
        finally { if (File.Exists(upload)) File.Delete(upload); }
    }

    static void CheckLegacy(string path)
    {
        var image = File.ReadAllBytes("build/Logo.png");
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(0x01425043);
            writer.Write((byte)2);
            writer.Write(.85);
            foreach (int length in new[] { Picture.MaxBytes + 1, image.Length })
            {
                writer.Write(.5);
                writer.Write(.5);
                writer.Write(1.0);
                writer.Write(length);
                writer.Write(image);
                stream.Position += length - image.Length;
            }
        }
        var layout = Composition.Load(path);
        Check(layout.SkippedLargeFiles && layout.Pictures.Count == 1 && layout.SyncOpacity &&
              layout.EffectiveOpacity(layout.Pictures[0]) == .425,
              "Preserve valid images and slider value from older layouts");
        var editor = new BackgroundEditor(layout, 16.0 / 9, value => value.Save(path));
        Check(((TextBlock)editor.Scene.FindName("Message")).Text.Contains("5 MB"), "Warn about skipped images");
        Click(editor, "Cancel");
        Check(Composition.Load(path).SkippedLargeFiles, "Cancel never overwrites an older layout");
    }

    static void CheckLayerPixels(Composition layout, double first, double second)
    {
        var area = new Size(256, 128);
        using (var file = MemoryMappedFile.CreateNew(null, BackgroundSession.Capacity))
        using (var view = file.CreateViewAccessor())
        {
            BackgroundSession.Publish(view, layout, area, new IntPtr(42));
            for (int i = 0; i < 2; i++)
            {
                var rect = layout.Pictures[i].Bounds(area);
                int x = (int)(rect.Left + rect.Width / 2), y = (int)(rect.Top + rect.Height / 2);
                int alpha = view.ReadByte(BackgroundSession.Header + 4 * (y * 256 + x) + 3);
                Check(Math.Abs(alpha - 255 * (i == 0 ? first : second)) <= 1, "Published layer opacity " + i);
            }
        }
    }

    static void CheckSync(string path)
    {
        var original = new Composition { Opacity = .40 };
        var editor = new BackgroundEditor(original, 16.0 / 9, value => value.Save(path));
        var sync = (CheckBox)editor.Scene.FindName("SyncOpacity");
        var slider = (Slider)editor.Scene.FindName("OpacityControl");
        var percent = (TextBlock)editor.Scene.FindName("Percent");
        var strip = (StackPanel)editor.Scene.FindName("Thumbnails");
        Check(sync.IsChecked == true && slider.Value == 40, "Start synced");
        editor.AddFiles(new[] { "assets/Phoenix.jpg" });
        var left = editor.Preview.Selected;
        left.Scale = .48;
        left.X = 0;
        sync.IsChecked = false;
        slider.Value = 24;
        editor.AddFiles(new[] { "build/Logo.png" });
        var right = editor.Preview.Selected;
        right.Scale = .48;
        right.X = 1;
        Check(slider.Value == 40, "New images start at the shared setting");
        editor.Preview.Select(left);
        sync.IsChecked = true;
        Check(slider.Value == 24, "Sync picks the selected value over the old shared setting");
        slider.Value = 90;
        editor.Preview.Select(right);
        Check(slider.Value == 90, "Selection keeps the synced slider stable");
        sync.IsChecked = false;
        Check(slider.Value == 40, "Sync preserves untouched layer values");
        slider.Value = 80;
        Render(editor, "individual");
        ((Button)strip.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(slider.Value == 24 && percent.Text == "24%", "Thumbnail restores individual slider");
        editor.Preview.Select(null);
        Check(!slider.IsEnabled, "No individual slider without a selection");
        editor.Preview.Select(right);
        Check(slider.IsEnabled && slider.Value == 80, "Canvas selection restores slider");
        editor.SelectThumbnail(right, 60);
        editor.DragThumbnail(19);
        Click(editor, "Apply");
        var separate = Composition.Load(path);
        Check(!separate.SyncOpacity && separate.Pictures[0].IndividualOpacity == .80 &&
              separate.Pictures[1].IndividualOpacity == .24, "Individual values follow reordered pictures");
        CheckLayerPixels(separate, .40, .12);

        editor = new BackgroundEditor(separate, 16.0 / 9, value => value.Save(path));
        sync = (CheckBox)editor.Scene.FindName("SyncOpacity");
        slider = (Slider)editor.Scene.FindName("OpacityControl");
        Check(sync.IsChecked == false && slider.Value == 24, "Reopen in individual mode");
        sync.IsChecked = true;
        Check(slider.Value == 24, "Sync takes the selected opacity");
        slider.Value = 60;
        editor.Preview.Select(null);
        Check(slider.IsEnabled && slider.Value == 60, "Synced slider works without a selection");
        Click(editor, "Apply");
        var shared = Composition.Load(path);
        Check(shared.SyncOpacity && shared.Opacity == .60, "Persist sync");
        CheckLayerPixels(shared, .30, .30);

        editor = new BackgroundEditor(shared, 16.0 / 9, value => value.Save(path));
        sync = (CheckBox)editor.Scene.FindName("SyncOpacity");
        slider = (Slider)editor.Scene.FindName("OpacityControl");
        sync.IsChecked = false;
        Check(slider.Value == 24, "Restore individual opacity after syncing and saving");
        editor.Preview.Remove();
        Check(slider.Value == 80, "Removal restores the remaining layer's opacity");
        slider.Value = 100;
        Click(editor, "Clear");
        Check(sync.IsChecked == true && slider.IsEnabled && slider.Value == 30, "Clear restores sync");
        Click(editor, "Cancel");
        Check(shared.SyncOpacity && shared.Pictures[0].IndividualOpacity == .80 && shared.Pictures.Count == 2 &&
              Composition.Load(path).SyncOpacity, "Cancel leaves applied layer settings alone");
    }

    internal static void Run()
    {
        string path = Path.GetFullPath(@"build\" + Guid.NewGuid().ToString("N") + ".cpb");
        try
        {
            CheckGif(path);
            CheckLegacy(path);
            CheckSync(path);
            File.Delete(path);
            var current = new Composition();
            var editor = new BackgroundEditor(current, 16.0 / 9, value => value.Save(path));
            var opacity = (Slider)editor.Scene.FindName("OpacityControl");
            Check((string)((Button)editor.Scene.FindName("Clear")).Content == "Clear" &&
                  (string)((Button)editor.Scene.FindName("Cancel")).Content == "Cancel" &&
                  (string)((Button)editor.Scene.FindName("Apply")).Content == "Apply" &&
                  ((TextBlock)editor.Scene.FindName("Message")).Text.Length == 0, "English editor and empty header");
            Check(opacity.Minimum == 1 && opacity.Maximum == 100 && opacity.Value == 30 &&
                  current.EffectiveOpacity() == .15, "Slider range and default opacity");
            Check(new Composition { Opacity = .01 }.EffectiveOpacity() == .01 &&
                  new Composition { Opacity = 1 }.EffectiveOpacity() == .5, "Actual opacity limits");
            Render(editor, "empty");
            editor.AddFiles(new[] { "README.md" });
            Check(editor.Preview.Selected == null, "Reject non-images");
            editor.AddFiles(new[] { "assets/Phoenix.jpg" });
            var preview = editor.Preview;
            var picture = preview.Selected;
            Size area = preview.RenderSize;
            Rect initial = picture.Bounds(area);
            Check((Math.Abs(initial.Width - area.Width) < .001 ||
                   Math.Abs(initial.Height - area.Height) < .001) &&
                  initial.Width <= area.Width + .001 && initial.Height <= area.Height + .001,
                  "Fit the first image without cropping");
            Render(editor, "fit");
            preview.Drag(initial, new Vector(-200, -100), true);
            Rect reduced = picture.Bounds(area);
            Check(Math.Abs(reduced.Left - initial.Left) < .001 && Math.Abs(reduced.Top - initial.Top) < .001 &&
                reduced.Height < initial.Height && Math.Abs(reduced.Width / reduced.Height -
                    initial.Width / initial.Height) < .001, "Proportional resize with fixed top left");
            double x = (area.Width - reduced.Width) / 2, y = (area.Height - reduced.Height) / 2;
            preview.Drag(reduced, new Point(x - 3, 5) - reduced.TopLeft, false);
            Check(preview.VerticalGuide && !preview.HorizontalGuide && picture.X == .5 && picture.Y == 0,
                "X guide and top snap");
            preview.Drag(reduced, new Point(2 * x - 5, y + 3) - reduced.TopLeft, false);
            Check(!preview.VerticalGuide && preview.HorizontalGuide && picture.X == 1 && picture.Y == .5,
                "Y guide and right snap");
            preview.Drag(reduced, new Point(2, 2 * y - 3) - reduced.TopLeft, false);
            Check(picture.X == 0 && picture.Y == 1 &&
                  !preview.VerticalGuide && !preview.HorizontalGuide, "Bottom and left edges, no guides");
            preview.Drag(reduced, new Point(x, y) - reduced.TopLeft, false);
            Check(preview.VerticalGuide && preview.HorizontalGuide, "Both guides");
            Render(editor, "center");
            preview.Drag(reduced, new Point(x + 13, y + 13) - reduced.TopLeft, false);
            Check(!preview.VerticalGuide && !preview.HorizontalGuide, "Unsnapped guides");
            preview.Drag(reduced, new Point(x, y) - reduced.TopLeft, false);
            preview.ClearGuides();
            Check(!preview.VerticalGuide && !preview.HorizontalGuide, "Release hides both guides");
            Render(editor, "placed");
            Check(!File.Exists(path) && current.Pictures.Count == 0, "Draft only");
            Click(editor, "Apply");
            current = Composition.Load(path);
            Check(current.Pictures.Count == 1 && current.Pictures[0].Scale == picture.Scale &&
                  current.Pictures[0].X == .5, "Persist placement");
            editor = new BackgroundEditor(current, 16.0 / 9, value => value.Save(path));
            string[] more = new string[10];
            for (int i = 0; i < more.Length; ++i) more[i] = "build/Logo.png";
            editor.AddFiles(more);
            Render(editor, "full");
            Check(!((Button)editor.Scene.FindName("Browse")).IsEnabled && editor.Preview.Selected.Scale == 1 &&
                  ((StackPanel)editor.Scene.FindName("Thumbnails")).Children.Count == 10, "10 image cap");
            var strip = (StackPanel)editor.Scene.FindName("Thumbnails");
            var controls = (StackPanel)((Slider)editor.Scene.FindName("OpacityControl")).Parent;
            Check(strip.TranslatePoint(new Point(strip.ActualWidth, 0), editor.Scene).X <
                  controls.TranslatePoint(new Point(), editor.Scene).X, "Ten thumbnails fit beside opacity and sync");
            ((Button)strip.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var selected = editor.Preview.Selected;
            Check(selected.Scale == picture.Scale, "Select bottom layer");
            ((Button)strip.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(editor.Preview.Selected == selected, "Click leaves order unchanged");
            editor.SelectThumbnail(selected, 12);
            editor.DragThumbnail(22);
            editor.DragThumbnail(110);
            ((Button)strip.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(editor.Preview.Selected == selected, "Reorder to the right");
            editor.SelectThumbnail(selected, 107);
            editor.DragThumbnail(-30);
            ((Button)strip.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(editor.Preview.Selected == selected, "Reorder to the left");
            editor.Preview.Remove();
            Check(((Button)editor.Scene.FindName("Browse")).IsEnabled, "Removal restores upload");
            opacity = (Slider)editor.Scene.FindName("OpacityControl");
            opacity.Value = 100;
            Click(editor, "Clear");
            Check(editor.Preview.Selected == null && strip.Children.Count == 0 && opacity.Value == 30 &&
                  ((TextBlock)editor.Scene.FindName("Percent")).Text == "30%", "Clear resets draft");
            Click(editor, "Cancel");
            Check(Composition.Load(path).Pictures.Count == 1 && current.Pictures.Count == 1,
                  "Cancel preserves saved layout");
            editor = new BackgroundEditor(current, 16.0 / 9, value => value.Save(path));
            editor.AddFiles(new[] { "build/Logo.png" });
            editor.SelectThumbnail(editor.Preview.Selected, 60);
            editor.DragThumbnail(10);
            ((Slider)editor.Scene.FindName("OpacityControl")).Value = 100;
            Render(editor, "layers");
            Click(editor, "Apply");
            var reordered = Composition.Load(path);
            Check(reordered.Pictures.Count == 2 && reordered.Pictures[1].Scale == picture.Scale &&
                  reordered.EffectiveOpacity() == .5, "Persist dragged layer order and 100% slider");
            editor = new BackgroundEditor(current, 16.0 / 9, value => value.Save(path));
            Click(editor, "Clear");
            Click(editor, "Apply");
            Check(Composition.Load(path).Pictures.Count == 0 && Composition.Load(path).Opacity == .30,
                  "Apply persists an empty layout");
            var target = BackgroundSession.Target(7680, 4320);
            Check(target.Width == 3840 && target.Height == 2160, "Bound texture allocation");
            using (var file = MemoryMappedFile.CreateNew(null, BackgroundSession.Capacity))
            using (var view = file.CreateViewAccessor())
            {
                var window = new IntPtr(123456);
                BackgroundSession.Publish(view, current, new Size(800, 450), window);
                int alpha = BackgroundSession.Header + 3;
                Check(view.ReadInt64(0) == 2 && view.ReadInt32(8) == 800 && view.ReadInt32(12) == 450 &&
                    view.ReadInt64(16) == window.ToInt64() && view.ReadByte(alpha) == 0 &&
                    view.ReadByte(alpha + (225 * 800 + 400) * 4) > 0,
                    "Published main window, image, transparent margin and no mockup");
                BackgroundSession.Publish(view, new Composition(), new Size(800, 450), window);
                Check(view.ReadInt64(0) == 4 && view.ReadInt64(8) == 0, "Clear texture");
                // Recreate a square picture at 85% in a wide client, without
                // any personal files. Sample all four corners and the center.
                var square = new Composition { Opacity = .85 };
                var pixels = new byte[300 * 300 * 3];
                var image = BitmapSource.Create(300, 300, 96, 96, PixelFormats.Bgr24, null, pixels, 900);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using (var stream = new MemoryStream())
                {
                    png.Save(stream);
                    square.Pictures.Add(new Picture(stream.ToArray()));
                }
                BackgroundSession.Publish(view, square, new Size(2554, 1376), window);
                foreach (int row in new[] { 4, 688, 1371 })
                {
                    foreach (int col in new[] { 593, 1277, 1960 })
                        Check(Math.Abs(view.ReadByte(alpha + (row * 2554 + col) * 4) - 108) <= 1,
                            "85% slider gives 42.5% throughout the fitted square");
                    Check(view.ReadByte(alpha + (row * 2554 + 580) * 4) == 0 &&
                          view.ReadByte(alpha + (row * 2554 + 1974) * 4) == 0, "Transparent side margins");
                }
            }
            Console.WriteLine("OK  ImageBackground GIF playback, 5 MB, synced and individual opacity, layers, reset, fit, snap, save and BGRA");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
