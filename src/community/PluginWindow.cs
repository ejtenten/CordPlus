using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

internal sealed partial class PluginWindow : Window
{
    readonly PluginSession session;
    readonly Border root;
    TextBox sourceCode;
    CommunityPlugin panelOwner;
    StackPanel panel;
    readonly StackPanel body, actions;
    readonly TextBlock heading, notice;
    readonly ScrollViewer scroll;
    bool closed;

    static Brush Ink(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

    internal PluginWindow(PluginSession session, CommunityPlugin plugin) {
        this.session = session;
        using (var stream = typeof(PluginWindow).Assembly.GetManifestResourceStream("CordPlus.PluginWindow"))
            root = (Border)XamlReader.Load(stream);
        SettingsPopup.Attach(this, root);
        actions = (StackPanel)root.FindName("Actions");
        body = (StackPanel)root.FindName("Body");
        heading = (TextBlock)root.FindName("Heading");
        notice = (TextBlock)root.FindName("Notice");
        scroll = (ScrollViewer)root.FindName("Scroll");
        SizeChanged += (s,e) => FitSource();
        ((Button)root.FindName("Dismiss")).Click += (s,e) => Close();
        Title = "CordPlus - Custom Plugins";
        PreviewKeyDown += (s,e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (s,e) => closed = true;
        if (plugin == null) Add(); else Settings(plugin);
    }

    void Page(string title, double width = 444) {
        panelOwner = null;
        panel = null;
        sourceCode = null;
        root.Width = width;
        root.MaxHeight = 640;
        body.Children.Clear();
        actions.Children.Clear();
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

    static Border Input(TextBox field, string hint) {
        var prompt = new TextBlock { Text = hint, Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden, FontSize = 15, Foreground = Ink("#91959F"),
            Margin = new Thickness(2,0,0,0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        field.TextChanged += (s,e) => prompt.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        System.Windows.Automation.AutomationProperties.SetName(field,hint);
        var grid = new Grid();
        grid.Children.Add(prompt);
        grid.Children.Add(field);
        var box = new Border { Background = Ink("#1C1C20"), BorderBrush = Ink("#36373D"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Height = 40,
            Padding = new Thickness(12,0,8,0), Child = grid };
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
        ButtonFor(actions, "Back", back).Background = Brushes.Transparent;
        return actions;
    }

    Button ButtonFor(Panel parent, string title, Action run, bool primary = false) {
        var b = new Button { Content = title };
        if (parent == actions) {
            b.MinWidth = 92;
            if (actions.Children.Count != 0) b.Margin = new Thickness(10,0,0,0);
        }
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

    async void LoadPage(Func<Task> run, bool lockSettings = false) {
        body.IsEnabled = false;
        if (lockSettings) actions.IsEnabled = false;
        Message("Loading...");
        try { await run(); }
        catch (Exception ex) { Failure(ex); }
        finally {
            body.IsEnabled = true;
            if (lockSettings) actions.IsEnabled = true;
        }
    }

    void Add() {
        Page("Add Plugin");
        Row("Local file", "Import a .plugin.js file from your computer.", "Choose File", () => {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Community plugin|*.plugin.js" };
            if (dialog.ShowDialog(this) == true) Import(dialog.FileName, true);
        }, true);
        Label(body,"Direct HTTPS link",true);
        var row = new DockPanel { Margin = new Thickness(0,2,0,10) };
        var url = Field("");
        var button = ButtonFor(row, "Review Link", () => Import(url.Text.Trim(), false));
        DockPanel.SetDock(button, Dock.Right);
        button.Margin = new Thickness(12,0,0,0);
        row.Children.Add(Input(url,"Paste a direct HTTPS link..."));
        body.Children.Add(row);
        ButtonFor(actions, "Cancel", Close).Background = Brushes.Transparent;
    }

    void Import(string path, bool local) {
        LoadPage(async () => {
            var p = await CommunityPlugin.Import(path, local);
            if (!closed) Review(p, Add);
        });
    }

    internal void ReviewItem(LibraryItem item) {
        Page(item.name);
        Label(body, item.description);
        ButtonFor(actions, "Cancel", Close).Background = Brushes.Transparent;
        var installed = session.Find(item.id);
        if (installed != null) {
            Update(installed);
            return;
        }
        LoadPage(async () => {
            var plugin = await session.FetchPlugin(item);
            if (!closed) Review(plugin, Close);
        });
    }

    void Update(CommunityPlugin installed, bool fromSettings = false) {
        LoadPage(async () => {
            var plugin = await session.FetchUpdate(installed);
            if (closed) return;
            if (plugin == null) Message("This plugin is up to date.");
            else Review(plugin, fromSettings ? (Action)(() => Settings(installed)) : Close, installed);
        }, fromSettings);
    }

    void FitSource() {
        if (sourceCode == null) return;
        root.Width = ActualWidth > 0 ? Math.Max(360, Math.Min(960, ActualWidth - 64)) : 960;
        root.MaxHeight = ActualHeight > 0 ? Math.Max(340, Math.Min(800, ActualHeight - 48)) : 800;
        sourceCode.Height = root.MaxHeight - 224;
    }

    void Source(CommunityPlugin p, Action back) {
        Page("Plugin Source");
        Label(body,p.Source);
        var code = Field(p.Code, true);
        sourceCode = code;
        FitSource();
        code.VerticalContentAlignment = VerticalAlignment.Top;
        code.FontFamily = new FontFamily("Consolas");
        code.FontSize = 14;
        code.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        code.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        body.Children.Add(new Border { Background = Ink("#19191D"), Child = code, Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8), Margin = new Thickness(0,8,0,8) });
        Footer(back);
    }

    void Details(CommunityPlugin p, Action back) {
        Row("Community  ·  " + p.Author + "  ·  v" + p.Version, p.Description, "View Code", () => Source(p,back));
    }

    void Review(CommunityPlugin p, Action back, CommunityPlugin updating = null) {
        Page(p.Name);
        Details(p, () => Review(p,back,updating));
        var previous = session.Find(p.Id);
        if (updating != null && previous != updating)
            throw new InvalidOperationException("The installed plugin changed. Check for updates again.");
        bool replaceUnreadable = previous == null && session.HasRecord(p);
        Section("Permissions");
        foreach (var grant in p.Grants) {
            bool added = previous != null && (!previous.Allows(grant) ||
                (grant == "network" && Array.Exists(p.Domains,d => Array.IndexOf(previous.Domains,d)<0)));
            Label(body,(added ? "New permission - " : "") + grant,true);
            if (added) ((TextBlock)body.Children[body.Children.Count-1]).Foreground = Ink("#F6C363");
            Label(body,CommunityPlugin.Access[grant]);
            if (grant == "network") Label(body,String.Join(", ",p.Domains),true);
        }
        Section("Source");
        Label(body,p.Source);
        if (previous != null) Label(body, "Replaces " + previous.Name + " v" + previous.Version +
            " by " + previous.Author + " from " + previous.Source + ".");
        if (replaceUnreadable)
            Label(body,"A saved copy with this ID could not be loaded. Replacing it resets its settings.",true);
        Label(body, updating != null
            ? "CordPlus tests the update in isolation and keeps this plugin switched " + (previous.Enabled ? "on." : "off.")
            : "Installation tests the plugin in isolation and leaves it switched off.");
        ButtonFor(Footer(back), previous == null && !replaceUnreadable ? "Install" : "Replace Plugin", () => {
            session.Install(p, previous, replaceUnreadable, updating != null);
            Close();
        }, true);
    }

    internal void RefreshPanel(CommunityPlugin p) {
        if (closed || panelOwner != p || panel == null) return;
        panel.Children.Clear();
        var frame = session.Panel(p);
        if (frame == null) {
            Label(panel,"Enable this plugin to use its panel.");
            return;
        }
        foreach (var row in frame.Rows) {
            if (row.Control != null && row.Control.type != "progress") {
                RichRow(panel,row.Control);
                continue;
            }
            Label(panel,row.Control == null ? row.Text : row.Control.label,true);
            int progress = row.Control == null ? row.Progress : row.Control.progress;
            if (progress < 0) continue;
            var track = new Grid { Margin = new Thickness(0,2,0,10), Height = 6 };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(progress,GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100-progress,GridUnitType.Star) });
            var bar = new Border { Background = Ink("#414249"), CornerRadius = new CornerRadius(3) };
            Grid.SetColumnSpan(bar,2);
            track.Children.Add(bar);
            track.Children.Add(new Border { Background = Ink(row.Control == null ? "#7983F5" : row.Control.color), CornerRadius = new CornerRadius(3) });
            panel.Children.Add(track);
        }
        var buttons = new WrapPanel();
        for (int i = 0; i < frame.Actions.Count; i++) {
            int index = i;
            var button = ButtonFor(buttons,frame.Actions[i],() => session.Click(p,index),i == 0);
            button.Margin = new Thickness(0,5,8,2);
        }
        panel.Children.Add(buttons);
    }

    void Settings(CommunityPlugin p, Preferences imported = null) {
        Page(p.Name, 512);
        Details(p, () => Settings(p));
        if (p.Allows("ui.panel")) {
            Section("Plugin panel");
            panelOwner = p;
            panel = new StackPanel();
            body.Children.Add(new Border { Background = Ink("#1E1E23"), Padding = new Thickness(12),
                CornerRadius = new CornerRadius(8), Child = panel });
            RefreshPanel(p);
        }
        var boxes = new Dictionary<string,CheckBox>();
        var sliders = new Dictionary<string,Slider>();
        if (p.Labels.Count != 0) Section("General");
        foreach (var pair in p.Labels) {
            int[] range;
            if (p.Ranges.TryGetValue(pair.Key,out range)) {
                var slider = new Slider { Minimum = range[0], Maximum = range[1], Value = imported == null ? p.Numbers[pair.Key] : imported.sliders[pair.Key],
                    TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0,4,0,12) };
                string title = pair.Value + "  ·  ";
                var caption = new TextBlock { Text = title + slider.Value, FontWeight = FontWeights.SemiBold };
                slider.ValueChanged += (s,e) => caption.Text = title + slider.Value;
                System.Windows.Automation.AutomationProperties.SetName(slider,pair.Value);
                sliders.Add(pair.Key,slider);
                body.Children.Add(caption);
                body.Children.Add(slider);
                continue;
            }
            var box = new CheckBox { Content = pair.Value, IsChecked = imported == null ? p.Settings[pair.Key] : imported.switches[pair.Key] };
            body.Children.Add(box);
            boxes.Add(pair.Key, box);
        }
        var fields = new Dictionary<string,Func<string>>();
        Action fieldChanged = () => {};
        RenderSettings(p, imported, fields, () => fieldChanged());
        if (!p.UpdateOnly) Section("Permissions");
        foreach (var grant in p.Grants) {
            Label(body,grant,true);
            Label(body,CommunityPlugin.Access[grant]);
            if (grant == "network") Label(body,String.Join(", ",p.Domains),true);
        }
        Section("Plugin");
        Row("Update plugin", "Check GitHub for a newer version.", "Update", () => Update(p, true));
        Row("Uninstall " + p.Name, "Remove this plugin and its settings.", "Uninstall", () => {
            Page("Remove " + p.Name + "?");
            Label(body, "This removes the installed copy and its settings.");
            ButtonFor(Footer(() => Settings(p)), "Uninstall", () => {
                session.Uninstall(p);
                Close();
            }).Background = Ink("#CD2B39");
        }, false, true);
        if (boxes.Count + sliders.Count + fields.Count != 0) {
            ButtonFor(actions, "Done", Close, true);
            Func<Preferences> read = () => {
                var choices = new Dictionary<string,bool>();
                foreach (var pair in boxes) choices.Add(pair.Key, pair.Value.IsChecked == true);
                var numbers = new Dictionary<string,int>();
                foreach (var pair in sliders) numbers.Add(pair.Key,(int)pair.Value.Value);
                var values = new Dictionary<string,string>();
                foreach (var pair in fields) values.Add(pair.Key,pair.Value());
                return new Preferences { plugin = p.Id, switches = choices, sliders = numbers, fields = values };
            };
            Transfer(p,read);
            var save = ButtonFor(actions, "Save Changes", () => {
                var chosen = read();
                chosen.Validate(p);
                session.Configure(p, chosen.switches, chosen.sliders, chosen.fields);
                Close();
            }, true);
            save.Visibility = Visibility.Collapsed;
            Action changed = fieldChanged = () => {
                actions.Children[0].Visibility = Visibility.Collapsed;
                save.Visibility = Visibility.Visible;
            };
            if (imported != null) changed();
            foreach (var box in boxes.Values) box.Click += (s,e) => changed();
            foreach (var slider in sliders.Values) slider.ValueChanged += (s,e) => changed();
        } else ButtonFor(actions, "Done", Close, true);
    }
}
