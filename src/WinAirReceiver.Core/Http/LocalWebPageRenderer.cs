// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Net;
using System.Text;

namespace WinAirReceiver.Http;

internal static class LocalWebPageRenderer
{
    public static string Render(
        LocalWebStatusSnapshot snapshot,
        bool includeStatus,
        bool includeUpload,
        bool includeExchangeJoin = false,
        WebUiLanguage language = WebUiLanguage.English)
    {
        var zh = language == WebUiLanguage.Chinese;
        var receiverName = WebUtility.HtmlEncode(snapshot.ReceiverName);
        var uploadCopy = WebUtility.HtmlEncode(zh
            ? $"文件将保存在此电脑（{snapshot.ReceiverName}），单文件上限 {FormatBytes(snapshot.Upload.MaxBytes)}。"
            : $"Files are saved on this PC ({snapshot.ReceiverName}). Max {FormatBytes(snapshot.Upload.MaxBytes)}.");
        var switchHref = zh ? "/?lang=en" : "/?lang=zh";
        var switchText = zh ? "English" : "中文";

        var builder = new StringBuilder();
        builder.AppendLine("<!doctype html>");
        builder.AppendLine(zh ? "<html lang=\"zh-CN\">" : "<html lang=\"en\">");
        builder.AppendLine("<head>");
        builder.AppendLine("<meta charset=\"utf-8\">");
        builder.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        builder.AppendLine("<title>WinAirReceiver</title>");
        builder.AppendLine("<style>");
        builder.AppendLine(":root{color-scheme:light dark;--bg:#f4f6f9;--panel:#ffffff;--text:#0f172a;--muted:#64748b;--line:#e2e8f0;--accent:#0f766e;--warn:#b45309;--bad:#b91c1c}@media(prefers-color-scheme:dark){:root{--bg:#0f1419;--panel:#171d24;--text:#f1f5f9;--muted:#94a3b8;--line:#29323d;--accent:#14b8a6;--warn:#fbbf24;--bad:#fb7185}}*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:15px/1.5 system-ui,-apple-system,Segoe UI,sans-serif}.shell{width:min(880px,100%);margin:0 auto;padding:20px 14px 32px}header{display:flex;align-items:center;justify-content:space-between;gap:12px;margin-bottom:16px;flex-wrap:wrap}h1{font-size:22px;font-weight:700;margin:0}.head-right{display:flex;align-items:center;gap:8px}.state{border:1px solid var(--line);background:var(--panel);border-radius:999px;padding:4px 12px;font-size:13px;color:var(--muted);white-space:nowrap}.lang{border:1px solid var(--line);background:var(--panel);border-radius:999px;padding:4px 12px;font-size:13px;color:var(--accent);text-decoration:none}.grid{display:grid;grid-template-columns:1fr 1fr;gap:14px}.panel{background:var(--panel);border:1px solid var(--line);border-radius:14px;padding:16px}.panel h2{font-size:16px;margin:0 0 10px}.track{font-size:20px;font-weight:650;margin:0 0 4px}.meta,.small{color:var(--muted);margin:4px 0}.artwork{width:100%;max-width:260px;aspect-ratio:1;border:1px solid var(--line);border-radius:10px;object-fit:cover;background:var(--bg)}.progress{height:6px;background:var(--bg);border:1px solid var(--line);border-radius:999px;overflow:hidden;margin-top:12px}.bar{height:100%;width:0;background:var(--accent)}.upload-row{display:flex;gap:10px;align-items:center;flex-wrap:wrap}.upload-row input{font:16px/1.4 inherit;padding:8px 12px;border:1px solid var(--line);border-radius:10px;background:var(--bg);color:var(--text);flex:1 1 160px;max-width:100%}button{border:0;background:var(--accent);color:#fff;border-radius:10px;padding:9px 16px;font:600 14px/1.2 inherit;cursor:pointer}button:disabled{opacity:.55;cursor:not-allowed}.message{margin-top:10px;color:var(--muted)}.fault{color:var(--bad)}footer{margin-top:14px;color:var(--muted);font-size:13px}@media(max-width:720px){.grid{grid-template-columns:1fr}}</style>");
        builder.AppendLine("</head>");
        builder.AppendLine("<body>");
        builder.AppendLine("<main class=\"shell\">");
        builder.AppendLine("<header>");
        builder.Append(CultureInfo.InvariantCulture, $"<h1>{receiverName}</h1>");
        builder.Append("<div class=\"head-right\">");
        builder.Append(CultureInfo.InvariantCulture, $"<div id=\"state\" class=\"state\">{(zh ? "加载中" : "Loading")}</div>");
        builder.Append(CultureInfo.InvariantCulture, $"<a class=\"lang\" href=\"{switchHref}\">{switchText}</a>");
        builder.AppendLine("</div></header>");
        builder.AppendLine("<div class=\"grid\">");
        if (includeExchangeJoin)
        {
            builder.AppendLine("<section class=\"panel\" aria-labelledby=\"exchange-title\" style=\"grid-column:1/-1\">");
            builder.Append(CultureInfo.InvariantCulture, $"<h2 id=\"exchange-title\">{(zh ? "加入文件与文本互传" : "Join a file exchange")}</h2>");
            builder.Append(CultureInfo.InvariantCulture, $"<p class=\"meta\">{(zh ? "输入电脑端显示的数字或字母加入码即可开始互传。" : "Enter the code shown on the sharing PC.")}</p>");
            builder.AppendLine("<form method=\"post\" action=\"/exchange/join\">");
            builder.Append(CultureInfo.InvariantCulture, $"<div class=\"upload-row\"><label for=\"exchange-code\">{(zh ? "加入码" : "Join code")}</label><input id=\"exchange-code\" name=\"code\" type=\"text\" inputmode=\"text\" autocomplete=\"one-time-code\" autocapitalize=\"characters\" spellcheck=\"false\" placeholder=\"{(zh ? "例如 123456" : "e.g. 123456")}\" required maxlength=\"64\"><button type=\"submit\">{(zh ? "进入互传" : "Join")}</button></div>");
            builder.AppendLine("</form>");
            builder.AppendLine("</section>");
        }

        if (includeStatus)
        {
            builder.AppendLine("<section class=\"panel\" aria-labelledby=\"status-title\">");
            builder.Append(CultureInfo.InvariantCulture, $"<h2 id=\"status-title\">{(zh ? "正在播放" : "Now Playing")}</h2>");
            builder.AppendLine("<p id=\"fault\" class=\"fault\" hidden></p>");
            builder.Append(CultureInfo.InvariantCulture, $"<p id=\"track\" class=\"track\">{(zh ? "等待播放" : "Nothing playing")}</p>");
            builder.AppendLine("<p id=\"artist\" class=\"meta\"></p>");
            builder.AppendLine("<p id=\"album\" class=\"meta\"></p>");
            builder.AppendLine("<div class=\"progress\"><div id=\"progress\" class=\"bar\"></div></div>");
            builder.AppendLine("<p id=\"time\" class=\"small\"></p>");
            builder.AppendLine("<p id=\"volume\" class=\"small\"></p>");
            builder.AppendLine("</section>");
            builder.Append(CultureInfo.InvariantCulture, $"<section class=\"panel\" aria-label=\"Artwork\"><img id=\"artwork\" class=\"artwork\" alt=\"\" hidden><p id=\"artwork-empty\" class=\"meta\">{(zh ? "暂无封面" : "No artwork")}</p></section>");
        }
        else if (!includeExchangeJoin)
        {
            builder.AppendLine("<section class=\"panel\"><h2>Status</h2><p class=\"meta\">Status page is turned off on this receiver.</p></section>");
        }

        if (includeUpload)
        {
            builder.AppendLine("<section class=\"panel\" aria-labelledby=\"upload-title\" style=\"grid-column:1/-1\">");
            builder.Append(CultureInfo.InvariantCulture, $"<h2 id=\"upload-title\">{(zh ? "常驻文件上传" : "Upload")}</h2>");
            builder.Append(CultureInfo.InvariantCulture, $"<p class=\"meta\">{uploadCopy}</p>");
            builder.Append(CultureInfo.InvariantCulture, $"<div class=\"upload-row\"><input id=\"file\" type=\"file\"><button id=\"upload\" type=\"button\">{(zh ? "上传" : "Upload")}</button></div>");
            builder.AppendLine("<div class=\"progress\"><div id=\"upload-progress\" class=\"bar\"></div></div>");
            builder.AppendLine("<p id=\"upload-message\" class=\"message\"></p>");
            builder.AppendLine("</section>");
        }
        else if (!includeExchangeJoin)
        {
            builder.AppendLine("<section class=\"panel\"><h2>Upload</h2><p class=\"meta\">File upload is turned off on this receiver.</p></section>");
        }

        builder.AppendLine("</div>");
        builder.AppendLine("</main>");
        builder.AppendLine("<script>");
        builder.Append(CultureInfo.InvariantCulture, $"const statusEnabled={(includeStatus ? "true" : "false")};");
        builder.Append(CultureInfo.InvariantCulture, $"const uploadEnabled={(includeUpload ? "true" : "false")};");
        builder.Append(CultureInfo.InvariantCulture, $"const txtRunning='{(zh ? "运行中" : "Running")}';const txtStopped='{(zh ? "已停止" : "Stopped")}';const txtFault='{(zh ? "故障" : "Faulted")}';const txtIdle='{(zh ? "等待播放" : "Nothing playing")}';const txtReady='{(zh ? "互传已就绪" : "Ready")}';");
        builder.AppendLine("function text(id,value){const el=document.getElementById(id);if(el)el.textContent=value||''}function fmt(s){if(s==null)return'';const m=Math.floor(s/60),r=Math.floor(s%60);return m+':'+String(r).padStart(2,'0')}async function refresh(){if(!statusEnabled){text('state',txtReady);return;}try{const r=await fetch('/api/status',{cache:'no-store'});if(!r.ok)return;const s=await r.json();text('state',s.running?txtRunning:(s.faulted?txtFault:txtStopped));const f=document.getElementById('fault');if(f){f.hidden=!s.faulted;text('fault',s.faultCategory||'receiver_fault')}const n=s.nowPlaying||{};text('track',n.title||txtIdle);text('artist',n.artist||'');text('album',n.album||'');const pct=n.durationSeconds>0?Math.max(0,Math.min(100,(n.positionSeconds||0)*100/n.durationSeconds)):0;const p=document.getElementById('progress');if(p)p.style.width=pct+'%';text('time',n.durationSeconds>0?fmt(n.positionSeconds||0)+' / '+fmt(n.durationSeconds):'');const v=s.volume||{};text('volume',v.decibels==null?'':(Math.round(v.decibels*10)/10)+' dB'+(v.muted?', muted':''));const img=document.getElementById('artwork'),empty=document.getElementById('artwork-empty');if(img&&empty){if(n.hasArtwork){img.hidden=false;empty.hidden=true;img.src='/api/artwork?d='+Date.now()}else{img.hidden=true;empty.hidden=false;img.removeAttribute('src')}}}catch{}}function upload(){const input=document.getElementById('file'),msg=document.getElementById('upload-message'),bar=document.getElementById('upload-progress');if(!uploadEnabled||!input||!input.files||input.files.length===0)return;const file=input.files[0],data=new FormData();data.append('file',file,file.name);const xhr=new XMLHttpRequest();xhr.open('POST','/upload');xhr.upload.onprogress=e=>{if(e.lengthComputable&&bar)bar.style.width=Math.round(e.loaded*100/e.total)+'%'};xhr.onload=()=>{if(msg)msg.textContent=xhr.responseText||xhr.statusText;if(bar)bar.style.width=xhr.status>=200&&xhr.status<300?'100%':'0'};xhr.onerror=()=>{if(msg)msg.textContent='Upload failed.';if(bar)bar.style.width='0'};xhr.send(data)}const button=document.getElementById('upload');if(button)button.addEventListener('click',upload);refresh();setInterval(refresh,2000);");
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
