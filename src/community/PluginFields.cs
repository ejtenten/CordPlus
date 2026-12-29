using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed partial class PluginWindow {
    static void RichRow(Panel target, PluginControl row) {
        if (!String.IsNullOrEmpty(row.label)) Label(target,row.Caption,row.type != "text");
        if (row.type == "list")
            foreach (var item in row.options) Label(target,"•  " + item);
        if (row.type != "table") return;
        var grid = new Grid { Margin = new Thickness(0,4,0,10) };
        for (int i = 0; i < row.rows.Length; i++) {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int j = 0; j < row.rows[i].Length; j++) {
                if (grid.ColumnDefinitions.Count <= j) grid.ColumnDefinitions.Add(new ColumnDefinition());
                var cell = new StackPanel { Margin = new Thickness(5,3,5,0) };
                Label(cell,row.rows[i][j],i == 0);
                Grid.SetColumn(cell,j);
                Grid.SetRow(cell,i);
                grid.Children.Add(cell);
            }
        }
        target.Children.Add(grid);
    }

    // Buttons switch between live panels. An unsaved value survives navigation between tabs.
    void RenderSettings(CommunityPlugin p, Preferences imported, Dictionary<string,Func<string>> getters, Action changed) {
        if (p.Controls == null || p.Controls.Count == 0) return;
        var tabs = new Dictionary<string,StackPanel>();
        var strip = new WrapPanel { Margin = new Thickness(0,10,0,6) };
        body.Children.Add(strip);
        var sections = new Dictionary<string,string>();
        foreach (var field in p.Controls) {
            var name = field.tab ?? "General";
            StackPanel target;
            if (!tabs.TryGetValue(name,out target)) {
                target = new StackPanel { Visibility = tabs.Count == 0 ? Visibility.Visible : Visibility.Collapsed };
                tabs.Add(name,target);
                var button = ButtonFor(strip,name,() => {
                    foreach (var pair in tabs)
                        pair.Value.Visibility = pair.Key == name ? Visibility.Visible : Visibility.Collapsed;
                    foreach (Button b in strip.Children)
                        b.Background = Ink((string)b.Content == name ? "#5865F2" : "#36373E");
                },tabs.Count == 1);
                button.Margin = new Thickness(0,0,6,6);
                body.Children.Add(target);
            }
            string section;
            if (field.section != null && (!sections.TryGetValue(name,out section) || section != field.section)) {
                sections[name] = field.section;
                Label(target,field.section,true);
            }
            string value;
            var current = imported == null ? p.Fields : imported.fields;
            if (current == null || !current.TryGetValue(field.key,out value) || !field.Accepts(value)) value = field.value;
            getters.Add(field.key,RenderField(target,field,value,changed));
        }
        if (tabs.Count == 1) strip.Visibility = Visibility.Collapsed;
    }

    Func<string> RenderField(StackPanel parent, PluginControl item, string value, Action changed) {
        var line = new StackPanel { Margin = new Thickness(0,4,0,10) };
        parent.Children.Add(line);
        if (item.type == "toggle") {
            var toggle = new CheckBox { Content = item.label, IsChecked = value == "true" };
            toggle.Click += (s,e) => changed();
            line.Children.Add(toggle);
            return () => toggle.IsChecked == true ? "true" : "false";
        }
        if (item.type == "slider") {
            var slider = new Slider { Minimum = item.min, Maximum = item.max, Value = int.Parse(value),
                IsSnapToTickEnabled = true, TickFrequency = 1 };
            var title = new TextBlock { Text = item.label + "  ·  " + value, TextWrapping = TextWrapping.Wrap };
            slider.ValueChanged += (s,e) => { title.Text = item.label + "  ·  " + slider.Value; changed(); };
            line.Children.Add(title);
            line.Children.Add(slider);
            return () => ((int)slider.Value).ToString();
        }
        Label(line,item.label,true);
        if (item.type == "select") {
            var menu = new ComboBox { ItemsSource = item.options, SelectedItem = value, MinHeight = 32,
                Padding = new Thickness(9,5,9,5), Foreground = Brushes.Black };
            menu.SelectionChanged += (s,e) => changed();
            line.Children.Add(menu);
            return () => (string)menu.SelectedItem;
        }
        if (item.type == "color") {
            var picker = ButtonFor(line,value,() => {},false);
            Action repaint = () => {
                var brush = (SolidColorBrush)Ink(value);
                picker.Background = brush;
                var c = brush.Color;
                picker.Foreground = c.R * 299 + c.G * 587 + c.B * 114 > 150000 ? Brushes.Black : Brushes.White;
                picker.Content = value;
            };
            repaint();
            picker.Click += (s,e) => {
                using (var dialog = new System.Windows.Forms.ColorDialog {
                    FullOpen = true, Color = System.Drawing.ColorTranslator.FromHtml(value) }) {
                    if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                    value = "#" + (dialog.Color.ToArgb() & 0xFFFFFF).ToString("X6");
                    repaint();
                    changed();
                }
            };
            return () => value;
        }
        var box = Field(value);
        box.MaxLength = 1024;
        var input = Input(box,item.label);
        box.TextChanged += (s,e) => changed();
        line.Children.Add(input);
        return () => box.Text;
    }

    [DataContract]
    internal sealed class Preferences {
        [DataMember] public string plugin;
        [DataMember] public Dictionary<string,bool> switches;
        [DataMember] public Dictionary<string,int> sliders;
        [DataMember] public Dictionary<string,string> fields;

        internal void Validate(CommunityPlugin p) {
            if (plugin != p.Id || switches == null || sliders == null || fields == null ||
                switches.Count != p.Settings.Count || sliders.Count != p.Ranges.Count ||
                fields.Count != (p.Controls == null ? 0 : p.Controls.Count))
                throw new InvalidDataException("Choose settings exported from this plugin.");
            foreach (var key in switches.Keys)
                if (!p.Settings.ContainsKey(key)) throw new InvalidDataException("Unknown switch.");
            foreach (var pair in sliders) {
                int[] range;
                if (!p.Ranges.TryGetValue(pair.Key,out range) || pair.Value < range[0] || pair.Value > range[1])
                    throw new InvalidDataException("Invalid slider value.");
            }
            if (p.Controls != null) foreach (var item in p.Controls) {
                string v;
                if (!fields.TryGetValue(item.key,out v) || !item.Accepts(v))
                    throw new InvalidDataException("Invalid setting for " + item.label + ".");
                PluginControl.ValidateField(item.key,v);
            }
        }
    }

    void Transfer(CommunityPlugin p, Func<Preferences> read) {
        var buttons = new WrapPanel { Margin = new Thickness(0,6,0,6) };
        var serializer = new DataContractJsonSerializer(typeof(Preferences));
        ButtonFor(buttons,"Export settings",() => {
            var choices = read();
            choices.Validate(p);
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Settings|*.json", FileName = p.Id + ".json" };
            if (dialog.ShowDialog(this) == true)
                using (var file = dialog.OpenFile()) serializer.WriteObject(file,choices);
        }).Margin = new Thickness(0,0,8,0);
        ButtonFor(buttons,"Import settings",() => {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Settings|*.json" };
            if (dialog.ShowDialog(this) != true) return;
            Preferences chosen;
            using (var file = dialog.OpenFile()) {
                if (file.Length > 512 * 1024) throw new InvalidDataException("Settings file too large.");
                chosen = (Preferences)serializer.ReadObject(file);
            }
            chosen.Validate(p);
            Settings(p,chosen);
        });
        body.Children.Add(buttons);
    }
}
