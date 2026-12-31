using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ADDoctor.Cloud;

namespace ADDoctor
{
    /// <summary>The whole tenant on one page: a card for each service with its numbers. Every number opens its report.</summary>
    static class CloudBirdsEye
    {
        static string N(int? n) { return n == null ? "-" : n.Value.ToString("N0", CultureInfo.CurrentCulture); }

        static string GlyphOf(string service)
        {
            switch (service)
            {
                case "Entra ID": return Glyph.User;
                case "Security": return Glyph.Shield;
                case "Exchange": return Glyph.Mail;
                case "Teams": return Glyph.Group;
                case "SharePoint": return Glyph.Globe;
                case "OneDrive": return Glyph.Cloud;
                case "Devices": return Glyph.Computer;
                case "Apps": return Glyph.Link;
                default: return Glyph.Key;
            }
        }

        static string HueOf(string service)
        {
            switch (service)
            {
                case "Security": return "Secure";
                case "Exchange": case "Apps": return "Policy";
                case "Teams": return "Group";
                case "SharePoint": case "OneDrive": return "Net";
                case "Devices": return "Computer";
                default: return "User";
            }
        }

        static string GlyphOfBlock(string report)
        {
            switch (report)
            {
                case "groups": case "teams": return Glyph.Group;
                case "admins": case "mfa-ready": return Glyph.Shield;
                case "guests": case "sites": return Glyph.Globe;
                case "sspr": return Glyph.Refresh;
                case "signins": case "lic-users": return Glyph.Key;
                case "pw-never": return Glyph.Lock;
                case "audit": case "mail-all": return Glyph.List;
                case "mailboxes": return Glyph.Mail;
                case "drives": return Glyph.Cloud;
                case "files-use": return Glyph.Folder;
                case "intune": case "devices": return Glyph.Computer;
                case "subs": return Glyph.Clock;
                case "apps": return Glyph.Link;
                default: return Glyph.User;
            }
        }

        public static FrameworkElement Build(CloudData d, Action<string> openReport, Action<string> openSection)
        {
            MasonryPanel p = new MasonryPanel();
            foreach (CloudReports.Service s in CloudReports.BirdsEye(d)) p.Children.Add(Card(d, s, openReport, openSection));
            return p;
        }

        static Border Card(CloudData d, CloudReports.Service s, Action<string> openReport, Action<string> openSection)
        {
            string hue = "Hue" + HueOf(s.Name);
            StackPanel all = new StackPanel();
            Border edge = new Border { Height = 4, CornerRadius = new CornerRadius(9, 9, 0, 0) };
            edge.SetResourceReference(Border.BackgroundProperty, hue + "Solid");
            all.Children.Add(edge);

            DockPanel head = new DockPanel { Margin = new Thickness(16, 12, 10, 12) };
            Border icon = U.IconTile(GlyphOf(s.Name), 32, 16, hue + "Bg", hue);
            icon.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(icon, Dock.Left);
            head.Children.Add(icon);
            List<DomainAudit.Finding> f = d.Findings.Where(x => s.Areas.Contains(x.Category)).ToList();
            if (f.Count > 0)
            {
                string worst = SectionPage.Worst(f), area = s.Areas.First(a => f.Any(x => x.Category == a));
                bool crit = worst == "Critical" || worst == "High", warn = worst == "Medium";
                Button find = U.Btn(null, null, delegate { openSection(area); }, "GhostBtn");
                Border chip = U.Chip(N(f.Count) + (f.Count == 1 ? " finding" : " findings"), null, crit ? "CritBg" : warn ? "WarnBg" : "InfoBg", crit ? "CritFg" : warn ? "WarnFg" : "InfoFg");
                chip.Margin = new Thickness(0);
                find.Content = chip;
                find.Padding = new Thickness(2);
                find.VerticalAlignment = VerticalAlignment.Center;
                find.ToolTip = "Open the findings with their fix";
                AutomationProperties.SetName(find, s.Name + ": findings");
                DockPanel.SetDock(find, Dock.Right);
                head.Children.Add(find);
            }
            TextBlock name = U.Wrap(U.Text(s.Name, 15, FontWeights.SemiBold, hue));
            name.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(name);
            all.Children.Add(head);

            foreach (CloudReports.Block b in s.Blocks) all.Children.Add(Block(d, s, b, hue, openReport));
            Border card = U.Card(all, 0);
            return card;
        }

