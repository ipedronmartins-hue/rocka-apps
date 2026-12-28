using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Zap
{
    // The questions the pages ask, in one place. Each gives null when the person changed their mind.
    internal static class Dialogos
    {
        public static async Task<ContentDialogResult> ShowAsync(ContentDialog d)
        {
            try { return await d.ShowAsync(); }
            catch (Exception) { return ContentDialogResult.None; }   // another one is already up
        }

        private static InputScope Words(InputScopeNameValue kind = InputScopeNameValue.Chat) { InputScope s = new InputScope(); s.Names.Add(new InputScopeName(kind)); return s; }

        // the engine puts its refusals together from these (ZapClient.Grupos.cs): each is translated on its own
        private static readonly string[] Bits =
        {
            "bloqueou-te",
            "só entra com um convite; manda-lhe a ligação do grupo",
            "não tem WhatsApp ou já não está no grupo",
            "saiu há pouco tempo; manda-lhe a ligação do grupo",
            "já está no grupo",
            "o grupo está cheio",
            "o WhatsApp não aceitou (",
            "O WhatsApp não aceitou",
            "O WhatsApp não deu a ligação",
            "O WhatsApp não criou o grupo",
            ": não respondeu. Vê se há ligação; pode ter ficado feito.",
            ": não tens permissão para isto (talvez só os administradores possam).",
            ": já não existe, ou já não fazes parte.",
            ": há qualquer coisa no que escreveste que não é permitida.",
            ": foram pedidos a mais em pouco tempo; espera um pouco."
        };

        /// <summary>What went wrong, in the person's language.</summary>
        public static string Why(Exception ex) { return Said(Rocka.Falhas.Say(ex)); }

        public static string Said(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string whole = Rocka.Lang.L(text);
            if (whole != text) return whole;
            foreach (string b in Bits) if (text.IndexOf(b, StringComparison.Ordinal) >= 0) text = text.Replace(b, Rocka.Lang.L(b));
            return text;
        }

        /// <summary>Said for sure: with another question up, it waits for that one to be answered.</summary>
        public static async Task TellAsync(string title, string text)
        {
            for (int i = 0; i < 400; i++)
            {
                try
                {
                    await new ContentDialog { Title = title, Content = new ScrollViewer { MaxHeight = 360, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true } }, PrimaryButtonText = "ok" }.ShowAsync();
                    return;
                }
                catch (Exception) { }
                await Task.Delay(800);
            }
        }

        public static async Task<string> AskAsync(string title, string value, string hint, int most, string yes = "guardar", bool lines = false, InputScopeNameValue kind = InputScopeNameValue.Chat)
        {
            TextBox box = new TextBox { Text = value ?? string.Empty, PlaceholderText = hint, MaxLength = most, InputScope = Words(kind), TextWrapping = lines ? TextWrapping.Wrap : TextWrapping.NoWrap, AcceptsReturn = lines, MaxHeight = lines ? 200 : double.PositiveInfinity };
            ContentDialog d = new ContentDialog { Title = title, Content = box, PrimaryButtonText = yes, SecondaryButtonText = "cancelar" };
            return await ShowAsync(d) == ContentDialogResult.Primary ? box.Text.Trim() : null;
        }

        /// <summary>One of several; -1 when none was chosen.</summary>
        public static async Task<int> ChooseAsync(string title, string text, IList<string> options, int now, string yes = "guardar")
        {
            StackPanel panel = new StackPanel();
            if (text != null) panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            List<RadioButton> all = new List<RadioButton>();
            foreach (string o in options)
            {
                RadioButton b = new RadioButton { Content = o, GroupName = "um", IsChecked = all.Count == now };
                all.Add(b);
                panel.Children.Add(b);
            }
            ContentDialog d = new ContentDialog { Title = title, Content = new ScrollViewer { Content = panel, MaxHeight = 360 }, PrimaryButtonText = yes, SecondaryButtonText = "cancelar" };
            return await ShowAsync(d) == ContentDialogResult.Primary ? all.FindIndex(b => b.IsChecked == true) : -1;
        }

        // ---- a poll ----

        public sealed class Poll { public string Question = string.Empty; public List<string> Options = new List<string>(); public bool Several; }

        /// <summary>A poll to write; an empty option appears each time the last one is filled, up to twelve.</summary>
        public static async Task<Poll> PollAsync(Poll before)
        {
            Poll p = before ?? new Poll();
            TextBox question = new TextBox { Text = p.Question, PlaceholderText = "pergunta", MaxLength = 255, TextWrapping = TextWrapping.Wrap, InputScope = Words() };
            StackPanel options = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            CheckBox several = new CheckBox { Content = "podem escolher várias", IsChecked = p.Several, Margin = new Thickness(0, 8, 0, 0) };
            TextBlock wrong = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromArgb(255, 0xE8, 0x5D, 0x4A)), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
            Action<string> add = null;
            add = text =>
            {
                TextBox box = new TextBox { Text = text, PlaceholderText = Rocka.Lang.L("opção") + " " + (options.Children.Count + 1), MaxLength = 100, Margin = new Thickness(0, 0, 0, 6), InputScope = Words() };
                Rocka.Lang.SetSkip(box, true);
                box.TextChanged += (s, a) =>
                {
                    wrong.Visibility = Visibility.Collapsed;
                    if (options.Children.IndexOf(box) == options.Children.Count - 1 && box.Text.Length > 0 && options.Children.Count < Zap.Host.ZapClient.MostPollOptions) add(string.Empty);
                };
                options.Children.Add(box);
            };
            foreach (string o in p.Options.Take(Zap.Host.ZapClient.MostPollOptions)) add(o);
            while (options.Children.Count < 2) add(string.Empty);
            if (options.Children.Count < Zap.Host.ZapClient.MostPollOptions && ((TextBox)options.Children[options.Children.Count - 1]).Text.Length > 0) add(string.Empty);

            StackPanel all = new StackPanel();
            all.Children.Add(question);
            all.Children.Add(options);
            all.Children.Add(several);
            all.Children.Add(wrong);
            ContentDialog d = new ContentDialog { Title = "Nova sondagem", Content = new ScrollViewer { Content = all, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, PrimaryButtonText = "enviar", SecondaryButtonText = "cancelar" };
            Func<Poll> read = () => new Poll { Question = question.Text.Trim(), Several = several.IsChecked == true, Options = options.Children.OfType<TextBox>().Select(b => b.Text.Trim()).Where(t => t.Length > 0).ToList() };
            d.PrimaryButtonClick += (s, a) =>
            {
                Poll now = read();
                string why = now.Question.Length == 0 ? "Falta a pergunta." : now.Options.Distinct().Count() < 2 ? "São precisas pelo menos duas opções." : now.Options.Distinct().Count() < now.Options.Count ? "Há opções repetidas." : null;
                if (why == null) return;
                a.Cancel = true;
                wrong.Text = Rocka.Lang.L(why);
                wrong.Visibility = Visibility.Visible;
                wrong.StartBringIntoView();
            };
            return await ShowAsync(d) == ContentDialogResult.Primary ? read() : null;
        }

        // ---- a photo or a film, before it goes ----

        /// <summary>As it will be seen, with a box for its words. Null: not sent. Throws when another question is already up.</summary>
        public static async Task<string> PreviewAsync(StorageFile file, string words, string question, string yes = "enviar", string note = null)
        {
            Image picture = new Image { MaxHeight = 280, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
            try
            {
                using (Windows.Storage.FileProperties.StorageItemThumbnail thumb = await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.PicturesView, 520))
                {
                    BitmapImage bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(thumb);
                    picture.Source = bitmap;
                }
            }
            catch (Exception) { }   // no picture to show: the words and the buttons are still there
            TextBox box = new TextBox { Text = words ?? string.Empty, PlaceholderText = "legenda (opcional)", TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 110, Margin = new Thickness(0, 10, 0, 0), InputScope = Words() };
            StackPanel content = new StackPanel();
            content.Children.Add(picture);
            content.Children.Add(box);
            if (note != null) content.Children.Add(Note(note));
            ContentDialog dialog = new ContentDialog { Title = question, Content = new ScrollViewer { Content = content, MaxHeight = 440 }, PrimaryButtonText = yes, SecondaryButtonText = "cancelar" };
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text.Trim() : null;
        }

        private static TextBlock Note(string text) { return new TextBlock { Text = text, FontSize = 13, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }; }

        // ---- a written status ----

        // calm ones, dark enough for white words
        public static readonly uint[] Backs = { 0xFF1F6F5C, 0xFF2B5C8A, 0xFF6A4C93, 0xFF9C3D54, 0xFFA8552A, 0xFF4B5563 };

        public static Color ColorOf(uint argb) { return Color.FromArgb(255, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb); }

        public sealed class Written { public string Text = string.Empty; public uint Back = Backs[0]; }

        public static async Task<Written> WriteStatusAsync(Written before, string note)
        {
            Written w = new Written { Text = before != null ? before.Text : string.Empty, Back = before != null ? before.Back : Backs[0] };
            Border paper = new Border { Background = new SolidColorBrush(ColorOf(w.Back)), Padding = new Thickness(14, 18, 14, 18), MinHeight = 170 };
            TextBox box = new TextBox
            {
                Text = w.Text, PlaceholderText = "escreve aqui", MaxLength = 700, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 220, TextAlignment = TextAlignment.Center, FontSize = 22,
                VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), RequestedTheme = ElementTheme.Dark, InputScope = Words()
            };
            // the system paints a box white while it is written in: here the colour is the paper, all the time
            foreach (string k in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) box.Resources[k] = new SolidColorBrush(Colors.Transparent);
            foreach (string k in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" }) box.Resources[k] = new SolidColorBrush(Colors.White);
            foreach (string k in new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused" }) box.Resources[k] = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255));
            paper.Child = box;
            Color ring = Rocka.Ui.Aparencia.Escuro ? Colors.White : Colors.Black;
            StackPanel colours = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            List<Button> squares = new List<Button>();
            foreach (uint c in Backs)
            {
                uint mine = c;
                Button square = new Button { Width = 40, Height = 40, MinWidth = 0, Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(ColorOf(c)), BorderThickness = new Thickness(3), BorderBrush = new SolidColorBrush(c == w.Back ? ring : Colors.Transparent) };
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(square, Rocka.Lang.L("cor") + " " + (squares.Count + 1));
                square.Click += (s, a) =>
                {
                    w.Back = mine;
                    paper.Background = new SolidColorBrush(ColorOf(mine));
                    foreach (Button b in squares) b.BorderBrush = new SolidColorBrush(b == square ? ring : Colors.Transparent);
                };
                squares.Add(square);
                colours.Children.Add(square);
            }
            StackPanel all = new StackPanel();
            all.Children.Add(paper);
            all.Children.Add(colours);
            all.Children.Add(Note(note));
            ContentDialog d = new ContentDialog { Title = "Novo estado", Content = new ScrollViewer { Content = all, MaxHeight = 420 }, PrimaryButtonText = "publicar", SecondaryButtonText = "cancelar" };
            d.PrimaryButtonClick += (s, a) => { if (box.Text.Trim().Length == 0) a.Cancel = true; };
            if (await ShowAsync(d) != ContentDialogResult.Primary) return null;
            w.Text = box.Text.Trim();
            return w;
        }

        // ---- files ----

        public static async Task<StorageFile> PickAsync(bool video)
        {
            FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = video ? PickerLocationId.VideosLibrary : PickerLocationId.PicturesLibrary };
            foreach (string kind in video ? new[] { ".mp4", ".m4v", ".mov", ".3gp", ".wmv" } : new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif" }) picker.FileTypeFilter.Add(kind);
            return await picker.PickSingleFileAsync();
        }
    }
}
