using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class BackgroundTests
{
    static readonly ClientLayout Desktop = ClientLayout.Estimate(new Size(1920, 1080), 1);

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

    static void CheckPanels(string path)
    {
        var client = new Size(2090, 1376);
        var window = new IntPtr(42);
        ClientLayout panels;
        using (var file = MemoryMappedFile.CreateNew(null, BadgeView.Capacity))
        using (var view = file.CreateViewAccessor())
        {
            const int pos = 80 + 24 * 4096;
            view.Write(pos + 8, 1L);
            view.Write(pos + 16, window.ToInt64());
            view.Write(pos + 24, 2090);
            view.Write(pos + 28, 1376);
            view.Write(pos + 32, 68f);
            view.Write(pos + 36, 438f);
            view.Write(pos + 40, 1760f);
            view.Write(pos + 44, 40f);
            view.Write(pos + 48, 102f);
            Check(!ClientLayout.TryRead(view, window, client, out panels), "Reject torn panel measurements");
            view.Write(pos + 8, 2L);
            Check(!ClientLayout.TryRead(view, new IntPtr(43), client, out panels) &&
                  !ClientLayout.TryRead(view, window, Desktop.Size, out panels), "Ignore other windows and old sizes");
            Check(ClientLayout.TryRead(view, window, new Size(1045, 688), out panels) &&
                panels.Chat == 438 && panels.Members == 1760 && panels.Top == 40 && panels.Header == 102,
                "Panel edges in renderer pixels on a scaled monitor");
        }
        var editor = new BackgroundEditor(new Composition(), Desktop, value => value.Save(path));
        editor.SetClientLayout(panels);
        Render(editor, "panels");
        var preview = editor.Preview;
        var area = preview.RenderSize;
        Check(Math.Abs(area.Width / area.Height - client.Width / client.Height) < .00001 &&
            ((TextBlock)editor.Scene.FindName("Estimate")).Visibility == Visibility.Collapsed, "Live preview aspect");
        editor.AddFiles(new[] { "assets/Phoenix.jpg" });
        var image = preview.Selected;
        image.X = image.Y = 0;
        var start = image.Bounds(area);
        double rail = area.Width * 68 / client.Width;
        preview.Drag(start, new Vector(rail + 2 - start.Width, 0), true);
        Check(Math.Abs(image.Bounds(area).Right - rail - 2) < .001, "No automatic snap to panels");
        preview.Drag(start, new Vector(rail - start.Width, area.Height - start.Height), true);
        Render(editor, "rail");
        Click(editor, "Apply");
        var saved = Composition.Load(path);
        Check(Math.Abs(saved.Pictures[0].Bounds(client).Right - 68) < .001, "Exact narrow rail after Apply");
        using (var file = MemoryMappedFile.CreateNew(null, BackgroundSession.Capacity))
        using (var view = file.CreateViewAccessor())
        {
            BackgroundSession.Publish(view, saved, client, window);
            int edge = BackgroundSession.Header + 4 * (688 * 2090 + 68) + 3;
            Check(view.ReadByte(edge - 4) > 0 && view.ReadByte(edge) == 0, "Wallpaper ends at server divider");
        }
        editor = new BackgroundEditor(saved, panels, value => { throw new IOException(); });
        panels.Members = client.Width;
        panels.Chat = 340;
        editor.SetClientLayout(panels);
        Render(editor, "no-members");
        Check(editor.Preview.Client.Members == 2090 && editor.Preview.Client.Chat == 340,
            "Update columns without resizing window");
        bool closed = false;
        editor.Closed += (s, e) => closed = true;
        Click(editor, "Apply");
        Check(!closed && ((TextBlock)editor.Scene.FindName("Message")).Text.Length > 0,
            "Failed Apply leaves the editor open");
        Click(editor, "Cancel");
    }

    static void CheckApplyWindow()
    {
        var owner = new Window {
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            WindowStyle = WindowStyle.None, AllowsTransparency = true,
            Width = 200, Height = 200
        };
        owner.Show();
        try
        {
            foreach (var state in new[] { WindowState.Normal, WindowState.Maximized })
            {
                owner.WindowState = state;
                bool saved = false;
                var editor = new BackgroundEditor(new Composition(), Desktop, value => saved = true) {
                    ShowActivated = false, Opacity = 0
                };
                new WindowInteropHelper(editor).Owner = new WindowInteropHelper(owner).Handle;
                BackgroundSession.FitEditor(editor, new WindowInteropHelper(owner).Handle);
                editor.Show();
                if (state == WindowState.Normal)
                {
                    Check(Math.Abs(editor.Width - owner.ActualWidth) < 2 &&
                          Math.Abs(editor.Height - owner.ActualHeight) < 2, "Editor fits the client");
                    owner.Left += 30;
                    owner.Width += 100;
                    BackgroundSession.FitEditor(editor, new WindowInteropHelper(owner).Handle);
                    Check(Math.Abs(editor.Left - owner.Left) < 2 && Math.Abs(editor.Width - owner.Width) < 2,
                          "Editor tracks moving and resizing the client");
                }
                Click(editor, "Apply");
                Check(saved && !editor.IsVisible && owner.IsVisible && owner.WindowState == state,
                    "Apply preserves the owner window state");
            }
        }
        finally { owner.Close(); }
        using (var file = MemoryMappedFile.CreateNew(null, BadgeView.Capacity))
        using (var view = file.CreateViewAccessor())
        {
            Check(BackgroundSession.EditorRequested(view, 1, 0, false), "New editor request");
            Check(!BackgroundSession.EditorRequested(view, 1, 1, false), "Do not reopen after Cancel");
            view.Write(BadgeView.EditorClosed, 1);
            Check(!BackgroundSession.EditorRequested(view, 1, 1, true), "Settings closed while editing");
            Check(!BackgroundSession.EditorRequested(view, 1, 0, false), "Settings closed before helper startup");
            Check(BackgroundSession.EditorRequested(view, 2, 1, false), "Fresh request after settings reopen");
        }
    }

    static byte[] Sample(BitmapEncoder encoder)
    {
        var pixel = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr24, null, new byte[3], 3);
        encoder.Frames.Add(BitmapFrame.Create(pixel));
        using (var stream = new MemoryStream())
        {
            encoder.Save(stream);
            return stream.ToArray();
        }
    }

    static void CheckJpegMetadata(string path)
    {
        // A valid JPEG with an EXIF marker but an empty TIFF header.
        byte[] jpeg = Sample(new JpegBitmapEncoder());
        byte[] marker = { 0xff, 0xe1, 0, 52, (byte)'E', (byte)'x', (byte)'i', (byte)'f' };
        int markerSize = marker[3] + 2;
        byte[] photo = new byte[jpeg.Length + markerSize];
        Array.Copy(jpeg, photo, 2);
        Array.Copy(marker, 0, photo, 2, marker.Length);
        Array.Copy(jpeg, 2, photo, 2 + markerSize, jpeg.Length - 2);

        string upload = path + ".jpg";
        try
        {
            File.WriteAllBytes(upload, photo);
            var editor = new BackgroundEditor(new Composition(), Desktop, value => value.Save(path));
            editor.AddFiles(new[] { upload });
            Check(editor.Preview.Selected != null && ((TextBlock)editor.Scene.FindName("Message")).Text == "",
                "Import JPEG with unreadable EXIF metadata");
            Click(editor, "Apply");
            var saved = Composition.Load(path);
            Check(saved.Pictures.Count == 1 && saved.Pictures[0].Image.PixelWidth == 1 &&
                  saved.Pictures[0].Bytes.SequenceEqual(photo),
                  "Reopen JPEG without rewriting the original bytes");
        }
        finally { if (File.Exists(upload)) File.Delete(upload); }
    }

    static void CheckFormats(string path)
    {
        string upload = path + ".bmp";
        var editor = new BackgroundEditor(new Composition(), Desktop, value => value.Save(path));
        var message = (TextBlock)editor.Scene.FindName("Message");
        try
        {
            File.WriteAllBytes(upload, Sample(new TiffBitmapEncoder()));
            editor.AddFiles(new[] { upload });
            Check(editor.Preview.Selected == null && message.Text.Contains("PNG, JPG or BMP"),
                "Reject unsupported content even with a supported extension");
            File.WriteAllBytes(upload, Sample(new BmpBitmapEncoder()));
            using (var file = File.OpenWrite(upload)) file.SetLength(Picture.MaxBytes + 1);
            editor.AddFiles(new[] { upload });
            Check(editor.Preview.Selected == null && message.Text.Contains("5 MB"), "Reject oversized uploads");
            using (var file = File.OpenWrite(upload)) file.SetLength(Picture.MaxBytes);
            editor.AddFiles(new[] { upload });
            Check(editor.Preview.Selected != null && message.Text.Length == 0, "Accept BMP at exactly 5 MB");
        }
        finally
        {
            Click(editor, "Cancel");
            if (File.Exists(upload)) File.Delete(upload);
        }
    }

    static void CheckLegacy(string path)
    {
        var image = File.ReadAllBytes("build/Logo.png");
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(0x01425043);
            writer.Write((byte)3);
            writer.Write(.85);
            foreach (var bytes in new[] { new byte[Picture.MaxBytes + 1], Sample(new TiffBitmapEncoder()), image })
            {
                writer.Write(.5);
                writer.Write(.5);
                writer.Write(1.0);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
        }
        var layout = Composition.Load(path);
        Check(layout.SkippedFiles && layout.Pictures.Count == 1 && layout.SyncOpacity &&
              layout.EffectiveOpacity(layout.Pictures[0]) == .30,
              "Preserve valid images and clamp old slider values");
        var editor = new BackgroundEditor(layout, Desktop, value => value.Save(path));
        Check(((TextBlock)editor.Scene.FindName("Message")).Text.Contains("5 MB"), "Warn about skipped images");
        Click(editor, "Cancel");
        Check(Composition.Load(path).SkippedFiles, "Cancel never overwrites an older layout");
        editor = new BackgroundEditor(layout, Desktop, value => value.Save(path));
        Click(editor, "Apply");
        layout = Composition.Load(path);
        Check(!layout.SkippedFiles && layout.Pictures.Count == 1, "Apply saves only supported layers");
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
        var original = new Composition { Opacity = .36 };
        var editor = new BackgroundEditor(original, Desktop, value => value.Save(path));
        var sync = (CheckBox)editor.Scene.FindName("SyncOpacity");
        var slider = (Slider)editor.Scene.FindName("OpacityControl");
        var percent = (TextBlock)editor.Scene.FindName("Percent");
        var strip = (StackPanel)editor.Scene.FindName("Thumbnails");
        Check(sync.IsChecked == true && slider.Value == 60, "Start synced");
        editor.AddFiles(new[] { "assets/Phoenix.jpg" });
        var left = editor.Preview.Selected;
        left.Scale = .48;
        left.X = 0;
        sync.IsChecked = false;
        slider.Value = 24;
        Check(slider.Value == 25 && percent.Text == "25%", "Round to a five-percent step");
        editor.AddFiles(new[] { "build/Logo.png" });
        var right = editor.Preview.Selected;
        right.Scale = .48;
        right.X = 1;
        Check(slider.Value == 60, "New images start at the shared setting");
        editor.Preview.Select(left);
        sync.IsChecked = true;
        Check(slider.Value == 25, "Sync picks the selected value over the old shared setting");
        slider.Value = 90;
        editor.Preview.Select(right);
        Check(slider.Value == 90, "Selection keeps the synced slider stable");
        sync.IsChecked = false;
        Check(slider.Value == 60, "Sync preserves untouched layer values");
        slider.Value = 80;
        Render(editor, "individual");
        ((Button)strip.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(slider.Value == 25 && percent.Text == "25%", "Thumbnail restores individual slider");
        editor.Preview.Select(null);
        Check(!slider.IsEnabled, "No individual slider without a selection");
        editor.Preview.Select(right);
        Check(slider.IsEnabled && slider.Value == 80, "Canvas selection restores slider");
        editor.SelectThumbnail(right, 60);
        editor.DragThumbnail(19);
        Click(editor, "Apply");
        var separate = Composition.Load(path);
        Check(!separate.SyncOpacity && separate.Pictures[0].IndividualOpacity == .48 &&
              separate.Pictures[1].IndividualOpacity == Composition.FromSlider(25), "Individual values follow reordered pictures");
        CheckLayerPixels(separate, .24, .0805555556);

        editor = new BackgroundEditor(separate, Desktop, value => value.Save(path));
        sync = (CheckBox)editor.Scene.FindName("SyncOpacity");
        slider = (Slider)editor.Scene.FindName("OpacityControl");
        Check(sync.IsChecked == false && slider.Value == 25, "Reopen in individual mode");
        sync.IsChecked = true;
        Check(slider.Value == 25, "Sync takes the selected opacity");
        slider.Value = 100;
        editor.Preview.Select(null);
        Check(slider.IsEnabled && slider.Value == 100, "Synced slider works without a selection");
        Click(editor, "Apply");
        var shared = Composition.Load(path);
        Check(shared.SyncOpacity && shared.Opacity == .60, "Persist sync");
        CheckLayerPixels(shared, .30, .30);

        editor = new BackgroundEditor(shared, Desktop, value => value.Save(path));
        sync = (CheckBox)editor.Scene.FindName("SyncOpacity");
        slider = (Slider)editor.Scene.FindName("OpacityControl");
        sync.IsChecked = false;
        Check(slider.Value == 25, "Restore individual opacity after syncing and saving");
        editor.Preview.Remove();
        Check(slider.Value == 80, "Removal restores the remaining layer's opacity");
        slider.Value = 100;
        Click(editor, "Clear");
        Check(sync.IsChecked == true && slider.IsEnabled && slider.Value == 50, "Clear restores sync");
        Click(editor, "Cancel");
        Check(shared.SyncOpacity && shared.Pictures[0].IndividualOpacity == .48 && shared.Pictures.Count == 2 &&
              Composition.Load(path).SyncOpacity, "Cancel leaves applied layer settings alone");
    }

    internal static void Run()
    {
        string path = Path.GetFullPath(@"build\" + Guid.NewGuid().ToString("N") + ".cpb");
        try
        {
            CheckPanels(path);
            CheckApplyWindow();
            CheckFormats(path);
            CheckJpegMetadata(path);
            CheckLegacy(path);
            CheckSync(path);
            File.Delete(path);
            var current = new Composition();
            var editor = new BackgroundEditor(current, Desktop, value => value.Save(path));
            var opacity = (Slider)editor.Scene.FindName("OpacityControl");
            Check((string)((Button)editor.Scene.FindName("Clear")).Content == "Clear" &&
                  (string)((Button)editor.Scene.FindName("Cancel")).Content == "Cancel" &&
                  (string)((Button)editor.Scene.FindName("Apply")).Content == "Apply" &&
                  ((TextBlock)editor.Scene.FindName("Message")).Text.Length == 0, "English editor without warning");
            Check(opacity.Minimum == 5 && opacity.TickFrequency == 5 && opacity.IsSnapToTickEnabled &&
                  opacity.SmallChange == 5 && opacity.LargeChange == 5 && opacity.Maximum == 100 && opacity.Value == 50 &&
                  current.EffectiveOpacity() == .15, "Slider range and default opacity");
            Check(new Composition { Opacity = .01 }.EffectiveOpacity() == .025 &&
                  new Composition { Opacity = 1 }.EffectiveOpacity() == .3, "Actual opacity limits");
            for (int step = 5; step <= 100; step += 5)
                Check(Composition.SliderPercent(Composition.FromSlider(step)) == step, "Slider round trip");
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
            preview.Drag(initial, new Vector(-125, 0), true);
            Rect stretched = picture.Bounds(area);
            Check(Math.Abs(stretched.Width - initial.Width + 125) < .001 &&
                  Math.Abs(stretched.Height - initial.Height) < .001 &&
                  (stretched.TopLeft - initial.TopLeft).Length < .001, "Horizontal stretch without Shift");
            preview.Drag(stretched, new Vector(0, -70), true);
            Rect shorter = picture.Bounds(area);
            Check(Math.Abs(shorter.Width - stretched.Width) < .001 &&
                  Math.Abs(shorter.Height - stretched.Height + 70) < .001, "Independent height");
            preview.Drag(shorter, new Vector(-75, -30), true, true);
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
            editor = new BackgroundEditor(current, Desktop, value => value.Save(path));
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
            Check(editor.Preview.Selected == null && strip.Children.Count == 0 && opacity.Value == 50 &&
                  ((TextBlock)editor.Scene.FindName("Percent")).Text == "50%", "Clear resets draft");
            Click(editor, "Cancel");
            Check(Composition.Load(path).Pictures.Count == 1 && current.Pictures.Count == 1,
                  "Cancel preserves saved layout");
            editor = new BackgroundEditor(current, Desktop, value => value.Save(path));
            editor.AddFiles(new[] { "build/Logo.png" });
            editor.SelectThumbnail(editor.Preview.Selected, 60);
            editor.DragThumbnail(10);
            ((Slider)editor.Scene.FindName("OpacityControl")).Value = 100;
            Render(editor, "layers");
            Click(editor, "Apply");
            var reordered = Composition.Load(path);
            Check(reordered.Pictures.Count == 2 && reordered.Pictures[1].Scale == picture.Scale &&
                  reordered.EffectiveOpacity() == .3, "Persist dragged layer order and 100% slider");
            editor = new BackgroundEditor(current, Desktop, value => value.Save(path));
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
                        Check(Math.Abs(view.ReadByte(alpha + (row * 2554 + col) * 4) - 77) <= 1,
                            "Legacy 85% caps at 30% throughout the fitted square");
                    Check(view.ReadByte(alpha + (row * 2554 + 580) * 4) == 0 &&
                          view.ReadByte(alpha + (row * 2554 + 1974) * 4) == 0, "Transparent side margins");
                }
            }
            Console.WriteLine("OK  ImageBackground PNG/JPG/BMP, 5 MB, opacity steps, stretch, Shift, layers, snap, save and BGRA");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
