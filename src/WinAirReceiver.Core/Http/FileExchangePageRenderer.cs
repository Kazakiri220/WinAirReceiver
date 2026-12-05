// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Net;
using System.Text;

namespace WinAirReceiver.Http;

internal static class FileExchangePageRenderer
{
    public static string Render(string token, FileExchangeSnapshot snapshot, WebUiLanguage language = WebUiLanguage.English)
    {
        var zh = language == WebUiLanguage.Chinese;
        var escapedToken = EscapeSegment(token);
        var switchLangHref = $"/x/{escapedToken}/?lang={(zh ? "en" : "zh")}";
        var switchLangLabel = zh ? "English" : "中文";
        var title = zh ? "文件与信息互传" : "File exchange";
        var filesHeading = zh ? "电脑分享的文件" : "Files from this PC";
        var expiresText = string.Create(
            CultureInfo.InvariantCulture,
            $"{(zh ? "有效期至" : "Available until")} {snapshot.ExpiresAt.ToUniversalTime():HH:mm} UTC");

        var builder = new StringBuilder();
        builder.AppendLine("<!doctype html>");
        builder.Append(CultureInfo.InvariantCulture, $"<html lang=\"{(zh ? "zh-CN" : "en")}\"><head><meta charset=\"utf-8\">");
        builder.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        builder.Append(CultureInfo.InvariantCulture, $"<title>{WebUtility.HtmlEncode(title)}</title>");
        builder.AppendLine("<style>");
        builder.AppendLine(":root{color-scheme:light dark;--bg:#f4f6f9;--card:#ffffff;--ink:#0f172a;--muted:#64748b;--line:#e2e8f0;--accent:#0f766e;--accent2:#0d9488;--soft:#f1f5f9;--pc:#e0f2fe;--pcInk:#075985;--ok:#15803d;--err:#b91c1c}@media(prefers-color-scheme:dark){:root{--bg:#0f1419;--card:#171d24;--ink:#f1f5f9;--muted:#94a3b8;--line:#29323d;--accent:#14b8a6;--accent2:#2dd4bf;--soft:#1e2630;--pc:#0c2d48;--pcInk:#7dd3fc;--ok:#4ade80;--err:#f87171}}*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.5 system-ui,-apple-system,Segoe UI,sans-serif}.wrap{max-width:680px;margin:0 auto;padding:16px 14px 40px}.top{display:flex;align-items:center;justify-content:space-between;gap:12px;margin-bottom:14px}.top h1{font-size:20px;margin:0}.top-right{display:flex;align-items:center;gap:8px;flex-wrap:wrap}.badge{font-size:12px;color:var(--muted);background:var(--card);border:1px solid var(--line);border-radius:999px;padding:4px 10px;white-space:nowrap}.lang{font-size:12px;color:var(--accent);text-decoration:none;border:1px solid var(--line);background:var(--card);border-radius:999px;padding:4px 10px}.card{background:var(--card);border:1px solid var(--line);border-radius:14px;padding:16px;margin-bottom:14px}.card h2{font-size:16px;margin:0 0 12px;display:flex;align-items:center;justify-content:space-between}ul.files{list-style:none;padding:0;margin:0}ul.files li{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:10px 0;border-bottom:1px solid var(--line)}ul.files li:last-child{border-bottom:none}.fname{font-weight:500;word-break:break-word}.fsize{display:block;font-size:12px;color:var(--muted)}.fbtns{display:flex;align-items:center;gap:8px;flex-shrink:0}.btn{display:inline-flex;align-items:center;justify-content:center;border:0;border-radius:10px;padding:9px 14px;background:var(--accent);color:#fff;font:600 14px/1.2 inherit;text-decoration:none;cursor:pointer;white-space:nowrap}.btn:active{opacity:.85}.btn-soft{background:var(--soft);color:var(--ink);border:1px solid var(--line);padding:6px 11px;font-size:13px}.btn:disabled{opacity:.55;cursor:not-allowed}.drop{margin-top:12px;padding:12px;border:1.5px dashed var(--line);border-radius:12px;background:var(--soft)}.drop.over{border-color:var(--accent)}.upload-row{display:flex;gap:10px;align-items:center;flex-wrap:wrap}input[type=file],textarea{font:16px/1.45 inherit;color:var(--ink)}input[type=file]{max-width:100%;flex:1 1 200px}textarea{width:100%;padding:10px 12px;border:1px solid var(--line);border-radius:10px;background:var(--bg);resize:vertical;min-height:66px}.prog{height:6px;background:var(--line);border-radius:999px;overflow:hidden;margin-top:10px;display:none}.prog>div{height:100%;width:0;background:var(--accent);transition:width .15s}.status{margin:8px 0 0;font-size:13px;color:var(--muted)}.status.ok{color:var(--ok)}.status.err{color:var(--err)}.msgs{display:flex;flex-direction:column;gap:8px;margin-bottom:12px}.msg{padding:10px 12px;border-radius:12px;background:var(--soft);border:1px solid var(--line)}.msg.pc{background:var(--pc);border-color:transparent}.msg-head{display:flex;align-items:center;justify-content:space-between;gap:8px;margin-bottom:6px;font-size:12px;color:var(--muted)}.sender{font-weight:600;color:var(--ink)}.msg.pc .sender{color:var(--pcInk)}.msg-body{margin:0;white-space:pre-wrap;word-break:break-word;font-size:15px}.compose{display:flex;flex-direction:column;gap:8px}.compose-actions{display:flex;justify-content:space-between;align-items:center;gap:10px}.muted{color:var(--muted);font-size:13px;margin:0}");
        builder.AppendLine("</style></head><body><main class=\"wrap\">");

        builder.AppendLine("<header class=\"top\">");
        builder.Append(CultureInfo.InvariantCulture, $"<h1>{WebUtility.HtmlEncode(title)}</h1>");
        builder.Append("<div class=\"top-right\">");
        builder.Append(CultureInfo.InvariantCulture, $"<span class=\"badge\">{WebUtility.HtmlEncode(expiresText)}</span>");
        builder.Append(CultureInfo.InvariantCulture, $"<a class=\"lang\" href=\"{WebUtility.HtmlEncode(switchLangHref)}\">{WebUtility.HtmlEncode(switchLangLabel)}</a>");
        builder.AppendLine("</div></header>");

        // Files card
        builder.AppendLine("<section class=\"card\" aria-labelledby=\"files-title\">");
        builder.Append(CultureInfo.InvariantCulture, $"<h2 id=\"files-title\"><span>{WebUtility.HtmlEncode(filesHeading)}</span>");
        var bundleStyle = snapshot.Files.Count >= 2 ? string.Empty : " style=\"display:none\"";
        builder.Append(CultureInfo.InvariantCulture, $"<a id=\"bundle-btn\" class=\"btn btn-soft\" download href=\"/x/{escapedToken}/bundle.zip\"{bundleStyle}>{(zh ? "全部打包下载 (.zip)" : "Download all (.zip)")}</a>");
        builder.AppendLine("</h2>");
        builder.AppendLine("<ul id=\"file-list\" class=\"files\" aria-label=\"Shared files\">");
        foreach (var file in snapshot.Files)
        {
            var safeName = FileNameSanitizer.SanitizeForPresentation(file.DisplayName);
            if (safeName.Length == 0)
            {
                safeName = "download";
            }

            var safeFileId = EscapeSegment(file.FileId);
            var safeSegmentName = EscapeSegment(safeName);
            var href = "/x/" + escapedToken + "/files/" + safeFileId + "/" + safeSegmentName;
            var previewHref = "/x/" + escapedToken + "/preview/" + safeFileId + "/" + safeSegmentName;
            builder.Append("<li><div><span class=\"fname\">");
            builder.Append(WebUtility.HtmlEncode(safeName));
            builder.Append("</span><small class=\"fsize\">");
            builder.Append(FormatBytes(file.Length));
            builder.Append("</small></div><div class=\"fbtns\">");
            if (PreviewContentTypeResolver.CanPreviewInline(safeName))
            {
                builder.Append("<a class=\"btn btn-soft\" target=\"_blank\" rel=\"noopener\" href=\"");
                builder.Append(WebUtility.HtmlEncode(previewHref));
                builder.Append(CultureInfo.InvariantCulture, $"\">{(zh ? "打开" : "Open")}</a>");
            }

            builder.Append("<a class=\"btn\" download href=\"");
            builder.Append(WebUtility.HtmlEncode(href));
            builder.Append(CultureInfo.InvariantCulture, $"\">{(zh ? "下载" : "Download")}</a></div></li>");
        }

        if (snapshot.Files.Count == 0)
        {
            builder.Append("<li class=\"muted\">");
            builder.Append(zh
                ? "暂无电脑分享的文件，可直接向电脑发送文件或文本。"
                : "No files are currently shared. This exchange is ready to receive files.");
            builder.AppendLine("</li>");
        }

        builder.AppendLine("</ul>");
        var tipStyle = snapshot.Files.Count > 0 ? "margin-top:8px" : "margin-top:8px;display:none";
        var tipText = zh
            ? "提示：点「打开」可在线浏览图片/文档/音视频（长按图片可存相册）；如需转发文件本体到微信等应用，推荐使用「收电脑文件」快捷指令，或点「下载」后在浏览器地址栏 ↓ 下载项中分享。"
            : "Tip: Tap Open to view images, docs, or media (long-press images to Save to Photos). To share the actual file to other apps, use the Pull-from-PC Shortcut or tap Download → Safari's ↓ Downloads menu.";
        builder.Append(CultureInfo.InvariantCulture, $"<p id=\"file-tip\" class=\"muted\" style=\"{tipStyle}\">{WebUtility.HtmlEncode(tipText)}</p>");

        if (snapshot.AllowUploads)
        {
            builder.AppendLine("<div id=\"drop-zone\" class=\"drop\">");
            builder.Append(CultureInfo.InvariantCulture, $"<form id=\"upload-form\" method=\"post\" action=\"/x/{escapedToken}/upload\" enctype=\"multipart/form-data\">");
            builder.Append("<div class=\"upload-row\">");
            builder.Append("<input id=\"upload-file\" type=\"file\" name=\"file\" multiple required>");
            builder.Append(CultureInfo.InvariantCulture, $"<button id=\"upload-btn\" class=\"btn\" type=\"submit\">{(zh ? "发送到电脑" : "Send files")}</button>");
            builder.Append("</div>");
            builder.AppendLine("</form>");
            builder.AppendLine("<div id=\"upload-prog\" class=\"prog\"><div id=\"upload-bar\"></div></div>");
            builder.AppendLine("<p id=\"upload-status\" class=\"status\"></p>");
            builder.AppendLine("</div>");
        }
        else
        {
            builder.Append("<p class=\"muted\" style=\"margin-top:10px\">");
            builder.Append(zh ? "当前仅允许从电脑下载。" : "This exchange is download-only.");
            builder.AppendLine("</p>");
        }

        builder.AppendLine("</section>");

        // Messages & Clipboard card
        builder.AppendLine("<section class=\"card\" aria-labelledby=\"msg-title\">");
        builder.Append(CultureInfo.InvariantCulture, $"<h2 id=\"msg-title\">{(zh ? "文本与剪贴板" : "Text &amp; Clipboard")}</h2>");
        builder.AppendLine("<div id=\"msg-list\" class=\"msgs\">");
        if (snapshot.Messages.Count == 0)
        {
            builder.Append("<p class=\"muted\">");
            builder.Append(zh ? "暂无文本消息。" : "No messages yet.");
            builder.AppendLine("</p>");
        }
        else
        {
            foreach (var msg in snapshot.Messages)
            {
                var isPc = msg.Sender == SharedMessageSender.Pc;
                var senderLabel = isPc ? (zh ? "电脑" : "PC") : (zh ? "手机" : "Phone");
                builder.Append(CultureInfo.InvariantCulture, $"<article class=\"msg{(isPc ? " pc" : string.Empty)}\">");
                builder.Append(CultureInfo.InvariantCulture, $"<div class=\"msg-head\"><span class=\"sender\">{WebUtility.HtmlEncode(senderLabel)} · {msg.CreatedAtUtc.ToLocalTime():HH:mm}</span>");
                builder.Append(CultureInfo.InvariantCulture, $"<button type=\"button\" class=\"btn btn-soft copy-msg\">{(zh ? "复制" : "Copy")}</button></div>");
                builder.Append(CultureInfo.InvariantCulture, $"<pre class=\"msg-body\">{WebUtility.HtmlEncode(msg.Text)}</pre>");
                builder.AppendLine("</article>");
            }
        }

        builder.AppendLine("</div>");

        if (snapshot.AllowUploads)
        {
            builder.Append(CultureInfo.InvariantCulture, $"<form id=\"msg-form\" class=\"compose\" method=\"post\" action=\"/x/{escapedToken}/messages\">");
            builder.Append(CultureInfo.InvariantCulture, $"<textarea id=\"msg-input\" name=\"text\" rows=\"2\" maxlength=\"16384\" placeholder=\"{(zh ? "输入或粘贴文本发送到电脑..." : "Type or paste text to send to PC...")}\" required></textarea>");
            builder.Append("<div class=\"compose-actions\">");
            builder.AppendLine("<span id=\"msg-status\" class=\"status\" style=\"margin:0\"></span>");
            builder.Append(CultureInfo.InvariantCulture, $"<button id=\"msg-btn\" class=\"btn\" type=\"submit\">{(zh ? "发送文本" : "Send text")}</button>");
            builder.AppendLine("</div></form>");
        }

        builder.AppendLine("</section>");
        builder.Append("<p class=\"muted\" style=\"text-align:center\">");
        builder.Append(zh ? "仅在受信任的局域网内使用，关闭电脑端即失效。" : "Trusted LAN only. Stopping WinAirReceiver ends access.");
        builder.AppendLine("</p>");
        builder.AppendLine("</main>");

        AppendClientScript(builder, escapedToken, zh);
        builder.AppendLine("</body></html>");
        return builder.ToString();
    }

