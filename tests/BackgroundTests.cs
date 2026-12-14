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

    internal static void Run()
    {
        string path = Path.GetFullPath(@"build\" + Guid.NewGuid().ToString("N") + ".cpb");
        try
        {
            var current = new Composition();
            var editor = new BackgroundEditor(current, 16.0 / 9, value => value.Save(path));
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
            editor.Preview.Remove();
            Check(((Button)editor.Scene.FindName("Browse")).IsEnabled, "Removal restores upload");
            Click(editor, "Cancel");
            Check(Composition.Load(path).Pictures.Count == 1 && current.Pictures.Count == 1,
                  "Cancel preserves saved layout");
            var target = BackgroundSession.Target(7680, 4320);
            Check(target.Width == 3840 && target.Height == 2160, "Bound texture allocation");
            using (var file = MemoryMappedFile.CreateNew(null, BackgroundSession.Capacity))
            using (var view = file.CreateViewAccessor())
            {
                BackgroundSession.Publish(view, current, new Size(800, 450));
                Check(view.ReadInt64(0) == 2 && view.ReadInt32(8) == 800 && view.ReadInt32(12) == 450 &&
                    view.ReadByte(19) == 0 && view.ReadByte(19 + (225 * 800 + 400) * 4) > 0,
                    "Published image, transparent margin and no mockup");
                BackgroundSession.Publish(view, new Composition(), new Size(800, 450));
                Check(view.ReadInt64(0) == 4 && view.ReadInt64(8) == 0, "Clear texture");
            }
            Console.WriteLine("OK  ImageBackground preview, fit, resize, snap, guides, limit, draft, save and BGRA");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
