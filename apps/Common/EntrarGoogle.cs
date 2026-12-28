using System;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Rocka
{
    /// <summary>
    /// Signing in to Google, the same window in every app: the QR code for another phone's camera, the short code below it, and a way to do it
    /// on this phone. Done once in one app, the others find the account there (<see cref="ContaGoogle"/>).
    /// </summary>
    internal static class EntrarGoogle
    {
        private static bool _open;   // one window of this at a time: the system allows only one

        /// <summary>Signs in; or, when the account is there already, shows it. True when there is an account at the end.</summary>
        public static async Task<bool> AbrirAsync(string scope = null)
        {
            if (_open) return false;
            _open = true;
            try
            {
                await ContaGoogle.ReadAsync();
                if (ContaGoogle.SignedIn && (scope == null || ContaGoogle.Can(scope))) return await AccountAsync(scope);
                // a client of the TV kind can only ask for YouTube and Drive's own files: the rest takes one of the other kind, that signs in for every app
                bool page = ContaGoogle.OnlyByPage(scope);
                if ((!ContaGoogle.HasClient || (page && !ContaGoogle.ByPage)) && !await AskClientAsync(page)) return false;
                return ContaGoogle.ByPage ? await PageAsync(scope) : await SignInAsync(scope);
            }
            catch (Exception ex) { await SayAsync(Falhas.Say(ex)); return false; }
            finally { _open = false; }
        }

        // ---- on Google's page, in Metro ----

        private static TaskCompletionSource<bool> _back;

        private static string Me()
        {
            // Rocka.Gmail answers to rocka-gmail:, and so do the others
            string n = Windows.ApplicationModel.Package.Current.Id.Name;
            return "rocka-" + n.Substring(n.LastIndexOf('.') + 1).ToLowerInvariant();
        }

        /// <summary>For each app's OnActivated: true when this was Google's answer, coming back from Metro. "done" runs at the end when the app was closed meanwhile and nobody was waiting any more.</summary>
        public static bool Voltou(Windows.ApplicationModel.Activation.IActivatedEventArgs args, Action done = null)
        {
            var p = args as Windows.ApplicationModel.Activation.ProtocolActivatedEventArgs;
            if (p == null || p.Uri == null || p.Uri.AbsolutePath.Trim('/') != "entrar-google") return false;
            var go = AnswerAsync(p.Uri, done);
            return true;
        }

        private static async Task AnswerAsync(Uri answer, Action done)
        {
            bool? ok;
            try { ok = await ContaGoogle.PageAnswerAsync(answer); }
            catch (Exception ex) { ok = false; ContaGoogle.LastError = Falhas.Say(ex); }
            if (ok == null) return;   // nobody asked
            TaskCompletionSource<bool> to = _back;
            if (to != null) { to.TrySetResult(ok.Value); return; }
            if (ok.Value) { try { await Passos.MarkAsync("tubo", "tubo.google", true); } catch (Exception) { } if (done != null) done(); }
            else await SayAsync(ContaGoogle.LastError);
        }

        private static async Task<bool> PageAsync(string scope)
        {
            TaskCompletionSource<bool> back = _back = new TaskCompletionSource<bool>();
            ContaGoogle.LastError = null;
            try
            {
                if (!await Links.MetroAsync(ContaGoogle.PageAsk(Me())))
                {
                    ContaGoogle.PageForget();
                    await SayAsync(Lingua.T("Para entrares com o teu email e palavra-passe é preciso o nosso browser, o Metro (5.2.2 ou mais novo). Instala-o e toca outra vez em entrar.", "To sign in with your email and password you need our browser, Metro (5.2.2 or newer). Install it and touch sign in again."));
                    return false;
                }
                bool closed = false;
                StackPanel p = new StackPanel();
                p.Children.Add(Line(Lingua.T("Entra na página da Google que abriu no Metro, com o teu email e palavra-passe, e deixa tudo marcado. No fim voltas aqui sozinho.", "Sign in on Google's page, open in Metro, with your email and password, and leave everything ticked. At the end you come back here by yourself.")));
                p.Children.Add(Line(Lingua.T("Se a Google disser que não verificou a app, é por ser o teu próprio projeto: toca em Avançadas e continua. Se o Metro ficar numa página que não abre, precisas do Metro 5.2.2 ou mais novo.", "If Google says it has not verified the app, that is because it is your own project: touch Advanced and go on. If Metro stops at a page that does not open, you need Metro 5.2.2 or newer."), 13, 0));
                ContentDialog box = new ContentDialog { Title = Lingua.T("Entrar com a Google", "Sign in with Google"), Content = p, SecondaryButtonText = Lingua.T("cancelar", "cancel") };
                box.Closed += (s, a) => { closed = true; back.TrySetResult(false); };
                if (!back.Task.IsCompleted) { var shown = box.ShowAsync(); }   // the answer may be here already
                bool ok = await back.Task;
                if (closed) { ContaGoogle.PageForget(); return false; }   // given up
                try { box.Hide(); } catch (Exception) { }
                if (!ok) { await SayAsync(ContaGoogle.LastError ?? Lingua.T("A entrada não se completou. Tenta outra vez.", "The sign-in did not finish. Try again.")); return false; }
                await Passos.MarkAsync("tubo", "tubo.google", true);
                if (scope == null || ContaGoogle.Can(scope)) return true;
                await SayAsync(Lingua.T("Entraste, mas sem a permissão que esta app precisa. Entra outra vez e deixa tudo marcado na página da Google.", "You are in, but without the permission this app needs. Sign in again and leave everything ticked on Google's page."));
                return false;
            }
            finally { _back = null; }
        }

        private static async Task SayAsync(string text)
        {
            try { await new MessageDialog(text, "Google").ShowAsync(); } catch (Exception) { }
        }

        private static TextBlock Line(string text, double size = 15, double below = 8)
        {
            return new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, below) };
        }

        private static TextBlock Allowed(string name, bool yes, string less = null)
        {
            TextBlock t = Line(string.Empty, 15, 4);
            t.Inlines.Add(new Windows.UI.Xaml.Documents.Run { Text = yes || less != null ? "\uE73E" : "\uE711", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13 });
            t.Inlines.Add(new Windows.UI.Xaml.Documents.Run { Text = "  " + name + (yes ? string.Empty : ": " + (less ?? Lingua.T("falta autorizar", "not allowed yet"))) });
            if (!yes && less == null) t.Opacity = 0.6;
            return t;
        }

        /// <summary>Whose account it is, what it allows our apps, and the way in again or out. True when the account is there at the end.</summary>
        private static async Task<bool> AccountAsync(string scope)
        {
            bool leave = false;
            StackPanel p = new StackPanel();
            if (ContaGoogle.Email.Length > 0) p.Children.Add(new TextBlock { Text = ContaGoogle.Email, FontSize = 18, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            p.Children.Add(Line(Lingua.T("Uma entrada para todas as nossas apps Google.", "One sign-in for all our Google apps."), 13, 10));
            p.Children.Add(Allowed("Gmail", ContaGoogle.Can(ContaGoogle.Mail)));
            p.Children.Add(Allowed("YouTube", ContaGoogle.Can(ContaGoogle.YouTube)));
            p.Children.Add(Allowed("Drive", ContaGoogle.Can(ContaGoogle.DriveAll), ContaGoogle.Can(ContaGoogle.Drive) ? Lingua.T("só o que as nossas apps lá puseram", "only what our apps put there") : null));
            p.Children.Add(Allowed(Lingua.T("Calendário", "Calendar"), ContaGoogle.Can(ContaGoogle.Calendar)));
            p.Children.Add(Allowed(Lingua.T("Tarefas", "Tasks"), ContaGoogle.Can(ContaGoogle.Tasks)));
            p.Children.Add(Allowed(Lingua.T("Contactos", "Contacts"), ContaGoogle.Can(ContaGoogle.Contacts)));
            p.Children.Add(Allowed(Lingua.T("Fotos", "Photos"), ContaGoogle.Can(ContaGoogle.PhotosSend) && ContaGoogle.Can(ContaGoogle.PhotosSent) && ContaGoogle.Can(ContaGoogle.PhotosPick)));
            Button go = new Button { Content = Lingua.T("sair em todas as apps", "sign out in all the apps"), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44, Margin = new Thickness(0, 12, 0, 0) };
            p.Children.Add(go);
            ContentDialog box = new ContentDialog
            {
                Title = Lingua.T("Conta Google", "Google account"), Content = new ScrollViewer { Content = p, MaxHeight = 420 },
                PrimaryButtonText = Lingua.T("entrar outra vez", "sign in again"), SecondaryButtonText = Lingua.T("fechar", "close")
            };
            go.Click += (s, a) => { leave = true; box.Hide(); };
            ContentDialogResult said = await box.ShowAsync();
            if (leave)
            {
                ContentDialog sure = new ContentDialog
                {
                    Title = Lingua.T("Sair em todas?", "Sign out in all?"),
                    Content = Line(Lingua.T("O Gmail, o Short, o Stream e a Nuvem ficam sem a conta Google. No teu Google nada é apagado.", "Gmail, Short, Stream and Cloud are left without the Google account. Nothing is deleted at Google.")),
                    PrimaryButtonText = Lingua.T("sair", "sign out"), SecondaryButtonText = Lingua.T("ficar", "stay")
                };
                if (await sure.ShowAsync() != ContentDialogResult.Primary) return true;
                await ContaGoogle.SignOutAsync();
                await Passos.MarkAsync("tubo", "tubo.google", false);
                return false;
            }
            if (said != ContentDialogResult.Primary) return true;
            if (ContaGoogle.ByPage || await AskClientAsync(true)) await PageAsync(scope);
            return scope == null ? ContaGoogle.SignedIn : ContaGoogle.Can(scope);   // one refused leaves the one there was
        }

        // Google gives accounts only to an app it knows: the person's own project, made once on the PC
        private static async Task<bool> AskClientAsync(bool newKind)
        {
            string[] client = null;
            StackPanel p = new StackPanel();
            if (newKind && ContaGoogle.HasClient) p.Children.Add(Line(Lingua.T("O ficheiro que já deste só serve para o YouTube e parte do Drive. Para o resto é preciso um do tipo \"Desktop app\", que passa a servir para tudo.", "The file you gave before is only for YouTube and part of Drive. The rest needs one of the type \"Desktop app\", which then works for everything."), 15, 10));
            p.Children.Add(Line(Lingua.T("Só desta vez, a Google pede o teu próprio cliente. Se já tens o ficheiro .json, abre-o aqui.", "Just this once, Google asks for your own client. If you have the .json file, open it here."), 15, 10));
            Button file = new Button { Content = Lingua.T("abrir o ficheiro da Google (.json)", "open Google's file (.json)"), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44, Margin = new Thickness(0, 0, 0, 14) };
            ContentDialog ask = new ContentDialog
            {
                Title = Lingua.T("Cliente Google", "Google client"),
                Content = new ScrollViewer { Content = p, MaxHeight = 420 },
                PrimaryButtonText = Lingua.T("seguinte", "next"),
                SecondaryButtonText = Lingua.T("cancelar", "cancel"),
                IsPrimaryButtonEnabled = false
            };
            file.Click += async (s, a) =>
            {
                try
                {
                    var pick = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
                    pick.FileTypeFilter.Add(".json");
                    Windows.Storage.StorageFile f = await pick.PickSingleFileAsync();
                    if (f == null) return;
                    client = ContaGoogle.ReadClient(await Windows.Storage.FileIO.ReadTextAsync(f));
                    if (newKind && client != null && client[2].Length == 0) client = null;
                    file.Content = client == null ? Lingua.T("esse não é o do cliente. Escolher outro", "that is not the client's. Choose another") : Lingua.T("lido: toca em seguinte", "read: touch next");
                    ask.IsPrimaryButtonEnabled = client != null;
                }
                catch (Exception ex) { file.Content = Falhas.Say(ex); }
            };
            p.Children.Add(file);
            p.Children.Add(Line(Lingua.T("Para o ter, no PC, em console.cloud.google.com:", "To get it, on a PC, at console.cloud.google.com:"), 13, 6));
            string[] guide =
            {
                Lingua.T("1. APIs e serviços > Biblioteca: ativa \"Gmail API\", \"YouTube Data API v3\", \"Google Drive API\", \"Google Calendar API\", \"Google Tasks API\", \"People API\", \"Photos Library API\" e \"Google Photos Picker API\".", "1. APIs & services > Library: enable \"Gmail API\", \"YouTube Data API v3\", \"Google Drive API\", \"Google Calendar API\", \"Google Tasks API\", \"People API\", \"Photos Library API\" and \"Google Photos Picker API\"."),
                Lingua.T("2. Google Auth Platform > Audience: \"External\", e junta o teu email em \"Test users\". Ou toca em \"Publish app\": assim a entrada não acaba ao fim de 7 dias.", "2. Google Auth Platform > Audience: \"External\", and add your email to \"Test users\". Or touch \"Publish app\": then the sign-in does not end after 7 days."),
                Lingua.T("3. Google Auth Platform > Clients > Create client, do tipo \"Desktop app\". No fim, \"Download JSON\".", "3. Google Auth Platform > Clients > Create client, of the type \"Desktop app\". At the end, \"Download JSON\".")
            };
            foreach (string line in guide) p.Children.Add(Line(line, 13, 6));
            if (await ask.ShowAsync() != ContentDialogResult.Primary || client == null) return false;
            await ContaGoogle.SetClientAsync(client[0], client[1], client[2].Length > 0);
            return true;
        }

        private static async Task<bool> SignInAsync(string scope)
        {
            JsonObject start = await ContaGoogle.StartAsync();
            string code = start.GetNamedString("user_code", string.Empty), url = start.GetNamedString("verification_url", "https://www.google.com/device");
            if (!url.StartsWith("http", StringComparison.Ordinal)) url = "https://" + url;
            StackPanel show = new StackPanel();
            show.Children.Add(Line(Lingua.T("Lê com a câmara de outro telemóvel e aceita lá.", "Scan it with another phone's camera and accept there.")));
            try { show.Children.Add(QrView.Make(url + "?user_code=" + Uri.EscapeDataString(code), 200)); }
            catch (Exception) { }   // the written code below does the same
            TextBlock number = new TextBlock { Text = code, FontSize = 30, FontWeight = Windows.UI.Text.FontWeights.Light, CharacterSpacing = 80, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), IsTextSelectionEnabled = true };
            show.Children.Add(number);
            show.Children.Add(new TextBlock { Text = url.Replace("https://", string.Empty).Replace("www.", string.Empty), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, Foreground = (Brush)Application.Current.Resources["Brand"], Margin = new Thickness(0, 0, 0, 8) });
            StackPanel wait = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
            wait.Children.Add(new ProgressRing { IsActive = true, Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) });
            wait.Children.Add(new TextBlock { Text = Lingua.T("à espera que aceites", "waiting for you to accept"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            show.Children.Add(wait);
            Button here = new Button { Content = Lingua.T("entrar neste telemóvel", "sign in on this phone"), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44 };
            here.Click += async (s, a) =>
            {
                try
                {
                    var copy = new Windows.ApplicationModel.DataTransfer.DataPackage();
                    copy.SetText(code);
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(copy);
                    Uri page = new Uri(url);
                    if (!await Links.OpenAsync(page, false)) await Windows.System.Launcher.LaunchUriAsync(page);
                }
                catch (Exception ex) { here.Content = Falhas.Say(ex); }
            };
            show.Children.Add(here);
            show.Children.Add(Line(Lingua.T("O código fica copiado: cola-o na página, aceita e volta aqui.", "The code is copied: paste it on the page, accept and come back."), 13, 0));

            bool closed = false;
            ContentDialog box = new ContentDialog { Title = Lingua.T("Entrar com a Google", "Sign in with Google"), Content = new ScrollViewer { Content = show, MaxHeight = 470 }, SecondaryButtonText = Lingua.T("cancelar", "cancel") };
            box.Closed += (s, a) => closed = true;
            // the person is looking at the other phone: this one must not go to sleep and lose the wait
            var awake = new Windows.System.Display.DisplayRequest();
            bool held = false;
            try { awake.RequestActive(); held = true; } catch (Exception) { }
            bool ok = false;
            string failed = null;
            try
            {
                var shown = box.ShowAsync();
                ok = await ContaGoogle.WaitAsync(start, () => closed);
                if (!ok) failed = ContaGoogle.LastError ?? Lingua.T("O código expirou. Toca de novo em entrar.", "The code expired. Touch sign in again.");
            }
            catch (Exception ex) { failed = Falhas.Say(ex); }
            finally { if (held) try { awake.RequestRelease(); } catch (Exception) { } }
            bool person = closed;
            if (!closed) box.Hide();
            if (!ok)
            {
                if (!person) await SayAsync(failed);
                return false;
            }
            await Passos.MarkAsync("tubo", "tubo.google", true);
            if (scope != null && !ContaGoogle.Can(scope))
            {
                await SayAsync(Lingua.T("Entraste, mas sem a permissão que esta app precisa. Entra outra vez e deixa tudo marcado na página da Google.", "You are in, but without the permission this app needs. Sign in again and leave everything ticked on Google's page."));
                return false;
            }
            return true;
        }
    }
}
