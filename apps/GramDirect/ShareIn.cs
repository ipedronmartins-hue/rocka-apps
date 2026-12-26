using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.ShareTarget;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Gram
{
    /// <summary>
    /// Direct in the phone's Share list: a screenshot, a photo, a link or a text from any app goes to an Instagram conversation picked
    /// here, with Gram's session (no sign-in of its own, as the rest of Direct).
    /// </summary>
    internal static class ShareIn
    {
        public static async void Show(ShareTargetActivatedEventArgs args)
        {
            ShareOperation op = args.ShareOperation;
            string text = null;
            StorageFile photo = null;
            try
            {
                DataPackageView data = op.Data;
                if (data.Contains(StandardDataFormats.StorageItems))
                {
                    var items = await data.GetStorageItemsAsync();
                    StorageFile f = items.OfType<StorageFile>().FirstOrDefault(x => x.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase));
                    if (f != null) photo = await f.CopyAsync(ApplicationData.Current.TemporaryFolder, "partilha" + f.FileType, NameCollisionOption.ReplaceExisting);
                }
                if (photo == null && data.Contains(StandardDataFormats.Bitmap))
                {
                    var bmp = await data.GetBitmapAsync();
                    photo = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("partilha.png", CreationCollisionOption.ReplaceExisting);
                    using (var input = await bmp.OpenReadAsync())
                    using (var output = await photo.OpenAsync(FileAccessMode.ReadWrite))
                        await Windows.Storage.Streams.RandomAccessStream.CopyAsync(input, output);
                }
                if (data.Contains(StandardDataFormats.WebLink)) text = (await data.GetWebLinkAsync()).ToString();
                if (data.Contains(StandardDataFormats.Text))
                {
                    string t = await data.GetTextAsync();
                    text = string.IsNullOrEmpty(text) ? t : (t.Contains(text) ? t : t + "\n" + text);
                }
            }
            catch (Exception ex) { Ui.Trace("partilha: nao li o que veio " + ex.Message); }

            StackPanel page = new StackPanel { Background = Ui.Res("RkPage") };
            page.Children.Add(new TextBlock { Text = "DIRECT", Style = (Style)Application.Current.Resources["MetroAppTitle"], Foreground = (Brush)Application.Current.Resources["InstaAccent"], Height = 48, Padding = new Thickness(0, 14, 0, 0) });
            string what = photo != null ? "uma foto" + (string.IsNullOrEmpty(text) ? string.Empty : " e o texto") : (text ?? string.Empty);
            page.Children.Add(new TextBlock { Text = "enviar " + (what.Length > 120 ? what.Substring(0, 120) + "…" : what) + " para:", FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 8), Foreground = Ui.Res("RkMuted") });
            TextBlock status = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 8) };
            page.Children.Add(status);
            ListView list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, Height = Window.Current.Bounds.Height - 140 };
            page.Children.Add(list);
            Window.Current.Content = page;
            Window.Current.Activate();

            if (photo == null && string.IsNullOrEmpty(text)) { status.Text = "Isto não se pode enviar por mensagem."; return; }
            status.Text = "a abrir as conversas...";
            List<Thread> threads;
            try
            {
                if (!Core.Ready)
                {
                    var session = await SharedSession.ImportAsync();
                    if (session == null) { status.Text = "Abre o Instagram (Gram) uma vez com a tua conta."; return; }
                    await Core.EnsureIdentityAsync();
                    if (!Core.RestoreWith(session)) { status.Text = "Abre o Instagram (Gram) uma vez com a tua conta."; return; }
                }
                threads = await Ig.InboxAsync();
            }
            catch (Exception ex) { status.Text = "Não abriu: " + Friendly.Pt(Rocka.Falhas.Say(ex)); return; }
            foreach (Thread t in threads.Take(60)) list.Items.Add(new TextBlock { Text = t.Title, FontSize = 18, Padding = new Thickness(14, 10, 14, 10), Tag = t.Id });
            status.Text = string.Empty;

            bool sending = false;
            var had = new HashSet<string>();   // the photo is already there: only the words are missing
            list.ItemClick += async (s, e) =>
            {
                if (sending) return;
                string id = (e.ClickedItem as TextBlock)?.Tag as string;
                if (id == null) return;
                sending = true;
                status.Text = "a enviar...";
                try
                {
                    op.ReportStarted();
                    if (photo != null && !had.Contains(id)) { await Ig.SendPhotoAsync(id, photo); had.Add(id); }
                    if (!string.IsNullOrEmpty(text)) await Ig.SendDirectAsync(id, null, text);
                    op.ReportCompleted();
                }
                catch (IgException ex) when (ex.Unsure) { status.Text = ex.Message; }   // it may be there: not offered again
                catch (Exception ex) { status.Text = "Não foi enviado: " + Friendly.Pt(Rocka.Falhas.Say(ex)); sending = false; }
            };
        }
    }
}
