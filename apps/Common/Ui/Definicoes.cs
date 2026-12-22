using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Rocka.Ui
{
    /// <summary>
    /// What an app tells the shared settings (docs/ecossistema.md 12). Everything is optional: a line whose part is missing is not
    /// shown. Plain delegates, no binding or reflection (.NET Native). The piece never touches stored data itself: every change and
    /// every sign-out is done by the app's own code through these delegates.
    /// </summary>
    public sealed class DefinicoesOpcoes
    {
        /// <summary>The app's own section (its switches and sliders), shown first under its own title.</summary>
        public UIElement Proprio;
        public string ProprioTitulo;

        // notifications
        public Func<bool> AvisosLigados;
        /// <summary>Turns them on or off and registers; returns what to say (the problem, or the new state).</summary>
        public Func<bool, Task<string>> MudarAvisos;
        public string AvisosExplica;
        public Action TestarAviso;
        public Func<Task<string>> VerAgora;

        /// <summary>Shows the theme row (only for apps that read the "theme" key at start and whose colours follow it).</summary>
        public bool MostraTema;

        // account
        /// <summary>Who is signed in ("Ligado como ..."), or null when nobody is; may be slow or fail.</summary>
        public Func<Task<string>> Conta;
        public string SairTexto = "sair da conta";
        public string SairTitulo = "Sair da conta?";
        public string SairAviso = "Para voltar, tens de entrar outra vez.";
        public string SairBotao = "sair";
        /// <summary>Signs out; returns the error, or null. What comes after (going to the login page) is the app's.</summary>
        public Func<Task<string>> Sair;
        public Action DepoisDeSair;

        // diagnostics
        /// <summary>What "ver o registo" shows (the piece keeps the last ~2000 characters on screen).</summary>
        public Func<Task<string>> RegistoVer;
        /// <summary>The whole log, for "copiar o registo".</summary>
        public Func<Task<string>> RegistoCopiar;
        public string NotaPrivacidade = "Não tem o texto das mensagens.";
        /// <summary>The app's own diagnostic actions: the words of the button, and what to do (returns what to say).</summary>
        public List<KeyValuePair<string, Func<Task<string>>>> Acoes = new List<KeyValuePair<string, Func<Task<string>>>>();

        /// <summary>"Nome 1.2.3 · cliente não oficial, sem ligação a ..."</summary>
        public string Sobre;
    }

    /// <summary>
    /// The settings every app shares, the same sections in the same order (docs/ecossistema.md 12): the app's own, notifications,
    /// look, account, first steps, diagnostics, about. Placed inside each app's own settings page, which keeps its header and its
    /// navigation. Built in code, like the steps view.
    /// </summary>
    public sealed class Definicoes : StackPanel
    {
        /// <summary>The key every app keeps its theme under: 0 the phone's, 1 light, 2 dark (the Zap's, kept as it was).</summary>
        public const string ThemeKey = "theme";

        private static bool _dialogOpen;
        private readonly DefinicoesOpcoes _o;
        private TextBlock _say;

        public Definicoes(DefinicoesOpcoes options)
        {
            _o = options ?? new DefinicoesOpcoes();
            Margin = new Thickness(12, 0, 12, 24);
            Build();
        }

        // ---- resources, read safely: a missing key must not close the app in Release ----

        private static object Res(string key)
        {
            object v;
            return Application.Current.Resources.TryGetValue(key, out v) ? v : null;
        }

        private static Brush BrushOr(string key, Windows.UI.Color fallback) { return Res(key) as Brush ?? new SolidColorBrush(fallback); }
        private static Brush Accent { get { return BrushOr("Brand", Windows.UI.Color.FromArgb(255, 0x1E, 0x9B, 0xF0)); } }
        private static Brush Muted { get { return BrushOr("RkMuted", Windows.UI.Color.FromArgb(255, 0x8E, 0x8E, 0x96)); } }

        private static TextBlock Text(string s, double size, Brush color = null)
        {
            TextBlock t = new TextBlock { Text = s ?? string.Empty, FontFamily = new FontFamily("Segoe UI"), FontSize = size, TextWrapping = TextWrapping.Wrap };
            if (color != null) t.Foreground = color;
            return t;
        }

        private void Head(string title)
        {
            TextBlock h = Text(title.ToUpperInvariant(), 14, Accent);
            h.FontWeight = FontWeights.SemiBold;
            h.CharacterSpacing = 40;
            h.Margin = new Thickness(0, Children.Count == 0 ? 8 : 26, 0, 6);
            Children.Add(h);
        }

        private Button Line(string words, Func<Task> act, Brush color = null)
        {
            Button b = new Button
            {
                Content = words, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Windows.UI.Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(0, 10, 0, 10),
                FontFamily = new FontFamily("Segoe UI"), FontSize = 16, MinHeight = 44
            };
            if (color != null) b.Foreground = color;
            b.Click += async (s, e) => { try { await act(); } catch (Exception ex) { Say("Não deu: " + Rocka.Falhas.Say(ex)); } };
            Children.Add(b);
            return b;
        }

        private void Note(string words)
        {
            if (string.IsNullOrEmpty(words)) return;
            TextBlock t = Text(words, 14, Muted);
            t.Margin = new Thickness(0, 2, 0, 4);
            Children.Add(t);
        }

        /// <summary>What the last action said, under the section it came from.</summary>
        public void Say(string words)
        {
            if (_say == null) return;
            _say.Text = words ?? string.Empty;
        }

        private void Build()
        {
            // 1. the app's own
            if (_o.Proprio != null)
            {
                Head(_o.ProprioTitulo ?? "esta app");
                Children.Add(_o.Proprio);
            }

            // 2. notifications
            if (_o.AvisosLigados != null && _o.MudarAvisos != null)
            {
                Head("avisos");
                ToggleSwitch sw = new ToggleSwitch { Header = "Avisos com a app fechada", OnContent = "ligados", OffContent = "desligados", IsOn = _o.AvisosLigados() };
                TextBlock state = Text(string.Empty, 14, Accent);
                sw.Toggled += async (s, e) =>
                {
                    state.Text = "a mudar...";
                    try { state.Text = await _o.MudarAvisos(sw.IsOn) ?? string.Empty; }
                    catch (Exception ex) { state.Text = "Não mudou: " + Rocka.Falhas.Say(ex); }
                };
                Children.Add(sw);
                Note(_o.AvisosExplica);
                Children.Add(state);
                if (_o.TestarAviso != null)
                    Line("testar um aviso", () => { _o.TestarAviso(); state.Text = "Aviso de teste enviado. Se não apareceu, os avisos desta app estão desligados nas definições do Windows."; return Task.FromResult(0); });
                if (_o.VerAgora != null)
                    Line("procurar agora", async () => { state.Text = "a pedir..."; state.Text = await _o.VerAgora(); });
                Line("avisos nas definições do Windows", async () => { await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:notifications")); });
            }

            // 3. look: in an app on the 1709 look, the choice every app shares (Aparencia); in the others, the old per-app theme
            if (Aparencia.Ativa) BuildLook();
            else if (_o.MostraTema)
            {
                Head("aspeto");
                ComboBox theme = new ComboBox { Header = "Tema", HorizontalAlignment = HorizontalAlignment.Stretch };
                theme.Items.Add("o do telemóvel"); theme.Items.Add("claro"); theme.Items.Add("escuro");
                int now = 0;
                try { object v = Windows.Storage.ApplicationData.Current.LocalSettings.Values[ThemeKey]; if (v is int) now = (int)v; } catch (Exception) { }
                theme.SelectedIndex = Math.Max(0, Math.Min(2, now));
                TextBlock note = Text(string.Empty, 14, Muted);
                theme.SelectionChanged += (s, e) =>
                {
                    // the one setting the piece writes itself: a plain number under the same key the app reads at start
                    try { Windows.Storage.ApplicationData.Current.LocalSettings.Values[ThemeKey] = theme.SelectedIndex; } catch (Exception) { }
                    note.Text = "O tema muda da próxima vez que abrires a app.";
                };
                Children.Add(theme);
                Children.Add(note);
                Note("A língua segue a do telemóvel.");
            }

            // 4. account
            if (_o.Conta != null || _o.Sair != null)
            {
                Head("conta");
                TextBlock who = Text("a ver...", 16);
                who.Margin = new Thickness(0, 0, 0, 4);
                Children.Add(who);
                if (_o.Conta != null)
                {
                    Task fill = FillAsync(who);
                }
                else who.Text = string.Empty;
                TextBlock accountSay = Text(string.Empty, 14, Muted);
                if (_o.Sair != null)
                {
                    Line(_o.SairTexto, async () =>
                    {
                        if (!await ConfirmAsync(_o.SairTitulo, _o.SairAviso, _o.SairBotao)) return;
                        accountSay.Text = "a sair...";
                        string error = await _o.Sair();
                        if (error != null) { accountSay.Text = error; return; }
                        accountSay.Text = string.Empty;
                        if (_o.DepoisDeSair != null) _o.DepoisDeSair();
                    }, BrushOr("RkDanger", Windows.UI.Color.FromArgb(255, 0xE0, 0x52, 0x4E)));
                }
                Children.Add(accountSay);
            }

            // 5. first steps: the sheet every app's header already opens
            Head("primeiros passos");
            Line("o que falta ligar no ecossistema", () => { PassosView.ShowSheet(); return Task.FromResult(0); });

            // 6. diagnostics
            bool anyDiag = _o.RegistoVer != null || _o.RegistoCopiar != null || _o.Acoes.Count > 0 || Aparencia.Ativa;
            if (anyDiag)
            {
                Head("diagnóstico");
                // what the screen really is on this phone: resolution, scale, text size, and the sizes the system itself uses
                if (Aparencia.Ativa)
                {
                    TextBlock m = Text(Aparencia.Medidas(), 13, Muted);
                    m.IsTextSelectionEnabled = true;
                    m.Margin = new Thickness(0, 0, 0, 6);
                    Children.Add(m);
                }
                foreach (KeyValuePair<string, Func<Task<string>>> a in _o.Acoes)
                {
                    Func<Task<string>> act = a.Value;
                    Line(a.Key, async () => { Say("a fazer..."); Say(await act()); });
                }
                if (_o.RegistoVer != null)
                    Line("ver o registo", async () =>
                    {
                        string log = await _o.RegistoVer() ?? string.Empty;
                        Say(log.Length > 2000 ? "…" + log.Substring(log.Length - 2000) : log);
                    });
                if (_o.RegistoCopiar != null)
                    Line("copiar o registo", async () =>
                    {
                        Say("a juntar o registo...");
                        DataPackage package = new DataPackage();
                        package.SetText(await _o.RegistoCopiar() ?? string.Empty);
                        Clipboard.SetContent(package);
                        Say("Registo copiado. " + _o.NotaPrivacidade);
                    });
                _say = Text(string.Empty, 14, Muted);
                _say.IsTextSelectionEnabled = true;
                _say.Margin = new Thickness(0, 6, 0, 0);
                Children.Add(_say);
            }

            // 7. about
            if (!string.IsNullOrEmpty(_o.Sobre))
            {
                Head("sobre");
                Note(_o.Sobre);
            }

            // 8. whose work the app stands on
            Head(Rocka.Obrigado.Titulo);
            Children.Add(Rocka.Obrigado.Painel());
        }

        /// <summary>Theme, what is behind, and the veil: one choice for all the apps, shown at once in this one.</summary>
        private void BuildLook()
        {
            Head(Rocka.Lingua.T("aspeto", "look"));
            Children.Add(Aspeto());
        }

        /// <summary>
        /// The look controls on their own (docs/design-w10m-plano.md 3), for the settings above and for the sheet an app without a settings
        /// page opens from its "…" menu (<see cref="MostrarAspeto"/>). Every touch is kept and shown at once.
        /// </summary>
        public static StackPanel Aspeto()
        {
            StackPanel p = new StackPanel();
            TextBlock note = Text(string.Empty, 13, Muted);
            int tema = Aparencia.Tema, fundo = Aparencia.Fundo, veu = Aparencia.Veu;
            Action apply = () => Aparencia.Mudar(tema, fundo, veu);

            p.Children.Add(Label(Rocka.Lingua.T("Tema", "Theme")));
            Group(p, new[] { Rocka.Lingua.T("o do telemóvel", "the phone's"), Rocka.Lingua.T("escuro", "dark"), Rocka.Lingua.T("claro", "light") },
                tema, i => { tema = i; apply(); });

            p.Children.Add(Label(Rocka.Lingua.T("Fundo", "Background")));
            RadioButton[] backs = Group(p, new[] { Rocka.Lingua.T("sem imagem", "no picture"),
                Aparencia.ImagemDaApp != null ? Rocka.Lingua.T("imagem da app", "the app's picture") : Rocka.Lingua.T("imagem da app (esta não tem)", "the app's picture (none here)"),
                Rocka.Lingua.T("uma foto minha", "a photo of mine") },
                fundo, i =>
                {
                    fundo = i;
                    if (i == Aparencia.FundoMinha && !Aparencia.TemImagemMinha) { note.Text = Rocka.Lingua.T("Escolhe a foto em baixo.", "Pick the photo below."); return; }
                    note.Text = string.Empty;
                    apply();
                });
            Button pick = new Button { Content = Rocka.Lingua.T("escolher foto", "choose photo"), Margin = new Thickness(0, 4, 0, 4) };
            object style = Res("RkButton");
            if (style is Style) pick.Style = (Style)style;
            pick.Click += async (s, e) =>
            {
                string said = await Aparencia.EscolherFotoAsync();
                if (said != null) { note.Text = said; return; }
                fundo = Aparencia.FundoMinha;
                backs[Aparencia.FundoMinha].IsChecked = true;
                note.Text = Rocka.Lingua.T("Foto posta.", "Photo set.");
            };
            p.Children.Add(pick);

            p.Children.Add(Label(Rocka.Lingua.T("Véu sobre a imagem", "Veil over the picture")));
            Group(p, new[] { Rocka.Lingua.T("leve", "light"), Rocka.Lingua.T("médio", "medium"), Rocka.Lingua.T("forte", "strong") },
                veu, i => { veu = i; apply(); });

            p.Children.Add(note);
            TextBlock about = Text(Rocka.Lingua.T("Vale para todas as apps. Uma parte muda ao voltar a abrir cada app. A língua segue a do telemóvel.",
                "It applies to every app. Some parts change when each app is opened again. The language follows the phone's."), 13, Muted);
            about.Margin = new Thickness(0, 2, 0, 4);
            p.Children.Add(about);
            return p;
        }

        /// <summary>The look as a sheet from the bottom, for apps without a settings page; closes with a touch outside it.</summary>
        public static void MostrarAspeto()
        {
            try
            {
                Windows.Foundation.Rect bounds = Window.Current.Bounds;
                bool dark = Aparencia.Escuro;
                StackPanel body = new StackPanel { Padding = new Thickness(12, 8, 12, 16) };
                TextBlock title = Text(Rocka.Lingua.T("aspeto", "look"), 24);
                title.FontWeight = FontWeights.SemiLight;
                body.Children.Add(title);
                body.Children.Add(Aspeto());
                TextBlock thanks = Text(Rocka.Obrigado.Titulo, 24);
                thanks.FontWeight = FontWeights.SemiLight;
                thanks.Margin = new Thickness(0, 20, 0, 8);
                body.Children.Add(thanks);
                body.Children.Add(Rocka.Obrigado.Painel());
                ScrollViewer scroll = new ScrollViewer { Content = body, MaxHeight = bounds.Height * 0.85, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                // a Popup is outside the page: it gets the theme by hand, and an opaque card (the page brushes may be see-through)
                Border card = new Border
                {
                    Background = new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(255, 0x1F, 0x1F, 0x1F) : Windows.UI.Color.FromArgb(255, 0xF2, 0xF2, 0xF2)),
                    Child = scroll, Width = bounds.Width, VerticalAlignment = VerticalAlignment.Bottom, RequestedTheme = Aparencia.TemaDoElemento
                };
                Grid shade = new Grid { Width = bounds.Width, Height = bounds.Height, Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x99, 0, 0, 0)) };
                shade.Children.Add(card);
                Windows.UI.Xaml.Controls.Primitives.Popup popup = new Windows.UI.Xaml.Controls.Primitives.Popup { Child = shade, IsLightDismissEnabled = true };
                shade.Tapped += (s, e) => { if (e.OriginalSource == shade) popup.IsOpen = false; };
                // a theme chosen in the sheet shows in the sheet too
                Action repaint = () =>
                {
                    bool d = Aparencia.Escuro;
                    card.RequestedTheme = Aparencia.TemaDoElemento;
                    card.Background = new SolidColorBrush(d ? Windows.UI.Color.FromArgb(255, 0x1F, 0x1F, 0x1F) : Windows.UI.Color.FromArgb(255, 0xF2, 0xF2, 0xF2));
                };
                Aparencia.Mudou += repaint;
                popup.Closed += (s, e) => Aparencia.Mudou -= repaint;
                popup.IsOpen = true;
            }
            catch (Exception) { }
        }

        private static TextBlock Label(string words)
        {
            TextBlock t = Text(words, 15);
            t.Margin = new Thickness(0, 10, 0, 0);
            return t;
        }

        private static RadioButton[] Group(Panel host, string[] options, int selected, Action<int> chosen)
        {
            string group = "aspeto_" + Guid.NewGuid().ToString("N");
            RadioButton[] all = new RadioButton[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                int n = i;
                RadioButton r = new RadioButton { Content = options[i], GroupName = group, IsChecked = i == selected, MinHeight = 44, FontSize = 15 };
                r.Checked += (s, e) => chosen(n);
                host.Children.Add(r);
                all[i] = r;
            }
            return all;
        }

        private async Task FillAsync(TextBlock who)
        {
            try { who.Text = await _o.Conta() ?? "Sem conta ligada."; }
            catch (Exception ex) { who.Text = "Não consegui ver a conta: " + Rocka.Falhas.Say(ex); }
        }

        /// <summary>A yes/no question; never two at once (Windows 10 Mobile throws on a second open dialog).</summary>
        public static async Task<bool> ConfirmAsync(string title, string text, string yes)
        {
            if (_dialogOpen) return false;
            _dialogOpen = true;
            try
            {
                ContentDialog d = new ContentDialog { Title = title, Content = text, PrimaryButtonText = yes, SecondaryButtonText = "cancelar" };
                return await d.ShowAsync() == ContentDialogResult.Primary;
            }
            catch (Exception) { return false; }
            finally { _dialogOpen = false; }
        }
    }
}
