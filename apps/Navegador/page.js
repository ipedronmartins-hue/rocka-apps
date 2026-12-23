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

// the page as text and pictures, in the order it is read
function pieces(){
 var out=[],size=0,words='',kind='p';
 function put(){var t=words.replace(/[ \t\r\n]+/g,' ').trim();words='';if(t&&size<400000){size+=t.length;out.push({k:kind,t:t});}}
 function walk(e){
  if(size>=400000)return;
  for(var c=e.firstChild;c;c=c.nextSibling){
   if(c.nodeType===3){words+=c.data;continue;}
   if(c.nodeType!==1)continue;
   var g=c.tagName.toUpperCase();
   if(/^(SCRIPT|STYLE|NOSCRIPT|TEMPLATE|SVG|CANVAS|IFRAME|VIDEO|AUDIO|BUTTON|SELECT|DIALOG)$/.test(g))continue;
   if(g==='BR'){put();continue;}
   var st=getComputedStyle(c);if(st.display==='none'||st.visibility==='hidden'||st.position==='fixed'||c.getAttribute('aria-hidden')==='true')continue;
   if(g==='IMG'){var r=c.getBoundingClientRect();if(r.width>=90&&r.height>=60){put();out.push({k:'img',t:abs(c.currentSrc||c.src)});}continue;}
   if(g==='INPUT'||g==='TEXTAREA'){if(!/^(password|hidden|submit|button|checkbox|radio)$/.test(c.type)&&c.value)words+=' '+c.value+' ';continue;}
   if(g==='TR'){put();var row=[];for(var i=0;i<c.cells.length;i++){var x=c.cells[i].innerText.trim();if(x)row.push(x);}
    if(c.querySelector('table')||row.join('').length>600){walk(c);put();}else{words=row.join('   ');put();}continue;}
   if(/^(inline|contents)/.test(st.display)&&!/^(H[1-6]|LI|P)$/.test(g)){walk(c.shadowRoot||c);continue;}
   put();var was=kind;
   if(/^H[1-6]$/.test(g))kind='h';else if(g==='LI')kind='li';else if(g==='BLOCKQUOTE')kind='q';
   walk(c.shadowRoot||c);put();kind=was;}}
 walk(document.body);put();
 say({title:document.title,url:location.href,p:out});}

try{({hit:hit,select:select,find:find,pause:pause,play:play,save:save,pieces:pieces,hello:function(){say({ok:1});}})[q.c]();}catch(e){say({e:String(e)});}
})('%s')
