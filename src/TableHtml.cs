using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace ADDoctor
{
    /// <summary>A list as one self-contained web page: header, number tiles, and a table that can be searched, sorted and printed.</summary>
    public static class TableHtml
    {
        static string E(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        /// <summary>"2026-05-01 08:15" stays on one line.</summary>
        static bool IsDate(string s) { return s.Length >= 10 && s.Length <= 19 && char.IsDigit(s[0]) && s[4] == '-' && s[7] == '-'; }

        const string Logo = "<svg viewBox='0 0 64 64' width='52' height='52' aria-hidden='true'><rect width='64' height='64' rx='14' fill='#6673F2'/>" +
            "<path fill='#fff' opacity='.18' d='M29.18,6.15 L34.82,6.15 L35.67,11.31 L39.67,12.38 L42.98,8.33 L47.87,11.16 L46.02,16.05 L48.95,18.98 L53.84,17.13 L56.67,22.02 L52.62,25.33 L53.69,29.33 L58.85,30.18 L58.85,35.82 L53.69,36.67 L52.62,40.67 L56.67,43.98 L53.84,48.87 L48.95,47.02 L46.02,49.95 L47.87,54.84 L42.98,57.67 L39.67,53.62 L35.67,54.69 L34.82,59.85 L29.18,59.85 L28.33,54.69 L24.33,53.62 L21.02,57.67 L16.13,54.84 L17.98,49.95 L15.05,47.02 L10.16,48.87 L7.33,43.98 L11.38,40.67 L10.31,36.67 L5.15,35.82 L5.15,30.18 L10.31,29.33 L11.38,25.33 L7.33,22.02 L10.16,17.13 L15.05,18.98 L17.98,16.05 L16.13,11.16 L21.02,8.33 L24.33,12.38 L28.33,11.31 Z'/>" +
            "<path fill='#E5404B' d='M32,50.6 C32,50.6 13,39.2 13,28.75 C13,22.1 17.75,17.35 23.45,17.35 C27.25,17.35 30.48,19.82 32,23.05 C33.52,19.82 36.75,17.35 40.55,17.35 C46.25,17.35 51,22.1 51,28.75 C51,39.2 32,50.6 32,50.6 Z'/>" +
            "<g fill='none' stroke='#fff' stroke-linejoin='round' stroke-linecap='round'><path stroke-width='3' d='M22.66,33 L27.17,22.5 L31.69,33 M24.91,29.22 H29.43 M33.79,22.5 V33 H36.66 A4.69,5.25 0 0 0 36.66,22.5 Z'/><path stroke-width='2.2' d='M21,39.5 H28.56 L30.35,35.93 L32.83,43.08 L34.48,39.5 H43'/></g></svg>";

        const string Css = "*{box-sizing:border-box}body{margin:0;background:#EEF2F9;color:#111827;font:14px/1.45 'Segoe UI',system-ui,-apple-system,Roboto,Arial,sans-serif}" +
            "header{background:linear-gradient(100deg,#262C6E,#4F5BD5);color:#fff;padding:28px 36px;display:flex;gap:20px;align-items:center;-webkit-print-color-adjust:exact;print-color-adjust:exact}" +
            "header svg{flex:none}h1{margin:0;font-size:26px;line-height:1.2;font-weight:600}header p{margin:4px 0 0;color:#D3D9FF;max-width:80ch}" +
            "main{padding:24px 36px 40px}.facts{display:flex;flex-wrap:wrap;gap:6px 28px;margin:0 0 20px;color:#566074}.facts b{color:#111827;font-weight:600}" +
            ".tiles{display:flex;flex-wrap:wrap;gap:12px;margin:0 0 20px}.tile{background:#fff;border:1px solid #DCE3EE;border-radius:10px;padding:12px 18px;min-width:132px}" +
            ".tile b{display:block;font-size:24px;line-height:1.2;font-weight:600;font-variant-numeric:tabular-nums}.tile span{color:#566074;font-size:13px}.tile:first-child{background:#4F5BD5;border-color:#4F5BD5;color:#fff;-webkit-print-color-adjust:exact;print-color-adjust:exact}.tile:first-child span{color:#E4E8FF}" +
            ".note{background:#FFF4D9;color:#7A4800;border-radius:8px;padding:10px 14px;margin:0 0 12px}" +
            ".bar{display:flex;flex-wrap:wrap;gap:10px 18px;align-items:center;margin:0 0 12px;color:#566074}.bar input[type=search]{font:inherit;color:#111827;padding:8px 12px;width:300px;max-width:100%;border:1px solid #B9C3D6;border-radius:8px;background:#fff}" +
            ".wrap{background:#fff;border:1px solid #DCE3EE;border-radius:10px;overflow:auto;max-height:calc(100vh - 32px)}table{border-collapse:collapse;width:100%;font-size:13px}" +
            "th,td{text-align:left;vertical-align:top;padding:8px 12px;border-bottom:1px solid #E6EBF4;overflow-wrap:break-word;max-width:420px}" +
            "th{position:sticky;top:0;background:#E9EEFA;padding:0;white-space:nowrap}th button{all:unset;box-sizing:border-box;display:block;width:100%;padding:9px 12px;font-weight:600;cursor:pointer}th button:hover{background:#DDE4F6}th button:focus-visible{outline:2px solid #4F5BD5;outline-offset:-2px}" +
            "th[aria-sort=ascending] button::after{content:' \\2191'}th[aria-sort=descending] button::after{content:' \\2193'}" +
            "tbody tr:last-child td{border-bottom:0}tbody tr:hover td{background:#F3F6FB}tr.critical td{background:#FDECEC}tr.warning td{background:#FFF4D9}tr.critical td:first-child{box-shadow:inset 3px 0 #C8312B}tr.warning td:first-child{box-shadow:inset 3px 0 #D98A00}" +
            "table:not(.all) .x{display:none}footer{padding:0 36px 32px;color:#566074;font-size:12.5px}" +
            "@media(max-width:640px){header,main{padding-left:16px;padding-right:16px}footer{padding:0 16px 24px}}" +
            "td.d{white-space:nowrap}" +
            "@media print{@page{size:landscape;margin:12mm}body{background:#fff;font-size:11px}header{padding:14px 18px;border-radius:8px}main{padding:14px 0}footer{padding:0}.bar{display:none}.wrap{border:0;overflow:visible;max-height:none}table{font-size:9.5px}th{position:static;white-space:normal}th button{padding:5px 6px}td{padding:4px 6px}thead{display:table-header-group}tr{break-inside:avoid}th,.note,tr.critical td,tr.warning td{-webkit-print-color-adjust:exact;print-color-adjust:exact}}";

        const string Script = "(function(){var t=document.querySelector('table'),b=t.tBodies[0],rows=[].slice.call(b.rows),q=document.getElementById('q'),n=document.getElementById('n'),a=document.getElementById('all');" +
            "q.oninput=function(){var f=q.value.trim().toLowerCase(),c=0;rows.forEach(function(r){var s=!f||r.textContent.toLowerCase().indexOf(f)>=0;r.hidden=!s;if(s)c++});n.textContent=f?c.toLocaleString()+' of '+rows.length.toLocaleString()+' rows':''};" +
            "if(a)a.onchange=function(){t.classList.toggle('all',a.checked)};" +
            "var cmp=new Intl.Collator(undefined,{numeric:true,sensitivity:'base'}).compare;" +
            "[].forEach.call(t.tHead.rows[0].cells,function(h,i){h.firstChild.onclick=function(){var d=h.getAttribute('aria-sort')=='ascending'?-1:1;" +
            "[].forEach.call(t.tHead.rows[0].cells,function(x){x.removeAttribute('aria-sort')});h.setAttribute('aria-sort',d>0?'ascending':'descending');" +
            "rows.map(function(r){return[r.cells[i].textContent,r]}).sort(function(x,y){if(!x[0]!=!y[0])return x[0]?-1:1;return d*cmp(x[0],y[0])}).forEach(function(p){b.appendChild(p[1])})}})})()";

        public static string Build(ExportTable t)
        {
            List<int> order = new List<int>(t.Columns);
            int shown = order.Count;
            for (int i = 0; i < t.Headers.Length; i++) if (!order.Contains(i)) order.Add(i);

            StringBuilder h = new StringBuilder();
            h.Append("<!doctype html><html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>")
             .Append("<meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'\">")
             .Append("<title>").Append(E(t.Title)).Append(" - AD Doctor</title><style>").Append(Css).Append("</style></head><body>");
            h.Append("<header>").Append(Logo).Append("<div><h1>").Append(E(t.Title)).Append("</h1>");
            if (!string.IsNullOrEmpty(t.Subtitle)) h.Append("<p>").Append(E(t.Subtitle)).Append("</p>");
            h.Append("</div></header><main><div class='facts'>");
            foreach (KeyValuePair<string, string> f in t.Facts()) h.Append("<span>").Append(E(f.Key)).Append(": <b>").Append(E(f.Value)).Append("</b></span>");
            h.Append("</div><div class='tiles'>");
            foreach (KeyValuePair<string, int> k in t.Tiles()) h.Append("<div class='tile'><b>").Append(ExportTable.N(k.Value)).Append("</b><span>").Append(E(k.Key)).Append("</span></div>");
            h.Append("</div>");
            foreach (string n in t.Notes) h.Append("<div class='note'>").Append(E(n)).Append("</div>");

            h.Append("<div class='bar'><input id='q' type='search' placeholder='Search this list' aria-label='Search this list'>");
            if (shown < order.Count) h.Append("<label><input id='all' type='checkbox'> Show all ").Append(order.Count).Append(" columns</label>");
            h.Append("<span id='n' role='status'></span></div><div class='wrap'><table><thead><tr>");
            for (int i = 0; i < order.Count; i++) h.Append(i < shown ? "<th>" : "<th class='x'>").Append("<button type='button'>").Append(E(t.Headers[order[i]])).Append("</button></th>");
            h.Append("</tr></thead><tbody>");
            for (int r = 0; r < t.Rows.Count; r++)
            {
                Severity? m = t.Mark(r);
                h.Append(m == Severity.Critical ? "<tr class='critical'>" : m == Severity.Warning ? "<tr class='warning'>" : "<tr>");
                for (int i = 0; i < order.Count; i++) 
                {
                    string cell = t.Cell(r, order[i]);
                    string css = (i < shown ? "" : "x ") + (IsDate(cell) ? "d" : "");
                    h.Append(css.Length == 0 ? "<td>" : "<td class='" + css.Trim() + "'>").Append(E(cell).Replace("\n", "<br>")).Append("</td>");
                }
                h.Append("</tr>");
            }
            h.Append("</tbody></table></div></main><footer>Created with AD Doctor ").Append(E(Brand.Version)).Append("</footer><script>").Append(Script).Append("</script></body></html>");
            return h.ToString();
        }
    }
}
