(function(arg){
var q;try{q=JSON.parse(decodeURIComponent(escape(atob(arg.replace(/-/g,'+').replace(/_/g,'/')))));}catch(e){return;}
// answers go back through prompt(), which the app takes before anybody sees it; long ones in pieces
function say(o){if(!q.id)return;var s=JSON.stringify(o),n=Math.max(1,Math.ceil(s.length/8000));for(var i=0;i<n;i++)if(prompt('metro:'+q.id+':'+i+':'+n,s.substr(i*8000,8000))===null)return;}
function abs(u){try{return new URL(u,document.baseURI).href;}catch(e){return '';}}
function up(e){return e.parentElement||(e.getRootNode&&e.getRootNode().host)||null;}
function docs(d,out){out.push(d);var f=d.querySelectorAll('iframe');for(var i=0;i<f.length;i++)try{if(f[i].contentDocument)docs(f[i].contentDocument,out);}catch(e){}return out;}
function seen(e){var r=e.getClientRects();return r.length>0&&r[0].width>0&&r[0].height>0&&getComputedStyle(e).visibility!=='hidden';}
function selection(){var s=getSelection();if(s&&String(s))return String(s);var a=document.activeElement;if(a&&typeof a.selectionStart==='number'&&a.type!=='password')try{return a.value.substring(a.selectionStart,a.selectionEnd);}catch(e){}return '';}

function hit(){
 var v=window.visualViewport,z=v?v.scale:1,x=q.x/devicePixelRatio/z+(v?v.offsetLeft:0),y=q.y/devicePixelRatio/z+(v?v.offsetTop:0);
 var d=document,e=d.elementFromPoint(x,y),stack=d.elementsFromPoint(x,y),root=d;
 for(var g=0;e&&g<12;g++){
  if(e.shadowRoot){var in1=e.shadowRoot.elementFromPoint(x,y);if(in1&&in1!==e){root=e.shadowRoot;e=in1;stack=root.elementsFromPoint(x,y);continue;}}
  if(e.tagName==='IFRAME'){try{var b=e.getBoundingClientRect(),d2=e.contentDocument;if(!d2)break;x-=b.left;y-=b.top;d=d2;root=d;e=d.elementFromPoint(x,y);stack=d.elementsFromPoint(x,y);continue;}catch(err){break;}}
  break;}
 var o={a:'',t:'',i:'',s:''};if(!e){say(o);return;}
 for(var p=e,k=0;p&&k<30;p=up(p),k++){
  var href=p.tagName&&(p.tagName.toLowerCase()==='a'||p.tagName==='AREA')&&p.href;if(href&&href.baseVal!==undefined)href=abs(href.baseVal);
  if(href){if(!/^javascript:/i.test(href)){o.a=href;o.t=(p.innerText||p.getAttribute&&p.getAttribute('aria-label')||p.title||'').trim().replace(/\s+/g,' ').slice(0,200);}break;}}
 for(var j=0;j<stack.length&&j<8&&!o.i;j++){var m=stack[j];
  if(m.tagName==='IMG')o.i=m.currentSrc||m.src;
  else if(m.tagName==='VIDEO')o.i=m.poster||'';
  else{var bg=d.defaultView.getComputedStyle(m).backgroundImage,u=/^url\(["']?(.*?)["']?\)$/.exec(bg||'');if(u&&m!==d.body&&m!==d.documentElement&&m.clientWidth>40)o.i=u[1];}}
 if(o.i)o.i=abs(o.i);
 if(e.isContentEditable||/^(INPUT|TEXTAREA|SELECT|VIDEO|AUDIO|CANVAS)$/.test(e.tagName)){o.f=1;say(o);return;}
 if(!o.a&&!o.i){
  var now=selection();if(now){o.s=now;say(o);return;}
  var c=d.caretRangeFromPoint?d.caretRangeFromPoint(x,y):null;
  if(c&&c.startContainer.nodeType===3){
   var r=d.createRange();r.selectNodeContents(c.startContainer);var near=false,l=r.getClientRects();
   for(var w=0;w<l.length;w++)if(x>=l[w].left-12&&x<=l[w].right+12&&y>=l[w].top-12&&y<=l[w].bottom+12)near=true;
   if(near){var s=d.getSelection();s.removeAllRanges();s.addRange(c);s.modify('move','forward','character');s.modify('move','backward','word');s.modify('extend','forward','word');o.s=String(s);if(!o.s.trim())s.removeAllRanges();}}}
 say(o);}

function frameSelection(){var a=docs(document,[]);for(var i=0;i<a.length;i++){var s=a[i].getSelection();if(s&&s.rangeCount&&String(s))return s;}return getSelection();}
function select(){
 var s=frameSelection();if(!s){say({s:''});return;}
 if(q.op==='none'){docs(document,[]).forEach(function(d){d.getSelection().removeAllRanges();});return;}
 if(q.op==='more')s.modify('extend','forward','word');
 else if(q.op==='less')s.modify('extend','backward','word');
 else if(q.op==='line')s.modify('extend','forward','line');
 else if(q.op==='all')s.selectAllChildren((s.anchorNode&&s.anchorNode.ownerDocument||document).body);
 else if(q.op==='para'&&s.anchorNode){
  var p=s.anchorNode.nodeType===1?s.anchorNode:s.anchorNode.parentElement,was=String(s).length;
  while(p&&(/^inline/.test(getComputedStyle(p).display)||p.innerText.trim().length<=was)&&p!==p.ownerDocument.body)p=p.parentElement;
  if(p)s.selectAllChildren(p);}
 say({s:String(s)});}

function find(){
 var H=window.CSS&&CSS.highlights,out=[],term=(q.q||'').toLowerCase();
 if(H){CSS.highlights.delete('metro');CSS.highlights.delete('metro-now');}
 if(!term){return;}
 var it=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT,null),run=[],text='',box=null,n,home=new Map();
 function blockOf(e){var c=e,path=[];while(c&&c!==document.body&&!home.has(c)){path.push(c);if(!/^(inline|contents)/.test(getComputedStyle(c).display))break;c=c.parentElement;}var b=home.has(c)?home.get(c):c;path.forEach(function(k){home.set(k,b);});return b;}
 function flush(){
  var low=text.toLowerCase();if(low.length!==text.length)low=text;
  for(var at=low.indexOf(term);at>=0&&out.length<1000;at=low.indexOf(term,at+term.length)){
   var r=document.createRange(),end=at+term.length;
   for(var i=0;i<run.length;i++){var a=run[i];if(at>=a.at&&at<a.at+a.n.length)r.setStart(a.n,at-a.at);if(end>a.at&&end<=a.at+a.n.length){r.setEnd(a.n,end-a.at);break;}}
   if(r.getClientRects().length)out.push(r);}
  run=[];text='';}
 while((n=it.nextNode())&&out.length<1000){
  var e=n.parentElement;if(!e||/^(SCRIPT|STYLE|NOSCRIPT|TEMPLATE)$/.test(e.tagName))continue;
  var b=blockOf(e);if(b!==box){flush();box=b;}
  run.push({n:n,at:text.length});text+=n.data;}
 flush();
 if(!out.length){say({c:0,n:0});return;}
 var i=q.n;
 if(q.f){i=0;for(var k=0;k<out.length;k++)if(out[k].getBoundingClientRect().bottom>0){i=k;break;}}
 i=((i%out.length)+out.length)%out.length;var now=out[i];
 if(H){
  if(!document.adoptedStyleSheets.some(function(s){return s.metro;})){var css=new CSSStyleSheet();css.metro=true;css.replaceSync('::highlight(metro){background-color:#ffe066;color:#000}::highlight(metro-now){background-color:#ff7a00;color:#000}');document.adoptedStyleSheets=document.adoptedStyleSheets.concat([css]);}
  var h=new Highlight();out.forEach(function(r){h.add(r);});CSS.highlights.set('metro',h);var one=new Highlight(now);one.priority=1;CSS.highlights.set('metro-now',one);
 }else{var s=getSelection();s.removeAllRanges();s.addRange(now);}
 var t=now.startContainer.parentElement;t.scrollIntoView({block:'center',inline:'nearest'});
 say({c:out.length,n:i});}

// every player, also inside shadow roots
function players(){var out=[];function look(r){r.querySelectorAll('*').forEach(function(e){if(e.tagName==='VIDEO'||e.tagName==='AUDIO')out.push(e);if(e.shadowRoot)look(e.shadowRoot);});}docs(document,[]).forEach(look);return out;}
function pause(){players().forEach(function(m){if(!m.paused){m.metroWas=true;m.pause();}});}
function play(){players().forEach(function(m){if(m.metroWas){m.metroWas=false;var p=m.play();if(p&&p.catch)p.catch(function(){});}});}

function save(){var a=document.createElement('a');a.href=q.u;a.download=q.name||'';a.style.display='none';document.body.appendChild(a);a.click();a.remove();}

// the videos that are plain files: those the players have open, and those the page itself names. What comes in pieces (blob:, m3u8, mpd) is only counted
function videos(){
 var out=[],n=0;function add(u){u=u?abs(u):'';if(/^https?:/i.test(u)&&!/\.(m3u8|mpd)(\?|#|$)/i.test(u)&&out.indexOf(u)<0&&out.length<20)out.push(u);}
 players().forEach(function(m){if(m.tagName!=='VIDEO')return;n++;add(m.currentSrc||m.src);if(!/^https?:/i.test(m.currentSrc||''))m.querySelectorAll('source').forEach(function(s){add(s.src);});});
 docs(document,[]).forEach(function(d){
  d.querySelectorAll('meta[property="og:video"],meta[property="og:video:url"],meta[property="og:video:secure_url"]').forEach(function(m){if(/\.(mp4|webm|m4v|mov)(\?|$)/i.test(m.content))add(m.content);});
  d.querySelectorAll('script[type="application/ld+json"]').forEach(function(s){var r=/"contentUrl"\s*:\s*"([^"]+?\.(?:mp4|webm|m4v|mov)(?:\?[^"]*)?)"/gi,m;while((m=r.exec(s.textContent)))add(m[1].replace(/\\\//g,'/'));});});
 say({title:document.title,n:n,v:out});}

// a colour as six digits, or '' when it lets most of what is behind through
var paint;
function hex(c){
 var m=/^rgba?\((\d+), (\d+), (\d+)(?:, ([\d.]+))?\)$/.exec(c||''),p;
 if(m)p=[+m[1],+m[2],+m[3],m[4]===undefined?255:m[4]*255];
 else{if(!paint){paint=document.createElement('canvas');paint.width=paint.height=1;paint=paint.getContext('2d',{willReadFrequently:true});}
  paint.clearRect(0,0,1,1);paint.fillStyle='rgba(0,0,0,0)';paint.fillStyle=c;paint.fillRect(0,0,1,1);p=paint.getImageData(0,0,1,1).data;}
 return p[3]<128?'':((1<<24)+(p[0]<<16)+(p[1]<<8)+p[2]).toString(16).slice(1);}

// the page as text and pictures, in the order it is read, with how each looks: s size, b bold, i italic, u underlined, c colour, g the
// colour behind it, a side, n a line that goes on in the next, m what marks a list item, r the pieces of a text of more than one look
function pieces(){
 var out=[],size=0,runs=[],kind='p',mark='',view=document.documentElement.clientWidth||innerWidth;
 var body=hex(getComputedStyle(document.body).backgroundColor)||hex(getComputedStyle(document.documentElement).backgroundColor)||'ffffff',behind=body,side='';
 function look(st,o){o.s=Math.round(parseFloat(st.fontSize)*10)/10;if(+st.fontWeight>=600)o.b=1;if(/^(italic|oblique)/.test(st.fontStyle))o.i=1;o.c=hex(st.webkitTextFillColor)||hex(st.color)||'000000';return o;}
 function add(text,st,under){if(!text)return;var o=look(st,{t:text});if(under)o.u=1;runs.push(o);}
 function same(a,b){return a.s===b.s&&a.b===b.b&&a.i===b.i&&a.u===b.u&&a.c===b.c;}
 function put(more,cells){
  var all=[],gap=true,text='';
  runs.forEach(function(o){
   var t=o.t.replace(/[ \t\r\n]+/g,' ');if(gap&&t[0]===' ')t=t.slice(1);if(!t)return;gap=t[t.length-1]===' ';o.t=t;
   var last=all[all.length-1];if(last&&(same(last,o)||t===' '))last.t+=t;else all.push(o);});
  runs=[];
  while(all.length){var l=all[all.length-1];l.t=l.t.replace(/ +$/,'');if(l.t)break;all.pop();}
  all.forEach(function(o){text+=o.t;});
  if(!text.trim()||size>=400000)return;
  size+=text.length;
  var p={k:kind,t:text},main=all[0];all.forEach(function(o){if(o.t.length>main.t.length)main=o;});
  ['s','b','i','u','c'].forEach(function(x){if(main[x])p[x]=main[x];});
  if(behind!==body)p.g=behind;if(side)p.a=side;if(more)p.n=1;if(cells)p.d=cells;if(mark){p.m=mark;mark='';}
  if(all.length>1&&!cells)p.r=all.map(function(o){var x={t:o.t};['s','b','i','u','c'].forEach(function(y){if(o[y]!==main[y])x[y]=o[y]||0;});return x;});
  out.push(p);}
 function walk(e,st,under){
  if(size>=400000)return;
  // what a page puts into a component is not under its slot, only pointed at from there
  var put1=e.tagName==='SLOT'?e.assignedNodes({flatten:true}):[],all=put1.length?put1:e.childNodes;
  for(var k=0;k<all.length;k++){var c=all[k];
   if(c.nodeType===3){add(c.data,st,under);continue;}
   if(c.nodeType!==1)continue;
   var g=c.tagName.toUpperCase();
   if(/^(SCRIPT|STYLE|NOSCRIPT|TEMPLATE|SVG|CANVAS|IFRAME|VIDEO|AUDIO|BUTTON|SELECT|DIALOG)$/.test(g))continue;
   if(g==='BR'){put(1);continue;}
   var cs=getComputedStyle(c);if(cs.display==='none'||cs.visibility==='hidden'||cs.position==='fixed'||c.getAttribute('aria-hidden')==='true')continue;
   if(g==='IMG'){var r=c.getBoundingClientRect();var from=c.currentSrc||c.getAttribute('src');if(!from||/^data:image\/(gif|svg)/.test(from))from=c.dataset.src||c.dataset.original||c.dataset.lazySrc||'';if(from&&r.width>=90&&r.height>=60){put();out.push({k:'img',t:abs(from),w:Math.min(1,Math.round(r.width/view*100)/100)});}continue;}
   if(g==='INPUT'||g==='TEXTAREA'){if(!/^(password|hidden|submit|button|checkbox|radio)$/.test(c.type)&&c.value)add(' '+c.value+' ',cs);continue;}
   var line=cs.textDecorationLine||'',un=line.indexOf('underline')>=0||(under&&cs.display!=='inline-block');
   var wasB=behind,wasS=side,wasK=kind,b=hex(cs.backgroundColor);
   if(g==='TR'){put();if(b)behind=b;var row=[];for(var i=0;i<c.cells.length;i++){var x=c.cells[i].innerText.trim();if(x)row.push(x.replace(/\s+/g,' '));}
    if(c.querySelector('table,img')||row.join('').length>600){walk(c,cs,un);put();}
    else if(row.length){var one=getComputedStyle(c.cells[0]);if(hex(one.backgroundColor))behind=hex(one.backgroundColor);add(row.join('   '),one);put(0,row.length>1?row:null);}
    behind=wasB;continue;}
   if(/^(inline|contents)/.test(cs.display)&&!/^(H[1-6]|LI|P)$/.test(g)){walk(c.shadowRoot||c,cs,un);continue;}
   put();
   if(b)behind=b;side=/center$/.test(cs.textAlign)?'c':/^(right|end)$/.test(cs.textAlign)?'r':'';
   if(/^H[1-6]$/.test(g))kind='h';else if(g==='LI'){kind='li';mark=cs.listStyleType==='none'?'':e.tagName==='OL'?(c.value||Array.prototype.indexOf.call(e.children,c)+1)+'.':'\u2022';}else if(g==='BLOCKQUOTE')kind='q';
   walk(c.shadowRoot||c,cs,un);put();kind=wasK;behind=wasB;side=wasS;if(g==='LI')mark='';}}
 walk(document.body,getComputedStyle(document.body));put();
 say({title:document.title,url:location.href,g:body,p:out});}

try{({hit:hit,select:select,find:find,pause:pause,play:play,save:save,videos:videos,pieces:pieces,hello:function(){say({ok:1});}})[q.c]();}catch(e){say({e:String(e)});}
})('%s')
