// Runs apps/Navegador/page.js in the PC's own Edge the way the Metro runs it on the phone: a javascript: address, answers through prompt().
// node tests/Metro.Page/run.js
const {spawn}=require('child_process'),fs=require('fs'),os=require('os'),path=require('path'),http=require('http');
const src=fs.readFileSync(path.join(__dirname,'../../apps/Navegador/page.js'),'utf8').trim();
const head=src.slice(0,src.lastIndexOf('%s')),tail=src.slice(src.lastIndexOf('%s')+2);
const PORT=9377,dir=fs.mkdtempSync(path.join(os.tmpdir(),'metro-'));
const html=`<!doctype html><meta name=viewport content="width=device-width"><title>Teste</title><body style="margin:20px;font:16px Arial">
<div style="position:fixed;top:0;right:0">fixo</div><h1>Olá mundo</h1><p id=p>A primeira frase tem <b>palavras</b> soltas. Pala<i>vras</i> juntas também.</p>
<a id=a href="/outra?x=1"><span>Uma  notícia</span></a><br><a href="/foto"><img id=i src="/i.png" width=120 height=80></a>
<div id=bg style="width:200px;height:90px;background:url(/fundo.jpg)"></div><video id=v src="/v.mp4"></video>
<table><tr><td>Pão</td><td>1,20</td></tr></table><ul><li>item um</li></ul><input id=n value="abc"><p style="display:none">palavras escondidas</p>
<div id=cor style="background:#102030;color:#fff;text-align:center;font-size:20px">claro <b style="color:#ff0000">e <i>forte</i></b></div><ol><li>primeiro</li><li>segundo</li></ol><video id=mse></video><script type="application/ld+json">{"contentUrl":"https:\\/\\/ex.pt\\/n.mp4?a=1"}</script>
<div id=host></div><div style="height:3000px"></div><p id=fim>palavras no fim</p>`;
const png=Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==','base64');
const srv=http.createServer((q,r)=>{ if(q.url==='/'){r.setHeader('Content-Type','text/html; charset=utf-8');r.setHeader('Content-Security-Policy',"default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; require-trusted-types-for 'script'");r.end(html);} else {r.setHeader('Content-Type','image/png');r.end(png);} }).listen(0,'127.0.0.1');
const edge=spawn('C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',['--headless=new','--disable-gpu','--no-first-run','--force-device-scale-factor=2','--window-size=420,800','--remote-debugging-port='+PORT,'--user-data-dir='+dir,'about:blank'],{stdio:'ignore'});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
let bad=0;const ok=(n,c,x)=>{console.log((c?'ok   ':'FAIL ')+n+(c?'':'  '+JSON.stringify(x)));if(!c)bad++;};
(async()=>{
 let t;for(let i=0;i<60&&!t;i++){try{t=(await(await fetch('http://127.0.0.1:'+PORT+'/json/list')).json()).find(x=>x.type==='page');}catch(e){}await sleep(250);}
 const ws=new WebSocket(t.webSocketDebuggerUrl);await new Promise(r=>ws.onopen=r);
 let n=0;const wait={},asks={};
 const cdp=(m,p={})=>new Promise(r=>{const id=++n;wait[id]=r;ws.send(JSON.stringify({id,method:m,params:p}));});
 ws.onmessage=e=>{const d=JSON.parse(e.data);if(d.id&&wait[d.id]){wait[d.id](d.result||d.error);delete wait[d.id];}
  if(d.method==='Page.javascriptDialogOpening'){const m=/^metro:([^:]+):(\d+):(\d+)$/.exec(d.params.message);cdp('Page.handleJavaScriptDialog',{accept:true});if(m&&asks[m[1]]){const a=asks[m[1]];a.s+=d.params.defaultPrompt;if(+m[2]===+m[3]-1)a.r(JSON.parse(a.s));}}};
 const ask=o=>new Promise(r=>{const id='k'+(++n);asks[id]={s:'',r};o.id=id;const arg=Buffer.from(JSON.stringify(o)).toString('base64').replace(/\+/g,'-').replace(/\//g,'_').replace(/=/g,'');
  cdp('Page.navigate',{url:'javascript:'+encodeURIComponent(head)+arg+encodeURIComponent(tail)});setTimeout(()=>r(null),3000);});
 const js=async x=>(await cdp('Runtime.evaluate',{expression:x,returnByValue:true})).result.value;
 await cdp('Page.enable');await cdp('Page.navigate',{url:'http://127.0.0.1:'+srv.address().port+'/'});await sleep(1500);
 await js("document.getElementById('host').attachShadow({mode:'open'}).appendChild(Object.assign(document.createElement('a'),{href:'https://ex.pt/s',textContent:'sombra'}));document.getElementById('host').shadowRoot.appendChild(document.createElement('slot'));document.getElementById('host').appendChild(Object.assign(document.createElement('span'),{textContent:'encaixado'}));1");
 const at=async s=>js("(()=>{const e="+s+";e.scrollIntoView({block:'center'});const r=e.getBoundingClientRect();return {x:(r.left+Math.min(12,r.width/2))*devicePixelRatio,y:(r.top+Math.min(9,r.height/2))*devicePixelRatio}})()");
 const hit=async s=>ask({c:'hit',...await at(s)});
 console.log('window '+await js("innerHeight+', link at '+document.getElementById('host').getBoundingClientRect().top+', field at '+document.getElementById('n').getBoundingClientRect().top"));
 let r=await ask({c:'hello'});ok('answers under a strict CSP',r&&r.ok,r);
 r=await hit("document.getElementById('a')");ok('link',r&&/outra\?x=1$/.test(r.a)&&r.t==='Uma notícia'&&!r.i,r);
 r=await hit("document.getElementById('i')");ok('picture inside a link',r&&/\/foto$/.test(r.a)&&/i\.png$/.test(r.i),r);
 r=await hit("document.getElementById('bg')");ok('background picture',r&&/fundo\.jpg$/.test(r.i),r);
 r=await hit("document.getElementById('host').shadowRoot.querySelector('a')");ok('link in a shadow root',r&&r.a==='https://ex.pt/s',r);
 r=await hit("document.getElementById('n')");ok('a field is left alone',r&&r.f===1&&!r.s,r);
 r=await hit("document.getElementById('p')");ok('word',r&&r.s.trim()==='A',r);
 r=await ask({c:'select',op:'more'});ok('one more word',r&&r.s.trim()==='A primeira',r);
 r=await ask({c:'select',op:'less'});ok('one word less',r&&r.s.trim()==='A',r);
 r=await ask({c:'select',op:'para'});ok('paragraph',r&&/^A primeira.*também\.\s*$/.test(r.s),r);
 r=await ask({c:'select',op:'all'});ok('all',r&&/Olá mundo/.test(r.s)&&/no fim/.test(r.s),r);
 await js("scrollTo(0,0);window.cr=document.createRange();cr.setStart(document.getElementById('p').firstChild,2);cr.setEnd(document.getElementById('p').firstChild,3);getSelection().removeAllRanges();1");r=await ask({c:'hit',...await js("(()=>{const r=cr.getBoundingClientRect();return {x:(r.left+1)*devicePixelRatio,y:(r.top+8)*devicePixelRatio}})()")});ok('word held on its first letter',r&&r.s.trim()==='primeira',r);
 await ask({c:'select',op:'none'});ok('none',await js("String(getSelection())")==='' );
 r=await ask({c:'find',q:'PALAVRAS',n:0,f:1});ok('find: three, one across tags, hidden left out',r&&r.c===3&&r.n===0,r);
 r=await ask({c:'find',q:'palavras',n:2});ok('find: goes to the third',r&&r.n===2&&await js("scrollY>500"),r);
 r=await ask({c:'find',q:'palavras',n:3});ok('find: goes round',r&&r.n===0,r);
 r=await ask({c:'find',q:'palavras',n:-1});ok('find: back from the first goes to the last',r&&r.n===2,r);
 r=await ask({c:'find',q:'xyzzy',n:0,f:1});ok('find: nothing',r&&r.c===0,r);
 await js("var m=document.createElement('video');document.getElementById('host').shadowRoot.appendChild(m);Object.defineProperty(m,'paused',{get:()=>!!window.paused});m.pause=()=>{window.paused=1};m.play=()=>{window.paused=0};1");await ask({c:'pause'});ok('pause, in a shadow root',await js("window.paused")===1);await ask({c:'play'});ok('play again',await js("window.paused")===0);
 r=await ask({c:'pieces'});const k=r&&r.p.map(x=>x.k+':'+x.t);
 ok('pieces',r&&r.title==='Teste'&&k.includes('h:Olá mundo')&&k.includes('p:Pão 1,20')&&k.includes('li:item um')&&k.some(x=>/^img:.*i\.png/.test(x))&&!k.some(x=>/escondidas|fixo/.test(x))&&k.some(x=>/^p:A primeira.*Palavras juntas também\.$/.test(x)),r);
 const one=x=>r&&r.p.find(y=>y.t.includes(x));
 let c=one('claro');ok('colours, size, side and runs',c&&c.g==='102030'&&c.c==='ffffff'&&c.s===20&&c.a==='c'&&c.r.length===3&&c.r[1].c==='ff0000'&&c.r[1].b===1&&c.r[2].i===1&&c.t==='claro e forte'&&c.r.map(x=>x.t).join('')===c.t,c);
 ok('page colour, link underlined, cells, list marks',r.g==='ffffff'&&one('notícia').u===1&&one('Pão').d.length===2&&one('item um').m==='•'&&one('segundo').m==='2.'&&one('Olá').b===1&&r.p.filter(y=>y.t.includes('encaixado')).length===1,r.p);
 r=await ask({c:'videos'});ok('videos: the file, the one the page names, not those in pieces',r&&r.v.length===2&&/v\.mp4$/.test(r.v[0])&&r.v[1]==='https://ex.pt/n.mp4?a=1'&&r.n>=2,r);
 await js("document.getElementById('fim').textContent='ç'.repeat(30000);1");r=await ask({c:'pieces'});ok('a long answer arrives whole',r&&r.p.some(x=>x.t.length===30000),r&&r.p.length);
 console.log(bad?bad+' FAILED':'ALL PASSED');ws.close();edge.kill();srv.close();await sleep(800);try{fs.rmSync(dir,{recursive:true,force:true});}catch(e){}process.exit(bad?1:0);
})().catch(e=>{console.log(e);edge.kill();process.exit(1);});
