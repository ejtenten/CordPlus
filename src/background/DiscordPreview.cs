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
    internal Picture Selected { get; private set; }
    internal bool VerticalGuide { get; private set; }
    internal bool HorizontalGuide { get; private set; }
    Point origin;
    Rect initial;
    bool resizing, selectedFromStrip;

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
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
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

    static Point Handle(Rect rect, bool resize)
    {
        double x = Math.Min(14, rect.Width / 2), y = Math.Min(14, rect.Height / 2);
        return resize ? new Point(rect.Right - x, rect.Bottom - y) : new Point(rect.X + x, rect.Y + y);
    }

    bool Hit(Picture item, Point p, bool resize)
    {
        if (item == null || Selected == null) return false;
        Rect rect = item.Bounds(RenderSize);
        Point center = Handle(rect, resize);
        if (Under(center) != item) return false;
        Vector delta = center - p;
        return Math.Abs(delta.X) <= 14 && Math.Abs(delta.Y) <= 14;
    }

    Picture Under(Point point)
    {
        // A thumbnail can select a completely covered layer. Keep its
        // handles and drag area reachable without changing paint order.
        if (selectedFromStrip && Selected != null && Selected.Bounds(RenderSize).Contains(point))
            return Selected;
        for (int i = draft.Pictures.Count - 1; i >= 0; --i)
            if (draft.Pictures[i].Bounds(RenderSize).Contains(point)) return draft.Pictures[i];
        return null;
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
        initial = Selected.Bounds(RenderSize);
        CaptureMouse();
    }

    internal void Drag(Rect start, Vector delta, bool resize)
    {
        bool vertical = false, horizontal = false;
        if (resize) Selected.Resize(RenderSize, start, delta);
        else Selected.Move(RenderSize, start, delta, out vertical, out horizontal);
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
            else Drag(initial, point - origin, resizing);
        }
        else
        {
            Picture item = Under(point);
            Cursor = Hit(item, point, false) ? Cursors.Hand : Hit(item, point, true) ? Cursors.SizeNWSE :
                item != null ? Cursors.SizeAll : Cursors.Arrow;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    internal void ClearGuides()
    {
        VerticalGuide = HorizontalGuide = false;
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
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

    void Mockup(DrawingContext dc, double w, double h)
    {
        double servers = 46, left = Math.Round(w * .25), right = Math.Round(w * .815);
        double rail = left - servers, chat = right - left, members = w - right;
        Box(dc, Base, 0, 0, w, h);
        Box(dc, Side, servers, 22, rail, h - 22);
        Box(dc, Chat, left, 22, w - left, h - 22);
        Box(dc, Side, right, 55, members, h - 55);
        draft.Draw(dc, RenderSize);
        var pen = new Pen(Strong, 1.4);
        Box(dc, Divider, left, 22, 1, h);
        Box(dc, Divider, right, 55, 1, h);
        Box(dc, Divider, servers, 54, w - servers, 1);
        Box(dc, Muted, w / 2 - 35, 9, 70, 5, 3);
        for (int i = 0; i < 3; ++i) Box(dc, Strong, w - 50 + 16 * i, 9, 5, 5, 3);
        Box(dc, Server, 9, 28, 28, 28, 10);
        Box(dc, Brushes.White, 16, 40, 14, 4, 2);
        Box(dc, Muted, 10, 62, 26, 1);
        for (int y = 70; y + 30 < h - 44; y += 36)
        {
            Box(dc, y == 70 ? Strong : Muted, 9, y, 28, 28, y == 70 ? 9 : 14);
            if (y == 70) Box(dc, Brushes.White, 0, y + 4, 3, 20, 2);
        }
        Box(dc, Strong, servers + 11, 35, rail * .58, 7, 4);
        for (int i = 0, y = 69; y + 16 < h - 43; ++i, y += 23)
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
        Hash(dc, pen, left + 14, 33);
        Box(dc, Strong, left + 32, 35, 64, 7, 3);
        Box(dc, Divider, right + 8, 30, members - 22, 16, 5);
        for (int y = 71, i = 0; y + 20 < h; ++i, y += 27)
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
        for (int y = (int)h - 104, i = 0; y >= 64; ++i, y -= 57)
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
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        Mockup(dc, w, h);
        if (Selected == null) return;
        Rect bounds = Selected.Bounds(RenderSize);
        dc.DrawRectangle(null, new Pen(Selection, 2), bounds);
        if (VerticalGuide) Box(dc, Guide, w / 2 - .8, 0, 1.6, h);
        if (HorizontalGuide) Box(dc, Guide, 0, h / 2 - .8, w, 1.6);
        foreach (var picture in draft.Pictures)
        {
            Rect rect = picture.Bounds(RenderSize);
            Point remove = Handle(rect, false), grip = Handle(rect, true);
            if (Under(remove) == picture) DrawRemove(dc, remove);
            if (Under(grip) == picture) DrawGrip(dc, grip);
        }
    }

    static void DrawRemove(DrawingContext dc, Point remove)
    {
        dc.DrawEllipse(Danger, null, remove, 11, 11);
        var pen = new Pen(Brushes.White, 1.7);
        Stroke(dc, pen, remove.X - 4, remove.Y - 4, remove.X + 4, remove.Y + 4);
        Stroke(dc, pen, remove.X + 4, remove.Y - 4, remove.X - 4, remove.Y + 4);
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
