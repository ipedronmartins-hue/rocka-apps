using System;
using System.Threading.Tasks;
using Windows.UI.Xaml.Controls;
using Windows.Web.Http;

namespace Rocka
{
    /// <summary>
    /// YouTube's own embedded player inside a WebView, on the web engine of 2017 the phone has (EdgeHTML 15/16). Three things kept it
    /// black (Dec 2026): the page calls queueMicrotask, which that engine lacks, and stops before asking for the video; it refuses who
    /// says to be youtube.com (error 152: an app has to say its own address in the Referer); and it now and then calls its start before
    /// the file that holds it has run. Only what is missing is added; the player, its adverts and its streams stay YouTube's.
    /// </summary>
    internal static class YouTubePlayer
    {
        /// <summary>Call once, before the first Open.</summary>
        public static void Attach(WebView web)
        {
            web.ContentLoading += async (s, a) =>
            {
                if (a.Uri == null || !a.Uri.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase)) return;
                try { await s.InvokeScriptAsync("eval", new[] { Script() }); } catch (Exception) { }
            };
        }

        private static string Script()
        {
#if DEBUG
            // a test on the PC: how the density of the screen changes the picture YouTube sends
            try { string f = Windows.Storage.ApplicationData.Current.LocalFolder.Path + "\\dpr.txt"; if (System.IO.File.Exists(f)) return Missing.Replace("/*dpr*/", "try{Object.defineProperty(window,'devicePixelRatio',{configurable:true,get:function(){return " + System.IO.File.ReadAllText(f).Trim() + "}})}catch(x){}"); } catch (Exception) { }
#endif
            return Missing;
        }

        /// <param name="mark">Put in the address, for SongAsync to know this page from the one before of the same song.</param>
        /// <param name="start">The second to begin at.</param>
        public static void Open(WebView web, string id, string app, string mark = null, int start = 0)
        {
            HttpRequestMessage go = new HttpRequestMessage(HttpMethod.Get, new Uri("https://www.youtube.com/embed/" + Uri.EscapeDataString(id) + "?autoplay=1&playsinline=1&rel=0" + (mark == null ? string.Empty : "&rk=" + mark) + (start > 0 ? "&start=" + start : string.Empty)));
            go.Headers.Referer = new Uri("https://" + app + "/");
            web.NavigateWithHttpRequestMessage(go);
        }

