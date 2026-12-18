using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>
    /// Domain-wide "Audit" page: the read-only security and configuration check,
    /// shown natively. Affected objects open in the object view, so a finding leads straight to its fix.
    /// </summary>
    public class AuditView
    {
        static readonly string[] Sevs = { "Critical", "High", "Medium", "Low" };

        readonly AuditResult r;
        readonly Action<string, string> open;      // (kind, value): "sam", "gpoguid" or "gponame"
        readonly StackPanel filterHost = new StackPanel();
        readonly StackPanel list = new StackPanel();
        string sevFilter, catFilter;

        public FrameworkElement Root { get; private set; }

        // ============================================================ colours

        static string SevHex(string s)
        {
            switch (s) { case "Critical": return "#E5484D"; case "High": return "#F07B3F"; case "Medium": return "#E8A13A"; default: return "#5B6CF0"; }
        }

        static string SevFgHex(string s)
        {
            if (Theme.Dark)
                switch (s) { case "Critical": return "#FF8E8E"; case "High": return "#FFA66E"; case "Medium": return "#FFC964"; default: return "#A6ACFF"; }
            switch (s) { case "Critical": return "#C8312B"; case "High": return "#B4501C"; case "Medium": return "#8A5A00"; default: return "#3F4AC4"; }
        }

        static Brush Tint(string hex)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            c.A = Theme.Dark ? (byte)0x38 : (byte)0x22;
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        static Border SevChip(string sev)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(11);
            b.Padding = new Thickness(9, 2, 10, 2);
            b.Background = Tint(SevHex(sev));
            TextBlock t = U.Text(sev, 12, FontWeights.SemiBold, null);
            t.Foreground = Theme.Solid(SevFgHex(sev));
            b.Child = t;
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        // ============================================================ intro (before the first run)

        public static FrameworkElement Intro(string domain, Action run, string error, bool elevationTip)
        {
            StackPanel sp = new StackPanel();
            sp.MaxWidth = 760;
            sp.Margin = new Thickness(28, 40, 28, 28);
            sp.HorizontalAlignment = HorizontalAlignment.Center;

            Border ic = new Border();
            ic.Width = 56; ic.Height = 56; ic.CornerRadius = new CornerRadius(14);
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            ic.SetResourceReference(Border.BackgroundProperty, "Selected");
            TextBlock g = U.Icon(Glyph.Shield, 26, "Accent");
            g.HorizontalAlignment = HorizontalAlignment.Center;
            ic.Child = g;
            sp.Children.Add(ic);

            sp.Children.Add(U.M(U.Text("Audit", 26, FontWeights.SemiBold, "Text"), 0, 16, 0, 4));
            sp.Children.Add(U.Wrap(U.Dim("A read-only security and configuration check of " + domain + ". Every finding is scored by severity, " +
                "comes with a recommendation, and lists the affected objects, which you can open here to fix them.", 14)));

            if (!string.IsNullOrEmpty(error))
                sp.Children.Add(U.M(U.Banner("The last audit failed: " + error, Glyph.Error, "CritBg", "CritFg"), 0, 16, 0, 0));
            if (elevationTip)
                sp.Children.Add(U.M(U.Banner("AD Doctor is running on a domain controller without administrator rights. " +
                    "To include the local service, LDAP signing and SMBv1 checks, restart it with Run as administrator.", Glyph.Warning, "WarnBg", "WarnFg"), 0, 16, 0, 0));

            string[][] areas =
            {
                new string[] { "Domain controllers", "Reachability, core services, Print Spooler, OS support, backup age, FSMO roles" },
                new string[] { "Replication", "Failing links and links not replicated in 24 hours" },
                new string[] { "Privileged access", "Admin groups (nested), Kerberoastable admins, krbtgt password age" },
                new string[] { "User accounts", "Stale, non-expiring or not-required passwords, AS-REP roastable, SPNs, SID history" },
                new string[] { "Computer accounts", "Stale, unsupported OS, unconstrained delegation, machine account quota" },
                new string[] { "Group Policy", "Unlinked and empty GPOs, GPP passwords in SYSVOL, SYSVOL state, FRS vs DFSR" },
                new string[] { "Security settings", "Password and lockout policy, LDAP signing, channel binding, SMBv1, LAPS, Recycle Bin" },
                new string[] { "Sites and trusts", "Sites without subnets or DCs, SID filtering, selective authentication" }
            };
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < areas.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock k = U.Text(areas[i][0], 13, FontWeights.SemiBold, "Text");
                k.Margin = new Thickness(0, 5, 0, 5);
                k.VerticalAlignment = VerticalAlignment.Top;
                TextBlock v = U.Wrap(U.Dim(areas[i][1], 13));
                v.Margin = new Thickness(0, 5, 0, 5);
                Grid.SetRow(k, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                grid.Children.Add(k); grid.Children.Add(v);
            }
            Border card = U.TitledCard("What it checks", Glyph.List, grid, null);
            card.Margin = new Thickness(0, 20, 0, 18);
            sp.Children.Add(card);

            Button go = U.Btn("Run audit", Glyph.Shield, run, "AccentBtn");
            go.HorizontalAlignment = HorizontalAlignment.Left;
            go.Padding = new Thickness(18, 9, 18, 9);
            sp.Children.Add(go);
            sp.Children.Add(U.M(U.Wrap(U.Dim("Nothing in the directory is changed. It usually takes one to five minutes, longer in large domains. " +
                "Service, LDAP signing, SMBv1 and backup checks need administrator rights on the domain controllers; " +
                "anything that cannot be read is listed as not collected, never as a pass or a failure.", 12.5)), 0, 12, 0, 0));

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Content = sp;
            return sv;
        }

        // ============================================================ results

        public AuditView(AuditResult result, Action<string, string> open, Action rerun)
        {
            r = result;
            this.open = open;

            StackPanel root = new StackPanel();
            root.Margin = new Thickness(28, 22, 16, 24);

            // ---------------- header
            DockPanel head = new DockPanel();
            head.Margin = new Thickness(0, 0, 12, 16);
            StackPanel btns = U.Row(U.Btn("Run again", Glyph.Refresh, rerun, "Btn"));
            btns.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(btns, Dock.Right);
            head.Children.Add(btns);
            StackPanel titles = new StackPanel();
            titles.Children.Add(U.Text("Audit", 26, FontWeights.SemiBold, "Text"));
            TimeSpan took = r.Finished - r.Started;
            titles.Children.Add(U.Trim(U.Dim(r.Domain + "   ·   run " + r.Finished.ToString("dd MMM yyyy HH:mm", CultureInfo.CurrentCulture) +
                " in " + (took.TotalMinutes >= 1 ? ((int)took.TotalMinutes) + " min " + took.Seconds + " s" : ((int)took.TotalSeconds) + " s") +
                "   ·   " + (r.Data.Meta.Collector ?? ""), 13)));
            if (r.PreviousTotal.HasValue)
            {
                int delta = r.Findings.Count - r.PreviousTotal.Value;
                string when = r.PreviousRun.HasValue ? r.PreviousRun.Value.ToLocalTime().ToString("dd MMM yyyy", CultureInfo.CurrentCulture) : "the last run";
                Border ch = delta < 0 ? U.Chip(N(-delta) + " fewer findings than on " + when, Glyph.Check, "OkBg", "OkFg")
                          : delta > 0 ? U.Chip(N(delta) + " more findings than on " + when, Glyph.Warning, "WarnBg", "WarnFg")
                          : U.Chip("Same number of findings as on " + when, Glyph.Info, "Surface2", "TextDim");
                ch.HorizontalAlignment = HorizontalAlignment.Left;
                ch.Margin = new Thickness(0, 8, 0, 0);
                titles.Children.Add(ch);
            }
            head.Children.Add(titles);
            root.Children.Add(head);

            // ---------------- not collected
            if (r.Data.Errors.Count > 0)
            {
                Border b = U.Banner(r.Data.Errors.Count + " check(s) could not be collected, so they are left out of the findings rather than reported as passed. " +
                    "Details are at the bottom of this page.", Glyph.Warning, "WarnBg", "WarnFg");
                b.Margin = new Thickness(0, 0, 12, 14);
                root.Children.Add(b);
            }

            root.Children.Add(filterHost);
            list.Margin = new Thickness(0, 4, 12, 0);
            root.Children.Add(list);
            Render();

            // ---------------- domain controllers, summary, privileged groups
            WrapPanel more = new WrapPanel();
            more.Margin = new Thickness(0, 18, 0, 0);
            Border dcs = DashboardView.Card("Domain controllers", Glyph.Server, DcTable(), double.NaN);
            dcs.MinWidth = 820;
            more.Children.Add(dcs);
            more.Children.Add(DashboardView.Card("Domain summary", Glyph.Info, Summary(), 460));
            more.Children.Add(DashboardView.Card("Privileged groups", Glyph.Shield, PrivBars(), 400));
            if (r.Data.Errors.Count > 0)
                more.Children.Add(DashboardView.Card("Checks not collected", Glyph.Warning, ErrorTable(), 820));
            root.Children.Add(more);

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Content = root;
            Root = sv;
        }

        int Count(string sev, string cat)
        {
            int n = 0;
            foreach (DomainAudit.Finding f in r.Findings)
                if ((sev == null || f.Severity == sev) && (cat == null || f.Category == cat)) n++;
            return n;
        }

        void Render()
        {
            // ---- severity tiles: click to filter, click again to show all
            filterHost.Children.Clear();
            WrapPanel tiles = new WrapPanel();
            foreach (string s in Sevs)
            {
                string sev = s;
                tiles.Children.Add(SevTile(sev, Count(sev, null), sevFilter == sev, delegate { sevFilter = sevFilter == sev ? null : sev; Render(); }));
            }
            filterHost.Children.Add(tiles);

            // ---- category chips
            List<string> cats = new List<string>();
            foreach (DomainAudit.Finding f in r.Findings) if (!cats.Contains(f.Category)) cats.Add(f.Category);
            cats.Sort(StringComparer.CurrentCulture);
            if (cats.Count > 1)
            {
                WrapPanel chips = new WrapPanel();
                chips.Margin = new Thickness(0, 2, 12, 8);
                chips.Children.Add(FilterChip("All areas", Count(sevFilter, null), catFilter == null, delegate { catFilter = null; Render(); }));
                foreach (string c in cats)
                {
                    string cat = c;
                    chips.Children.Add(FilterChip(cat, Count(sevFilter, cat), catFilter == cat, delegate { catFilter = catFilter == cat ? null : cat; Render(); }));
                }
                filterHost.Children.Add(chips);
            }

            // ---- findings
            list.Children.Clear();
            if (r.Findings.Count == 0)
            {
                list.Children.Add(U.Banner("No findings. Every check that could run passed.", Glyph.Check, "OkBg", "OkFg"));
                return;
            }
            int shown = 0;
            foreach (DomainAudit.Finding f in r.Findings)
            {
                if (sevFilter != null && f.Severity != sevFilter) continue;
                if (catFilter != null && f.Category != catFilter) continue;
                list.Children.Add(FindingCard(f));
                shown++;
            }
            if (shown == 0)
                list.Children.Add(U.Banner("No findings match this filter.", Glyph.Info, "Surface2", "TextDim"));
        }

        static Button SevTile(string sev, int count, bool selected, Action click)
        {
            Button b = new Button();
            Style st = U.S("TileBtn");
            if (st != null) b.Style = st;
            b.Width = 196;
            if (selected) b.BorderBrush = Theme.Solid(SevHex(sev));
            if (selected) b.BorderThickness = new Thickness(2);
            StackPanel sp = new StackPanel();
            Border ic = new Border();
            ic.Width = 32; ic.Height = 32; ic.CornerRadius = new CornerRadius(8);
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            ic.Background = count > 0 ? Tint(SevHex(sev)) : Theme.B("Surface2");
            TextBlock g = U.Icon(sev == "Critical" ? Glyph.Error : sev == "Low" ? Glyph.Info : Glyph.Warning, 15, null);
            g.Foreground = count > 0 ? Theme.Solid(SevFgHex(sev)) : Theme.B("TextDim");
            g.HorizontalAlignment = HorizontalAlignment.Center;
            ic.Child = g;
            sp.Children.Add(ic);
            TextBlock v = U.Text(N(count), 28, FontWeights.SemiBold, count > 0 ? null : "Text");
            if (count > 0) v.Foreground = Theme.Solid(SevFgHex(sev));
            v.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(v);
            sp.Children.Add(U.Text(sev, 13, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.Dim(selected ? "showing only these" : count > 0 ? "click to show only these" : "none", 12));
            b.Content = sp;
            b.ToolTip = sev + " findings: " + count;
            b.Click += delegate { click(); };
            return b;
        }

        static Border FilterChip(string text, int count, bool selected, Action click)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(14);
            b.Padding = new Thickness(12, 5, 12, 5);
            b.Margin = new Thickness(0, 0, 8, 8);
            b.BorderThickness = new Thickness(1);
            b.Cursor = Cursors.Hand;
            b.SetResourceReference(Border.BackgroundProperty, selected ? "Accent" : "Surface");
            b.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : "Border");
            TextBlock t = U.Text(text + "  " + count, 12.5, FontWeights.SemiBold, selected ? "AccentText" : "Text");
            b.Child = t;
            if (!selected)
            {
                b.MouseEnter += delegate { b.SetResourceReference(Border.BackgroundProperty, "Hover"); };
                b.MouseLeave += delegate { b.SetResourceReference(Border.BackgroundProperty, "Surface"); };
            }
            b.MouseLeftButtonUp += delegate { click(); };
            return b;
        }

        // ============================================================ finding card

        FrameworkElement FindingCard(DomainAudit.Finding f)
        {
            Border outer = new Border();
            outer.CornerRadius = new CornerRadius(10);
            outer.BorderThickness = new Thickness(1);
            outer.Margin = new Thickness(0, 0, 0, 10);
            outer.SetResourceReference(Border.BackgroundProperty, "Surface");
            outer.SetResourceReference(Border.BorderBrushProperty, "Border");

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Border strip = new Border();
            strip.CornerRadius = new CornerRadius(9, 0, 0, 9);
            strip.Background = Theme.Solid(SevHex(f.Severity));
            g.Children.Add(strip);

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(16, 14, 18, 14);
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            DockPanel top = new DockPanel();
            if (f.Affected.Count > 0)
            {
                TextBlock cnt = U.Dim(f.Affected.Count + (f.Affected.Count >= 50 ? "+" : "") + " affected", 12);
                DockPanel.SetDock(cnt, Dock.Right);
                top.Children.Add(cnt);
            }
            StackPanel left = U.Row(SevChip(f.Severity), U.M(U.Dim(f.Category, 12.5), 10, 0, 0, 0));
            top.Children.Add(left);
            sp.Children.Add(top);

            sp.Children.Add(U.M(U.Wrap(U.Text(f.Title, 15, FontWeights.SemiBold, "Text")), 0, 8, 0, 2));
            sp.Children.Add(U.Wrap(U.Dim(f.Detail, 13)));

            Border rec = new Border();
            rec.CornerRadius = new CornerRadius(8);
            rec.Padding = new Thickness(12, 9, 12, 9);
            rec.Margin = new Thickness(0, 10, 0, 0);
            rec.SetResourceReference(Border.BackgroundProperty, "Surface2");
            DockPanel rd = new DockPanel();
            TextBlock ri = U.Icon(Glyph.Check, 13, "Accent");
            ri.VerticalAlignment = VerticalAlignment.Top;
            ri.Margin = new Thickness(0, 2, 10, 0);
            DockPanel.SetDock(ri, Dock.Left);
            rd.Children.Add(ri);
            StackPanel rt = new StackPanel();
            rt.Children.Add(U.Text("Recommended fix", 12, FontWeights.SemiBold, "Text"));
            rt.Children.Add(U.Wrap(U.Text(f.Recommendation, 13, FontWeights.Normal, "Text")));
            rd.Children.Add(rt);
            rec.Child = rd;
            sp.Children.Add(rec);

            if (f.Affected.Count > 0)
            {
                WrapPanel aff = new WrapPanel();
                aff.Margin = new Thickness(0, 12, 0, 0);
                FillAffected(aff, f, false);
                sp.Children.Add(aff);
            }

            outer.Child = g;
            return outer;
        }

        const int AffectedPreview = 12;

        void FillAffected(WrapPanel aff, DomainAudit.Finding f, bool all)
        {
            aff.Children.Clear();
            int n = 0;
            foreach (string item in f.Affected)
            {
                if (!all && n >= AffectedPreview) break;
                aff.Children.Add(AffectedChip(f, item));
                n++;
            }
            if (!all && f.Affected.Count > AffectedPreview)
            {
                Border more = U.Chip("+" + (f.Affected.Count - AffectedPreview) + " more", null, "Surface2", "Accent");
                more.Cursor = Cursors.Hand;
                more.ToolTip = "Show all";
                more.MouseLeftButtonUp += delegate { FillAffected(aff, f, true); };
                aff.Children.Add(more);
            }
        }

        FrameworkElement AffectedChip(DomainAudit.Finding f, string item)
        {
            string[] target = Target(f, item);
            Border b = new Border();
            b.CornerRadius = new CornerRadius(6);
            b.Padding = new Thickness(9, 4, 9, 4);
            b.Margin = new Thickness(0, 0, 6, 6);
            b.BorderThickness = new Thickness(1);
            b.SetResourceReference(Border.BorderBrushProperty, "Border");
            b.SetResourceReference(Border.BackgroundProperty, "Bg");
            TextBlock t = U.Text(item, 12.5, FontWeights.Normal, target != null ? "Accent" : "Text");
            if (target == null) { b.Child = t; b.ToolTip = item; return b; }
            b.Child = U.Row(t, U.M(U.Icon(Glyph.ChevronRight, 9, "Accent"), 6, 1, 0, 0));
            b.Cursor = Cursors.Hand;
            b.ToolTip = "Open " + item + " in AD Doctor";
            b.MouseEnter += delegate { b.SetResourceReference(Border.BackgroundProperty, "Hover"); };
            b.MouseLeave += delegate { b.SetResourceReference(Border.BackgroundProperty, "Bg"); };
            b.MouseLeftButtonUp += delegate { open(target[0], target[1]); };
            return b;
        }

        /// <summary>Works out which directory object an affected item refers to, or null if it is not an object (a site, a trust, a file).</summary>
        static string[] Target(DomainAudit.Finding f, string item)
        {
            if (string.IsNullOrEmpty(item)) return null;
            switch (f.Category)
            {
                case "User Accounts":
                case "Privileged Access":
                    return new string[] { "sam", item };
                case "Computer Accounts":
                    {
                        int p = item.IndexOf(" (", StringComparison.Ordinal);   // "NAME (Windows 7 Professional)"
                        string name = p > 0 ? item.Substring(0, p) : item;
                        return new string[] { "sam", name + "$" };
                    }
                case "Domain Controllers":
                case "Security Settings":
                    return new string[] { "sam", item.Split('.')[0] + "$" };
                case "Replication":
                    {
                        int p = item.IndexOf(" <- ", StringComparison.Ordinal);   // "DC01 <- DC02"
                        return new string[] { "sam", (p > 0 ? item.Substring(0, p) : item) + "$" };
                    }
                case "Group Policy":
                    {
                        Match m = Regex.Match(item, @"\{([0-9A-Fa-f\-]{36})\}");   // cpassword file path inside a GPO folder
                        if (m.Success) return new string[] { "gpoguid", m.Groups[1].Value };
                        if (item.IndexOf('\\') >= 0) return null;
                        return new string[] { "gponame", item };
                    }
                default:
                    return null;
            }
        }

        // ============================================================ tables and summary

        FrameworkElement DcTable()
        {
            DataGrid g = U.Table("Domain controller|150", "Site|110", "Operating system|*", "Reachable|80", "Services|1.2*", "LDAP signing|105", "SMBv1|80", "Last backup|105", "Roles|*");
            List<GridRow> rows = new List<GridRow>();
            foreach (DomainAudit.DcInfo d in r.Data.DCs)
            {
                string services;
                if (!d.Reachable) services = "-";
                else if (!d.RemoteCollected) services = "Not collected";
                else
                {
                    List<string> down = new List<string>();
                    foreach (KeyValuePair<string, string> kv in d.Services)
                    {
                        if (kv.Key == "Spooler") { if (kv.Value == "Running") down.Add("Spooler running"); continue; }
                        if (kv.Value != "Running" && kv.Value != "NotInstalled") down.Add(kv.Key + " " + kv.Value.ToLowerInvariant());
                    }
                    services = down.Count == 0 ? "All running" : string.Join(", ", down.ToArray());
                }
                string signing = !d.Reachable ? "-" : !d.LdapCollected ? "Not collected" :
                    d.LdapSigning == 2 ? "Required" : d.LdapSigning == 1 ? "Negotiated" : "None";
                string smb = !d.Reachable ? "-" : !d.SMB1.HasValue ? "Not collected" : d.SMB1.Value ? "Enabled" : "Disabled";
                string backup = !d.Reachable ? "-" : !d.BackupCollected ? "Not collected" : !d.LastBackup.HasValue ? "Never" :
                    Days(d.LastBackup.Value) + " ago";
                string roles = string.Join(", ", d.Roles.ToArray()).Replace("Master", "").Replace("Emulator", "");
                GridRow row = new GridRow(d.Name + (d.ReadOnly ? " (RODC)" : ""), d.Site, d.OS, d.Reachable ? "Yes" : "No", services, signing, smb, backup, roles)
                    .WithTag(d.Name);
                if (!d.Reachable) row.Sev(Severity.Critical);
                rows.Add(row);
            }
            g.ItemsSource = rows;
            g.MaxHeight = 360;
            U.OnOpen(g, delegate (GridRow row) { string n = row.Tag as string; if (!string.IsNullOrEmpty(n)) open("sam", n + "$"); });
            if (rows.Count == 0) return U.Dim("No domain controllers were found.", 12.5);
            return g;
        }

        static string Days(DateTime utc)
        {
            int d = (int)(DateTime.UtcNow - utc).TotalDays;
            return d <= 0 ? "under a day" : d == 1 ? "1 day" : d + " days";
        }

        FrameworkElement Summary()
        {
            DomainAudit.AuditData a = r.Data;
            DomainAudit.PasswordPolicyInfo p = a.Security.PasswordPolicy;
            DomainAudit.SecurityInfo s = a.Security;
            string laps = !s.LapsWindows && !s.LapsLegacy ? "Not deployed"
                : (s.LapsWindows ? "Windows LAPS" : "Legacy LAPS") + (s.LapsEligible > 0 ? ", " + (int)Math.Round(100.0 * s.LapsCovered / s.LapsEligible) + "% of computers" : "");
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Domain", (a.Domain.Name ?? r.Domain) + (string.IsNullOrEmpty(a.Domain.NetBIOS) ? "" : "  (" + a.Domain.NetBIOS + ")")),
                new KeyValuePair<string, string>("Forest", (a.Meta.Forest ?? "") + "   ·   " + (a.Meta.Environment ?? "")),
                new KeyValuePair<string, string>("Functional level", (a.Domain.DomainMode ?? "?") + " / " + (a.Domain.ForestMode ?? "?")),
                new KeyValuePair<string, string>("Users", N(a.Domain.EnabledUsers) + " enabled of " + N(a.Domain.Users)),
                new KeyValuePair<string, string>("Computers", N(a.Domain.EnabledComputers) + " enabled of " + N(a.Domain.Computers)),
                new KeyValuePair<string, string>("Domain controllers", N(a.Domain.DCCount)),
                new KeyValuePair<string, string>("Password policy", "min " + p.MinLength + " chars, " + (p.Complexity ? "complexity on" : "complexity off") +
                    ", " + (p.MaxAgeDays == 0 ? "never expires" : "expires after " + p.MaxAgeDays + " days")),
                new KeyValuePair<string, string>("Lockout", p.LockoutThreshold == 0 ? "Disabled" : "after " + p.LockoutThreshold + " bad attempts"),
                new KeyValuePair<string, string>("Fine-grained policies", N(s.FGPPCount)),
                new KeyValuePair<string, string>("LAPS", laps),
                new KeyValuePair<string, string>("AD Recycle Bin", a.Domain.RecycleBin == true ? "Enabled" : a.Domain.RecycleBin == false ? "Not enabled" : "Not collected"),
                new KeyValuePair<string, string>("krbtgt password", a.Privileged.KrbtgtPwdLastSet.HasValue ? "changed " + Days(a.Privileged.KrbtgtPwdLastSet.Value) + " ago" : "Not collected"),
                new KeyValuePair<string, string>("Machine account quota", N(a.Domain.MachineAccountQuota))
            };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < items.Count; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock k = U.Dim(items[i].Key, 12.5);
                k.Margin = new Thickness(0, 4, 0, 4);
                k.VerticalAlignment = VerticalAlignment.Top;
                TextBlock v = U.Wrap(U.Text(items[i].Value, 12.5, FontWeights.SemiBold, "Text"));
                v.Margin = new Thickness(0, 4, 0, 4);
                Grid.SetRow(k, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                g.Children.Add(k); g.Children.Add(v);
            }
            return g;
        }

        FrameworkElement PrivBars()
        {
            List<DashItem> items = new List<DashItem>();
            foreach (DomainAudit.PrivGroup pg in r.Data.Privileged.Groups)
                items.Add(new DashItem(pg.Name, pg.Count, pg.Count == 0 ? DashboardService.Gray : DashboardService.Orange, pg.Name));
            if (items.Count == 0) return U.Dim("Privileged groups were not collected.", 12.5);
            StackPanel sp = new StackPanel();
            sp.Children.Add(Charts.Bars(items, delegate (DashItem i) { if (i != null) open("sam", i.ListKey); }));
            sp.Children.Add(U.M(U.Wrap(U.Dim("Members are counted with nesting resolved. Click a group to open it.", 12)), 0, 8, 0, 0));
            return sp;
        }

        FrameworkElement ErrorTable()
        {
            DataGrid g = U.Table("Check|240", "Reason|*");
            List<GridRow> rows = new List<GridRow>();
            foreach (DomainAudit.CollectError e in r.Data.Errors) rows.Add(new GridRow(e.Check, e.Error));
            g.ItemsSource = rows;
            g.MaxHeight = 280;
            return g;
        }
    }

    /// <summary>Progress page while the audit runs. Update() must be called on the UI thread.</summary>
    public class AuditProgressView
    {
        readonly ProgressBar bar = new ProgressBar();
        readonly TextBlock step;
        readonly StackPanel log = new StackPanel();
        readonly ScrollViewer logScroll = new ScrollViewer();

        public FrameworkElement Root { get; private set; }

        public AuditProgressView(string domain)
        {
            StackPanel sp = new StackPanel();
            sp.Width = 620;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;
            TextBlock ic = U.Icon(Glyph.Shield, 44, "Accent");
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(ic);
            TextBlock t = U.Text("Auditing " + domain + "...", 18, FontWeights.SemiBold, "Text");
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 14, 0, 6);
            sp.Children.Add(t);
            step = U.Dim("Starting", 13);
            step.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(step);
            bar.Height = 4;
            bar.Minimum = 0; bar.Maximum = 100;
            bar.Margin = new Thickness(0, 16, 0, 14);
            bar.BorderThickness = new Thickness(0);
            bar.SetResourceReference(Control.ForegroundProperty, "Accent");
            bar.SetResourceReference(Control.BackgroundProperty, "Surface2");
            sp.Children.Add(bar);
            logScroll.MaxHeight = 240;
            logScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            logScroll.Content = log;
            sp.Children.Add(U.Card(logScroll, 12));
            sp.Children.Add(U.M(U.Wrap(U.Dim("Read-only. You can keep using AD Doctor while this runs; the results appear on this page.", 12)), 0, 10, 0, 0));
            Root = sp;
        }

        public void Update(string message, int percent)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (percent >= 0)
            {
                bar.Value = Math.Max(bar.Value, Math.Min(100, percent));
                step.Text = message.Trim();
            }
            bool warn = message.TrimStart().StartsWith("!", StringComparison.Ordinal);
            TextBlock line = U.Wrap(U.Text(message.TrimEnd(), 12, FontWeights.Normal, warn ? "WarnFg" : "TextDim"));
            line.Margin = new Thickness(0, 1, 0, 1);
            log.Children.Add(line);
            if (log.Children.Count > 300) log.Children.RemoveAt(0);
            logScroll.ScrollToEnd();
        }
    }
}