    public static string RenderUploadConfirmation(string token, string storedFileName, WebUiLanguage language = WebUiLanguage.English)
    {
        var zh = language == WebUiLanguage.Chinese;
        var safeName = FileNameSanitizer.SanitizeForPresentation(storedFileName);
        if (safeName.Length == 0)
        {
            safeName = zh ? "已上传文件" : "uploaded file";
        }

        var returnPath = "/x/" + EscapeSegment(token) + "/" + (zh ? "?lang=zh" : string.Empty);
        var title = zh ? "上传完成" : "Upload received";
        var bodyLine = zh
            ? $"已保存为 {WebUtility.HtmlEncode(safeName)}"
            : $"Stored as {WebUtility.HtmlEncode(safeName)}";
        var hintLine = zh
            ? "文件已保存在电脑接收目录中，可在电脑端点击“打开接收目录”查看。"
            : "The file is saved on the PC. In its File exchange window, click Open folder.";
        var backLabel = zh ? "返回互传页面" : "Return to the file exchange";

        return "<!doctype html><html lang=\"" + (zh ? "zh-CN" : "en")
            + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>"
            + WebUtility.HtmlEncode(title)
            + "</title><style>body{font:16px/1.5 system-ui,sans-serif;max-width:560px;margin:40px auto;padding:0 16px;color:#0f172a}a{color:#0f766e}</style></head><body><main><h1>"
            + WebUtility.HtmlEncode(title) + "</h1><p>" + bodyLine + "</p><p>" + WebUtility.HtmlEncode(hintLine)
            + "</p><p><a href=\"" + WebUtility.HtmlEncode(returnPath) + "\">" + WebUtility.HtmlEncode(backLabel) + "</a></p></main></body></html>";
    }

