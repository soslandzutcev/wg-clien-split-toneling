using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WGSplit
{
    internal sealed class CountryEditor
    {
        readonly Dashboard view;
        readonly ComboBox country, action, fallback;
        readonly StackPanel rows;
        readonly TextBox search;
        readonly System.Collections.Generic.Dictionary<string,string> aliases = new System.Collections.Generic.Dictionary<string,string>();
        readonly System.Collections.Generic.Dictionary<string,DockPanel> assigned = new System.Collections.Generic.Dictionary<string,DockPanel>();
        readonly Button save, add;
        CountryRules draft;
        Profile target;
        public event Action<Profile, string> Apply;

        public CountryEditor(Dashboard dashboard)
        {
            view = dashboard;
            country = view.Find<ComboBox>("Country");
            action = view.Find<ComboBox>("Action");
            fallback = view.Find<ComboBox>("DefaultRoute");
            rows = view.Find<StackPanel>("RuleRows");
            save = view.Find<Button>("SaveRules");
            add = view.Find<Button>("AddRule");
            using (var input = new StreamReader(typeof(CountryEditor).Assembly.GetManifestResourceStream("CountrySearch.ru.txt")))
            {
                string line;
                while ((line = input.ReadLine()) != null) aliases[line.Substring(0, 2)] = line.Substring(3);
            }
            aliases["GB"] += " UK Britain Англия";
            aliases["US"] += " USA Америка";
            aliases["RU"] += " РФ";
            search = view.Find<TextBox>("Search");
            search.TextChanged += delegate { Filter(); };
            search.PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e) {
                if (e.Key == System.Windows.Input.Key.Escape) { search.Clear(); e.Handled = true; }
                if (e.Key == System.Windows.Input.Key.Down && country.Items.Count > 0)
                { country.Focus(); country.IsDropDownOpen = true; e.Handled = true; }
            };
            view.Find<Button>("ClearSearch").Click += delegate { search.Clear(); search.Focus(); };
            country.SelectionChanged += delegate { Validate(); };
            fallback.SelectionChanged += delegate {
                action.SelectedIndex = fallback.SelectedIndex;
                Validate();
            };
            add.Click += delegate {
                var item = country.SelectedItem as Country;
                if (item == null) return;
                draft.Routes[item.Code] = action.SelectedIndex == 0;
                Refresh();
            };
            save.Click += delegate { Apply(target, draft.Save()); };
            view.Find<Button>("ClearRoutes").Click += delegate { Apply(target, null); };
        }

        public void Open(Profile profile)
        {
            target = profile;
            draft = CountryRules.Read(target.Direct);
            view.Find<TextBlock>("ProfileLabel").Text = profile.Name + "   /   " + Country.All.Count + " countries and territories";
            fallback.SelectedIndex = draft.DefaultDirect ? 1 : 0;
            action.SelectedIndex = fallback.SelectedIndex;
            view.Find<Button>("ClearRoutes").IsEnabled = profile.Direct != null;
            Refresh();
            view.ShowEditor();
        }

        void Refresh()
        {
            rows.Children.Clear();
            assigned.Clear();
            foreach (var route in draft.Routes)
            {
                var item = Country.All[route.Key];
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
                var remove = new Button { Content = "×", Padding = new Thickness(9,1,9,4), Margin = new Thickness(8,0,0,0),
                    FontSize = 19, ToolTip = "Remove " + item.Name };
                AutomationProperties.SetName(remove, "Remove " + item.Name);
                remove.Click += delegate { draft.Routes.Remove(item.Code); Refresh(); };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var direction = new ComboBox { ItemsSource = new[] { "Direct", "VPN" }, SelectedIndex = route.Value ? 0 : 1,
                    Width = 92, Padding = new Thickness(7,5,7,5), Margin = new Thickness(5,0,0,0) };
                AutomationProperties.SetName(direction, "Route for " + item.Name);
                direction.SelectionChanged += delegate {
                    draft.Routes[item.Code] = direction.SelectedIndex == 0;
                    Validate();
                };
                DockPanel.SetDock(direction, Dock.Right);
                row.Children.Add(direction);
                row.Children.Add(new TextBlock { Text = item.ToString(), FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = item.Name });
                rows.Children.Add(row);
                assigned.Add(item.Code, row);
            }
            search.Clear();
            Filter();
        }

        bool Matches(Country item, string query)
        {
            string localized;
            bool match = item.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                item.Code.StartsWith(query, StringComparison.OrdinalIgnoreCase) ||
                (aliases.TryGetValue(item.Code, out localized) && localized.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            return match;
        }

        void Filter()
        {
            if (draft == null) return;
            string query = search.Text.Trim();
            bool empty = query.Length == 0;
            view.Find<TextBlock>("Placeholder").Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            view.Find<Button>("ClearSearch").Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            bool exact = Country.All.ContainsKey(query.ToUpperInvariant());
            var hits = Country.All.Values.Where(c => exact ? c.Code.Equals(query, StringComparison.OrdinalIgnoreCase) : Matches(c, query))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var pair in assigned)
                pair.Value.Visibility = hits.Contains(Country.All[pair.Key]) ? Visibility.Visible : Visibility.Collapsed;
            country.ItemsSource = hits.Where(c => !draft.Routes.ContainsKey(c.Code)).ToList();
            country.SelectedIndex = !empty && country.Items.Count > 0 ? 0 : -1;
            country.IsEnabled = country.Items.Count > 0;
            var hint = view.Find<TextBlock>("Hint");
            hint.Text = empty ? "Choose a country and click Add." : hits.Count == 0 ? "No countries found." :
                country.Items.Count == 0 ? "Already added. Change the route below." : string.Format("{0} available · Open the list to see matches.", country.Items.Count);
            hint.Visibility = empty && assigned.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            Validate();
        }

        void Validate()
        {
            if (draft == null) return;
            draft.DefaultDirect = fallback.SelectedIndex == 1;
            add.IsEnabled = country.SelectedItem != null;
            int count = draft.Routes.Where(pair => pair.Value != draft.DefaultDirect).Sum(pair => Country.All[pair.Key].Count);
            bool valid = count <= CountryRules.Limit && target.Routes == "0.0.0.0/0" && target.Dns != "System default";
            save.IsEnabled = valid && draft.Routes.Count > 0;
            view.Find<TextBlock>("RouteCount").Text = !valid
                ? (count > CountryRules.Limit ? "Too many routes. Change the default or remove a country."
                    : "Requires AllowedIPs = 0.0.0.0/0 and IPv4 DNS servers.")
                : string.Format("{0} countries   ·   {1:N0} route exceptions", draft.Routes.Count, count);
        }
    }
}
