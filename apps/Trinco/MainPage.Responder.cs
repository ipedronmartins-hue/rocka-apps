using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.System.Display;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Conversa = Rocka.Conversa;
using Ida = Rocka.Ida;

namespace Trinco
{
    // an answer from the lock (docs/pesquisa-resposta-video.md): only "enviar" sends, once, and what became of it is always told as it is
    public sealed partial class MainPage
    {
        private Conversa _to; private int _talk; private bool _sending, _hearing; private DateTime _typed;
        private string _draft, _draftOf;   // in memory only: a screen that goes off halfway does not take the words away
        private string _tell;              // what became of an answer when its panel was already gone

        private bool Answering { get { return ReplyPanel.Visibility == Visibility.Visible && (_sending || _hearing || Box.Text.Length > 0 && (DateTime.UtcNow - _typed).TotalSeconds < 60); } }

        /// <summary>The button beside a notice; null where there is nobody to answer, or the person did not allow it.</summary>
        private Button ReplyButton(Aviso a, bool list)
        {
            if (!CanReply(a)) return null;
            Button b = new Button { Style = (Style)Resources["Tecla"], Content = "\uE97A", Width = 48, FontSize = 18, Margin = new Thickness(6, 0, 0, 0), Background = Tint("Cartao") };
            Named(b, T("responder no ", "answer in ") + a.Nome);
            Touch(b, list, a, null); return b;
        }
        private static bool CanReply(Aviso a) { return a != null && a.Conversas.Count > 0 && Fontes.Opcao("responder") && Fontes.Opcao("texto"); }
        /// <summary>The short answers on the first card. A touch only writes it in the box: what sends is still "enviar", so a pocket answers nobody.</summary>
        private FrameworkElement Pills(Aviso a, bool list)
        {
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0, 0, 10) };
            foreach (string s in new[] { T("Até já!", "See you!"), T("Obrigado", "Thanks"), null })
            { Button b = new Button { Style = (Style)Resources["Frase"], Content = s ?? T("escrever", "write"), MinHeight = 40, FontWeight = Windows.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0) }; Named(b, T("responder no ", "answer in ") + a.Nome + ": " + b.Content); Touch(b, list, a, s); p.Children.Add(b); }
            return p;
        }
        private void Touch(Button b, bool list, Aviso a, string words)
        {
            // a slide that begins here is the face's too, and is not a touch
            bool moved = false; b.ManipulationMode = list ? ManipulationModes.System : ManipulationModes.TranslateX | ManipulationModes.TranslateY;
            b.AddHandler(PointerPressedEvent, new PointerEventHandler((s, e) => moved = false), true); b.ManipulationDelta += (s, e) => { if (Math.Abs(e.Cumulative.Translation.Y) > 8 || Math.Abs(e.Cumulative.Translation.X) > 8) moved = true; };
            Conversa[] who = a.Conversas.ToArray();   // as it was when it was drawn: the list may change under the panel, who is answered does not
            b.Click += (s, e) => { if (moved) return; ShowReply(who); if (words != null && !_sending && Box.Text.Length == 0) Fill(words); };   // what was left half written is worth more
        }

        private void ShowReply(Conversa[] who)
        {
            if (_sending) return;
            Whom.Children.Clear();
            if (who.Length > 1) foreach (Conversa c in who) { Conversa one = c; Button b = new Button { Style = (Style)Resources["Frase"], Content = c.Nome, Tag = c, Margin = new Thickness(0, 0, 8, 8), MaxWidth = 160 }; b.Click += (s, e) => { if (!_sending) Pick(one); }; Whom.Children.Add(b); }
            Whom.Visibility = who.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (Phrases.Children.Count == 0) foreach (string p in new[] { T("Já te ligo.", "I will call you back."), T("Estou a caminho.", "On my way."), T("Agora não posso.", "I can't right now."), T("Sim.", "Yes.") })
            { string one = p; Button b = new Button { Style = (Style)Resources["Frase"], Content = p, Margin = new Thickness(0, 0, 8, 8) }; b.Click += (s, e) => { if (_sending) return; Quiet(); Fill(one); }; Phrases.Children.Add(b); }
            Phrases.ItemWidth = Quick.ItemWidth; Whom.ItemWidth = Quick.ItemWidth;
            CloseAll(); Enter(ReplyPanel); Pick(who[0]);
        }

        private void Pick(Conversa c)
        {
            _talk++; Hear(false); if (_to != null && _to.Id != c.Id) Hold(); _to = c; ReplyTo.Text = c.Nome; ReplySays.Text = c.Diz; ReplyNote.Text = T("vai pelo ", "goes through ") + c.Pela; Fill(_draftOf == c.Id ? _draft : string.Empty);
            foreach (Button b in Whom.Children.OfType<Button>()) { b.Background = b.Tag == c ? Accent : Tint("Chave"); b.Foreground = Tint(b.Tag == c ? "NaCor" : "Tinta"); }
        }
        private void Hold() { if (_to != null) { _draft = Box.Text; _draftOf = _to.Id; } }

        private void CloseReply()
        {
            if (ReplyPanel.Visibility == Visibility.Collapsed) return;
            _talk++; Hear(false); if (!_sending) Hold(); ReplyPanel.Visibility = Visibility.Collapsed; _to = null; Box.Text = string.Empty; ReplySays.Text = ReplyTo.Text = string.Empty; Whom.Children.Clear();
        }
        private void ReplyClose_Click(object sender, RoutedEventArgs e) { CloseReply(); }
        // the box does not always say that its words changed when it is not on screen yet
        private void Fill(string s) { Box.Text = s ?? string.Empty; Box_TextChanged(null, null); }
        private void Box_TextChanged(object sender, TextChangedEventArgs e) { _typed = DateTime.UtcNow; App.Touched(); Send.IsEnabled = !_sending && Box.Text.Trim().Length > 0; }

        // the microphone only writes in the box: what was understood is read before it goes
        private void Hear(bool on) { if (!on && _hearing) Fala2.Parar(); }
        // stopped by another choice: what it still understands (or that it heard nothing) is not for this box any more
        private void Quiet() { if (!_hearing) return; _talk++; Hear(false); ReplyNote.Text = _to == null ? string.Empty : T("vai pelo ", "goes through ") + _to.Pela; }
        private async void ReplyMic_Click(object sender, RoutedEventArgs e)
        {
            if (_sending) return; if (_hearing) { Hear(false); return; }
            int talk = _talk; _hearing = true; ReplyNote.Text = T("a ouvir…", "listening…");
            try
            {
                string said = await Fala2.OuvirAsync(); if (talk != _talk) return;
                if (said.Length > 0) Fill((Box.Text.Trim() + " " + said).Trim());
                ReplyNote.Text = said.Length > 0 ? T("Lê antes de enviar.", "Read it before sending.") : T("Não ouvi nada.", "I heard nothing.");
            }
            catch (Exception x) { App.Note("ditar: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); if (talk == _talk) ReplyNote.Text = Fala2.Porque(x); }
            finally { _hearing = false; }
        }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            string text = Box.Text.Trim(); Conversa to = _to; if (_sending || to == null || text.Length == 0) return;
            Quiet(); int talk = _talk; _sending = true; _draft = _draftOf = null; Send.IsEnabled = Box.IsEnabled = false; ReplyNote.Text = T("a enviar…", "sending…");
            // the screen stays on while it goes: a phone that sleeps may cut it halfway. If it is cut, that is told when the lock is seen again
            DisplayRequest lit = null; try { lit = new DisplayRequest(); lit.RequestActive(); } catch (Exception) { lit = null; }
            Fontes.PorSaber = to.Pela; Ida how = Ida.NaoSei;
            try { how = await Fontes.ResponderAsync(to, text); } catch (Exception x) { App.Note("responder: " + x.GetType().Name); }
            Fontes.PorSaber = null; _sending = false; Box.IsEnabled = true; if (lit != null) try { lit.RequestRelease(); } catch (Exception) { }
            string say = Rocka.Resposta.Dizer(how, to); bool again = Rocka.Resposta.Outra(how);   // surely not sent: the words stay
            if (talk != _talk) { if (again) { _draft = text; _draftOf = to.Id; } Tell(say); }
            else { Fill(again ? Box.Text : string.Empty); ReplyNote.Text = say; }
            if (how != Ida.Enviada) return;
            var go = LookAsync(); await Task.Delay(1200); if (talk == _talk && Box.Text.Length == 0) CloseReply();
        }

        /// <summary>One line at the foot of the face, for eight seconds in sight.</summary>
        private async void Tell(string s)
        {
            _tell = s; if (!Window.Current.Visible) return;   // Begin says it when the screen lights
            Hint.Text = s; await Task.Delay(8000); if (_tell == s && Window.Current.Visible) { _tell = null; Hint.Text = T("deslizar para abrir", "slide up to open"); }
        }

        // the lock was seen again: what became of an answer meanwhile, or that nobody knows
        private void TellAgain()
        {
            if (_sending) return;
            string by = Fontes.PorSaber; if (by != null) { Fontes.PorSaber = null; _tell = T("Não sei se a última resposta foi. Vê no ", "I do not know if the last answer went. Look in ") + by + T(" antes de repetir.", " before sending it again."); }
            if (_tell != null) Tell(_tell);
        }
    }
}
