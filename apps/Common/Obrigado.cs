using System;
using System.Collections.Generic;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Rocka
{
    /// <summary>
    /// The thanks of every app: whose work it stands on, what for, and under which licence. One table for all of them, by package name.
    /// The settings pieces show it at their end (<see cref="Painel"/>); an app without settings opens it from its menu or from a corner
    /// (<see cref="Mostrar"/>). The licence notices the engines ask for are here too, so keep their words as they are.
    /// </summary>
    public static class Obrigado
    {
        private sealed class Quem
        {
            public string Nome, Porque, Onde;
            public Quem(string nome, string pt, string en, string onde = null) { Nome = nome; Porque = Lingua.T(pt, en); Onde = onde; }
        }

        private static bool _open;

        /// <summary>"obrigado" / "thanks": the words of the menu item and of the heading.</summary>
        public static string Titulo { get { return Lingua.T("agradecimentos", "thanks"); } }

        private static List<Quem> Lista()
        {
            string name = string.Empty;
            try { name = Windows.ApplicationModel.Package.Current.Id.Name; } catch (Exception) { }
            if (name.StartsWith("Rocka.", StringComparison.Ordinal)) name = name.Substring(6);
            List<Quem> all = new List<Quem>();
            switch (name)
            {
                case "Navegador":
                case "Claude":
                case "ChatGPT":
                    all.Add(new Quem("Computershik73", "o Venetium, o motor Chromium que abre as páginas. Licença GPL-3.0.", "Venetium, the Chromium engine that opens the pages. Licence GPL-3.0.", "github.com/Computershik73/venetium-w10m"));
                    all.Add(new Quem("The Chromium Authors", "o próprio Chromium; e quem mantém as listas que bloqueiam os anúncios.", "Chromium itself; and whoever keeps the lists that block the ads."));
                    break;
                case "Zap":
                case "Zap5":
                    all.Add(new Quem("MaskNinjaSquared e os autores do Unison", "o motor que fala com o WhatsApp num Windows 10 Mobile. Esta app não existia sem ele. Só para uso não comercial.",
                        "the engine that talks to WhatsApp on Windows 10 Mobile. This app would not exist without it. Noncommercial use only.",
                        "Required Notice: Copyright Unison authors (https://github.com/MaskNinjaSquared/Unison)\nPolyForm Noncommercial 1.0.0: https://polyformproject.org/licenses/noncommercial/1.0.0"));
                    all.Add(new Quem("Baileys, Concentus, Bouncy Castle, Protocol Buffers, Json.NET", "as peças de código aberto por baixo do motor.", "the open source pieces under the engine."));
                    break;
                case "Gram":
                case "GramDirect":
                case "Insta":
                    all.Add(new Quem("Insta10 Protocol Probe contributors", "o motor que fala com o Instagram. Licença MIT.", "the engine that talks to Instagram. MIT licence.", "Copyright (c) 2026 Insta10 Protocol Probe contributors"));
                    break;
                case "Som":
                    all.Add(new Quem("Radio Browser", "a lista livre de rádios de todo o mundo.", "the free list of radio stations of the world.", "radio-browser.info"));
                    all.Add(new Quem("Internet Archive", "as músicas e gravações livres.", "the free music and recordings.", "archive.org"));
                    break;
                case "Mapas":
                    all.Add(new Quem("OpenStreetMap", "o mapa, feito por voluntários, e a procura de moradas (Nominatim).", "the map, made by volunteers, and the search of addresses (Nominatim).", "© OpenStreetMap contributors · openstreetmap.org/copyright"));
                    all.Add(new Quem("BRouter", "os percursos.", "the routes.", "brouter.de"));
                    break;
                case "Tempo":
                    all.Add(new Quem("IPMA", "as previsões do tempo, abertas a todos.", "the weather forecasts, open to everyone.", "ipma.pt"));
                    break;
                case "Cortana":
                    all.Add(new Quem("IPMA, Open-Meteo", "o tempo.", "the weather.", "ipma.pt · open-meteo.com"));
                    all.Add(new Quem(Lingua.T("Os jornais", "The newspapers"), "as notícias que publicam em RSS. Cada uma diz de quem é.", "the news they publish as RSS. Each one says whose it is."));
                    break;
                case "Noticias":
                    all.Add(new Quem("Público, Observador, RTP, CNN Portugal, ECO, Record, Maisfutebol, A Bola, zerozero, Bola na Rede", "as notícias, que publicam em RSS. São deles: aqui só se leem.", "the news, which they publish as RSS. It is theirs: here it is only read."));
                    break;
                case "Clipe":
                    all.Add(new Quem("Win2D", "os filtros e o texto sobre a imagem. Licença MIT.", "the filters and the text over the picture. MIT licence.", "github.com/microsoft/Win2D"));
                    break;
            }
            all.Add(new Quem(Lingua.T("A comunidade Windows 10 Mobile", "The Windows 10 Mobile community"), "quem mantém estes telemóveis vivos: quem faz apps, quem testa e quem ajuda.", "the people who keep these phones alive: who makes apps, who tests and who helps."));
            return all;
        }

        private static TextBlock Text(string s, double size, double opacity, double under)
        {
            return new TextBlock
            {
                Text = s, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Opacity = opacity, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, under)
            };
        }

        /// <summary>The names, what each one is thanked for and where to find them. Its colour is the one of the text around it.</summary>
        public static StackPanel Painel()
        {
            StackPanel p = new StackPanel();
            foreach (Quem q in Lista())
            {
                TextBlock who = Text(q.Nome, 15, 1, 0);
                who.FontWeight = FontWeights.SemiBold;
                p.Children.Add(who);
                p.Children.Add(Text(q.Porque, 14, 0.75, q.Onde == null ? 12 : 0));
                if (q.Onde == null) continue;
                // an address is only text to copy: a link here would open the phone's own browser
                TextBlock where = Text(q.Onde, 13, 0.6, 12);
                where.IsTextSelectionEnabled = true;
                p.Children.Add(where);
            }
            p.Children.Add(Text(Lingua.T("Feito por Rocka, sem fins comerciais.", "Made by Rocka, not for profit."), 13, 0.6, 0));
            return p;
        }

        /// <summary>The same, in a dialog, for the apps that have no settings page. A second dialog over an open one is not shown.</summary>
        public static async void Mostrar()
        {
            if (_open) return;
            _open = true;
            try
            {
                ContentDialog d = new ContentDialog
                {
                    Title = Titulo, PrimaryButtonText = Lingua.T("fechar", "close"),
                    Content = new ScrollViewer { Content = Painel(), MaxHeight = Math.Max(200, Window.Current.Bounds.Height * 0.6), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
                };
                FrameworkElement root = Window.Current.Content as FrameworkElement;
                if (root != null) d.RequestedTheme = root.RequestedTheme;
                await d.ShowAsync();
            }
            catch (Exception) { }
            finally { _open = false; }
        }

        public static void Abrir_Click(object sender, RoutedEventArgs e) { Mostrar(); }
    }
}
