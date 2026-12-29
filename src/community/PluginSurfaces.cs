using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

// The helper owns every popup. A plugin supplies inert captions and receives
// only its selected action, never a window handle, raw key stream or pointer.
internal sealed partial class PluginSession {
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { internal int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Bounds rect);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr handle,out int process);
    readonly Dictionary<string,Window> bars = new Dictionary<string,Window>();
    readonly HashSet<string> pressed = new HashSet<string>();
    Window popup, note;

    IntPtr OwnerWindow() {
        int owner;
        if (discordWindow == IntPtr.Zero || !IsWindowVisible(discordWindow) ||
            GetWindowThreadProcessId(discordWindow,out owner) == 0 || owner != pid) {
            using (var process = Process.GetProcessById(pid)) discordWindow = process.MainWindowHandle;
        }
        return discordWindow;
    }

    static Brush Paint(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
    static Window Surface(IntPtr owner, FrameworkElement content) {
        var w = new Window {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
            ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight,
            AllowsTransparency = true, Background = Brushes.Transparent, Foreground = Brushes.White,
            FontFamily = new FontFamily("Segoe UI"), FontSize = 14, Title = "CordPlus Plugins",
            Content = new Border { Background = Paint("#242429"), BorderBrush = Paint("#484950"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(5),
                Child = content }
        };
        new WindowInteropHelper(w).Owner = owner;
        w.PreviewKeyDown += (s,e) => { if (e.Key == Key.Escape) w.Close(); };
        return w;
    }
    static Button Chip(string label, string hint, Action run) {
        var button = new Button { Content = label, ToolTip = hint, Background = Paint("#38428F"),
            Foreground = Brushes.White, BorderThickness = new Thickness(0), Padding = new Thickness(9,4,9,4),
            Margin = new Thickness(2), Cursor = Cursors.Hand, MaxWidth = 250 };
        button.Click += (s,e) => run();
        return button;
    }

    static void Place(Window w, IntPtr owner, string where) {
        Bounds r;
        if (!GetWindowRect(owner,out r)) return;
        var dpi = HwndSource.FromHwnd(new WindowInteropHelper(w).EnsureHandle()).CompositionTarget.TransformFromDevice;
        var origin = dpi.Transform(new Point(r.Left,r.Top));
        var end = dpi.Transform(new Point(r.Right,r.Bottom));
        w.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        var size = w.DesiredSize;
        double x = end.X - size.Width - 16, y = end.Y - size.Height - 16;
        if (where == "center") {
            x = (origin.X + end.X - size.Width)/2;
            y = (origin.Y + end.Y - size.Height)/2;
        } else if (where == "cursor") {
            var cursor = System.Windows.Forms.Cursor.Position;
            var point = dpi.Transform(new Point(cursor.X,cursor.Y));
            x = point.X - size.Width - 8;
            y = point.Y;
        }
        w.Left = Math.Max(origin.X,Math.Min(end.X-size.Width,x));
        w.Top = Math.Max(origin.Y,Math.Min(end.Y-size.Height,y));
        w.Show();
    }
    static void Expire(Window w, int seconds) {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (s,e) => { timer.Stop(); w.Close(); };
        w.Closed += (s,e) => timer.Stop();
        timer.Start();
    }
    void NotifyPlugin(CommunityPlugin p, PluginControl request) {
        IntPtr owner = OwnerWindow();
        if (owner == IntPtr.Zero || IsIconic(owner)) return;
        if (note != null) note.Close();
        var body = new StackPanel { Width = 310, Margin = new Thickness(10) };
        body.Children.Add(new TextBlock { Text = "CordPlus  ·  " + p.Name, FontWeight = FontWeights.SemiBold });
        body.Children.Add(new TextBlock { Text = request.value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,6,0,6) });
        var w = Surface(owner,body);
        w.Closed += (s,e) => { if (note == w) note = null; };
        note = w;
        if (request.type == "dialog") body.Children.Add(Chip("Close","Dismiss",w.Close));
        else Expire(w,5);
        Place(w,owner,request.type == "dialog" ? "center" : "corner");
    }
    void CloseSurfaces() {
        if (popup != null) popup.Close();
        if (note != null) note.Close();
        foreach (var bar in new List<Window>(bars.Values)) bar.Close();
        bars.Clear();
        pressed.Clear();
    }

    void InvokeBinding(Binding b,string value) {
        if (scripts[b.Slot] == b.Script && bindings.Contains(b)) Deliver(b.Slot,b.Script,"binding",b.Index,value);
    }
    bool BarOwnsFocus(IntPtr foreground) {
        foreach (var bar in bars.Values)
            if (new WindowInteropHelper(bar).Handle == foreground) return true;
        return false;
    }

    void ShowContext(string target, ulong id) {
        IntPtr owner = OwnerWindow();
        var foreground = GetForegroundWindow();
        if (owner == IntPtr.Zero || (owner != foreground && !BarOwnsFocus(foreground))) return;
        var choices = bindings.FindAll(b => b.Item.placement == target ||
            (target == "members" && b.Item.placement == "userMenu"));
        if (choices.Count == 0) return;
        if (popup != null) popup.Close();
        var list = new StackPanel { Width = 250 };
        var menu = Surface(owner,new ScrollViewer { MaxHeight = 370, Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        popup = menu;
        menu.Closed += (s,e) => { if (popup == menu) popup = null; };
        menu.Deactivated += (s,e) => { if (menu.IsVisible) menu.Close(); };
        TextBox input = null;
        if (target == "command") {
            input = new TextBox { Text = "/", MaxLength = 1024, Padding = new Thickness(7), Margin = new Thickness(2) };
            list.Children.Add(input);
            input.KeyDown += (s,e) => {
                if (e.Key != Key.Enter) return;
                var parts = input.Text.Trim().Split(new[]{' '},2);
                var match = choices.Find(b => "/" + b.Item.key == parts[0]);
                if (match == null || choices.FindAll(b => b.Item.key == match.Item.key).Count != 1) return;
                menu.Close();
                InvokeBinding(match,parts.Length == 1 ? "" : parts[1]);
            };
        }
        foreach (var b in choices) {
            var p = plugins[b.Slot];
            string label = target == "command" ? "/" + b.Item.key : b.Item.Caption;
            list.Children.Add(Chip(label + "  ·  " + p.Name,p.Name + " - " + b.Item.Caption,() => {
                menu.Close();
                if (input == null) InvokeBinding(b,id.ToString());
                else {
                    string prefix = "/" + b.Item.key + " ";
                    InvokeBinding(b,input.Text.StartsWith(prefix,StringComparison.Ordinal) ? input.Text.Substring(prefix.Length) : "");
                }
            }));
        }
        list.Children.Add(Chip("Cancel","Dismiss",menu.Close));
        Place(menu,owner,"cursor");
        if (input != null) { menu.Activate(); input.Focus(); input.CaretIndex = 1; }
        else Expire(menu,12);
    }

    static IntPtr KeepFocus(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled) {
        if (message != 0x21) return IntPtr.Zero;
        handled = true;
        return new IntPtr(3); // WM_MOUSEACTIVATE / MA_NOACTIVATE
    }

    static bool Down(int key) { return GetAsyncKeyState(key) < 0; }

    void PositionSurfaces() {
        var owner = OwnerWindow();
        var foreground = GetForegroundWindow();
        bool active = owner != IntPtr.Zero && (owner == foreground || BarOwnsFocus(foreground)) && window == null && !IsIconic(owner);
        if (!active) {
            foreach (var bar in bars.Values) if (bar.IsVisible && new WindowInteropHelper(bar).Handle != foreground) bar.Hide();
            pressed.Clear();
            return;
        }
        Bounds r;
        if (!GetWindowRect(owner,out r)) return;
        var size = new Size(r.Right-r.Left,r.Bottom-r.Top);
        ClientLayout layout;
        if (!ClientLayout.TryRead(view,owner,size,out layout)) layout = ClientLayout.Estimate(size,1);
        // One surface per placement, even when many plugins share it.
        int placed = 0;
        foreach (var b in bindings) {
            string target = b.Item.placement;
            if (target == "shortcut") {
                string key = b.Item.label;
                bool hit = Down(17) == key.StartsWith("Ctrl") && Down(18) == key.StartsWith("Alt") &&
                    Down(16) == key.Contains("+Shift+") && Down(key[key.Length-1]);
                if (!hit) pressed.Remove(key);
                else if (pressed.Add(key)) InvokeBinding(b,"");
                continue;
            }
            int bit = target == "chat" ? 1 : target == "command" ? 2 : target == "sidebar" ? 4 :
                target == "channels" ? 8 : target == "header" ? 16 : 0;
            if (bit == 0 || (placed & bit) != 0) continue;
            placed |= bit;
            Window bar;
            if (!bars.TryGetValue(target,out bar)) {
                string label = target == "command" ? "/" : b.Item.Caption;
                var button = Chip(label,target == "command" ? "Local commands" : plugins[b.Slot].Name,() => {
                    if (target == "command" || bindings.FindAll(item => item.Item.placement == target).Count > 1)
                        ShowContext(target,0);
                    else InvokeBinding(b,"");
                });
                button.Focusable = false;
                button.MaxWidth = target == "sidebar" ? 48 : 128;
                bar = Surface(owner,button);
                // Keep Discord focused when the user clicks a plugin toolbar button.
                HwndSource.FromHwnd(new WindowInteropHelper(bar).EnsureHandle()).AddHook(KeepFocus);
                bar.Closed += (s,e) => bars.Remove(target);
                bars.Add(target,bar);
            }
            var dpi = HwndSource.FromHwnd(new WindowInteropHelper(bar).EnsureHandle()).CompositionTarget.TransformFromDevice;
            double x = layout.Members - 155, y = layout.Header + 5;
            if (target == "sidebar") { x = 4; y = size.Height-156; }
            if (target == "channels") { x = layout.Servers + 8; y = size.Height-114; }
            if (target == "chat") y = size.Height - 69;
            if (target == "command") { x = layout.Chat+12; y = size.Height-69; }
            var pt = dpi.Transform(new Point(r.Left+Math.Max(0,x),r.Top+Math.Max(0,y)));
            bar.Left = pt.X;
            bar.Top = pt.Y;
            if (!bar.IsVisible) bar.Show();
        }
    }
}
