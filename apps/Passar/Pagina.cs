namespace Passar
{
    /// <summary>The page a browser sees at the address of this phone: files go in with the same questions the LocalSend apps make, and come out with the code on the phone's screen.</summary>
    internal static class Pagina
    {
        public const string Html = @"<!DOCTYPE html><html><head><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>Passar</title><style>
body{font:16px 'Segoe UI',system-ui,sans-serif;background:#111;color:#fff;margin:0 auto;padding:24px;max-width:560px}h1{font-weight:300;font-size:34px;margin:0 0 24px}h2{font-weight:600;font-size:18px;margin:32px 0 12px}
button,input{font:inherit;padding:12px 16px;border:0;border-radius:2px}button{background:#0E7A0D;color:#fff;cursor:pointer}button:disabled{opacity:.5}input[type=text]{background:#2b2b2b;color:#fff;width:8em;margin-right:8px}
input[type=file]{padding:0 0 12px;display:block;color:#ccc;max-width:100%}a{color:#6ccb5f;display:block;padding:10px 0;overflow-wrap:anywhere}p{color:#ccc;overflow-wrap:anywhere}progress{width:100%}</style></head><body><h1>Passar</h1>
<h2 id=t1></h2><input type=file id=f multiple><button id=s></button><p id=m role=status></p><progress id=b hidden max=1 value=0></progress>
<h2 id=t2></h2><p id=h></p><input type=text id=c inputmode=numeric maxlength=6 autocomplete=off><button id=g></button><p id=n role=status></p><div id=l></div>
<script>
var pt=/^pt/i.test(navigator.language),T=function(a,b){return pt?a:b},$=function(i){return document.getElementById(i)},R='/api/localsend/v2/';
$('t1').textContent=T('Mandar para o telemóvel','Send to the phone');$('s').textContent=T('mandar','send');$('t2').textContent=T('Ir buscar ao telemóvel','Fetch from the phone');$('h').textContent=T('Escreve o código que está no ecrã do telemóvel.','Type the code on the phone screen.');$('g').textContent=T('ver os ficheiros','see the files');$('c').setAttribute('aria-label',T('código','code'));$('f').setAttribute('aria-label',T('ficheiros','files'));
var why={401:T('Código errado.','Wrong code.'),403:T('O telemóvel recusou.','The phone refused.'),409:T('O telemóvel está ocupado com outro envio.','The phone is busy with another transfer.'),429:T('Demasiadas tentativas. Abre a app outra vez no telemóvel.','Too many tries. Open the app again on the phone.'),507:T('Não cabe no telemóvel.','It does not fit on the phone.')};
function bad(c){return why[c]||T('Não deu. Vê se a app continua aberta no telemóvel.','It did not work. Check that the app is still open on the phone.')}
function ask(url,body,up){return new Promise(function(ok){var x=new XMLHttpRequest();x.open('POST',url);if(up)x.upload.onprogress=up;x.onload=function(){ok(x)};x.onerror=function(){ok({status:0})};x.send(body)})}
$('s').onclick=async function(){var fs=$('f').files,i,all={},total=0,done=0;if(!fs.length)return;for(i=0;i<fs.length;i++){all['f'+i]={id:'f'+i,fileName:fs[i].name,size:fs[i].size,fileType:fs[i].type||'application/octet-stream'};total+=fs[i].size}
$('s').disabled=true;var pin='',r;for(;;){$('m').textContent=T('Aceita no telemóvel.','Accept on the phone.');r=await ask(R+'prepare-upload'+(pin?'?pin='+encodeURIComponent(pin):''),JSON.stringify({info:{alias:'Browser',version:'2.0',deviceType:'web',fingerprint:'web',port:0,protocol:'http'},files:all}));if(r.status!=401)break;pin=prompt(T('Código que está no telemóvel','Code on the phone'))||'';if(!pin)break}
if(r.status!=200){$('m').textContent=bad(r.status);$('s').disabled=false;return}
var a=JSON.parse(r.responseText),fail=0,n=0;$('b').hidden=false;for(i=0;i<fs.length;i++){var k='f'+i;if(!a.files[k])continue;$('m').textContent=fs[i].name;var u=await ask(R+'upload?sessionId='+a.sessionId+'&fileId='+k+'&token='+a.files[k],fs[i],function(e){$('b').value=(done+e.loaded)/(total||1)});done+=fs[i].size;if(u.status==200)n++;else fail++}if(fail)await ask(R+'cancel?sessionId='+a.sessionId,null);
$('b').hidden=true;$('m').textContent=fail?T('Chegaram '+n+', falharam '+fail+'.',n+' arrived, '+fail+' failed.'):T('Já está no telemóvel.','It is on the phone.');$('s').disabled=false};
$('g').onclick=async function(){var r=await ask(R+'prepare-download?pin='+encodeURIComponent($('c').value.trim()),null);$('l').textContent='';$('n').textContent='';if(r.status!=200){$('n').textContent=r.status==403?T('O telemóvel não tem ficheiros para este browser.','The phone has no files for this browser.'):bad(r.status);return}
var a=JSON.parse(r.responseText);Object.keys(a.files).forEach(function(k){var e=document.createElement('a');e.href=R+'download?sessionId='+a.sessionId+'&fileId='+encodeURIComponent(k);e.textContent=a.files[k].fileName+' ('+(a.files[k].size/1048576).toFixed(1)+' MB)';$('l').appendChild(e)})};
</script></body></html>";
    }
}