    private static void AppendClientScript(StringBuilder builder, string escapedToken, bool zh)
    {
        var i18n = new
        {
            token = escapedToken,
            open = zh ? "打开" : "Open",
            dl = zh ? "下载" : "Download",
            noFiles = zh ? "电脑暂未分享文件。" : "Shared list is empty.",
            noMsgs = zh ? "暂无文本消息。" : "No messages yet.",
            pc = zh ? "电脑" : "PC",
            phone = zh ? "手机" : "Phone",
            copy = zh ? "复制" : "Copy",
            copied = zh ? "已复制" : "Copied",
            copyFail = zh ? "请长按文本复制" : "Select text to copy",
            uploading = zh ? "正在上传" : "Uploading",
            uploaded = zh ? "已保存：" : "Saved: ",
            uploadFail = zh ? "上传失败" : "Upload failed",
            sending = zh ? "发送中..." : "Sending...",
            sent = zh ? "已发送" : "Sent",
            sendFail = zh ? "发送失败" : "Send failed",
            expired = zh ? "会话已停止或过期" : "Session ended or expired"
        };

        builder.Append("<script>const T=");
        builder.Append(System.Text.Json.JsonSerializer.Serialize(i18n));
        builder.AppendLine(";");
        builder.AppendLine(@"const base='/x/'+T.token;
let lastSig='';
function fmtBytes(b){const u=['B','KB','MB','GB'];let v=b,i=0;while(v>=1024&&i<u.length-1){v/=1024;i++}return (Math.round(v*100)/100)+' '+u[i]}
function fmtTime(iso){try{const d=new Date(iso);return String(d.getHours()).padStart(2,'0')+':'+String(d.getMinutes()).padStart(2,'0')}catch{return''}}
async function copyText(txt,btn){
  let ok=false;
  if(navigator.clipboard&&window.isSecureContext){try{await navigator.clipboard.writeText(txt);ok=true}catch{}}
  if(!ok){
    const ta=document.createElement('textarea');
    ta.value=txt;ta.setAttribute('readonly','');
    ta.style.position='fixed';ta.style.top='-9999px';ta.style.left='-9999px';
    document.body.appendChild(ta);ta.focus();ta.select();
    try{ta.setSelectionRange(0,txt.length)}catch{}
    try{ok=document.execCommand('copy')}catch{}
    document.body.removeChild(ta);
  }
  const orig=btn.textContent;
  btn.textContent=ok?T.copied:T.copyFail;
  setTimeout(()=>{btn.textContent=orig},1500);
}
document.addEventListener('click',e=>{
  const btn=e.target.closest('.copy-msg');
  if(!btn)return;
  const body=btn.closest('.msg')?.querySelector('.msg-body');
  if(body)copyText(body.textContent||'',btn);
});
function renderFiles(files){
  const ul=document.getElementById('file-list');if(!ul)return;
  const bbtn=document.getElementById('bundle-btn');if(bbtn)bbtn.style.display=(files&&files.length>=2)?'':'none';
  const tip=document.getElementById('file-tip');if(tip)tip.style.display=(files&&files.length>0)?'':'none';
  ul.replaceChildren();
  if(!files||files.length===0){
    const li=document.createElement('li');li.className='muted';li.textContent=T.noFiles;ul.appendChild(li);return;
  }
  for(const f of files){
    const li=document.createElement('li');
    const info=document.createElement('div');
    const name=document.createElement('span');name.className='fname';name.textContent=f.displayName;
    const size=document.createElement('small');size.className='fsize';size.textContent=fmtBytes(f.length);
    info.appendChild(name);info.appendChild(size);
    const btns=document.createElement('div');btns.className='fbtns';
    const eid=encodeURIComponent(f.fileId),ename=encodeURIComponent(f.displayName);
    if(f.canPreview){
      const o=document.createElement('a');o.className='btn btn-soft';o.target='_blank';o.rel='noopener';
      o.href=base+'/preview/'+eid+'/'+ename;o.textContent=T.open;btns.appendChild(o);
    }
    const a=document.createElement('a');a.className='btn';a.download='';
    a.href=base+'/files/'+eid+'/'+ename;
    a.textContent=T.dl;
    btns.appendChild(a);
    li.appendChild(info);li.appendChild(btns);ul.appendChild(li);
  }
}
function renderMessages(msgs){
  const box=document.getElementById('msg-list');if(!box)return;
  box.replaceChildren();
  if(!msgs||msgs.length===0){
    const p=document.createElement('p');p.className='muted';p.textContent=T.noMsgs;box.appendChild(p);return;
  }
  for(const m of msgs){
    const art=document.createElement('article');art.className='msg'+(m.sender==='pc'?' pc':'');
    const head=document.createElement('div');head.className='msg-head';
    const who=document.createElement('span');who.className='sender';
    who.textContent=(m.sender==='pc'?T.pc:T.phone)+' · '+fmtTime(m.createdAtUtc);
    const btn=document.createElement('button');btn.type='button';btn.className='btn btn-soft copy-msg';btn.textContent=T.copy;
    head.appendChild(who);head.appendChild(btn);
    const pre=document.createElement('pre');pre.className='msg-body';pre.textContent=m.text;
    art.appendChild(head);art.appendChild(pre);box.appendChild(art);
  }
}
async function pollState(){
  if(document.visibilityState==='hidden')return;
  try{
    const r=await fetch(base+'/state',{cache:'no-store'});
    if(r.status===404){const s=document.getElementById('msg-status');if(s){s.textContent=T.expired;s.className='status err'}return;}
    if(!r.ok)return;
    const data=await r.json();
    const sig=JSON.stringify([data.files.map(x=>x.fileId),data.messages.map(x=>x.messageId)]);
    if(sig!==lastSig){lastSig=sig;renderFiles(data.files);renderMessages(data.messages);}
  }catch{}
}
const uploadForm=document.getElementById('upload-form');
if(uploadForm){
  const fileInput=document.getElementById('upload-file'),prog=document.getElementById('upload-prog'),bar=document.getElementById('upload-bar'),st=document.getElementById('upload-status'),btn=document.getElementById('upload-btn'),drop=document.getElementById('drop-zone');
  async function uploadAll(fileList){
    if(!fileList||fileList.length===0)return;
    btn.disabled=true;prog.style.display='block';st.className='status';
    const saved=[];
    for(let i=0;i<fileList.length;i++){
      const f=fileList[i];
      st.textContent=T.uploading+' ('+(i+1)+'/'+fileList.length+'): '+f.name;
      const ok=await new Promise(resolve=>{
        const fd=new FormData();fd.append('file',f,f.name);
        const xhr=new XMLHttpRequest();xhr.open('POST',base+'/upload');
        xhr.setRequestHeader('X-Requested-With','XMLHttpRequest');
        xhr.setRequestHeader('Accept','application/json');
        xhr.upload.onprogress=e=>{if(e.lengthComputable)bar.style.width=Math.round(((i+(e.loaded/e.total))/fileList.length)*100)+'%';};
        xhr.onload=()=>{
          if(xhr.status>=200&&xhr.status<300){
            try{const j=JSON.parse(xhr.responseText);saved.push(j.storedAs||f.name)}catch{saved.push(f.name)}
            resolve(true);
          }else{st.className='status err';st.textContent=xhr.responseText||T.uploadFail;resolve(false);}
        };
        xhr.onerror=()=>{st.className='status err';st.textContent=T.uploadFail;resolve(false);};
        xhr.send(fd);
      });
      if(!ok){btn.disabled=false;return;}
    }
    bar.style.width='100%';st.className='status ok';st.textContent=T.uploaded+saved.join(', ');
    fileInput.value='';btn.disabled=false;
  }
  uploadForm.addEventListener('submit',e=>{e.preventDefault();uploadAll(fileInput.files);});
  if(drop){
    drop.addEventListener('dragover',e=>{e.preventDefault();drop.classList.add('over')});
    drop.addEventListener('dragleave',()=>drop.classList.remove('over'));
    drop.addEventListener('drop',e=>{e.preventDefault();drop.classList.remove('over');if(e.dataTransfer?.files?.length)uploadAll(e.dataTransfer.files);});
  }
}
const msgForm=document.getElementById('msg-form');
if(msgForm){
  const input=document.getElementById('msg-input'),st=document.getElementById('msg-status'),btn=document.getElementById('msg-btn');
  msgForm.addEventListener('submit',async e=>{
    e.preventDefault();
    const txt=(input.value||'').trim();if(!txt)return;
    btn.disabled=true;st.className='status';st.textContent=T.sending;
    try{
      const r=await fetch(base+'/messages',{method:'POST',headers:{'Content-Type':'application/json','Accept':'application/json','X-Requested-With':'XMLHttpRequest'},body:JSON.stringify({text:txt})});
      if(r.ok){input.value='';st.className='status ok';st.textContent=T.sent;await pollState();}
      else{st.className='status err';st.textContent=await r.text()||T.sendFail;}
    }catch{st.className='status err';st.textContent=T.sendFail;}
    btn.disabled=false;
  });
}
setInterval(pollState,3000);</script>");
    }

    private static string EscapeSegment(string value) => Uri.EscapeDataString(value);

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
