using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

internal sealed class PluginWindow : Window
{
    readonly PluginSession session;
    readonly StackPanel body;
    readonly TextBlock heading, notice;
    readonly ScrollViewer scroll;
    bool closed;

    static Brush Ink(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

    internal PluginWindow(PluginSession session, CommunityPlugin plugin) {
        this.session = session;
        Border root;
        using (var stream = typeof(PluginWindow).Assembly.GetManifestResourceStream("CordPlus.PluginWindow"))
            root = (Border)XamlReader.Load(stream);
        Content = root;
        body = (StackPanel)root.FindName("Body");
        heading = (TextBlock)root.FindName("Heading");
        notice = (TextBlock)root.FindName("Notice");
        scroll = (ScrollViewer)root.FindName("Scroll");
        ((Button)root.FindName("Dismiss")).Click += (s,e) => Close();
        Title = "CordPlus - Custom Plugins";
        Width = Math.Min(598, SystemParameters.WorkArea.Width);
        MaxHeight = Math.Min(640, SystemParameters.WorkArea.Height - 32);
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        PreviewKeyDown += (s,e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (s,e) => closed = true;
        if (plugin == null) Add(); else Settings(plugin);
    }

    void Page(string title) {
        body.Children.Clear();
        heading.Text = title;
        notice.Visibility = Visibility.Collapsed;
        scroll.ScrollToTop();
    }

    void Message(string text) {
        notice.Text = text;
        notice.Visibility = Visibility.Visible;
    }

    static void Label(Panel parent, string text, bool strong = false) {
        parent.Children.Add(new TextBlock {
            Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,4),
            FontSize = strong ? 15 : 14, LineHeight = 19,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = Ink(strong ? "#F2F3F5" : "#ABAFB9")
        });
    }

    static TextBox Field(string text, bool readOnly = false) {
        return new TextBox { Text = text, IsReadOnly = readOnly, Background = Brushes.Transparent,
            Foreground = Ink("#F2F3F5"), CaretBrush = Brushes.White, BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center, FontSize = 15, Padding = new Thickness(0,0,6,0) };
    }

    static System.Windows.Shapes.Path Glyph(string data, string tone) {
        return new System.Windows.Shapes.Path { Data = Geometry.Parse(data), Stroke = Ink(tone),
            StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center };
    }

    static Border Input(TextBox field, string hint, bool search) {
        var row = new DockPanel();
        if (search) {
            var lens = Glyph("M13 7 A6 6 0 1 1 1 7 A6 6 0 1 1 13 7 M11.4 11.4 L16 16","#A8AAB2");
            lens.Margin = new Thickness(0,0,10,0);
            row.Children.Add(lens);
        }
        var prompt = new TextBlock { Text = hint, FontSize = 15, Foreground = Ink("#91959F"),
            Margin = new Thickness(2,0,0,0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        field.TextChanged += (s,e) => prompt.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        System.Windows.Automation.AutomationProperties.SetName(field,hint);
        var grid = new Grid();
        grid.Children.Add(prompt);
        grid.Children.Add(field);
        row.Children.Add(grid);
        var box = new Border { Background = Ink("#1C1C20"), BorderBrush = Ink("#36373D"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Height = 40,
            Padding = new Thickness(12,0,8,0), Child = row };
        field.GotKeyboardFocus += (s,e) => box.BorderBrush = Ink("#7983F5");
        field.LostKeyboardFocus += (s,e) => box.BorderBrush = Ink("#36373D");
        return box;
    }

    void Section(string title) {
        var row = new DockPanel { Margin = new Thickness(0,18,0,12) };
        row.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold });
        row.Children.Add(new Border { Background = Ink("#42434A"), Height = 1, Margin = new Thickness(12,1,0,0) });
        body.Children.Add(row);
    }

    void Row(string title, string detail, string caption, Action run, bool primary = false, bool danger = false) {
        var row = new DockPanel { Margin = new Thickness(0,3,0,12) };
        var button = ButtonFor(row, caption, run, primary);
        DockPanel.SetDock(button, Dock.Right);
        if (danger) button.Background = Ink("#CD2B39");
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(18,0,0,0);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Label(labels,title,true);
        if (detail != null) Label(labels,detail);
        row.Children.Add(labels);
        body.Children.Add(row);
    }

    StackPanel Footer(Action back) {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0,10,0,0) };
        body.Children.Add(row);
        ButtonFor(row, "Back", back).Background = Brushes.Transparent;
        return row;
    }

