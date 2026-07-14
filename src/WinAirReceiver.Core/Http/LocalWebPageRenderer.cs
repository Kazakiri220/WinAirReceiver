// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Net;
using System.Text;

namespace WinAirReceiver.Http;

internal static class LocalWebPageRenderer
{
    public static string Render(LocalWebStatusSnapshot snapshot, bool includeStatus, bool includeUpload)
    {
        var receiverName = WebUtility.HtmlEncode(snapshot.ReceiverName);
        var uploadCopy = WebUtility.HtmlEncode($"Files are saved on this PC ({snapshot.ReceiverName}). Max {FormatBytes(snapshot.Upload.MaxBytes)}.");
        var builder = new StringBuilder();
        builder.AppendLine("<!doctype html>");
        builder.AppendLine("<html lang=\"en\">");
        builder.AppendLine("<head>");
        builder.AppendLine("<meta charset=\"utf-8\">");
        builder.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        builder.AppendLine("<title>WinAirReceiver</title>");
        builder.AppendLine("<style>");
        builder.AppendLine(":root{color-scheme:light dark;--bg:#f7f8fa;--panel:#ffffff;--text:#1d232b;--muted:#5e6b78;--line:#d8dee6;--accent:#0f766e;--warn:#b45309;--bad:#b91c1c}@media(prefers-color-scheme:dark){:root{--bg:#101418;--panel:#171c22;--text:#eef2f5;--muted:#a9b4bf;--line:#303842;--accent:#2dd4bf;--warn:#fbbf24;--bad:#fb7185}}*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:15px/1.45 system-ui,-apple-system,Segoe UI,sans-serif}.shell{width:min(980px,100%);margin:0 auto;padding:24px 16px 32px}header{display:flex;align-items:center;justify-content:space-between;gap:16px;margin-bottom:18px}h1{font-size:24px;font-weight:650;margin:0}.state{border:1px solid var(--line);border-radius:999px;padding:5px 10px;color:var(--muted);white-space:nowrap}.grid{display:grid;grid-template-columns:1.2fr .8fr;gap:16px}.panel{background:var(--panel);border:1px solid var(--line);border-radius:8px;padding:16px}.panel h2{font-size:16px;margin:0 0 12px}.track{font-size:22px;font-weight:650;margin:0 0 4px}.meta,.small{color:var(--muted)}.artwork{width:100%;aspect-ratio:1;border:1px solid var(--line);border-radius:6px;object-fit:cover;background:var(--bg)}.progress{height:8px;background:var(--bg);border:1px solid var(--line);border-radius:999px;overflow:hidden;margin-top:14px}.bar{height:100%;width:0;background:var(--accent)}.upload-row{display:flex;gap:10px;align-items:center;flex-wrap:wrap}.upload-row input{max-width:100%}button{border:1px solid var(--accent);background:var(--accent);color:#fff;border-radius:6px;padding:8px 12px;font:inherit;cursor:pointer}button:disabled{opacity:.55;cursor:not-allowed}.message{margin-top:10px;color:var(--muted)}.fault{color:var(--bad)}footer{margin-top:16px;color:var(--muted);font-size:13px}@media(max-width:760px){.grid{grid-template-columns:1fr}header{display:block}.state{display:inline-block;margin-top:10px}}");
        builder.AppendLine("</style>");
        builder.AppendLine("</head>");
        builder.AppendLine("<body>");
        builder.AppendLine("<main class=\"shell\">");
        builder.AppendLine("<header>");
        builder.Append(CultureInfo.InvariantCulture, $"<h1>{receiverName}</h1>");
        builder.AppendLine("<div id=\"state\" class=\"state\">Loading</div>");
        builder.AppendLine("</header>");
        builder.AppendLine("<div class=\"grid\">");
        if (includeStatus)
        {
            builder.AppendLine("<section class=\"panel\" aria-labelledby=\"status-title\">");
            builder.AppendLine("<h2 id=\"status-title\">Now Playing</h2>");
            builder.AppendLine("<p id=\"fault\" class=\"fault\" hidden></p>");
            builder.AppendLine("<p id=\"track\" class=\"track\">Nothing playing</p>");
            builder.AppendLine("<p id=\"artist\" class=\"meta\"></p>");
            builder.AppendLine("<p id=\"album\" class=\"meta\"></p>");
            builder.AppendLine("<div class=\"progress\"><div id=\"progress\" class=\"bar\"></div></div>");
            builder.AppendLine("<p id=\"time\" class=\"small\"></p>");
            builder.AppendLine("<p id=\"volume\" class=\"small\"></p>");
            builder.AppendLine("<footer>This page shows what's currently playing and is visible to anyone on your local network.</footer>");
            builder.AppendLine("</section>");
            builder.AppendLine("<section class=\"panel\" aria-label=\"Artwork\"><img id=\"artwork\" class=\"artwork\" alt=\"\" hidden><p id=\"artwork-empty\" class=\"meta\">No artwork</p></section>");
        }
        else
        {
            builder.AppendLine("<section class=\"panel\"><h2>Status</h2><p class=\"meta\">Status page is turned off on this receiver.</p></section>");
        }

        if (includeUpload)
        {
            builder.AppendLine("<section class=\"panel\" aria-labelledby=\"upload-title\">");
            builder.AppendLine("<h2 id=\"upload-title\">Upload</h2>");
            builder.Append(CultureInfo.InvariantCulture, $"<p class=\"meta\">{uploadCopy}</p>");
            builder.AppendLine("<div class=\"upload-row\"><input id=\"file\" type=\"file\"><button id=\"upload\" type=\"button\">Upload</button></div>");
            builder.AppendLine("<div class=\"progress\"><div id=\"upload-progress\" class=\"bar\"></div></div>");
            builder.AppendLine("<p id=\"upload-message\" class=\"message\"></p>");
            builder.AppendLine("</section>");
        }
        else
        {
            builder.AppendLine("<section class=\"panel\"><h2>Upload</h2><p class=\"meta\">File upload is turned off on this receiver.</p></section>");
        }

        builder.AppendLine("</div>");
        builder.AppendLine("</main>");
        builder.AppendLine("<script>");
        builder.Append(CultureInfo.InvariantCulture, $"const statusEnabled={(includeStatus ? "true" : "false")};");
        builder.Append(CultureInfo.InvariantCulture, $"const uploadEnabled={(includeUpload ? "true" : "false")};");
        builder.AppendLine("function text(id,value){const el=document.getElementById(id);if(el)el.textContent=value||''}function fmt(s){if(s==null)return'';const m=Math.floor(s/60),r=Math.floor(s%60);return m+':'+String(r).padStart(2,'0')}async function refresh(){if(!statusEnabled)return;try{const r=await fetch('/api/status',{cache:'no-store'});if(!r.ok)return;const s=await r.json();text('state',s.running?'Running':(s.faulted?'Faulted':'Stopped'));const f=document.getElementById('fault');if(f){f.hidden=!s.faulted;text('fault',s.faultCategory||'receiver_fault')}const n=s.nowPlaying||{};text('track',n.title||'Nothing playing');text('artist',n.artist||'');text('album',n.album||'');const pct=n.durationSeconds>0?Math.max(0,Math.min(100,(n.positionSeconds||0)*100/n.durationSeconds)):0;const p=document.getElementById('progress');if(p)p.style.width=pct+'%';text('time',n.durationSeconds>0?fmt(n.positionSeconds||0)+' / '+fmt(n.durationSeconds):'');const v=s.volume||{};text('volume',v.decibels==null?'':(Math.round(v.decibels*10)/10)+' dB'+(v.muted?', muted':''));const img=document.getElementById('artwork'),empty=document.getElementById('artwork-empty');if(img&&empty){if(n.hasArtwork){img.hidden=false;empty.hidden=true;img.src='/api/artwork?d='+Date.now()}else{img.hidden=true;empty.hidden=false;img.removeAttribute('src')}}}catch{}}function upload(){const input=document.getElementById('file'),msg=document.getElementById('upload-message'),bar=document.getElementById('upload-progress');if(!uploadEnabled||!input||!input.files||input.files.length===0)return;const file=input.files[0],data=new FormData();data.append('file',file,file.name);const xhr=new XMLHttpRequest();xhr.open('POST','/upload');xhr.upload.onprogress=e=>{if(e.lengthComputable&&bar)bar.style.width=Math.round(e.loaded*100/e.total)+'%'};xhr.onload=()=>{if(msg)msg.textContent=xhr.responseText||xhr.statusText;if(bar)bar.style.width=xhr.status>=200&&xhr.status<300?'100%':'0'};xhr.onerror=()=>{if(msg)msg.textContent='Upload failed.';if(bar)bar.style.width='0'};xhr.send(data)}const button=document.getElementById('upload');if(button)button.addEventListener('click',upload);refresh();setInterval(refresh,2000);");
        builder.AppendLine("</script>");
        builder.AppendLine("</body>");
        builder.AppendLine("</html>");
        return builder.ToString();
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var value = (double)bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.##} {units[unitIndex]}");
    }
}
