using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.AppService;
using Windows.ApplicationModel.Background;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.ShareTarget;
using Windows.Foundation.Collections;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Notas
{
    /// <summary>What the page is asked to do when the app opens: write something, show one note, or say that one is done.</summary>
    public sealed class Pedido
    {
        public string Text;
        public long When;
        public int Repeat;
        public string ShowId;
        public string DoneId;
        public ShareOperation Share;
    }

    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            Rocka.Quando.Words = en => Rocka.Lingua.T(en, en); Rocka.Quando.Calendar = () => Rocka.Lingua.Culture;
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Start(FromArgument(e.Arguments));
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            Pedido p = null;
            if (args.Kind == ActivationKind.ToastNotification)
                p = FromArgument(((ToastNotificationActivatedEventArgs)args).Argument);
            else if (args.Kind == ActivationKind.Protocol)
            {
                ProtocolActivatedEventArgs pa = (ProtocolActivatedEventArgs)args;
                p = FromUri(pa.Uri, pa.CallerPackageFamilyName);
            }
            Start(p);
        }

        // "partilhar" from any app: the text or the link becomes a note, written in the box (saved with a tap)
        protected override async void OnShareTargetActivated(ShareTargetActivatedEventArgs args)
        {
            ShareOperation op = args.ShareOperation;
            string text = string.Empty;
            try
            {
                DataPackageView data = op.Data;
                string title = data.Properties.Title ?? string.Empty;
                if (data.Contains(StandardDataFormats.WebLink)) text = (title.Length > 0 ? title + "\n" : string.Empty) + (await data.GetWebLinkAsync()).AbsoluteUri;
                else if (data.Contains(StandardDataFormats.Text)) text = await data.GetTextAsync();
                else if (data.Contains(StandardDataFormats.Uri)) text = (await data.GetUriAsync()).AbsoluteUri;
            }
            catch (Exception) { }
            Frame f = new Frame();
            Window.Current.Content = f;
            f.Navigate(typeof(MainPage), new Pedido { Text = text, Share = op });
            Window.Current.Activate();
        }

        private void Start(Pedido p)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    MainPage page = root.Content as MainPage;
                    if (page != null && page.Back()) { a.Handled = true; return; }
                    if (root.CanGoBack) { root.GoBack(); a.Handled = true; }
                };
            }
            MainPage open = root.Content as MainPage;
            if (open == null) root.Navigate(typeof(MainPage), p);
            else if (p != null) open.Do(p);
            Window.Current.Activate();
        }

        // the toast: "nota=<id>" (a touch on it) or "feito=<id>" (its Done button)
        private static Pedido FromArgument(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return null;
            if (arg == "cartao") return new Pedido { Text = string.Empty };   // a touch on the card: ready to write
            if (arg.StartsWith("nota=", StringComparison.Ordinal)) return new Pedido { ShowId = arg.Substring(5) };
            if (arg.StartsWith("feito=", StringComparison.Ordinal)) return new Pedido { DoneId = arg.Substring(6) };
            return null;
        }

        /// <summary>
        /// rocka-notas: (docs/ecossistema.md 2.3) — "?escrever&amp;texto=…&amp;quando=&lt;unix&gt;&amp;repetir=n" writes in the box and
        /// waits for a tap; "?nota=&lt;id&gt;" shows one note. Saving with no tap is only for our own apps, through the app service.
        /// </summary>
        private static Pedido FromUri(Uri uri, string caller)
        {
            if (uri == null) return null;
            if (uri.Scheme == "onenote-cmd") return new Pedido { Text = string.Empty };   // "note", in the action center: an empty one, ready to write
            Dictionary<string, string> q = Query(uri.Query);
            string v;
            if (q.TryGetValue("nota", out v) && v.Length > 0) return new Pedido { ShowId = v };
            if (q.ContainsKey("escrever") || q.ContainsKey("texto"))
            {
                Pedido p = new Pedido { Text = q.TryGetValue("texto", out v) ? v : string.Empty };
                long when; int repeat;
                if (q.TryGetValue("quando", out v) && long.TryParse(v, out when) && when > 0) p.When = when;
                if (q.TryGetValue("repetir", out v) && int.TryParse(v, out repeat) && repeat >= 0 && repeat <= 2) p.Repeat = repeat;
                return p;
            }
            return null;
        }

        internal static Dictionary<string, string> Query(string query)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (query ?? string.Empty).TrimStart('?').Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string k = eq < 0 ? part : part.Substring(0, eq);
                string val = eq < 0 ? string.Empty : part.Substring(eq + 1);
                try { val = Uri.UnescapeDataString(val.Replace('+', ' ')); } catch (Exception) { }
                d[Uri.UnescapeDataString(k)] = val;
            }
            return d;
        }

        private static async Task<Rocka.Procura.Volta> LookAsync(string[] words, int from)
        {
            Rocka.Procura.Volta r = new Rocka.Procura.Volta();
            foreach (Nota n in (await Store.AllAsync()).Where(n => Rocka.Achar.Tem(n.Text, words)).OrderByDescending(n => Math.Max(n.Updated, n.Created)).Take(Rocka.Achar.Most))
            {
                // the first line names the note; what was found shows under it when it is not there
                string[] lines = n.Text.Split(new[] { '\n' }, 2);
                bool there = Rocka.Achar.Tem(lines[0], words);
                string rest = lines.Length > 1 ? lines[1].Trim() : string.Empty;
                r.Achados.Add(new Rocka.Achado { Titulo = Rocka.Achar.Excerto(lines[0], words, 70), Diz = there && rest.Length > 90 ? rest.Substring(0, 90).TrimEnd() + "…" : there ? rest : Rocka.Achar.Excerto(n.Text, words), Quando = n.IsReminder ? n.When : Math.Max(n.Updated, n.Created), Abre = "rocka-notas:?nota=" + Uri.EscapeDataString(n.Id) });
            }
            return r;
        }

        // ---- the app service "rocka.notas": the Cortana saves and asks without opening the app ----

        protected override void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            if (Rocka.Copia.Serve(args, MinhaCopia.Make)) return;   // the backup, asked by the Cortana
            if (Rocka.Procura.Serve(args, LookAsync, true)) return;       // the one search, asked by the Aura or in the Casa
            if (Cartao.Serve(args.TaskInstance)) return;   // the card in the action center
            base.OnBackgroundActivated(args);
            AppServiceTriggerDetails details = args.TaskInstance.TriggerDetails as AppServiceTriggerDetails;
            if (details == null) return;
            BackgroundTaskDeferral deferral = args.TaskInstance.GetDeferral();
            bool done = false;
            Action finish = () => { if (done) return; done = true; try { deferral.Complete(); } catch (Exception) { } };
            args.TaskInstance.Canceled += (s, r) => finish();
            string caller = details.CallerPackageFamilyName;
            details.AppServiceConnection.ServiceClosed += (s, e) => finish();
            details.AppServiceConnection.RequestReceived += async (c, e) =>
            {
                AppServiceDeferral d = e.GetDeferral();
                try { await e.Request.SendResponseAsync(await Servico.HandleAsync(caller, e.Request.Message)); }
                catch (Exception) { }
                finally { d.Complete(); }
            };
        }
    }

    /// <summary>The requests of the app service. Only our own apps (same publisher) may save; anyone else gets nothing.</summary>
    internal static class Servico
    {
        public static async Task<ValueSet> HandleAsync(string caller, ValueSet m)
        {
            ValueSet r = new ValueSet();
            if (!Lembretes.FromRocka(caller)) { r["ok"] = false; r["erro"] = "caller"; return r; }
            string what = Get(m, "do");
            if (what == "guardar")
            {
                string text = Get(m, "texto").Trim();
                long when = Number(m, "quando");
                int repeat = (int)Number(m, "repetir");
                if (text.Length == 0) { r["ok"] = false; r["erro"] = "vazio"; return r; }
                Nota n = await KeepAsync(text, when, repeat);
                r["ok"] = true;
                r["id"] = n.Id;
                r["quando"] = n.When;
                return r;
            }
            if (what == "feito")
            {
                await Store.DoneAsync(Get(m, "id"), true);
                r["ok"] = true;
                return r;
            }
            r["ok"] = false;
            r["erro"] = "pedido";
            return r;
        }

        internal static Task<Nota> KeepAsync(string text, long when, int repeat)
        {
            if (when == 0)
            {
                // a sentence with its time still in it: read here too
                Rocka.Quando q = Rocka.Quando.Parse(text, DateTime.Now);
                if (q.When.HasValue) { when = Nota.Unix(q.When.Value); repeat = q.Repeat; if (q.Text.Length > 0) text = q.Text; }
            }
            return Store.PutAsync(null, text, when, repeat < 0 || repeat > 2 ? 0 : repeat);
        }

        private static string Get(ValueSet m, string key)
        {
            object v;
            return m.TryGetValue(key, out v) && v != null ? v.ToString() : string.Empty;
        }

        private static long Number(ValueSet m, string key)
        {
            object v;
            if (!m.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception) { return 0; }
        }
    }
}
