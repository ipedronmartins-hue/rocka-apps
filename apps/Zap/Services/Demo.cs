using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Zap
{
    // Development aid: with demo.flag in LocalState the app runs on made-up chats (no account, no network), opens its pages by
    // itself and saves a PNG of each one to LocalState\shots. It lets the interface be checked on the PC without the phone.
    internal static class Demo
    {
        public static bool On;

        public static bool Requested()
        {
            try { return File.Exists(Path.Combine(ApplicationData.Current.LocalFolder.Path, "demo.flag")); }
            catch (Exception) { return false; }
        }

        public static List<ChatItem> Chats()
        {
            string[,] rows =
            {
                { "Ana Martins", "Chegas a que horas?", "10:22", "2", "" },
                { "Formação Sub-13", "Treino cancelado por causa da chuva", "10:04", "0", "" },
                { "Academia · Pais", "Boa tarde! Alguém tem a morada do estádio?", "09:39", "5", "" },
                { "Albergaria Rio Antigo Futebol Clube", "Quando souberes diz-me alguma coisa", "08:53", "0", "" },
                { "Pedro Nuno", "📷 Foto", "ontem", "0", "" },
                { "Mãe", "Já comeste?", "ontem", "0", "" },
                { "Tiago", "Vamos ver o jogo?", "terça", "0", "" },
                { "Contabilidade", "Enviei a fatura em anexo.", "segunda", "0", "" }
            };
            List<ChatItem> list = new List<ChatItem>();
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                list.Add(new ChatItem
                {
                    Jid = "demo" + i,
                    Name = rows[i, 0],
                    Preview = rows[i, 1],
                    TimeText = rows[i, 2],
                    Unread = int.Parse(rows[i, 3]),
                    ColorSlot = i * 3 + 1,
                    Pinned = i == 0
                });
            }
            return list;
        }

        private static MessageItem Msg(string text, string time, bool mine, string ticks = "", bool read = false, string quoteSender = null, string quote = null, string sender = null)
        {
            return new MessageItem
            {
                Text = text,
                TimeText = time,
                FromMe = mine,
                Ticks = mine ? (ticks.Length == 0 ? "✓✓" : ticks) : string.Empty,
                TicksRead = read,
                QuoteSender = quoteSender,
                QuoteText = quote,
                SenderName = sender,
                ShowSender = sender != null,
                Key = Guid.NewGuid().ToString()
            };
        }

        public static List<MessageItem> Messages()
        {
            List<MessageItem> m = new List<MessageItem>();
            m.Add(MessageItem.Separator("ONTEM"));
            m.Add(Msg("Boa noite! Já viste a convocatória?", "21:40", false));
            m.Add(Msg("Vi sim, obrigado. O treino de amanhã mantém-se?", "21:42", true, "✓✓", true));
            m.Add(Msg("Mantém-se. Às 18h no campo sintético.", "21:43", false));
            m.Add(MessageItem.Separator("HOJE"));
            m.Add(Msg("Chegas a que horas?", "10:22", false));
            m.Add(Msg("Por volta das 17h45, vou levar o João.", "10:23", true, "✓✓", true));
            m.Add(Msg("Perfeito 👍", "10:24", false, quoteSender: "Tu", quote: "Por volta das 17h45, vou levar o João."));
            MessageItem photo = Msg(string.Empty, "10:30", false);
            photo.Image = Gradient(220, 150);
            m.Add(photo);
            m.Add(Msg("Olha esta foto do jogo de domingo, ficou ótima e o resultado final foi mesmo muito bom para a equipa toda.", "10:31", false));
            m.Add(Msg("Que bom!", "10:32", true, "✓"));
            m.Add(Msg("Aprovado por todos os pais do grupo.", "10:33", false, sender: "Carlos Silva"));
            return m;
        }

        private static ImageSource Gradient(int w, int h)
        {
            WriteableBitmap bmp = new WriteableBitmap(w, h);
            byte[] px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    px[i] = (byte)(60 + y * 120 / h);       // B
                    px[i + 1] = (byte)(90 + x * 100 / w);   // G
                    px[i + 2] = (byte)(40 + y * 40 / h);    // R
                    px[i + 3] = 255;
                }
            }
            using (Stream s = bmp.PixelBuffer.AsStream()) s.Write(px, 0, px.Length);
            return bmp;
        }

        // ---- screenshots ----

        public static async Task ShotAsync(string name)
        {
            try
            {
                UIElement root = Window.Current.Content;
                RenderTargetBitmap rtb = new RenderTargetBitmap();
                await rtb.RenderAsync(root, 720, 1280);   // the 360 x 640 sandbox at 2x, like the phone
                IBuffer pixels = await rtb.GetPixelsAsync();
                StorageFolder dir = await ApplicationData.Current.LocalFolder.CreateFolderAsync("shots", CreationCollisionOption.OpenIfExists);
                StorageFile file = await dir.CreateFileAsync(name + ".png", CreationCollisionOption.ReplaceExisting);
                using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.ReadWrite))
                {
                    BitmapEncoder enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                    enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, pixels.ToArray());
                    await enc.FlushAsync();
                }
            }
            catch (Exception ex)
            {
                try { await FileIO.AppendTextAsync(await ApplicationData.Current.LocalFolder.CreateFileAsync("shots-error.txt", CreationCollisionOption.OpenIfExists), name + ": " + ex + "\r\n"); } catch (Exception) { }
            }
        }

        // opens the pages one after the other and photographs each
        public static async void RunTourAsync(Windows.UI.Xaml.Controls.Frame frame)
        {
            await Task.Delay(2500);
            await ShotAsync("01-conversas");
            frame.Navigate(typeof(ChatPage), "demo0");
            await Task.Delay(2500);
            await ShotAsync("02-conversa");
            frame.GoBack();
            await Task.Delay(1200);
            await FileIO.WriteTextAsync(await ApplicationData.Current.LocalFolder.CreateFileAsync("shots-done.txt", CreationCollisionOption.ReplaceExisting), "ok");
        }
    }
}