        /// <summary>
        /// Another video in the player that is already there: its two megabytes of script are not read again, which on the phone is most of
        /// the wait. False when there is no player that can be asked (then Open).
        /// </summary>
        public static async Task<bool> NextAsync(WebView web, string id, int start = 0)
        {
            try
            {
                return await web.InvokeScriptAsync("eval", new[] { "(function(){var m=document.getElementById('movie_player');if(location.pathname.indexOf('/embed/')!==0||!m||!m.loadVideoById||!document.querySelector('video'))return '';" +
                    "var d=m.getVideoData&&m.getVideoData();if(d&&d.errorCode)return '';m.loadVideoById('" + Uri.EscapeDataString(id).Replace("'", "%27") + "'" + (start > 0 ? "," + start : string.Empty) + ");return 'ok'})()" }) == "ok";
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The second the video is in while it plays; -1 when it is stopped or over; null while there is none, or an advert has its place
        /// (whose seconds are not the video's), or the page cannot be asked.
        /// </summary>
        public static async Task<int?> WhereAsync(WebView web)
        {
            try
            {
                string s = await web.InvokeScriptAsync("eval", new[] { "(function(){var p=document.querySelector('.html5-video-player'),v=document.querySelector('video');if(!p||!v||v.readyState<2||/ad-showing/.test(p.className))return '';" +
                    "return v.paused||v.ended||/ended-mode/.test(p.className)?'-1':String(Math.floor(v.currentTime))})()" });
                int n;
                return int.TryParse(s, out n) ? n : (int?)null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>The video (not an advert before or after it) played to its end.</summary>
        public static async Task<bool> EndedAsync(WebView web)
        {
            try
            {
                return await web.InvokeScriptAsync("eval", new[] { "(function(){var p=document.querySelector('.html5-video-player'),v=document.querySelector('video');if(!p||!v||/ad-showing/.test(p.className))return '';" +
                    "return v.ended||/ended-mode/.test(p.className)?'yes':''})()" }) == "yes";
            }
            catch (Exception) { return false; }
        }

        /// <summary>As StateAsync, but "loading" while the player still has the video before this one.</summary>
        public static async Task<string> StateAsync(WebView web, string id)
        {
            try
            {
                string has = await web.InvokeScriptAsync("eval", new[] { "(function(){var m=document.getElementById('movie_player'),d=m&&m.getVideoData&&m.getVideoData();return d&&d.video_id||''})()" });
                if (!string.IsNullOrEmpty(has) && has != id) return "loading";
            }
            catch (Exception) { return null; }
            return await StateAsync(web);
        }

        /// <summary>
        /// "playing", "ready" (waits for a touch), "loading", "none", or "error: " and what the player says. Starts the player when the
        /// page forgot to. Null when the page cannot be asked.
        /// </summary>
        public static async Task<string> StateAsync(WebView web)
        {
            try { return await web.InvokeScriptAsync("eval", new[] { Ask }); } catch (Exception) { return null; }
        }

        /// <summary>
        /// For music: as StateAsync, and also "paused" and "ended" (of the song, never of an advert), and "other" while the page of the
        /// song before is still there.
        /// </summary>
        public static async Task<string> SongAsync(WebView web, string id, string mark)
        {
            string st;
            try
            {
                st = await web.InvokeScriptAsync("eval", new[] { "(function(){if(location.pathname.indexOf('/embed/" + Uri.EscapeDataString(id) + "')!==0||(location.search+'&').indexOf('&rk=" + mark + "&')<0)return 'other';" +
                    "var p=document.querySelector('.html5-video-player'),v=document.querySelector('video');if(!p||!v||/ad-showing/.test(p.className))return '';" +
                    "if(v.ended||/ended-mode/.test(p.className))return 'ended';if(v.paused&&v.currentTime>0&&v.readyState>=2)return 'paused';return ''})()" });
            }
            catch (Exception) { return null; }
            return string.IsNullOrEmpty(st) ? await StateAsync(web) : st;
        }

        public static async Task PlayAsync(WebView web, bool on)
        {
            try { await web.InvokeScriptAsync("eval", new[] { "(function(){var v=document.querySelector('video');if(v){" + (on ? "var r=v.play();if(r&&r['catch'])r['catch'](function(){})" : "v.pause()") + "}return ''})()" }); }
            catch (Exception) { }
        }

        private const string Ask = "(function(){var p=document.querySelector('.html5-video-player');" +
            "if(!p){if(!window.__rkgo&&typeof window.writeEmbed==='function'&&document.readyState!=='loading'){window.__rkgo=1;window.writeEmbed()}" +
            "return 'none'+(window.__rkerr?': '+window.__rkerr:'')}" +
            "var e=document.querySelector('.ytp-error');if(e&&e.offsetParent!==null)return 'error: '+(e.innerText||'').replace(/\\s+/g,' ').trim().slice(0,160);" +
            // the player of Dec 2026 shows its refusal with no mark of its own on the page, and keeps the reason as a code
            "try{var m=document.getElementById('movie_player')||p,d=m.getVideoData&&m.getVideoData();if(d&&d.errorCode)return 'error: '+(document.body.innerText||'').replace(/\\s+/g,' ').trim().slice(0,120)}catch(x){}" +
            "var v=document.querySelector('video');if(!v)return 'none';" +
            "if(v.readyState>=2&&!v.paused)return 'playing';if(v.readyState>=2||(v.paused&&/unstarted-mode/.test(p.className)&&!/buffering-mode/.test(p.className)))return 'ready';" +
            "return 'loading'+(window.__rkerr&&!v.currentSrc?': '+window.__rkerr:'')})()";

        // what newer engines have and this one may not; each is added only where it is missing (no double quotes inside)
        private const string Missing = @"
/*dpr*/try{if(window.devicePixelRatio>2)Object.defineProperty(window,'devicePixelRatio',{configurable:true,get:function(){return 2}})}catch(x){}window.addEventListener('error',function(e){if(e.message&&!window.__rkerr&&e.message.indexOf('writeEmbed')<0)window.__rkerr=String(e.message).slice(0,120)},true);
(function(w){if(w.__rk)return;w.__rk=1;
function def(o,n,v){if(o&&!o[n])try{Object.defineProperty(o,n,{value:v,writable:true,configurable:true})}catch(e){o[n]=v}}
def(w,'globalThis',w);
def(w,'queueMicrotask',function(f){Promise.resolve().then(f)['catch'](function(e){setTimeout(function(){throw e},0)})});
def(w,'requestIdleCallback',function(f){return setTimeout(function(){f({didTimeout:false,timeRemaining:function(){return 20}})},1)});
def(w,'cancelIdleCallback',function(i){clearTimeout(i)});
if(w.NodeList)def(NodeList.prototype,'forEach',Array.prototype.forEach);
if(w.DOMTokenList)def(DOMTokenList.prototype,'forEach',Array.prototype.forEach);
function frag(a){var f=document.createDocumentFragment();for(var i=0;i<a.length;i++)f.appendChild(a[i] instanceof Node?a[i]:document.createTextNode(String(a[i])));return f}
[Element.prototype,Document.prototype,DocumentFragment.prototype].forEach(function(p){
def(p,'append',function(){this.appendChild(frag(arguments))});
def(p,'prepend',function(){this.insertBefore(frag(arguments),this.firstChild)});
def(p,'replaceChildren',function(){while(this.firstChild)this.removeChild(this.firstChild);this.appendChild(frag(arguments))})});
[Element.prototype,CharacterData.prototype].forEach(function(p){
def(p,'before',function(){this.parentNode&&this.parentNode.insertBefore(frag(arguments),this)});
def(p,'after',function(){this.parentNode&&this.parentNode.insertBefore(frag(arguments),this.nextSibling)});
def(p,'replaceWith',function(){this.parentNode&&this.parentNode.replaceChild(frag(arguments),this)})});
def(Element.prototype,'toggleAttribute',function(n,f){var h=this.hasAttribute(n),t=f===undefined?!h:!!f;if(t&&!h)this.setAttribute(n,'');if(!t&&h)this.removeAttribute(n);return t});
def(Element.prototype,'getAttributeNames',function(){return Array.prototype.map.call(this.attributes,function(a){return a.name})});
def(Event.prototype,'composedPath',function(){var r=[],n=this.target;while(n){r.push(n);n=n.parentNode}r.push(w);return r});
if(!('isConnected' in Node.prototype))Object.defineProperty(Node.prototype,'isConnected',{configurable:true,get:function(){return document.documentElement===this||document.documentElement.contains(this)}});
if(!w.AbortController){var S=function(){this.aborted=false;this.onabort=null;this.__l=[]};
S.prototype={addEventListener:function(t,f){this.__l.push(f)},removeEventListener:function(t,f){this.__l=this.__l.filter(function(x){return x!==f})},dispatchEvent:function(){return true}};
var C=function(){this.signal=new S()};C.prototype.abort=function(){var s=this.signal;if(s.aborted)return;s.aborted=true;var e={type:'abort',target:s};if(s.onabort)s.onabort(e);s.__l.slice().forEach(function(f){(f.handleEvent||f).call(f.handleEvent?f:s,e)})};
def(w,'AbortSignal',S);def(w,'AbortController',C);
var F=w.fetch;if(F)w.fetch=function(u,o){if(o&&o.signal){var c={};for(var k in o)if(k!=='signal')c[k]=o[k];o=c}return F.call(w,u,o)}}
if(!w.URLSearchParams){var enc=function(s){return encodeURIComponent(s).replace(/%20/g,'+')},dec=function(s){s=s.replace(/\+/g,' ');try{return decodeURIComponent(s)}catch(e){return s}};
var P=function(i){var l=this.__p=[];if(i==null)return;if(typeof i==='string'){i.replace(/^\?/,'').split('&').forEach(function(x){if(x){var q=x.indexOf('=');l.push(q<0?[dec(x),'']:[dec(x.slice(0,q)),dec(x.slice(q+1))])}})}
else if(i.forEach){i.forEach(i instanceof P?function(v,k){l.push([k,v])}:function(x){l.push([String(x[0]),String(x[1])])})}else for(var k in i)l.push([k,String(i[k])])};
P.prototype={append:function(k,v){this.__p.push([String(k),String(v)])},'delete':function(k){this.__p=this.__p.filter(function(x){return x[0]!==k})},get:function(k){for(var i=0;i<this.__p.length;i++)if(this.__p[i][0]===k)return this.__p[i][1];return null},
getAll:function(k){return this.__p.filter(function(x){return x[0]===k}).map(function(x){return x[1]})},has:function(k){return this.get(k)!==null},set:function(k,v){if(!this.has(k))return this.append(k,v);var d=0;v=String(v);this.__p=this.__p.filter(function(x){if(x[0]!==k)return true;if(d)return false;d=1;x[1]=v;return true})},
forEach:function(f,t){this.__p.forEach(function(x){f.call(t,x[1],x[0],this)},this)},sort:function(){this.__p.sort(function(a,b){return a[0]<b[0]?-1:a[0]>b[0]?1:0})},toString:function(){return this.__p.map(function(x){return enc(x[0])+'='+enc(x[1])}).join('&')},
entries:function(){return this.__p.slice()[Symbol.iterator]()},keys:function(){return this.__p.map(function(x){return x[0]})[Symbol.iterator]()},values:function(){return this.__p.map(function(x){return x[1]})[Symbol.iterator]()}};
P.prototype[Symbol.iterator]=P.prototype.entries;def(w,'URLSearchParams',P);
if(w.URL&&!('searchParams' in URL.prototype))Object.defineProperty(URL.prototype,'searchParams',{configurable:true,get:function(){var u=this;if(u.__s)return u.__s;var p=new P(u.search);['append','delete','set','sort'].forEach(function(m){p[m]=function(){var r=P.prototype[m].apply(p,arguments);u.search=p.toString();return r}});Object.defineProperty(u,'__s',{value:p});return p}})}
})(window);
'';";
    }
}
