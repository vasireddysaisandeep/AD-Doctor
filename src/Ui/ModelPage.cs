using System;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>What the person looks after. It decides which menu the sidebar shows, and whether AD Doctor looks for a domain at start.</summary>
    public enum AppModel { OnPrem, Cloud, Hybrid }

    /// <summary>The question on the first start: on-premises, cloud or hybrid. The answer is remembered and can be changed in the account menu.</summary>
    public static class ModelPage
    {
        const string Key = "model";

        /// <summary>The remembered answer, null when nobody has answered yet.</summary>
        public static AppModel? Saved
        {
            get
            {
                switch (Settings.Get(Key, ""))
                {
                    case "onprem": return AppModel.OnPrem;
                    case "cloud": return AppModel.Cloud;
                    case "hybrid": return AppModel.Hybrid;
                    default: return null;
                }
            }
            set { Settings.Set(Key, value.HasValue ? value.Value.ToString().ToLowerInvariant() : ""); }
        }

        public static string Name(AppModel m) { return m == AppModel.OnPrem ? "On-premises" : m.ToString(); }

        public static FrameworkElement Build(Action<AppModel> choose)
        {
            StackPanel sp = new StackPanel();
            sp.VerticalAlignment = VerticalAlignment.Center;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Margin = new Thickness(24, 28, 24, 28);

            FrameworkElement logo = U.AppLogo(56);
            logo.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(logo);
            sp.Children.Add(Centred(U.Text("What do you manage?", 28, FontWeights.SemiBold, "Text"), 16));
            sp.Children.Add(Centred(U.Dim("AD Doctor shows only the menu you need.", 14), 4));

            WrapPanel cards = new WrapPanel();
            cards.HorizontalAlignment = HorizontalAlignment.Center;
            cards.Margin = new Thickness(0, 26, 0, 0);
            cards.Children.Add(Card(AppModel.OnPrem, Glyph.Server, "Active Directory on your own servers.",
                "Users, computers, groups, Group Policy, DNS, DHCP, delegation, health and reports.", choose));
            cards.Children.Add(Card(AppModel.Cloud, Glyph.Cloud, "Microsoft 365 only, no domain.",
                "Entra ID, Exchange, SharePoint, OneDrive, Teams, Intune and licenses, each in the main menu.", choose));
            cards.Children.Add(Card(AppModel.Hybrid, Glyph.Link, "Active Directory and Microsoft 365.",
                "Both menus, with a switch at the top to go from one to the other.", choose));
            sp.Children.Add(cards);
            sp.Children.Add(Centred(U.Dim("You can change this later in the menu at the bottom left.", 12.5), 22));

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.SetResourceReference(Control.BackgroundProperty, "Bg");
            sv.Content = sp;
            return sv;
        }

        static TextBlock Centred(TextBlock t, double top)
        {
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, top, 0, 0);
            return t;
        }

        static Button Card(AppModel model, string glyph, string lead, string menu, Action<AppModel> choose)
        {
            string hue = "Hue" + Theme.HueOf(glyph);
            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(22, 22, 22, 24);
            Border icon = U.IconTile(glyph, 48, 23, hue + "Bg", hue);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(icon);
            sp.Children.Add(U.M(U.Text(Name(model), 19, FontWeights.SemiBold, "Text"), 0, 16, 0, 0));
            sp.Children.Add(U.M(U.Wrap(U.Text(lead, 13.5, FontWeights.SemiBold, "Text")), 0, 8, 0, 0));
            sp.Children.Add(U.M(U.Wrap(U.Dim(menu, 13)), 0, 6, 0, 0));

            Button b = new Button();
            Style st = U.S("TileBtn");
            if (st != null) b.Style = st;
            b.Width = 280; b.MinHeight = 236;
            b.Margin = new Thickness(9);
            b.Padding = new Thickness(0);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.VerticalContentAlignment = VerticalAlignment.Top;
            b.Content = sp;
            System.Windows.Automation.AutomationProperties.SetName(b, Name(model) + ". " + lead);
            b.Click += delegate { choose(model); };
            return b;
        }
    }
}
