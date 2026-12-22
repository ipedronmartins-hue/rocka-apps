using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Reddit
{
    // Signing in on Reddit's own page, inside the app: the person types the password on reddit.com, never in the app. When Reddit
    // answers with its session cookie, it is kept in the vault exactly as the pasted one is. The old Edge engine of the phone may not
    // draw every page of Reddit: the file and paste way on the login page stays as the fallback.
    public sealed partial class WebLoginPage : Page
    {
        private bool _done;

        public WebLoginPage() { this.InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            Web.Navigate(new Uri("https://old.reddit.com/login"));
        }

        private int _turn;

        // Reddit now checks the browser before it shows its sign-in, and that page is made for engines newer than the phone's: when no
        // place to write the password shows up, it is said, with the two ways that are left
        private async void Look(int turn)
        {
            string seen = null;
            string before = Info.Text;
            for (int i = 0; ; i++)
            {
                await System.Threading.Tasks.Task.Delay(i < 40 ? 1000 : 3000);
                if (_done || turn != _turn || Frame == null || Frame.Content != this) return;
                try { seen = await Web.InvokeScriptAsync("eval", new[] { "(function(){var p=document.querySelectorAll('input[type=password],input[type=text],input[type=email],input[type=tel],input[type=number],input:not([type])');for(var i=0;i<p.length;i++)if(p[i].offsetParent!==null)return 'form';return location.pathname+' '+(document.title||'')+' '+(document.body?document.body.innerText.length:0)})()" }); }
                catch (Exception) { }
#if DEBUG
                try { System.IO.File.AppendAllText(Windows.Storage.ApplicationData.Current.LocalFolder.Path + "\\weblogin.txt", i + "s " + seen + "\n"); } catch (Exception) { }
#endif
                if (seen == "form") { Info.Text = before; return; }   // it came, late or not
                if (i != 40) continue;
                RApi.Log("entrada: sem formulário (" + seen + ")");
                Info.Text = "A página de entrada do Reddit não funciona no motor web deste telemóvel. Volta atrás: podes abrir o Reddit no Metro, ou trazer a sessão de um PC.";
            }
        }

        private async void Web_NavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            if (_done) return;
            if (!args.IsSuccess) { Info.Text = "Não consegui abrir a página do Reddit (" + args.WebErrorStatus + "). Volta atrás e usa o ficheiro de sessão."; return; }
            string session = null;
            try
            {
                HttpBaseProtocolFilter filter = new HttpBaseProtocolFilter();
                foreach (HttpCookie c in filter.CookieManager.GetCookies(new Uri("https://www.reddit.com")))
                    if (c.Name == "reddit_session" && !string.IsNullOrEmpty(c.Value)) session = c.Value;
            }
            catch (Exception) { }
            if (session == null) { Look(++_turn); return; }   // still on the login page
            _done = true;
            Info.Text = "a confirmar com o Reddit...";
            RApi.SaveSession(session);
            try
            {
                RApi.Me me = await RApi.MeAsync(true);
                RApi.Log("sessão de u/" + me.Name + " (entrada pela página do Reddit)");
                Frame.Navigate(typeof(MainPage));
                Frame.BackStack.Clear();
            }
            catch (Exception ex)
            {
                RApi.SignOut();
                _done = false;
                Info.Text = "O Reddit não aceitou a entrada (" + Rocka.Falhas.Say(ex) + "). Tenta outra vez, ou usa o ficheiro de sessão.";
            }
        }
    }
}
