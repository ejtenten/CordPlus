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

// Only script notifications still use a popup. Controls and commands belong to GPUI.
internal sealed partial class PluginSession {
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { internal int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Bounds rect);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr handle,out int process);
    readonly HashSet<string> pressed = new HashSet<string>();
    Window note;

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
        if (note != null) note.Close();

        pressed.Clear();
    }

    void InvokeBinding(Binding b,string value) {
        if (scripts[b.Slot] != b.Script || !bindings.Contains(b) || stop.WaitOne(0)) return;
        if (b.Script.Busy) {
            int token = b.Token;
            if (b.Script.Queue.Count < 64)
                b.Script.Queue.Enqueue(() => { if (b.Token == token) InvokeBinding(b,value); });
            return;
        }
        Deliver(b.Slot,b.Script,"binding",b.Index,value);
    }
    static bool Down(int key) { return GetAsyncKeyState(key) < 0; }

    void PollShortcuts() {
        IntPtr owner = OwnerWindow();
        if (owner == IntPtr.Zero || owner != GetForegroundWindow() || window != null || IsIconic(owner)) {
            pressed.Clear();
            return;
        }
        foreach (var b in bindings) {
            if (b.Item.placement != "shortcut") continue;
            string key = b.Item.label;
            bool hit = Down(17) == key.StartsWith("Ctrl") && Down(18) == key.StartsWith("Alt") &&
                Down(16) == key.Contains("+Shift+") && Down(key[key.Length-1]);
            if (!hit) pressed.Remove(key);
            else if (pressed.Add(key)) InvokeBinding(b,"");
        }
    }
}
