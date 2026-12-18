using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>Pick one entry from a list, with a filter box (zones, scopes).</summary>
    public class ChooseDialog : ModernDialog
    {
        readonly ListBox list = new ListBox();
        readonly List<string> items;
        public int SelectedIndex { get; private set; }

        public ChooseDialog(Window owner, string title, string prompt, List<string> items, int current) : base(owner, title, 560)
        {
            this.items = items;
            SelectedIndex = -1;
            Body.Children.Add(U.M(U.Dim(prompt, 12.5), 0, 0, 0, 8));
            TextBox f = U.Input("Filter...", "Input");
            f.Margin = new Thickness(0, 0, 0, 8);
            Body.Children.Add(f);
            list.Height = 320;
            list.Background = Brushes.Transparent;
            list.BorderThickness = new Thickness(0);
            Fill("");
            if (current >= 0 && current < list.Items.Count) { list.SelectedIndex = current; list.ScrollIntoView(list.SelectedItem); }
            f.TextChanged += delegate { Fill(f.Text.Trim()); };
            list.MouseDoubleClick += delegate { if (Pick()) DialogResult = true; };
            Body.Children.Add(list);
            AddOkCancel("Open", Pick);
            Loaded += delegate { f.Focus(); };
        }

        void Fill(string filter)
        {
            list.Items.Clear();
            Style st = U.S("ResultItem");
            for (int i = 0; i < items.Count; i++)
            {
                if (filter.Length > 0 && items[i].IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                ListBoxItem it = new ListBoxItem();
                if (st != null) it.Style = st;
                it.Content = U.Text(items[i]);
                it.Tag = i;
                list.Items.Add(it);
            }
        }

        bool Pick()
        {
            ListBoxItem it = list.SelectedItem as ListBoxItem;
            if (it == null) return false;
            SelectedIndex = (int)it.Tag;
            return true;
        }
    }

    /// <summary>New DNS record. Validation builds the exact text the DNS server will be given.</summary>
    public class AddRecordDialog : ModernDialog
    {
        readonly TextBox name, data, ttl;
        readonly List<RadioButton> types = new List<RadioButton>();
        readonly CheckBox ptr;
        readonly TextBlock hint;
        readonly Border error;
        readonly string zone;

        public string RecordType { get; private set; }
        public string RecordText { get; private set; }
        public string RecordName { get { return name.Text.Trim(); } }
        public string RecordData { get { return data.Text.Trim(); } }
        public bool AlsoPtr { get { return ptr.IsEnabled && ptr.IsChecked == true; } }

        public AddRecordDialog(Window owner, string zone, bool reverse) : base(owner, "Add a record to " + zone, 520)
        {
            this.zone = zone;
            StackPanel seg = new StackPanel();
            seg.Orientation = Orientation.Horizontal;
            seg.Margin = new Thickness(0, 0, 0, 14);
            Style st = U.S("Seg");
            foreach (string t in DnsService.AddableTypes)
            {
                RadioButton rb = new RadioButton();
                if (st != null) rb.Style = st;
                rb.Content = t;
                rb.Tag = t;
                rb.GroupName = "rrtype";
                rb.Margin = new Thickness(0, 0, 6, 0);
                rb.Checked += delegate { OnType(); };
                types.Add(rb);
                seg.Children.Add(rb);
            }
            Body.Children.Add(U.M(U.Dim("Type", 12), 0, 0, 0, 4));
            Body.Children.Add(seg);
            name = Field("Name (leave empty or @ for the zone itself)", U.Input("e.g. web01", "Input"));
            data = Field("Data", U.Input("", "Input"));
            hint = U.Wrap(U.Dim("", 12));
            hint.Margin = new Thickness(0, -10, 0, 12);
            Body.Children.Add(hint);
            ttl = Field("Time to live in seconds (optional, empty = zone default)", U.Input("3600", "Input"));
            ptr = Check("Also create the matching PTR record in the reverse zone", true);
            error = U.Banner("", Glyph.Error, "CritBg", "CritFg");
            error.Visibility = Visibility.Collapsed;
            error.Margin = new Thickness(0, 4, 0, 0);
            Body.Children.Add(error);
            types[reverse ? 3 : 0].IsChecked = true;
            AddOkCancel("Next", Validate);
        }

        void OnType()
        {
            foreach (RadioButton rb in types) if (rb.IsChecked == true) RecordType = (string)rb.Tag;
            switch (RecordType)
            {
                case "A": hint.Text = "IPv4 address, e.g. 10.0.0.25"; break;
                case "AAAA": hint.Text = "IPv6 address, e.g. fd00::25"; break;
                case "CNAME": hint.Text = "The host this name points to, e.g. web01." + zone; break;
                case "PTR": hint.Text = "The host name for this address, e.g. web01.contoso.com. Name is the last octet(s), e.g. 25"; break;
                case "MX": hint.Text = "Preference and mail server, e.g. 10 mail." + zone; break;
                case "TXT": hint.Text = "Free text, e.g. v=spf1 -all"; break;
            }
            if (ptr != null) ptr.IsEnabled = RecordType == "A";
        }

        bool Validate()
        {
            try
            {
                int t = 0;
                string tt = ttl.Text.Trim();
                if (tt.Length > 0 && (!int.TryParse(tt, out t) || t < 0 || t > 2147483647)) throw new ArgumentException("Time to live must be a number of seconds.");
                RecordText = DnsService.TextFor(zone, name.Text, RecordType, data.Text, t);
                error.Visibility = Visibility.Collapsed;
                return true;
            }
            catch (ArgumentException ex)
            {
                ((TextBlock)((DockPanel)error.Child).Children[1]).Text = ex.Message;
                error.Visibility = Visibility.Visible;
                return false;
            }
        }
    }

    /// <summary>New DHCP reservation, optionally pre-filled from a lease.</summary>
    public class ReservationDialog : ModernDialog
    {
        readonly TextBox ip, mac, name, desc;
        readonly Border error;
        readonly DhcpScope scope;

        public string Ip { get { return ip.Text.Trim(); } }
        public string Mac { get { return mac.Text.Trim(); } }
        public string ClientName { get { return name.Text.Trim(); } }
        public string Description { get { return desc.Text.Trim(); } }

        public ReservationDialog(Window owner, DhcpScope scope, string presetIp, string presetMac, string presetName) : base(owner, "New reservation in " + scope.Id, 500)
        {
            this.scope = scope;
            Body.Children.Add(U.M(U.Wrap(U.Dim((scope.Name ?? "") + "   ·   " + scope.Server + "   ·   " + scope.RangeText, 12.5)), 0, 0, 0, 12));
            ip = Field("IP address", U.Input("e.g. 10.0.0.50", "Input"));
            mac = Field("MAC address", U.Input("e.g. 00-15-5D-01-02-03", "Input"));
            name = Field("Name", U.Input("e.g. printer-2nd-floor", "Input"));
            desc = Field("Description (optional)", U.Input("", "Input"));
            ip.Text = presetIp ?? ""; mac.Text = presetMac ?? ""; name.Text = presetName ?? "";
            if (scope.Failover != null)
                Note("This scope is in the failover relationship \u201C" + scope.Failover + "\u201D. After adding the reservation, replicate the scope " +
                     "(DHCP console, right-click the scope, Replicate Scope) so the partner server has it too.");
            error = U.Banner("", Glyph.Error, "CritBg", "CritFg");
            error.Visibility = Visibility.Collapsed;
            error.Margin = new Thickness(0, 8, 0, 0);
            Body.Children.Add(error);
            AddOkCancel("Next", Validate);
        }

        bool Validate()
        {
            try
            {
                uint a = DhcpApi.ParseIp(ip.Text);
                DhcpApi.ParseMac(mac.Text);
                if (!scope.Contains(a)) throw new ArgumentException(ip.Text.Trim() + " is not inside scope " + scope.Id + ".");
                if (name.Text.Trim().Length == 0) throw new ArgumentException("Enter a name, so the reservation can be recognised later.");
                return true;
            }
            catch (ArgumentException ex)
            {
                ((TextBlock)((DockPanel)error.Child).Children[1]).Text = ex.Message;
                error.Visibility = Visibility.Visible;
                return false;
            }
        }
    }
}
