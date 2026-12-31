using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>Themed dialog shell: title, body, right-aligned buttons.</summary>
    public class ModernDialog : Window
    {
        protected readonly StackPanel Body = new StackPanel();
        protected readonly StackPanel Buttons = new StackPanel();
        protected Button Primary;

        public ModernDialog(Window owner, string title, double width)
        {
            Owner = owner;
            Title = title;
            Width = width;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            FontFamily = new FontFamily(Theme.UiFont);
            FontSize = 13;
            UseLayoutRounding = true;
            SetResourceReference(BackgroundProperty, "Surface");
            SetResourceReference(ForegroundProperty, "Text");
            SourceInitialized += delegate { Theme.ApplyTitleBar(this); };

            DockPanel root = new DockPanel();
            root.Margin = new Thickness(24, 20, 24, 20);
            TextBlock t = U.Text(title, 20, FontWeights.SemiBold, "Text");
            t.Margin = new Thickness(0, 0, 0, 16);
            t.TextWrapping = TextWrapping.Wrap;
            DockPanel.SetDock(t, Dock.Top);
            Buttons.Orientation = Orientation.Horizontal;
            Buttons.HorizontalAlignment = HorizontalAlignment.Right;
            Buttons.Margin = new Thickness(0, 16, 0, 0);
            DockPanel.SetDock(Buttons, Dock.Bottom);
            root.Children.Add(t);
            root.Children.Add(Buttons);
            root.Children.Add(Body);
            Content = root;
            PreviewKeyDown += delegate (object s, KeyEventArgs e) { if (e.Key == Key.Escape) { DialogResult = false; } };
        }

        protected Button AddButton(string text, bool primary, Action click)
        {
            Button b = U.Btn(text, null, click, primary ? "AccentBtn" : "Btn");
            b.MinWidth = 96;
            b.Margin = new Thickness(8, 0, 0, 0);
            if (primary) { b.IsDefault = true; Primary = b; }
            Buttons.Children.Add(b);
            return b;
        }

        protected void AddOkCancel(string okText, Func<bool> validate)
        {
            AddButton(okText, true, delegate { if (validate == null || validate()) DialogResult = true; });
            AddButton("Cancel", false, delegate { DialogResult = false; });
        }

        protected T Field<T>(string label, T control) where T : FrameworkElement
        {
            TextBlock l = U.Dim(label, 12);
            l.Margin = new Thickness(0, 0, 0, 4);
            control.Margin = new Thickness(0, 0, 0, 14);
            Body.Children.Add(l);
            Body.Children.Add(control);
            return control;
        }

        protected CheckBox Check(string text, bool value)
        {
            CheckBox c = new CheckBox();
            c.Content = text;
            c.IsChecked = value;
            c.Margin = new Thickness(0, 0, 0, 10);
            Body.Children.Add(c);
            return c;
        }

        protected void Note(string text)
        {
            Body.Children.Add(U.Banner(text, Glyph.Info, "InfoBg", "InfoFg"));
        }

        public static PasswordBox Pwd()
        {
            PasswordBox p = new PasswordBox();
            Style s = U.S("InputPwd");
            if (s != null) p.Style = s;
            return p;
        }

        // --------------------------------------------------------------- simple helpers

        public static bool Confirm(Window owner, string title, string message, string okText)
        {
            ModernDialog d = new ModernDialog(owner, title, 460);
            d.Body.Children.Add(U.Wrap(U.Text(message, 13.5, FontWeights.Normal, "Text")));
            d.AddOkCancel(okText ?? "OK", null);
            return d.ShowDialog() == true;
        }

        public static void Alert(Window owner, string title, string message, bool error)
        {
            ModernDialog d = new ModernDialog(owner, title, 480);
            d.Body.Children.Add(U.Banner(message, error ? Glyph.Error : Glyph.Info, error ? "CritBg" : "InfoBg", error ? "CritFg" : "InfoFg"));
            d.AddButton("OK", true, delegate { d.DialogResult = true; });
            d.ShowDialog();
        }

        public static void ShowText(Window owner, string title, string text)
        {
            ModernDialog d = new ModernDialog(owner, title, 720);
            TextBox t = U.Value(text);
            t.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            t.FontSize = 12.5;
            t.MaxHeight = 520;
            t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            d.Body.Children.Add(t);
            d.AddButton("Copy", false, delegate { try { Clipboard.SetText(text); } catch { } });
            d.AddButton("Close", true, delegate { d.DialogResult = true; });
            d.ShowDialog();
        }
    }

    public class ConnectDialog : ModernDialog
    {
        readonly TextBox server, user;
        readonly PasswordBox pass;
        public string Server { get { return server.Text.Trim(); } }
        public string User { get { return user.Text.Trim(); } }
        public string Password { get { return pass.Password; } }

        public ConnectDialog(Window owner, string s, string u) : base(owner, "Connect to Active Directory", 460)
        {
            Note("Leave everything empty to use the current domain and your signed-in account.");
            server = Field("Domain or domain controller", U.Input("corp.example.com or dc01.corp.example.com", "Input"));
            server.Text = s ?? "";
            user = Field("User name (DOMAIN\\user)", U.Input("current user", "Input"));
            user.Text = u ?? "";
            pass = Field("Password", Pwd());
            AddOkCancel("Connect", null);
            Loaded += delegate { server.Focus(); };
        }
    }

    /// <summary>Name, address and app registration of a Microsoft 365 tenant in the list.</summary>
    public class TenantDialog : ModernDialog
    {
        public Cloud.SavedTenant Result;

        /// <param name="old">the tenant to change, null for a new one</param>
        public TenantDialog(Window owner, Cloud.SavedTenant old, List<Cloud.SavedTenant> all) : base(owner, old == null ? "Add a tenant" : "Edit " + old.Title, 480)
        {
            TextBox name = Field("Name in AD Doctor (optional)", U.Input("the tenant's own name", "Input"));
            TextBox tenant = Field("Tenant (domain name or tenant ID)", U.Input("contoso.com", "Input"));
            TextBox client = Field("Application (client) ID", U.Input("from the app registration in this tenant", "Input"));
            System.Windows.Automation.AutomationProperties.SetName(name, "Name in AD Doctor");
            System.Windows.Automation.AutomationProperties.SetName(tenant, "Tenant");
            System.Windows.Automation.AutomationProperties.SetName(client, "Client ID");
            if (old != null) { name.Text = old.Name; tenant.Text = old.Tenant; client.Text = old.ClientId; }
            Note("Every tenant needs its own app registration, set up once. The steps are on the Microsoft 365 page.");
            AddOkCancel("Save", delegate
            {
                Cloud.SavedTenant t = new Cloud.SavedTenant { Name = name.Text.Trim(), Tenant = tenant.Text.Trim(), ClientId = client.Text.Trim() };
                string problem = Cloud.SavedTenants.Problem(t, all, old);
                if (problem != null) { Alert(this, "Check the details", problem, true); return false; }
                Result = t;
                return true;
            });
            Loaded += delegate { name.Focus(); };
        }
    }

    public class PasswordDialog : ModernDialog
    {
        readonly PasswordBox p1, p2;
        readonly CheckBox must, unlock;
        readonly TextBox shown;
        public string Password { get { return p1.Password; } }
        public bool MustChange { get { return must.IsChecked == true; } }
        public bool Unlock { get { return unlock.IsChecked == true; } }

        public PasswordDialog(Window owner, string who, bool lockedOut) : base(owner, "Reset password for " + who, 480)
        {
            p1 = Field("New password", Pwd());
            p2 = Field("Confirm password", Pwd());
            shown = U.Value("");
            shown.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            shown.FontSize = 15;
            shown.Visibility = Visibility.Collapsed;
            shown.Margin = new Thickness(0, 0, 0, 12);
            Button gen = U.Btn("Generate strong password", Glyph.Key, delegate
            {
                string pw = AdActions.GeneratePassword(16);
                p1.Password = pw; p2.Password = pw;
                shown.Text = pw;
                shown.Visibility = Visibility.Visible;
            }, "Btn");
            gen.HorizontalAlignment = HorizontalAlignment.Left;
            gen.Margin = new Thickness(0, 0, 0, 10);
            Body.Children.Add(gen);
            Body.Children.Add(shown);
            must = Check("User must change password at next logon", true);
            unlock = Check("Unlock the account", lockedOut);
            Note("Untick 'must change' for VPN / remote users - they usually cannot complete the change prompt.");
            AddOkCancel("Reset password", delegate
            {
                if (p1.Password.Length == 0 || p1.Password != p2.Password)
                {
                    Alert(this, "Check the password", "The passwords are empty or do not match.", true);
                    return false;
                }
                return true;
            });
            Loaded += delegate { p1.Focus(); };
        }
    }

    /// <summary>Search AD and pick one object.</summary>
    public class PickObjectDialog : ModernDialog
    {
        readonly AdConnection conn;
        readonly string kind;
        readonly TextBox box;
        readonly ListBox list;
        public SearchHit Selected;

        public PickObjectDialog(Window owner, AdConnection c, string title, string kind) : base(owner, title, 560)
        {
            conn = c;
            this.kind = kind;
            box = U.Input("Type a name and press Enter", "Search");
            box.Margin = new Thickness(0, 0, 0, 10);
            box.KeyDown += delegate (object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; DoSearch(); } };
            Body.Children.Add(box);
            list = new ListBox();
            list.Height = 320;
            list.Background = Brushes.Transparent;
            list.BorderThickness = new Thickness(0);
            list.MouseDoubleClick += delegate { Accept(); };
            Body.Children.Add(list);
            AddButton("Select", true, delegate { Accept(); });
            AddButton("Cancel", false, delegate { DialogResult = false; });
            Primary.IsDefault = false;
            Loaded += delegate { box.Focus(); };
        }

        int searchToken;

        async void DoSearch()
        {
            string text = box.Text;
            int t = ++searchToken;
            list.Items.Clear();
            Cursor = Cursors.Wait;
            try
            {
                List<SearchHit> hits = await Task.Run(() => AdSearch.Find(conn, text, kind));
                if (t != searchToken) return;   // a newer search was started
                Style st = U.S("ResultItem");
                foreach (SearchHit h in hits)
                {
                    // only accounts and groups can be group members
                    if (h.Kind != AdObjectKind.User && h.Kind != AdObjectKind.Computer && h.Kind != AdObjectKind.Group) continue;
                    ListBoxItem it = new ListBoxItem();
                    if (st != null) it.Style = st;
                    it.Content = MainWindow.ResultRow(h);
                    it.Tag = h;
                    list.Items.Add(it);
                }
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            }
            catch (Exception ex) { if (t == searchToken) Alert(this, "Search failed", AdActions.Friendly(ex), true); }
            finally { if (t == searchToken) Cursor = null; }
        }

        void Accept()
        {
            ListBoxItem it = list.SelectedItem as ListBoxItem;
            if (it == null) return;
            Selected = (SearchHit)it.Tag;
            DialogResult = true;
        }
    }

    /// <summary>Pick one entry from a fixed list.</summary>
    public class ListPickDialog : ModernDialog
    {
        readonly ListBox list;
        public int SelectedIndex { get { return list.SelectedIndex; } }

        public ListPickDialog(Window owner, string title, string prompt, List<string> items) : base(owner, title, 520)
        {
            Body.Children.Add(U.M(U.Dim(prompt, 12.5), 0, 0, 0, 8));
            list = new ListBox();
            list.Height = 300;
            list.Background = Brushes.Transparent;
            list.BorderThickness = new Thickness(0);
            Style st = U.S("ResultItem");
            foreach (string s in items)
            {
                ListBoxItem it = new ListBoxItem();
                if (st != null) it.Style = st;
                it.Content = U.Text(s);
                list.Items.Add(it);
            }
            list.MouseDoubleClick += delegate { if (list.SelectedIndex >= 0) DialogResult = true; };
            Body.Children.Add(list);
            AddOkCancel("Remove", delegate { return list.SelectedIndex >= 0; });
        }
    }
}
