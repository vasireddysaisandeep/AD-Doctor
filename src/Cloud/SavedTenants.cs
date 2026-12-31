using System;
using System.Collections.Generic;
using System.Linq;

namespace ADDoctor.Cloud
{
    /// <summary>A Microsoft 365 tenant that was set up once: its name in AD Doctor, address and app registration. Never a password or a token.</summary>
    public class SavedTenant
    {
        public string Name = "";       // as the user calls it; empty until the tenant's own name is known
        public string Tenant = "";     // domain name or tenant ID
        public string ClientId = "";
        public string TenantId = "";   // the ID Microsoft gave at the last sign-in, empty before the first one

        public string Title { get { return Name.Length > 0 ? Name : Tenant; } }
    }

    /// <summary>The list of saved tenants as one line of text for the settings file, and the rules for adding to it.</summary>
    public static class SavedTenants
    {
        public static List<SavedTenant> Parse(string text)
        {
            List<SavedTenant> l = new List<SavedTenant>();
            foreach (string entry in (text ?? "").Split(';'))
            {
                string[] p = entry.Split('|').Select(Uri.UnescapeDataString).ToArray();
                if (p.Length < 4 || p[1].Length == 0 || p[2].Length == 0) continue;   // damaged by hand
                l.Add(new SavedTenant { Name = p[0], Tenant = p[1], ClientId = p[2], TenantId = p[3] });
            }
            return Sorted(l);
        }

        public static string Format(IEnumerable<SavedTenant> tenants)
        {
            return string.Join(";", tenants.Select(t => string.Join("|", new[] { t.Name, t.Tenant, t.ClientId, t.TenantId }.Select(x => Uri.EscapeDataString(x ?? "")).ToArray())).ToArray());
        }

        public static List<SavedTenant> Sorted(IEnumerable<SavedTenant> tenants)
        {
            return tenants.OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>The one tenant that versions before 2.9.0 remembered, or nothing if it was not filled in completely.</summary>
        public static List<SavedTenant> FromOlderVersion(string clientId, string tenant)
        {
            List<SavedTenant> l = new List<SavedTenant>();
            SavedTenant t = new SavedTenant { Tenant = (tenant ?? "").Trim(), ClientId = (clientId ?? "").Trim() };
            if (Problem(t, l, null) == null) l.Add(t);
            return l;
        }

        /// <summary>Why these details can't be saved, or null.</summary>
        /// <param name="editing">the entry that is being changed, null for a new one</param>
        public static string Problem(SavedTenant t, IEnumerable<SavedTenant> all, SavedTenant editing)
        {
            Guid id;
            if (t.Tenant.Length == 0) return "Enter the tenant's domain name (contoso.com) or tenant ID.";
            try { CloudSession.CheckTenant(t.Tenant); }
            catch (ArgumentException ex) { return ex.Message; }
            if (!Guid.TryParse(t.ClientId, out id)) return "Enter the application (client) ID of the app registration. It looks like 1b2c3d4e-0000-0000-0000-000000000000.";
            foreach (SavedTenant o in all)
            {
                if (o == editing) continue;
                if (Same(o.Tenant, t.Tenant) || Same(o.TenantId, t.Tenant)) return t.Tenant + " is already in the list, as \"" + o.Title + "\".";
                if (t.Name.Length > 0 && Same(o.Title, t.Name)) return "Another tenant in the list is already called \"" + o.Title + "\". Give this one its own name.";
            }
            return null;
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }
}
