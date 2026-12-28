using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;

namespace Rocka.Ui
{
    /// <summary>
    /// The ecosystem's six steps, drawn the same everywhere (docs/design.md 13-15): done ones as a short line with a ✓ in the app's
    /// colour, the others with why they matter and the button that does them. Used in the sheet that rises from the bottom (any app)
    /// and in the Cortana's Eu page. Built in code: a few rows, no template machinery.
    /// </summary>
    public sealed class PassosView : StackPanel
    {
        public PassosView() { Padding = new Thickness(14, 10, 14, 10); }

        /// <summary>The rounded button of the shared look, where the app has it; its own colour and size stay.</summary>
        internal static void Suave(Button button)
        {
            object style;
            if (Application.Current.Resources.TryGetValue("RkButton", out style) && style is Style) button.Style = (Style)style;
        }

        /// <summary>In the sheet of an app on the 1709 look: a last line that opens the look (theme and picture), reachable from every app.</summary>
        public bool ComAspeto;

        public async Task LoadAsync(bool fresh = false)
        {
            List<Rocka.Passo> steps = await Rocka.Passos.ReadAsync(fresh);
            Children.Clear();
            Brush accent = (Brush)Application.Current.Resources["Brand"];
            Brush muted = (Brush)Application.Current.Resources["RkMuted"];
            int done = 0;
            foreach (Rocka.Passo p in steps) if (p.Done) done++;
            Children.Add(new TextBlock { Text = Rocka.Lingua.T("PRIMEIROS PASSOS", "FIRST STEPS"), Style = (Style)Application.Current.Resources["RkAppName"], Foreground = accent, Margin = new Thickness(0, 0, 0, 2) });
            Children.Add(new TextBlock { Text = done == steps.Count ? Rocka.Lingua.T("Está tudo ligado.", "Everything is connected.") : string.Format(Rocka.Lingua.T("{0} de {1} feitos · cada um junta mais ao teu telemóvel", "{0} of {1} done · each one brings more into your phone"), done, steps.Count), Style = (Style)Application.Current.Resources["RkMeta"], Margin = new Thickness(0, 0, 0, 8) });
            foreach (Rocka.Passo p in steps)
            {
                Grid row = new Grid { MinHeight = 44, Margin = new Thickness(0, 4, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = p.Done ? "" : p.Expired ? "" : "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, Foreground = p.Done || p.Expired ? accent : muted, VerticalAlignment = VerticalAlignment.Center });
                StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                words.Children.Add(new TextBlock { Text = p.Title, FontFamily = new FontFamily("Segoe UI"), FontSize = 16, Foreground = p.Done ? muted : (Brush)Application.Current.Resources["RkInk"], TextWrapping = TextWrapping.Wrap });
                if (!p.Done) words.Children.Add(new TextBlock { Text = p.Expired ? Rocka.Lingua.T("a sessão terminou: entra outra vez", "the session ended: sign in again") : p.Why, Style = (Style)Application.Current.Resources["RkMeta"], FontSize = 13, MaxLines = 2, TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(words, 1);
                row.Children.Add(words);
                if (!p.Done)
                {
                    string link = p.Link;
                    Button go = new Button { Content = p.Expired ? Rocka.Lingua.T("entrar", "sign in") : p.Action, MinHeight = 44, MinWidth = 0, Padding = new Thickness(14, 0, 14, 0), Background = accent, Foreground = new SolidColorBrush(Windows.UI.Colors.White), BorderThickness = new Thickness(0), FontFamily = new FontFamily("Segoe UI"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                    Suave(go);
                    go.Click += async (s, e) => { await Links.OpenAsync(link); };
                    Grid.SetColumn(go, 2);
                    row.Children.Add(go);
                }
                Children.Add(row);
            }
            if (ComAspeto)
            {
                Button look = new Button
                {
                    Content = Rocka.Lingua.T("aspeto: tema e imagem de fundo", "look: theme and background picture"), MinHeight = 44, Margin = new Thickness(0, 10, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, FontFamily = new FontFamily("Segoe UI"), FontSize = 15
                };
                object style;
                if (Application.Current.Resources.TryGetValue("RkButton", out style) && style is Style) look.Style = (Style)style;
                look.Click += (s, e) => { if (Closing != null) Closing(); Definicoes.MostrarAspeto(); };
                Children.Add(look);
            }
        }

        /// <summary>The sheet closes before the look opens over it.</summary>
        public Action Closing;

        /// <summary>The sheet: rises from the bottom over the app, closes with a touch outside it. Never opens by itself.</summary>
        public static async void ShowSheet()
        {
            Windows.Foundation.Rect bounds = Window.Current.Bounds;
            bool w10 = Aparencia.Ativa;
            PassosView view = new PassosView { ComAspeto = w10 };
            Border card = new Border { Background = (Brush)Application.Current.Resources["RkCard"], Child = view, Width = bounds.Width, VerticalAlignment = VerticalAlignment.Bottom };
            // a Popup is outside the page: on the 1709 look it gets the theme by hand, and an opaque card (the page brushes may be see-through)
            if (w10)
            {
                card.RequestedTheme = Aparencia.TemaDoElemento;
                card.Background = new SolidColorBrush(Aparencia.Escuro ? Windows.UI.Color.FromArgb(255, 0x1F, 0x1F, 0x1F) : Windows.UI.Color.FromArgb(255, 0xF2, 0xF2, 0xF2));
            }
            Grid shade = new Grid { Width = bounds.Width, Height = bounds.Height, Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x99, 0, 0, 0)) };
            shade.Children.Add(card);
            Popup popup = new Popup { Child = shade, IsLightDismissEnabled = true };
            shade.Tapped += (s, e) => { if (e.OriginalSource == shade) popup.IsOpen = false; };
            view.Closing = () => popup.IsOpen = false;
            popup.IsOpen = true;
            await view.LoadAsync(true);
        }
    }
}
