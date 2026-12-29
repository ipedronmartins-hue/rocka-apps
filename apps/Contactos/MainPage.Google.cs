using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Contactos
{
    /// <summary>The Google side of the page: bringing the contacts of the account, keeping them as they are there, and taking them out.</summary>
    public sealed partial class MainPage
    {
        private void GoogleTexts()
        {
            GTitle.Text = T("Contactos da Google", "Google contacts");
            GRemove.Content = T("tirar os da Google", "remove Google's");
            AccountButton.Label = T("conta Google", "Google account");
        }

        private async Task GoogleShowAsync()
        {
            int n = 0;
            bool on = GoogleContas.Dono.Length > 0;
            if (on) try { n = await GoogleContas.QuantosAsync(); } catch (Exception) { }
#if DEBUG
            if (Rocka.Ui.Retratos.On) { on = _demoOn; n = 214; }
#endif
            GText.Text = !on ? T("Traz os contactos da tua conta para as Pessoas. A app só os lê: na Google nada muda.", "Brings your account's contacts into People. The app only reads them: nothing changes at Google.")
                : string.Format(T("{0} contactos da Google nas Pessoas. Atualizam quando abres esta app, no máximo uma vez por dia. Para mudar um, muda-o na Google.", "{0} Google contacts in People. They update when you open this app, at most once a day. To change one, change it at Google."), n);
            GButton.Content = on ? T("atualizar agora", "update now") : T("trazer da Google", "bring from Google");
            GRemove.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void Account_Click(object sender, RoutedEventArgs e) { if (_busy) return; await Rocka.EntrarGoogle.AbrirAsync(null); await GoogleShowAsync(); }

        private async void Google_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            // Metro in front can close this app: what was asked is kept, and goes on when the answer comes
            ApplicationData.Current.LocalSettings.Values["google-pedido"] = "contactos";
            await GoOnAsync();
        }

        /// <summary>Goes on with what the person asked before going to Google's page. Called too when the app was closed meanwhile.</summary>
        public async Task GoOnAsync()
        {
            var kept = ApplicationData.Current.LocalSettings.Values;
            if (kept["google-pedido"] == null || _busy) return;
            try
            {
#if DEBUG
                if (Rocka.Ui.Retratos.On) { kept.Remove("google-pedido"); await PretendAsync(); return; }
#endif
                await Rocka.ContaGoogle.ReadAsync();
                if (!Rocka.ContaGoogle.Can(Rocka.ContaGoogle.Contacts) && !await Rocka.EntrarGoogle.AbrirAsync(Rocka.ContaGoogle.Contacts)) { kept.Remove("google-pedido"); return; }   // given up: it does not come back by itself another day
                if (kept["google-pedido"] == null) return;   // the answer already went on with it
                kept.Remove("google-pedido");
                await BringAsync(true);
            }
            catch (Exception ex) { GStatus.Text = Rocka.Falhas.Say(ex); }
        }

        // once a day, when the app opens, with no question: what needs one waits for the button
        private async Task DailyAsync()
        {
#if DEBUG
            if (Rocka.Ui.Retratos.On) return;
#endif
            if (_busy || GoogleContas.Dono.Length == 0 || DateTimeOffset.UtcNow - GoogleContas.Ultima < TimeSpan.FromHours(20)) return;
            await BringAsync(false);
        }

        // asked: with questions and the page of the work; not asked: quietly, under the button
        private async Task BringAsync(bool asked)
        {
            if (_busy) return;
            _busy = true;
            string title = null, text = null, status = string.Empty;
            _stop = new CancellationTokenSource();
            _copying = new TaskCompletionSource<bool>();
            CancellationToken stop = _stop.Token;
            var awake = new Windows.System.Display.DisplayRequest();
            bool held = false, swap = false;
            try
            {
                if (asked) { try { awake.RequestActive(); held = true; } catch (Exception) { } }
                await Rocka.ContaGoogle.ReadAsync();
                string person = Rocka.ContaGoogle.Person, was = GoogleContas.Dono;
                if (person.Length == 0 || !Rocka.ContaGoogle.Can(Rocka.ContaGoogle.Contacts)) { status = T("Sem a conta Google não há o que atualizar. O que já veio fica.", "Without the Google account there is nothing to update. What already came stays."); return; }
                if (was.Length > 0 && was != person)
                {
                    if (!asked) { status = T("A conta Google agora é outra. Toca em atualizar para escolher.", "The Google account is another one now. Touch update to choose."); return; }
                    if (!await AskAsync(T("A conta Google agora é outra. Tirar das Pessoas os contactos da anterior e trazer os desta?", "The Google account is another one now. Remove the contacts of the one before from People and bring this one's?"), T("trocar", "swap"))) return;
                    swap = true;   // the old ones leave only when the new ones are here and chosen
                    was = string.Empty;
                }
                if (asked) Work(T("A ler os contactos da Google", "Reading Google's contacts"), true); else GStatus.Text = T("a atualizar da Google…", "updating from Google…");
                List<Vindo> google = await GoogleContas.LerAsync(new Progress<int>(n => { if (asked) WorkCount.Text = n.ToString(); }), stop);
                Dictionary<string, string> here = await GoogleContas.AquiAsync();
                List<Cartao> others = was.Length == 0 || !GoogleContas.Todos ? await Pessoas.OutrosAsync(GoogleContas.ListName) : new List<Cartao>();
                List<Cartao> cards = google.Select(v => v.Cartao).ToList();
                HashSet<Cartao> elsewhere = await Task.Run(() => Plano.NoutroLado(cards, others));
                bool all = GoogleContas.Todos, photos = GoogleContas.Fotos;
                if (was.Length == 0)
                {
                    if (google.Count == 0) { title = T("Sem contactos", "No contacts"); text = T("Esta conta Google não tem contactos guardados.", "This Google account has no contacts saved."); return; }
                    int? how = await ChooseAsync(google, elsewhere.Count);
                    if (how == null) return;
                    all = (how.Value & 1) != 0; photos = (how.Value & 2) != 0;
                    if (swap) { stop.ThrowIfCancellationRequested(); await GoogleContas.TirarAsync(); here = await GoogleContas.AquiAsync(); }
                    GoogleContas.Escolher(person, all, photos);
                }
                GooglePessoas.Mudancas m = await GoogleContas.VerAsync(google, here, all ? null : elsewhere, photos);
                if (m.Estranho(here.Count))
                {
                    if (!asked) { status = string.Format(T("Na Google faltam {0} contactos que estão aqui. Não mudei nada: toca em atualizar para veres.", "{0} contacts that are here are missing at Google. Nothing was changed: touch update to see."), m.Saem.Count); return; }
                    if (!await AskAsync(string.Format(T("Na Google faltam {0} dos {1} contactos que estão aqui. Se os apagaste lá, tiro-os também das Pessoas.", "{0} of the {1} contacts that are here are missing at Google. If you deleted them there, they leave People too."), m.Saem.Count, here.Count), T("tirar também", "remove too"))) m.Saem.Clear();
                }
                int doing = m.Novos.Count + m.Mudados.Count;
                if (asked) { Work(T("A pôr nas Pessoas", "Putting in People"), true); WorkBar.IsIndeterminate = doing == 0; WorkBar.Maximum = Math.Max(1, doing); }
                GoogleContas.Feito done = await GoogleContas.AplicarAsync(m, here, photos, new Progress<int>(n => { if (asked) { WorkBar.Value = n; WorkCount.Text = n + " / " + doing; } }), stop);
                List<string> lines = new List<string>();
                if (done.Novos > 0) lines.Add(Of(done.Novos, T("contacto novo", "new contact"), T("contactos novos", "new contacts")) + ".");
                if (done.Mudados > 0) lines.Add(Of(done.Mudados, T("atualizado", "updated"), T("atualizados", "updated")) + ".");
                if (done.Tirados > 0) lines.Add(Of(done.Tirados, T("tirado, porque saiu da Google", "removed, as it left Google"), T("tirados, porque saíram da Google", "removed, as they left Google")) + ".");
                if (m.Fora > 0) lines.Add(Of(m.Fora, T("ficou de fora, já o tinhas noutra lista", "left out, you had it in another list"), T("ficaram de fora, já os tinhas noutra lista", "left out, you had them in another list")) + ".");
                if (done.SemFoto > 0) lines.Add(Of(done.SemFoto, T("sem fotografia, não veio ou o telemóvel recusou-a", "without photo, it did not come or the phone refused it"), T("sem fotografia, não vieram ou o telemóvel recusou-as", "without photo, they did not come or the phone refused them")) + ".");
                if (done.Falhados > 0) lines.Add(Of(done.Falhados, T("não ficou bem. Tento outra vez na próxima atualização", "did not go well. It is tried again at the next update"), T("não ficaram bem. Tento outra vez na próxima atualização", "did not go well. They are tried again at the next update")) + ".");
                if (done.Parado) lines.Add(T("Parado a meio. O que já entrou fica, e continua na próxima.", "Stopped halfway. What came in stays, and it goes on next time."));
                if (lines.Count == 0) lines.Add(T("Já estava tudo igual.", "All was the same already."));
                if (asked) { title = done.Parado ? T("Parado a meio", "Stopped halfway") : T("Está feito", "Done"); text = string.Join("\n\n", lines); }
                else status = T("atualizado às ", "updated at ") + DateTime.Now.ToString("HH:mm");
            }
            catch (OperationCanceledException) { status = T("Parado. Não mudei nada.", "Stopped. Nothing was changed."); }
            catch (Exception ex) { if (asked) { title = T("Não consegui", "It did not work"); text = Rocka.Falhas.Say(ex); } else status = T("A Google não respondeu: ", "Google did not answer: ") + Rocka.Falhas.Say(ex); }
            finally
            {
                if (held) try { awake.RequestRelease(); } catch (Exception) { }
                _stop.Dispose(); _stop = null; _busy = false; _copying.TrySetResult(true);
                GStatus.Text = status;
                if (title != null) Done(title, text, true); else if (asked) Home(); else await GoogleShowAsync();
            }
        }

        // null: given up. 1: everybody, 2: with the pictures
        private async Task<int?> ChooseAsync(List<Vindo> google, int twice)
        {
            StackPanel p = new StackPanel();
            p.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, FontSize = 15,
                Text = string.Format(T("A tua conta tem {0} contactos.", "Your account has {0} contacts."), google.Count) + (twice == 0 ? string.Empty : "\n\n" + string.Format(T("{0} já estão neste telemóvel, com o mesmo nome e número. Se os trouxeres também, podem aparecer a dobrar.", "{0} are already on this phone, with the same name and number. If you bring them too, they may show twice."), twice))
            });
            CheckBox photos = new CheckBox { Content = Wrap(T("trazer as fotografias (demora mais)", "bring the photos (takes longer)")), IsChecked = true, MinHeight = 44, Margin = new Thickness(0, 8, 0, 0) };
            CheckBox all = new CheckBox { Content = Wrap(T("trazer também os que já cá estão", "also bring those already here")), MinHeight = 44, Visibility = twice > 0 ? Visibility.Visible : Visibility.Collapsed };
            if (google.Any(v => v.Foto.Length > 0)) p.Children.Add(photos); else photos.IsChecked = false;
            p.Children.Add(all);
            ContentDialog d = new ContentDialog { Title = T("Contactos da Google", "Google contacts"), Content = new ScrollViewer { Content = p, MaxHeight = 380 }, PrimaryButtonText = T("trazer", "bring"), SecondaryButtonText = T("cancelar", "cancel") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return null;
            return (all.IsChecked == true ? 1 : 0) | (photos.IsChecked == true ? 2 : 0);
        }

        private async void GRemove_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || !await AskAsync(T("Tirar das Pessoas os contactos da Google? Na Google fica tudo, e podes voltar a trazê-los.", "Remove Google's contacts from People? Everything stays at Google, and you can bring them again."), T("tirar", "remove")) || _busy) return;
            _busy = true;
            string wrong = null;
            try { Work(T("A tirar das Pessoas", "Removing from People"), false); await GoogleContas.TirarAsync(); GStatus.Text = string.Empty; }
            catch (Exception ex) { wrong = Rocka.Falhas.Say(ex); }
            finally { _busy = false; }
            Home();
            if (wrong != null) await TellAsync(wrong);
        }

#if DEBUG
        private bool _demoOn;
        // the pictures made on the PC: the question with invented numbers, and nothing is read nor written
        private async Task PretendAsync()
        {
            List<Vindo> some = Enumerable.Range(0, 214).Select(i => new Vindo { Cartao = new Cartao { Nome = "Ana" }, Foto = "https://example.com/a=s100" }).ToList();
            _demoOn = true;
            await ChooseAsync(some, 12);
            await GoogleShowAsync();
        }
#endif
    }
}
