using System;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Reddit
{
    /// <summary>
    /// "Publicar no Reddit": community, title, and the text or the link. Opened from a community (its name filled in) or from the
    /// Share list of any app (the link or text filled in). Nothing goes out without the touch on "publicar" (docs/ecossistema.md 2.3).
    /// </summary>
    internal static class Publish
    {
        /// <returns>The new post's address, or null when nothing was published.</returns>
        public static async Task<string> ShowAsync(string sub, string title, string body)
        {
            TextBox subBox = new TextBox { Header = "comunidade", PlaceholderText = "ex.: portugal", Text = sub ?? string.Empty, IsSpellCheckEnabled = false };
            TextBox titleBox = new TextBox { Header = "título", Text = title ?? string.Empty, TextWrapping = TextWrapping.Wrap, MaxLength = 300, Margin = new Thickness(0, 10, 0, 0) };
            TextBox bodyBox = new TextBox { Header = "texto ou link (opcional)", Text = body ?? string.Empty, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxHeight = 200, Margin = new Thickness(0, 10, 0, 0) };
            TextBlock say = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 10, 0, 0), Opacity = 0.8 };
            StackPanel panel = new StackPanel();
            panel.Children.Add(subBox); panel.Children.Add(titleBox); panel.Children.Add(bodyBox); panel.Children.Add(say);
            ContentDialog dialog = new ContentDialog
            {
                Title = "Publicar no Reddit",
                Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
                PrimaryButtonText = "publicar",
                SecondaryButtonText = "cancelar"
            };

            string published = null;
            dialog.PrimaryButtonClick += async (d, args) =>
            {
                string community = subBox.Text.Trim().TrimStart('/');
                if (community.StartsWith("r/", StringComparison.OrdinalIgnoreCase)) community = community.Substring(2);
                string t = titleBox.Text.Trim(), b = bodyBox.Text.Trim();
                if (community.Length == 0 || t.Length == 0) { say.Text = "Falta a comunidade ou o título."; args.Cancel = true; return; }
                var wait = args.GetDeferral();
                dialog.IsPrimaryButtonEnabled = false;
                say.Text = "a publicar...";
                try { published = await RApi.SubmitAsync(community, t, b); }
                catch (Exception ex) { say.Text = "Não foi publicado: " + Rocka.Falhas.Say(ex); args.Cancel = true; }
                dialog.IsPrimaryButtonEnabled = true;
                wait.Complete();
            };
            await dialog.ShowAsync();
            return published;
        }
    }
}
