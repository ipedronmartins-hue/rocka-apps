using System;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Reddit
{
    internal static class Crumb
    {
        public static string Last = "arranque";
        public static void Set(string step)
        {
            Last = step + " (" + DateTime.Now.ToString("HH:mm:ss") + ")";
        }
    }

    internal static class Ui
    {
        /// <summary>Texto longo em varios TextBlock (um por paragrafo): um unico TextBlock muito alto
        /// aparece cortado no 8.1.</summary>
        public static void Paragraphs(Panel panel, string text, double size, double lineHeight)
        {
            panel.Children.Clear();
            if (string.IsNullOrEmpty(text)) return;
            foreach (string block in text.Replace("\r", string.Empty).Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                TextBlock t = new TextBlock();
                t.Text = block.Trim();
                t.FontFamily = new FontFamily("Segoe UI");
                t.FontSize = size;
                t.LineHeight = lineHeight;
                t.TextWrapping = TextWrapping.Wrap;
                t.Foreground = RApi.Text;
                t.IsTextSelectionEnabled = true;
                t.Margin = new Thickness(0, 0, 0, 12);
                panel.Children.Add(t);
            }
        }
    }
}