    Button ButtonFor(Panel parent, string title, Action run, bool primary = false) {
        var b = new Button { Content = title };
        if (primary) b.Background = Ink("#5865F2");
        b.Click += (s,e) => {
            try { run(); }
            catch (Exception ex) { Failure(ex); }
        };
        parent.Children.Add(b);
        return b;
    }

    void Failure(Exception ex) {
        Message(ex is InvalidDataException || ex is TimeoutException || ex is InvalidOperationException
            ? ex.Message : "Could not load this plugin. Check its source, permissions and JavaScript.");
    }

    async void LoadPage(Func<Task> run) {
        body.IsEnabled = false;
        Message("Loading...");
        try { await run(); }
        catch (Exception ex) { Failure(ex); }
        finally { body.IsEnabled = true; }
    }

    void Add() {
        Page("Add Plugin");
        Row("Plugin Library", "Browse community plugins from GitHub.", "Browse", () => LoadPage(Library), true);
        Row("ClearLinks", "Try the example included with CordPlus.", "Review", () => Review(LibraryItem.Example().bundled, Add));
        Section("Import Plugin");
        var row = new DockPanel { Margin = new Thickness(0,2,0,18) };
        var url = Field("");
        var button = ButtonFor(row, "Review Link", () => Import(url.Text.Trim(), false));
        DockPanel.SetDock(button, Dock.Right);
        button.Margin = new Thickness(12,0,0,0);
        row.Children.Add(Input(url,"Paste a direct HTTPS link...",false));
        body.Children.Add(row);
        Row("Local file", "Import a .plugin.js file from your computer.", "Choose File", () => {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Community plugin|*.plugin.js" };
            if (dialog.ShowDialog(this) == true) Import(dialog.FileName, true);
        });
    }

    void Import(string path, bool local) {
        LoadPage(async () => {
            var p = await CommunityPlugin.Import(path, local);
            if (!closed) Review(p, Add);
        });
    }

    async Task Library() {
        LibraryItem[] items;
        bool offline = false;
        try {
            var data = await CommunityPlugin.Download(LibraryItem.Root + "catalog.json");
            items = LibraryItem.Parse(data);
        } catch (Exception) {
            items = new[]{LibraryItem.Example()};
            offline = true;
        }
        if (!closed) Browse(items, offline);
    }