        static Border Block(CloudData d, CloudReports.Service s, CloudReports.Block b, string hue, Action<string> open)
        {
            StackPanel p = new StackPanel();
            StackPanel title = new StackPanel();
            title.Children.Add(U.Trim(U.Dim(b.Head.Name, 12.5)));
            TextBlock n = U.Text(N(b.Head.Count), 26, FontWeights.SemiBold, b.Head.Count > 0 ? "Text" : "TextDim");
            title.Children.Add(n);
            DockPanel top = new DockPanel();
            TextBlock ic = U.Icon(GlyphOfBlock(b.Head.Report), 20, hue);
            ic.Opacity = 0.55;
            ic.VerticalAlignment = VerticalAlignment.Top;
            ic.Margin = new Thickness(6, 4, 0, 0);
            DockPanel.SetDock(ic, Dock.Right);
            top.Children.Add(ic);
            top.Children.Add(title);
            p.Children.Add(Row(d, s, b.Head, top, open));
            if (b.Percent != null)
            {
                StackPanel share = new StackPanel { Margin = new Thickness(6, 2, 6, 6) };
                int percent = Math.Max(0, Math.Min(100, b.Percent.Value));
                Grid bar = new Grid { Height = 6, Margin = new Thickness(0, 0, 0, 4) };
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(percent, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - percent, GridUnitType.Star) });
                Border back = new Border { CornerRadius = new CornerRadius(3) }, fill = new Border { CornerRadius = new CornerRadius(3) };
                back.SetResourceReference(Border.BackgroundProperty, "Surface2");
                fill.SetResourceReference(Border.BackgroundProperty, hue + "Solid");
                Grid.SetColumnSpan(back, 2);
                bar.Children.Add(back);
                bar.Children.Add(fill);
                share.Children.Add(bar);
                share.Children.Add(U.Trim(U.Dim(b.Percent + "% " + b.Of, 12)));
                p.Children.Add(share);
            }
            foreach (CloudReports.Fact f in b.Facts)
            {
                DockPanel row = new DockPanel();
                bool alert = f.Bad && f.Count > 0;
                TextBlock v = U.Text(N(f.Count), 13, FontWeights.SemiBold, alert ? "WarnFg" : f.Count > 0 ? "Text" : "TextDim");
                DockPanel.SetDock(v, Dock.Right);
                if (alert)   // not by colour alone
                {
                    TextBlock mark = U.Icon(Glyph.Warning, 11, "WarnFg");
                    mark.Margin = new Thickness(6, 0, 5, 0);
                    DockPanel.SetDock(mark, Dock.Right);
                    row.Children.Add(v);
                    row.Children.Add(mark);
                }
                else { v.Margin = new Thickness(6, 0, 0, 0); row.Children.Add(v); }
                row.Children.Add(U.Trim(U.Text(f.Name, 12.5, FontWeights.Normal, f.Count > 0 ? "Text" : "TextDim")));
                p.Children.Add(Row(d, s, f, row, open));
            }
            Border block = new Border { Child = p, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(10, 8, 10, 10) };
            block.SetResourceReference(Border.BorderBrushProperty, "Border");
            return block;
        }

        static Button Row(CloudData d, CloudReports.Service s, CloudReports.Fact f, UIElement content, Action<string> open)
        {
            Button b = U.Btn(null, null, delegate { open(f.Report); }, "GhostBtn");
            b.Content = content;
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(6, 3, 6, 3);
            CloudReport r = CloudReports.Find(f.Report);
            b.ToolTip = f.Count == null ? r.Missing(d) ?? "Could not be read. See Not collected." : r.Title + ": " + r.Description;
            AutomationProperties.SetName(b, s.Name + ", " + f.Name + ": " + N(f.Count));
            return b;
        }
    }
}
