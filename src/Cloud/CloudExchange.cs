using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ADDoctor.Cloud
{
    // What "Mailbox access" adds to the findings and the reports.

    public static partial class CloudChecks
    {
        /// <summary>An account that can open this many mailboxes of others is worth a look: whoever takes it over reads them all.</summary>
        public const int ManyMailboxes = 20;

        static void MailboxAccessChecks(CloudData d, Sink s)
        {
            ExchangeData x = d.Exchange;
            if (x == null) return;
            List<string> outside = x.Boxes.Where(b => b.ForwardOutside).Select(b => b.Upn + " (all mail to " + b.ForwardTo + ")")
                .Concat(x.Forwards.Where(f => f.Enabled && f.Outside).Select(f => f.Box.Upn + " (rule \"" + f.Name + "\" to " + string.Join(", ", f.To.ToArray()) + ")")).ToList();
            if (outside.Count > 0)
                s.Add("FORWARD-OUTSIDE", "High", Exchange, Count(outside.Count, "mailbox or rule sends", "mailboxes or rules send") + " mail outside by itself", "Attackers add such a rule to keep reading along after the password was changed. It also takes company mail out of your control.",
                    Steps("Ask the owner whether they set it up and why.", "If they didn't: reset the password, revoke sessions, delete the rule and look at the sign-ins of the user.", "Exchange admin center > Mailboxes > the user > Email forwarding: turn it off. Rules: the user deletes them in Outlook.",
                        "Microsoft Defender portal > Anti-spam outbound policy: set automatic forwarding to Off, and allow single mailboxes with their own policy."), outside);
            List<ExchangeBox> open = x.Boxes.Where(b => b.Shared && b.User != null && b.User.Enabled).ToList();
            if (open.Count > 0)
                s.Add("SHARED-SIGNIN", "Medium", Exchange, Count(open.Count, "shared mailbox can", "shared mailboxes can") + " be signed in to", "Nobody needs to: people open a shared mailbox with their own account. Its password is often old and known to many, and MFA is usually missing.",
                    "Microsoft 365 admin center > Users > Active users > the mailbox > Block sign-in. Access through Full Access and Send As keeps working.", open.Select(b => b.Upn));
            List<string> gone = x.Access.Where(a => a.Gone || a.User != null && !a.User.Enabled && !a.User.Shared).GroupBy(a => a.Box).Select(g => g.Key.Upn + " (" + string.Join(", ", g.Select(a => a.Address ?? a.Name).Distinct().ToArray()) + ")").ToList();
            if (gone.Count > 0)
                s.Add("ACCESS-LEFT", "Low", Exchange, Count(gone.Count, "mailbox still gives", "mailboxes still give") + " access to blocked or deleted accounts", "The access works again as soon as the account is unblocked.",
                    "Exchange admin center > Mailboxes > the mailbox > Delegation: remove the accounts that are no longer needed.", gone);
            List<string> many = x.Access.Where(a => a.Right == MailAccess.Full && !a.Gone).GroupBy(a => a.Address ?? a.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() >= ManyMailboxes)
                .OrderByDescending(g => g.Count()).Select(g => g.Key + " (" + N(g.Count()) + " mailboxes)").ToList();
            if (many.Count > 0)
                s.Add("ACCESS-MANY", "Medium", Exchange, Count(many.Count, "account or group", "accounts or groups") + " can open " + ManyMailboxes + " or more mailboxes", "Whoever takes over such an account reads all of them. Backup and migration tools often leave it behind.",
                    "Find out what needs the access. Remove it under Exchange admin center > Mailboxes > Delegation, or let the tool use its own app with access to selected mailboxes.", many);
        }
    }

    public static partial class CloudReports
    {
        const string AfterExchange = "Open Mailbox access and choose Read from Exchange first.";

        static void AddExchange()
        {
            int first = All.Count;
            Col<MailAccess>[] acc =
            {
                new Col<MailAccess>("Mailbox", 200, true, (d, a) => a.Box.Name), new Col<MailAccess>("Address", 220, false, (d, a) => a.Box.Address), new Col<MailAccess>("Mailbox type", 110, true, (d, a) => a.Box.Kind),
                new Col<MailAccess>("Right", 130, true, (d, a) => a.Right), new Col<MailAccess>("Person or group", 200, true, (d, a) => a.Name), new Col<MailAccess>("Sign-in name", 220, false, (d, a) => a.Address),
                new Col<MailAccess>("State", 90, true, (d, a) => a.State), new Col<MailAccess>("Last sign-in", 110, false, (d, a) => D(a.User == null ? null : a.User.LastSignIn)), new Col<MailAccess>("Department", 130, true, (d, a) => a.User == null ? null : a.User.Department)
            };
            Action<string, string, string, Func<MailAccess, bool>> access = (id, title, text, keep) =>
                Add(Mail, id, title, text, acc, null, a => a.User == null ? null : a.User.Upn, d => d.Exchange == null ? null : d.Exchange.Access.Where(keep).OrderBy(a => a.Box.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase));
            access("access", "Mailbox permissions", "Who may open or send from the mailbox of somebody else, one line for each right", a => true);
            access("access-full", "Full Access", "People who can open the mailbox and read everything in it", a => a.Right == MailAccess.Full);
            access("access-sendas", "Send As", "Mail they send looks as if the mailbox owner wrote it", a => a.Right == MailAccess.SendAs);
            access("access-behalf", "Send on Behalf", "Mail they send shows both names", a => a.Right == MailAccess.Behalf);
            access("access-shared", "Members of shared mailboxes", "Who uses which shared mailbox", a => a.Box.Shared);
            access("access-left", "Access of blocked or deleted accounts", "Left behind when somebody went. It can be removed", a => a.Gone || a.User != null && !a.User.Enabled && !a.User.Shared);
            access("access-guests", "Guests with access to mailboxes", "People from outside the organization", a => a.User != null && a.User.Guest);

            Col<ExchangeBox>[] box =
            {
                new Col<ExchangeBox>("Name", 200, false, (d, b) => b.Name), new Col<ExchangeBox>("Address", 230, false, (d, b) => b.Address), new Col<ExchangeBox>("Type", 100, true, (d, b) => b.Kind),
                new Col<ExchangeBox>("Sign-in", 90, true, (d, b) => b.User == null ? null : b.User.Enabled ? "Allowed" : "Blocked"), new Col<ExchangeBox>("People with access", 130, false, (d, b) => b.Access.Select(a => a.Address ?? a.Name).Distinct().Count()),
                new Col<ExchangeBox>("Forwards to", 220, true, (d, b) => b.ForwardTo), new Col<ExchangeBox>("Forwards outside", 120, true, (d, b) => b.ForwardOutside), new Col<ExchangeBox>("Keeps a copy", 100, true, (d, b) => b.ForwardTo == null ? null : (object)b.KeepsCopy),
                new Col<ExchangeBox>("Hidden from address lists", 150, true, (d, b) => b.Hidden), new Col<ExchangeBox>("Litigation hold", 110, true, (d, b) => b.Hold), new Col<ExchangeBox>("Archive", 80, true, (d, b) => b.Archive), new Col<ExchangeBox>("Audited", 80, true, (d, b) => B(b.Audited)),
                new Col<ExchangeBox>("POP3", 70, true, (d, b) => B(b.Pop)), new Col<ExchangeBox>("IMAP4", 70, true, (d, b) => B(b.Imap)), new Col<ExchangeBox>("Outlook on the web", 130, true, (d, b) => B(b.Web)), new Col<ExchangeBox>("Mobile sync", 100, true, (d, b) => B(b.Mobile)),
                new Col<ExchangeBox>("Licenses", 180, true, (d, b) => b.User == null ? null : b.User.SkuIds.Select(d.SkuName).ToList()), new Col<ExchangeBox>("Created", 100, false, (d, b) => D(b.Created))
            };
            Action<string, string, string, string, Func<ExchangeBox, bool>> boxes = (id, title, text, shown, keep) =>
                Add(Mail, id, title, text, box, shown, b => b.User == null ? null : b.User.Upn, d => d.Exchange == null ? null : d.Exchange.Boxes.Where(keep).OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase));
            boxes("box-settings", "Mailbox settings", "Type, access, forwarding, hold, archive and audit of every mailbox", "Name,Address,Type,Sign-in,People with access,Forwards to,Hidden from address lists,Litigation hold,Archive,Audited", b => true);
            boxes("box-protocols", "Ways to open each mailbox", "POP3, IMAP4, Outlook on the web and mobile sync", "Name,Address,Type,POP3,IMAP4,Outlook on the web,Mobile sync", b => true);
            boxes("box-old", "Mailboxes that allow POP3 or IMAP4", "Old protocols. Turn them off where nobody uses them", "Name,Address,Type,POP3,IMAP4", b => b.Pop == true || b.Imap == true);
            boxes("box-forward", "Mailboxes that forward everything", "Set by an administrator or by the owner", "Name,Address,Type,Forwards to,Forwards outside,Keeps a copy", b => b.ForwardTo != null);
            boxes("box-hidden", "Mailboxes hidden from address lists", "People can't find them in Outlook", "Name,Address,Type,Sign-in,Created", b => b.Hidden);
            boxes("box-rooms", "Rooms and equipment", "Mailboxes that people book", "Name,Address,Type,Sign-in,People with access,Created", b => b.Kind == "Room" || b.Kind == "Equipment");
            boxes("box-noaudit", "Mailboxes without auditing", "What happens in them isn't recorded", "Name,Address,Type,Audited,Created", b => b.Audited == false);

            Col<ForwardRule>[] rule =
            {
                new Col<ForwardRule>("Mailbox", 200, true, (d, r) => r.Box.Name), new Col<ForwardRule>("Address", 230, false, (d, r) => r.Box.Address), new Col<ForwardRule>("Rule", 220, false, (d, r) => r.Name), new Col<ForwardRule>("Sends to", 260, true, (d, r) => r.To),
                new Col<ForwardRule>("Outside", 80, true, (d, r) => r.Outside), new Col<ForwardRule>("Deletes the original", 130, true, (d, r) => r.Deletes), new Col<ForwardRule>("On", 60, true, (d, r) => r.Enabled)
            };
            Add(Mail, "rules-forward", "Inbox rules that forward", "Rules people have in Outlook that forward or redirect mail", rule, null, r => r.Box.User == null ? null : r.Box.User.Upn, d => d.Exchange == null || !d.Exchange.RulesRead ? null : d.Exchange.Forwards.OrderByDescending(r => r.Outside));
            Add(Mail, "rules-flow", "Mail flow rules", "Rules for all mail of the organization, with what each one does", new Col<TransportRule>[] {
                new Col<TransportRule>("Order", 60, false, (d, r) => r.Priority), new Col<TransportRule>("Rule", 240, false, (d, r) => r.Name), new Col<TransportRule>("State", 90, true, (d, r) => r.State), new Col<TransportRule>("Mode", 100, true, (d, r) => CloudText.Words(r.Mode)),
                new Col<TransportRule>("Copies or redirects to", 220, true, (d, r) => r.To), new Col<TransportRule>("What it does", 480, false, (d, r) => (r.Description ?? "").Replace("\r", "").Replace("\n", " ").Replace("\t", "").Trim()) }, null, null, d => d.Exchange == null ? null : d.Exchange.Rules);
            Add(Mail, "connectors", "Mail connectors", "Other mail servers and services that mail goes through", new Col<MailConnector>[] {
                new Col<MailConnector>("Connector", 240, false, (d, c) => c.Name), new Col<MailConnector>("Direction", 130, true, (d, c) => c.Direction), new Col<MailConnector>("Other side", 130, true, (d, c) => c.Type), new Col<MailConnector>("On", 60, true, (d, c) => c.Enabled),
                new Col<MailConnector>("Needs TLS", 90, true, (d, c) => B(c.Tls)), new Col<MailConnector>("Domains and servers", 380, false, (d, c) => c.Detail) }, null, null, d => d.Exchange == null ? null : d.Exchange.Connectors);
            Add(Mail, "access-changes", "Changes of mailbox permissions", "Who gave or took away access in the last " + ExchangeReader.ChangeDays + " days", new Col<AccessChange>[] {
                new Col<AccessChange>("Time", 140, false, (d, c) => new Moment(c.When)), new Col<AccessChange>("Change", 90, true, (d, c) => c.Added ? "Given" : "Removed"), new Col<AccessChange>("Right", 130, true, (d, c) => c.Right), new Col<AccessChange>("Mailbox", 230, true, (d, c) => c.Mailbox),
                new Col<AccessChange>("Person or group", 230, true, (d, c) => c.Person), new Col<AccessChange>("Changed by", 230, true, (d, c) => c.Who), new Col<AccessChange>("By Microsoft 365 itself", 150, true, (d, c) => c.System) }, null, null, d => d.Exchange == null ? null : d.Exchange.Changes);
            for (int i = first; i < All.Count; i++) All[i].Needs = d => d.Exchange == null ? AfterExchange : null;
        }
    }
}