    internal void Browse(LibraryItem[] items, bool offline) {
        Page("Plugin Library");
        var search = Field("");
        body.Children.Add(Input(search,"Search for a plugin...",true));
        Section("Community Plugins");
        var results = new UniformGrid { Columns = 2, Margin = new Thickness(-6,0,-6,0) };
        body.Children.Add(results);
        Action refresh = () => {
            results.Children.Clear();
            foreach (var item in items) {
                if ((item.name + " " + item.author + " " + item.description)
                    .IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) < 0) continue;
                var panel = new DockPanel();
                var actions = new DockPanel { Margin = new Thickness(0,12,0,0) };
                DockPanel.SetDock(actions,Dock.Bottom);
                panel.Children.Add(actions);
                var installed = session.Find(item.id);
                bool same = installed != null && installed.Version == item.version;
                var review = ButtonFor(actions, same ? "Installed" : installed == null ? "Review" : "Update",
                    () => LoadPage(async () => {
                        var plugin = await item.Fetch();
                        if (!closed) Review(plugin, () => Browse(items, offline));
                    }));
                review.IsEnabled = !same;
                review.MinHeight = 32;
                DockPanel.SetDock(review, Dock.Right);
                actions.Children.Add(new TextBlock { Text = "Community", Foreground = Ink("#999FAB"),
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 13 });
                var icon = Glyph("M8 3 L2 9 L8 15 M14 3 L20 9 L14 15", "#959CFF");
                icon.Margin = new Thickness(0,0,12,0);
                panel.Children.Add(icon);
                var detail = new StackPanel();
                Label(detail, item.name, true);
                Label(detail, item.description);
                Label(detail, item.author + "  ·  v" + item.version);
                panel.Children.Add(detail);
                results.Children.Add(new Border { Child = panel, Padding = new Thickness(16,17,14,12),
                    Background = Ink("#2B2C32"), CornerRadius = new CornerRadius(10), Margin = new Thickness(6,0,6,12) });
            }
            if (results.Children.Count == 0) Label(results, "No plugins found");
        };
        search.TextChanged += (s,e) => refresh();
        refresh();
        Footer(Add);
        if (offline) Message("Library unavailable. Showing the bundled example.");
    }

    void Source(CommunityPlugin p, Action back) {
        Page("Plugin Source");
        Label(body,p.Source);
        var code = Field(p.Code, true);
        code.Height = 320;
        code.FontFamily = new FontFamily("Consolas");
        code.FontSize = 13;
        code.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        code.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        body.Children.Add(new Border { Background = Ink("#19191D"), Child = code, Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8), Margin = new Thickness(0,8,0,8) });
        Footer(back);
    }

    void Details(CommunityPlugin p, Action back) {
        Row("Community  ·  " + p.Author + "  ·  v" + p.Version, p.Description, "View Code", () => Source(p,back));
    }

    void Review(CommunityPlugin p, Action back) {
        Page(p.Name);
        Details(p, () => Review(p,back));
        Section("Permissions");
        Label(body, "Remove link parameters", true);
        Label(body, "Can read domains and parameter names in outgoing links. Parameter values and the rest of the message stay private.");
        Section("Source");
        Label(body,p.Source);
        var previous = session.Find(p.Id);
        if (previous != null) Label(body, "Replaces " + previous.Name + " v" + previous.Version +
            " by " + previous.Author + " from " + previous.Source + ".");
        Label(body, "Installation tests the plugin in isolation and leaves it switched off.");
        ButtonFor(Footer(back), previous == null ? "Install" : "Replace Plugin", () => {
            session.Install(p, previous);
            Close();
        }, true);
    }

    void Settings(CommunityPlugin p) {
        Page(p.Name);
        Details(p, () => Settings(p));
        var boxes = new Dictionary<string,CheckBox>();
        if (p.Labels.Count != 0) Section("General");
        foreach (var pair in p.Labels) {
            var box = new CheckBox { Content = pair.Value, IsChecked = p.Settings[pair.Key] };
            body.Children.Add(box);
            boxes.Add(pair.Key, box);
        }
        Section("Plugin");
        Row("Update plugin", "Review a newer version from a file or link.", "Update", Add);
        Row("Uninstall " + p.Name, "Remove this plugin and its settings.", "Uninstall", () => {
            Page("Remove " + p.Name + "?");
            Label(body, "This removes the installed copy and its settings.");
            ButtonFor(Footer(() => Settings(p)), "Uninstall", () => {
                session.Uninstall(p);
                Close();
            }).Background = Ink("#CD2B39");
        }, false, true);
        if (boxes.Count != 0) {
            var save = ButtonFor(body, "Save Changes", () => {
                var choices = new Dictionary<string,bool>();
                foreach (var pair in boxes) choices.Add(pair.Key, pair.Value.IsChecked == true);
                session.Configure(p, choices);
                Close();
            }, true);
            save.HorizontalAlignment = HorizontalAlignment.Right;
            save.Margin = new Thickness(0,10,0,0);
            save.Visibility = Visibility.Collapsed;
            foreach (var box in boxes.Values)
                box.Click += (s,e) => save.Visibility = Visibility.Visible;
        }
    }
}
