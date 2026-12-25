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
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    /// <summary>
    /// Zap in the phone's Share list: a screenshot, a photo, a link or a text from any app (Gram, X, Reddit, Photos...) goes to a
    /// conversation picked here. A small page of its own, drawn in code, in the share window; the photo goes as WhatsApp sends
    /// photos (reduced, with its thumbnail), the rest as text.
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
                if (string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(data.Properties.Title) && photo == null) text = data.Properties.Title;
            }
            catch (Exception ex) { AppCore.Log.Warn("partilha: nao li o que veio", ex); }

            StackPanel page = new StackPanel { Background = Ui.Res("RkPage"), Padding = new Thickness(0, 0, 0, 12) };
            page.Children.Add(new TextBlock { Text = "WHATSAPP", Style = (Style)Application.Current.Resources["MetroAppTitle"], Foreground = (Brush)Application.Current.Resources["ZapGreenBrush"], Height = 48, Padding = new Thickness(0, 14, 0, 0) });
            string what = photo != null ? "uma foto" + (string.IsNullOrEmpty(text) ? string.Empty : " e o texto") : (text ?? string.Empty);
            page.Children.Add(new TextBlock { Text = "enviar " + (what.Length > 120 ? what.Substring(0, 120) + "…" : what) + " para:", FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 8), Foreground = Ui.Res("RkMuted") });
            TextBlock status = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 8) };
            page.Children.Add(status);
            ListView list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, Height = Window.Current.Bounds.Height - 140 };
            page.Children.Add(list);
            Window.Current.Content = page;
            Window.Current.Activate();

            if (photo == null && string.IsNullOrEmpty(text)) { status.Text = "Isto não se pode enviar pelo WhatsApp."; return; }
            status.Text = "a abrir as conversas...";
            try { await Task.Run(() => AppCore.StartAsync()); } catch (Exception ex) { status.Text = "Não abriu: " + Rocka.Falhas.Say(ex); return; }
            ZapClient client = AppCore.Client;
            if (client == null) { status.Text = "Abre o Zap uma vez com a tua conta."; return; }
            List<ZapChat> chats = client.Chats.GetChats().Take(60).ToList();
            foreach (ZapChat c in chats) list.Items.Add(new TextBlock { Text = client.Chats.DisplayName(c.Jid), FontSize = 18, Padding = new Thickness(14, 10, 14, 10), Tag = c.Jid });
            status.Text = string.Empty;

            bool sending = false, started = false;
            list.ItemClick += async (s, e) =>
            {
                if (sending) return;
                string jid = (e.ClickedItem as TextBlock)?.Tag as string;
                if (jid == null) return;
                string toName = client.Chats.DisplayName(jid);
                sending = true;   // no second touch while the question is open
                Windows.UI.Popups.MessageDialog ask = new Windows.UI.Popups.MessageDialog("Enviar para " + toName + "?");
                ask.Commands.Add(new Windows.UI.Popups.UICommand("enviar"));
                ask.Commands.Add(new Windows.UI.Popups.UICommand("cancelar"));
                ask.DefaultCommandIndex = 1;
                ask.CancelCommandIndex = 1;
                Windows.UI.Popups.IUICommand answer = null;
                try { answer = await ask.ShowAsync(); } catch (Exception) { }
                if (answer == null || answer.Label != "enviar") { sending = false; return; }
                status.Text = "a enviar para " + toName + "...";
                try
                {
                    if (!started) { started = true; op.ReportStarted(); }
                    if (photo != null)
                    {
                        await PhotoPrep.PrepareAsync(photo, jid);
                        Outbox.Ready = false;
                        int w = Outbox.Width, h = Outbox.Height;
                        byte[] main = await PhotoPrep.ReadAsync(Outbox.MainFile);
                        byte[] thumb = await PhotoPrep.ReadAsync(Outbox.ThumbFile);
                        string caption = text;
                        await Task.Run(() => client.SendPhotoAsync(jid, main, thumb, w, h, string.IsNullOrEmpty(caption) ? null : caption));
                    }
                    else await Task.Run(() => client.SendTextAsync(jid, text));
                    await client.FlushAsync();
                    op.ReportCompleted();
                }
                catch (Zap.Host.ZapClient.SendLaterException)
                {
                    // kept: it goes by itself with the app open. Not to be sent twice from here.
                    status.Text = Rocka.Lang.L("Sem ligação: ficou guardada e sai sozinha.");
                    try { await System.Threading.Tasks.Task.Delay(1800); op.ReportCompleted(); } catch (Exception) { }
                }
                catch (Exception ex)
                {
                    AppCore.Log.Warn("partilha: envio falhou", ex);
                    status.Text = "Não foi enviado: " + Rocka.Falhas.Say(ex);
                    try { op.ReportError("Não foi enviado: " + Rocka.Falhas.Say(ex)); } catch (Exception) { }
                    sending = false;
                    started = false;
                }
            };
        }
    }
}
