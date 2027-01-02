using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

// All pointer coordinates and snap distances use the preview's local DIPs.
// The mock data is painted separately and is never part of the saved image.
internal sealed class DiscordPreview : FrameworkElement
{
    readonly Composition draft;
    readonly Action changed;
    internal ClientLayout Client;
    internal Picture Selected { get; private set; }
    internal double? VerticalGuide { get; private set; }
    internal double? HorizontalGuide { get; private set; }
    Point origin;
    Rect initial;
    bool resizing, selectedFromStrip, naturalAtPress;

    static SolidColorBrush Ink(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + hex));
        brush.Freeze();
        return brush;
    }

    static readonly Brush Base = Ink("19191D"), Chat = Ink("222228"), Side = Ink("1D1D22"),
        Divider = Ink("18FFFFFF"), Muted = Ink("36C4C5D2"), Strong = Ink("63C4C5D2"),
        Selection = Ink("9DABFF"), Guide = Ink("38E3D7"), Danger = Ink("D83B51"),
        Server = Ink("848CFF"), Active = Ink("30FFFFFF"), Online = Ink("5DC99A");

    internal DiscordPreview(Composition composition, Action onChanged)
    {
        draft = composition;
        changed = onChanged;
        Focusable = true;
        ClipToBounds = true;
        Selected = draft.Pictures.Count > 0 ? draft.Pictures[draft.Pictures.Count - 1] : null;
    }

    internal void Select(Picture item, bool fromStrip = false)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
        Selected = item;
        selectedFromStrip = fromStrip;
        InvalidateVisual();
        changed();
    }

    internal void MoveLayer(int target)
    {
        int index = draft.Pictures.IndexOf(Selected);
        if (index < 0) return;
        target = Math.Max(0, Math.Min(draft.Pictures.Count - 1, target));
        if (target == index) return;
        draft.Pictures.RemoveAt(index);
        draft.Pictures.Insert(target, Selected);
        InvalidateVisual();
        changed();
    }

    internal void Remove()
    {
        if (Selected == null) return;
        draft.Pictures.Remove(Selected);
        Select(draft.Pictures.Count > 0 ? draft.Pictures[draft.Pictures.Count - 1] : null);
    }

    const double RemoveRadius = 19, GripRadius = 14;

    static double HandleRadius(Rect rect, bool resize)
    {
        // Leave a drag area between the controls on small stretched layers.
        return Math.Min(resize ? GripRadius : RemoveRadius, Math.Max(rect.Width, rect.Height) / 5);
    }

    static Point Handle(Rect rect, bool resize)
    {
        double radius = HandleRadius(rect, resize);
        double x = Math.Min(radius, rect.Width / 2), y = Math.Min(radius, rect.Height / 2);
        return resize ? new Point(rect.Right - x, rect.Bottom - y) : new Point(rect.X + x, rect.Y + y);
    }

    bool Hit(Picture item, Point p, bool resize)
    {
        if (item == null || Selected == null) return false;
        Rect rect = item.Bounds(RenderSize, Client);
        Point center = Handle(rect, resize);
        if (Under(center) != item) return false;
        Vector delta = center - p;
        return Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) <= HandleRadius(rect, resize);
    }

    Picture Under(Point point)
    {
        // A thumbnail can select a completely covered layer. Keep its
        // handles and drag area reachable without changing paint order.
        if (selectedFromStrip && Selected != null && Contains(Selected, point))
            return Selected;
        for (int i = draft.Pictures.Count - 1; i >= 0; --i)
            if (Contains(draft.Pictures[i], point)) return draft.Pictures[i];
        return null;
    }

    bool Contains(Picture picture, Point point)
    {
        Rect rect = picture.Bounds(RenderSize, Client);
        return rect.Width > 0 && rect.Height > 0 && rect.Contains(point);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        origin = e.GetPosition(this);
        e.Handled = true;
        Picture item = Under(origin);
        if (Hit(item, origin, false))
        {
            Selected = item;
            Remove();
            return;
        }
        resizing = Hit(item, origin, true);
        if (item != Selected) Select(item);
        if (Selected == null) return;
        initial = Selected.Bounds(RenderSize, Client);
        naturalAtPress = Selected.WidthFraction == 0;
        CaptureMouse();
    }

    internal void Drag(Rect start, Vector delta, bool resize, bool keepAspect = false)
    {
        double? vertical, horizontal;
        if (resize) Selected.Resize(RenderSize, Client, start, delta, keepAspect, out vertical, out horizontal);
        else
        {
            // Passing through a divider must not permanently stretch a
            // natural-aspect layer when the pointer leaves the snap zone.
            if (naturalAtPress) Selected.WidthFraction = Selected.HeightFraction = 0;
            Selected.Move(RenderSize, Client, start, delta, out vertical, out horizontal);
        }
        VerticalGuide = vertical;
        HorizontalGuide = horizontal;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point point = e.GetPosition(this);
        if (IsMouseCaptured)
        {
            if (e.LeftButton != MouseButtonState.Pressed) ReleaseMouseCapture();
            else Drag(initial, point - origin, resizing, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        }
        else
        {
            Picture item = Under(point);
            Cursor = Hit(item, point, false) ? Cursors.Hand : Hit(item, point, true) ? Cursors.SizeNWSE :
                item != null ? Cursors.SizeAll : Cursors.Arrow;
        }
    }

    void UpdateAspect(KeyEventArgs e)
    {
        if (IsMouseCaptured && resizing && (e.Key == Key.LeftShift || e.Key == Key.RightShift))
            Drag(initial, Mouse.GetPosition(this) - origin, true, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.IsRepeat) UpdateAspect(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        UpdateAspect(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    internal void ClearGuides()
    {
        VerticalGuide = HorizontalGuide = null;
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        naturalAtPress = false;
        ClearGuides();
    }

    static void Box(DrawingContext dc, Brush color, double x, double y, double w, double h, double r = 0)
    {
        if (w > 0 && h > 0) dc.DrawRoundedRectangle(color, null, new Rect(x, y, w, h), r, r);
    }

    static void Stroke(DrawingContext dc, Pen pen, double x, double y, double x2, double y2)
    {
        dc.DrawLine(pen, new Point(x, y), new Point(x2, y2));
    }

    static void Hash(DrawingContext dc, Pen pen, double x, double y)
    {
        Stroke(dc, pen, x + 3, y, x + 1, y + 10);
        Stroke(dc, pen, x + 8, y, x + 6, y + 10);
        Stroke(dc, pen, x, y + 3, x + 10, y + 3);
        Stroke(dc, pen, x - 1, y + 7, x + 9, y + 7);
    }

    void Mockup(DrawingContext dc)
    {
        // Use the server rail as a unit for decorative icons only. Every
        // boundary and the wallpaper share the renderer's coordinate system.
        double unit = Client.Servers / 46;
        double w = Client.Size.Width / unit, h = Client.Size.Height / unit;
        double servers = Client.Servers / unit, left = Client.Chat / unit, right = Client.Members / unit;
        double top = Client.Top / unit, header = Client.Header / unit;
        double rail = left - servers, chat = right - left, members = w - right;
        dc.PushTransform(new ScaleTransform(ActualWidth / w, ActualHeight / h));
        Box(dc, Base, 0, 0, w, h);
        Box(dc, Side, servers, top, rail, h - top);
        Box(dc, Chat, left, top, w - left, h - top);
        Box(dc, Side, right, header, members, h - header);
        dc.Pop();
        draft.Draw(dc, RenderSize, Client);
        dc.PushTransform(new ScaleTransform(ActualWidth / w, ActualHeight / h));
        var pen = new Pen(Strong, 1.4);
        Box(dc, Divider, servers, top, 1, h - top);
        Box(dc, Divider, left, top, 1, h - top);
        Box(dc, Divider, right, header, 1, h - header);
        Box(dc, Divider, servers, header - 1, w - servers, 1);
        if (top > 6)
        {
            Box(dc, Muted, w / 2 - 35, top / 2 - 2, 70, 5, 3);
            for (int i = 0; i < 3; ++i) Box(dc, Strong, w - 50 + 16 * i, top / 2 - 2, 5, 5, 3);
        }
        Box(dc, Server, 9, top + 6, 28, 28, 10);
        Box(dc, Brushes.White, 16, top + 18, 14, 4, 2);
        Box(dc, Muted, 10, top + 40, 26, 1);
        for (double y = top + 48; y + 30 < h - 44; y += 36)
        {
            bool first = y == top + 48;
            Box(dc, first ? Strong : Muted, 9, y, 28, 28, first ? 9 : 14);
            if (first) Box(dc, Brushes.White, 0, y + 4, 3, 20, 2);
        }
        double middle = (top + header) / 2;
        Box(dc, Strong, servers + 11, middle - 3, rail * .58, 7, 4);
        for (int i = 0, y = (int)header + 14; y + 16 < h - 43; ++i, y += 23)
        {
            if (i % 5 == 0)
            {
                Box(dc, Muted, servers + 11, y + 3, rail * .38, 5, 3);
                continue;
            }
            if (i == 1) Box(dc, Active, servers + 6, y - 5, rail - 12, 21, 5);
            Hash(dc, pen, servers + 14, y);
            Box(dc, i == 1 ? Strong : Muted, servers + 31, y + 2, rail * (.32 + .09 * (i % 4)), 6, 3);
        }
        Box(dc, Side, 5, h - 42, left - 10, 37, 8);
        Box(dc, Strong, 14, h - 34, 21, 21, 11);
        Box(dc, Online, 29, h - 19, 6, 6, 3);
        Box(dc, Strong, 44, h - 29, rail * .36, 5, 3);
        Box(dc, Muted, 44, h - 21, rail * .23, 4, 2);
        for (int i = 0; i < 3; ++i) Box(dc, Strong, left - 59 + 16 * i, h - 27, 8, 8, 4);
        Hash(dc, pen, left + 14, middle - 5);
        Box(dc, Strong, left + 32, middle - 3, 64, 7, 3);
        Box(dc, Divider, right + 8, middle - 8, members - 22, 16, 5);
        for (int y = (int)header + 16, i = 0; members > 0 && y + 20 < h; ++i, y += 27)
        {
            if (i == 0 || i == 6)
            {
                Box(dc, Muted, right + 12, y + 2, members * .43, 5, 3);
                y -= 6;
                continue;
            }
            Box(dc, Strong, right + 12, y, 18, 18, 10);
            if (i < 6) Box(dc, Online, right + 25, y + 13, 5, 5, 3);
            Box(dc, Muted, right + 38, y + 6, members * (.27 + .12 * (i % 3)), 6, 3);
        }
        double x = left + 47;
        for (int y = (int)h - 104, i = 0; y >= header + 9; ++i, y -= 57)
        {
            Box(dc, Strong, left + 13, y, 24, 24, 12);
            Box(dc, Strong, x, y + 1, 50 + 10 * (i % 3), 7, 4);
            Box(dc, Muted, x + 59 + 10 * (i % 3), y + 3, 22, 5, 2);
            Box(dc, Muted, x, y + 16, chat * (.48 + .11 * (i % 4)), 6, 3);
            if (i % 3 != 1) Box(dc, Muted, x, y + 28, chat * (.27 + .08 * (i % 4)), 6, 3);
        }
        Box(dc, Divider, left + 12, h - 42, chat - 24, 31, 8);
        Stroke(dc, pen, left + 23, h - 26, left + 33, h - 26);
        Stroke(dc, pen, left + 28, h - 31, left + 28, h - 21);
        Box(dc, Muted, left + 43, h - 29, chat * .32, 6, 3);
        for (int i = 0; i < 3; ++i) Box(dc, Strong, right - 69 + 18 * i, h - 31, 10, 10, 5);
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        Mockup(dc);
        if (Selected == null) return;
        Rect bounds = Selected.Bounds(RenderSize, Client);
        if (bounds.Width > 0 && bounds.Height > 0)
            dc.DrawRectangle(null, new Pen(Selection, 2), bounds);
        if (VerticalGuide.HasValue) Box(dc, Guide, VerticalGuide.Value - .8, 0, 1.6, h);
        if (HorizontalGuide.HasValue) Box(dc, Guide, 0, HorizontalGuide.Value - .8, w, 1.6);
        foreach (var picture in draft.Pictures)
        {
            Rect rect = picture.Bounds(RenderSize, Client);
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            Point remove = Handle(rect, false), grip = Handle(rect, true);
            if (Under(remove) == picture)
            {
                double scale = HandleRadius(rect, false) / RemoveRadius;
                dc.PushTransform(new ScaleTransform(scale, scale, remove.X, remove.Y));
                DrawRemove(dc, remove);
                dc.Pop();
            }
            if (Under(grip) == picture)
            {
                double scale = HandleRadius(rect, true) / GripRadius;
                dc.PushTransform(new ScaleTransform(scale, scale, grip.X, grip.Y));
                DrawGrip(dc, grip);
                dc.Pop();
            }
        }
    }

    static void DrawRemove(DrawingContext dc, Point remove)
    {
        dc.DrawEllipse(Danger, null, remove, 16, 16);
        double x = remove.X, y = remove.Y;
        Box(dc, Brushes.White, x - 3, y - 9, 6, 3, 1);
        Box(dc, Brushes.White, x - 8, y - 7, 16, 2, 1);
        Box(dc, Brushes.White, x - 6, y - 4, 12, 12, 2);
        Box(dc, Danger, x - 3, y - 2, 2, 8, 1);
        Box(dc, Danger, x + 1, y - 2, 2, 8, 1);
    }

    static void DrawGrip(DrawingContext dc, Point grip)
    {
        dc.DrawEllipse(Selection, null, grip, 11, 11);
        var pen = new Pen(Base, 1.6);
        Stroke(dc, pen, grip.X - 4, grip.Y - 4, grip.X + 4, grip.Y + 4);
        Stroke(dc, pen, grip.X - 5, grip.Y - 5, grip.X, grip.Y - 5);
        Stroke(dc, pen, grip.X - 5, grip.Y - 5, grip.X - 5, grip.Y);
        Stroke(dc, pen, grip.X + 5, grip.Y + 5, grip.X, grip.Y + 5);
        Stroke(dc, pen, grip.X + 5, grip.Y + 5, grip.X + 5, grip.Y);
    }
}
