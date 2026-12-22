using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    public sealed partial class ChatPage : Page
    {
        private const int FirstShown = 60;
        private const int MoreShown = 60;
        private volatile int _shown = FirstShown;     // quantas mensagens a conversa mostra: sobem de 60 em 60 quando se pedem as anteriores
        private volatile bool _expanding;
        private string _anchorKey;

        private volatile string _jid;
        private volatile bool _refreshPending;
        private volatile bool _visible;
        private string _key;

        // a lista e uma colecao fixa: so se acrescentam as mensagens novas, por isso cada uma entra animada e nada pisca
        private readonly System.Collections.ObjectModel.ObservableCollection<MessageItem> _items = new System.Collections.ObjectModel.ObservableCollection<MessageItem>();

        public ChatPage()
        {
            this.InitializeComponent();
            MessageList.ItemsSource = _items;
            SendButton.IsEnabled = false;
        }

        private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateSendState();
        }

        // o botao de enviar so fica ativo com texto escrito
        private void UpdateSendState()
        {
            SendButton.IsEnabled = InputBox.Text.Trim().Length > 0;
        }

        // acrescenta/atualiza so o que mudou; devolve quantas mensagens novas entraram
        private int ApplyDiff(List<MessageItem> built)
        {
            // a janela das 60 ultimas desliza quando chegam mensagens: tira do inicio o que saiu
            if (_items.Count > 0 && built.Count > 0 && _items[0].Key != built[0].Key)
            {
                int shift = -1;
                for (int i = 0; i < _items.Count; i++) { if (_items[i].Key == built[0].Key) { shift = i; break; } }
                for (int n = 0; n < shift; n++) _items.RemoveAt(0);
            }

            int added = 0;
            for (int i = 0; i < built.Count; i++)
            {
                if (i < _items.Count)
                {
                    if (_items[i].Key != built[i].Key) _items[i] = built[i];   // mudou (por exemplo, visto novo): troca no sitio
                }
                else
                {
                    _items.Add(built[i]);
                    added++;
                }
            }
            while (_items.Count > built.Count) _items.RemoveAt(_items.Count - 1);
            return added;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _jid = e.Parameter as string;
            _shown = FirstShown;
            _items.Clear();
            Notify.Clear(_jid);
            _key = null;
            _visible = true;
            if (Demo.On)
            {
                TitleText.Text = "Ana Martins";
                AvatarText.Text = "AM";
                AvatarBox.Background = Avatar.BrushFor(4);
                Light.Fill = new Windows.UI.Xaml.Media.SolidColorBrush(StateLight.Green);
                StatusText.Text = string.Empty;
                _items.Clear();
                foreach (MessageItem m in Demo.Messages()) _items.Add(m);
                return;
            }
            ZapClient client = AppCore.Client;
            string title = client.Chats.DisplayName(_jid);
            TitleText.Text = title;
            AvatarText.Text = Avatar.Initials(title);
            AvatarBox.Background = Avatar.BrushFor(client.Chats.ColorSlot(_jid));
            string photo = AvatarCache.PathFor(_jid);
            if (photo != null)
            {
                AvatarBox.Background = new Windows.UI.Xaml.Media.ImageBrush { ImageSource = new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri(photo)), Stretch = Windows.UI.Xaml.Media.Stretch.UniformToFill };
                AvatarText.Text = string.Empty;
            }
            ShowLight(client);

            client.Chats.Changed += OnChatsChanged;
            client.StatusChanged += OnStatusChanged;
            Refresh();
            SendPendingPhoto();   // se se chegou aqui vindo do seletor de fotos (app reiniciada)
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _visible = false;
            StopAudio();
            ZapClient client = AppCore.Client;
            if (client != null)
            {
                client.Chats.Changed -= OnChatsChanged;
                client.StatusChanged -= OnStatusChanged;
            }
        }

        private void OnChatsChanged()
        {
            // no maximo uma reconstrucao a cada poucos segundos (a sincronizacao envia muitos lotes)
            if (_refreshPending) return;
            _refreshPending = true;
            Task.Run(async delegate
            {
                await Task.Delay(700).ConfigureAwait(false);   // com a conversa aberta, as mensagens novas aparecem quase logo
                try
                {
                    LoadAndShow(false);
                }
                catch (Exception ex)
                {
                    _refreshPending = false;   // sem isto, uma falha parava as atualizacoes desta conversa
                    AppCore.Log.Warn("conversa: falhou a reconstruir", ex);
                }
            });
        }

        private void OnStatusChanged()
        {
            IAsyncAction ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, delegate
            {
                ShowLight(AppCore.Client);
            });
        }

        private StateLight _light;

        // the light is the connection; the words under the name are kept for what is happening (downloading, sending)
        private void ShowLight(ZapClient client)
        {
            if (_light == null) _light = new StateLight(Light);
            _light.Show(client);
            StatusText.Text = StateLight.Words(client);
        }

        // a abertura nao espera pelo conteudo: a pagina aparece logo e as mensagens entram a seguir
        private void Refresh()
        {
            Task.Run(delegate { LoadAndShow(true); });
        }

        // monta as bolhas fora da thread da interface e entrega a lista pronta de uma vez
        private void LoadAndShow(bool scroll)
        {
            string jid = _jid;
            ZapClient client = AppCore.Client;
            if (client == null || jid == null) { _refreshPending = false; return; }

            ChatStore store = client.Chats;
            ZapChat chat = store.GetChat(jid);
            bool isGroup = chat != null && chat.IsGroup;

            IList<ZapMessage> all = store.GetMessages(jid);
            int shown = _shown;
            List<MessageItem> built = new List<MessageItem>(shown);
            bool hasOlder = all.Count > shown;
            DateTime lastDay = DateTime.MinValue;
            foreach (ZapMessage message in all.Skip(Math.Max(0, all.Count - shown)))
            {
                DateTime day = TimeFormat.FromUnix(message.Timestamp).Date;
                if (day != lastDay)
                {
                    built.Add(MessageItem.Separator(DayLabel(day)));
                    lastDay = day;
                }

                // num grupo, sem autor conhecido nao se mostra nome (em vez do nome do grupo)
                string sender = !message.FromMe && isGroup && !string.IsNullOrEmpty(message.SenderJid) && message.SenderJid != jid
                    ? store.DisplayName(message.SenderJid) : null;
                string quoteSender = null;
                if (!string.IsNullOrEmpty(message.QuotedId))
                    quoteSender = message.QuotedSender == client.MyJid ? "Tu" : (string.IsNullOrEmpty(message.QuotedSender) ? "mensagem" : store.DisplayName(message.QuotedSender));
                built.Add(MessageItem.From(message, sender, isGroup, quoteSender));
            }

            string key = built.Count + ":" + string.Join(",", built.Select(b => b.Key));

            IAsyncAction ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Low, delegate
            {
                _refreshPending = false;
                if (jid != _jid || !_visible) return;   // fora da conversa nao se confirma leitura de nada
                AppCore.Client.MarkChatRead(jid);
                // sem mudancas nao se faz nada
                if (key == _key) return;
                _key = key;

                OlderButton.Visibility = hasOlder ? Visibility.Visible : Visibility.Collapsed;
                bool initial = _items.Count == 0;
                // older messages came in at the top: the list is rebuilt and put back where the person was reading
                if (_expanding)
                {
                    _expanding = false;
                    string anchor = _anchorKey;
                    _items.Clear();
                    foreach (MessageItem m in built) _items.Add(m);
                    LoadThumbs(_items.ToList(), jid);
                    MessageItem keep = _items.FirstOrDefault(i => i.Key == anchor);
                    if (keep != null)
                    {
                        MessageList.UpdateLayout();
                        MessageList.ScrollIntoView(keep, ScrollIntoViewAlignment.Leading);
                    }
                    return;
                }
                int added = ApplyDiff(built);
                LoadThumbs(_items.ToList(), jid);

                if (_items.Count > 0 && (initial || added > 0))
                {
                    MessageItem last = _items[_items.Count - 1];
                    // o deslocamento so funciona depois de a lista ter layout
                    MessageList.UpdateLayout();
                    MessageList.ScrollIntoView(last);
                    IAsyncAction again = Dispatcher.RunAsync(CoreDispatcherPriority.Low, delegate
                    {
                        if (jid == _jid && _items.Count > 0) MessageList.ScrollIntoView(_items[_items.Count - 1]);
                    });
                }
            });
        }

        private void Older_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            if (_items.Count > 0) _anchorKey = _items.FirstOrDefault(i => !i.IsSeparator) != null ? _items.First(i => !i.IsSeparator).Key : _items[0].Key;
            _shown += MoreShown;
            _expanding = true;
            _key = null;
            Refresh();
        }

        private static string DayLabel(DateTime day)
        {
            if (day == DateTime.Today) return "HOJE";
            if (day == DateTime.Today.AddDays(-1)) return "ONTEM";
            return day.ToString("d MMM", new System.Globalization.CultureInfo("pt-PT")).ToUpperInvariant().Replace(".", string.Empty);
        }

        // ---- anexos ----

        private readonly Dictionary<string, BitmapImage> _thumbCache = new Dictionary<string, BitmapImage>();

        // as miniaturas descodificam-se depois de a lista aparecer, uma a uma, sem bloquear
        private async void LoadThumbs(List<MessageItem> items, string jid)
        {
            foreach (MessageItem item in items)
            {
                if (jid != _jid) return;
                if (!item.HasThumb) continue;
                try
                {
                    string cacheKey = item.Media.MediaKey;
                    BitmapImage bmp;
                    if (!_thumbCache.TryGetValue(cacheKey, out bmp))
                    {
                        byte[] bytes = Convert.FromBase64String(item.Media.Thumb);
                        using (InMemoryRandomAccessStream stream = new InMemoryRandomAccessStream())
                        {
                            await stream.WriteAsync(bytes.AsBuffer());
                            stream.Seek(0);
                            bmp = new BitmapImage();
                            await bmp.SetSourceAsync(stream);
                        }
                        if (_thumbCache.Count > 120) _thumbCache.Clear();
                        _thumbCache[cacheKey] = bmp;
                    }
                    item.Image = bmp;
                }
                catch (Exception ex)
                {
                    AppCore.Log.Warn("miniatura invalida", ex);
                }
            }
        }

        private bool _opening;

        private async void MessageList_ItemClick(object sender, ItemClickEventArgs e)
        {
            MessageItem item = e.ClickedItem as MessageItem;
            if (item == null || item.Media == null || _opening) return;

            _opening = true;
            string previous = StatusText.Text;
            try
            {
                if (item.Media.Kind == "audio")
                {
                    await PlayAudioAsync(item.Media);
                    return;
                }

                StatusText.Text = "a descarregar...";
                StorageFile file = await GetMediaFileAsync(item.Media);

                if (item.Media.Kind == "image")
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.DecodePixelWidth = 1000;
                    using (IRandomAccessStream stream = await file.OpenReadAsync())
                    {
                        await bmp.SetSourceAsync(stream);
                    }
                    ViewerImage.Source = bmp;
                    Viewer.Visibility = Visibility.Visible;
                }
                else
                {
                    // LaunchFileAsync devolve false (sem erro) quando nenhuma app trata esse tipo de ficheiro
                    bool opened = await Windows.System.Launcher.LaunchFileAsync(file);
                    if (!opened)
                    {
                        Windows.System.LauncherOptions options = new Windows.System.LauncherOptions();
                        options.DisplayApplicationPicker = true;
                        opened = await Windows.System.Launcher.LaunchFileAsync(file, options);
                    }
                    if (!opened)
                    {
                        string ext = System.IO.Path.GetExtension(file.Name);
                        StatusText.Text = "O telemóvel não tem nenhuma app que abra ficheiros " + ext + ". Instala um leitor (por exemplo, para PDF) e toca outra vez.";
                        AppCore.Log.Warn("sem app para " + ext);
                        return;
                    }
                }
                StatusText.Text = previous;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Falhou: " + ex.GetBaseException().Message;
                AppCore.Log.Warn("abrir anexo falhou", ex);
            }
            finally
            {
                _opening = false;
            }
        }

        // ---- audio ----

        private bool _playing;
        private string _playingKey;
        private string _statusBeforeAudio;

        // toca a nota de voz; tocar na mesma outra vez para. O Opus do WhatsApp e descodificado para WAV aqui.
        private async Task PlayAudioAsync(ZapMedia media)
        {
            if (_playing && _playingKey == media.MediaKey)
            {
                StopAudio();
                return;
            }
            StopAudio();

            StatusText.Text = "a descarregar...";
            StorageFile source = await GetMediaFileAsync(media);

            StorageFile playable = source;
            byte[] bytes = null;
            using (IRandomAccessStream read = await source.OpenReadAsync())
            {
                byte[] head = new byte[4];
                IBuffer buffer = await read.ReadAsync(head.AsBuffer(), 4, InputStreamOptions.None);
                head = buffer.ToArray();
                if (head.Length == 4 && head[0] == (byte)'O' && head[1] == (byte)'g' && head[2] == (byte)'g' && head[3] == (byte)'S')
                {
                    bytes = new byte[0];   // marca: e Ogg
                }
            }

            if (bytes != null)
            {
                StatusText.Text = "a preparar o audio...";
                StorageFolder folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync("media", CreationCollisionOption.OpenIfExists);
                string wavName = source.Name + ".wav";
                StorageFile cached = null;
                try
                {
                    cached = await folder.GetFileAsync(wavName);
                }
                catch (System.IO.FileNotFoundException)
                {
                }

                if (cached != null)
                {
                    playable = cached;
                }
                else
                {
                    IBuffer all = await FileIO.ReadBufferAsync(source);
                    byte[] ogg = all.ToArray();
                    byte[] wav = await Task.Run(() => OpusVoice.OggToWav(ogg));
                    playable = await folder.CreateFileAsync(wavName, CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteBytesAsync(playable, wav);
                }
            }

            IRandomAccessStream stream = await playable.OpenReadAsync();
            _statusBeforeAudio = ZapStatus();
            _playingKey = media.MediaKey;
            _playing = true;
            Player.SetSource(stream, bytes != null ? "audio/wav" : playable.ContentType);
            Player.Play();
            StatusText.Text = "a tocar... (toca na mensagem para parar)";
        }

        private string ZapStatus()
        {
            ZapClient client = AppCore.Client;
            return StateLight.Words(client);
        }

        private void StopAudio()
        {
            if (!_playing) return;
            _playing = false;
            _playingKey = null;
            Player.Stop();
            StatusText.Text = _statusBeforeAudio ?? ZapStatus();
        }

        private void Player_MediaEnded(object sender, RoutedEventArgs e)
        {
            _playing = false;
            _playingKey = null;
            StatusText.Text = _statusBeforeAudio ?? ZapStatus();
        }

        private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e)
        {
            _playing = false;
            _playingKey = null;
            StatusText.Text = "Nao consegui tocar o audio: " + e.ErrorMessage;
            AppCore.Log.Warn("audio falhou: " + e.ErrorMessage);
        }

        private void Viewer_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            Viewer.Visibility = Visibility.Collapsed;
            ViewerImage.Source = null;
        }

        // descarrega uma vez; da segunda abre o ficheiro que ja esta guardado
        private static async Task<StorageFile> GetMediaFileAsync(ZapMedia media)
        {
            StorageFolder folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync("media", CreationCollisionOption.OpenIfExists);
            string name = SafeName(media.MediaKey) + Extension(media);

            try
            {
                return await folder.GetFileAsync(name);
            }
            catch (System.IO.FileNotFoundException)
            {
            }

            byte[] bytes = await AppCore.Client.DownloadMediaAsync(media);
            StorageFile file = await folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBytesAsync(file, bytes);
            return file;
        }

        private static string SafeName(string key)
        {
            char[] chars = key.Replace('/', '_').Replace('+', '-').Replace("=", string.Empty).ToCharArray();
            return new string(chars, 0, Math.Min(chars.Length, 24));
        }

        private static string Extension(ZapMedia media)
        {
            if (!string.IsNullOrEmpty(media.FileName))
            {
                string ext = System.IO.Path.GetExtension(media.FileName);
                if (!string.IsNullOrEmpty(ext) && ext.Length <= 8) return ext.ToLowerInvariant();
            }
            string mime = (media.MimeType ?? string.Empty).ToLowerInvariant();
            if (mime.Contains("png")) return ".png";
            if (mime.Contains("pdf")) return ".pdf";
            if (mime.Contains("mp4")) return ".mp4";
            if (mime.Contains("ogg")) return ".ogg";
            if (mime.Contains("mpeg")) return ".mp3";
            if (mime.Contains("aac")) return ".aac";
            switch (media.Kind)
            {
                case "image": return ".jpg";
                case "video": return ".mp4";
                case "audio": return ".ogg";
                default: return ".bin";
            }
        }

        // ---- enviar foto ----

        private async void Photo_Click(object sender, RoutedEventArgs e)
        {
            Windows.Storage.Pickers.FileOpenPicker picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.ViewMode = Windows.Storage.Pickers.PickerViewMode.Thumbnail;
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary;
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".png");
            Windows.Storage.StorageFile file = await picker.PickSingleFileAsync();   // UWP: the picker returns here, no app restart
            if (file == null) return;
            try
            {
                await PhotoPrep.PrepareAsync(file, _jid);
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("foto: nao consegui preparar", ex);
                return;
            }
            SendPendingPhoto();
        }

        /// <summary>Envia a foto que ficou preparada (Outbox), se for desta conversa. Chamada ao voltar do seletor.</summary>
        public async void SendPendingPhoto()
        {
            if (!Outbox.Ready || Outbox.Jid != _jid) return;
            Outbox.Ready = false;
            string jid = _jid;
            int width = Outbox.Width, height = Outbox.Height;
            StatusText.Text = "a enviar a foto...";

            try
            {
                ZapClient client = AppCore.Client;
                // a app pode ter acabado de reabrir: espera ate 20 s pela ligacao
                for (int i = 0; i < 40 && !(client != null && client.IsSocketConnected); i++)
                {
                    await Task.Delay(500);
                    client = AppCore.Client;
                }
                if (client == null || !client.IsSocketConnected) throw new InvalidOperationException("sem ligação ao WhatsApp");

                byte[] main = await PhotoPrep.ReadAsync(Outbox.MainFile);
                byte[] thumb = await PhotoPrep.ReadAsync(Outbox.ThumbFile);
                await Task.Run(() => client.SendPhotoAsync(jid, main, thumb, width, height, null));
                StatusText.Text = StateLight.Words(client);
                Refresh();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Falhou o envio da foto: " + ex.GetBaseException().Message;
                AppCore.Log.Warn("foto: envio falhou", ex);
            }
        }

        // ---- responder (citar) ----

        private ZapMessage _replyTo;

        // segurar numa bolha abre o menu com "responder"
        private void Bubble_Holding(object sender, Windows.UI.Xaml.Input.HoldingRoutedEventArgs e)
        {
            if (e.HoldingState != Windows.UI.Input.HoldingState.Started) return;
            FrameworkElement element = sender as FrameworkElement;
            MessageItem item = element != null ? element.DataContext as MessageItem : null;
            if (item == null || item.Source == null || item.IsSeparator) return;

            MenuFlyout menu = new MenuFlyout();
            ZapMessage source = item.Source;
            if (source.Deleted) return;
            MenuFlyoutItem reply = new MenuFlyoutItem { Text = "responder" };
            string who = item.FromMe ? "Tu" : (!string.IsNullOrEmpty(item.SenderName) ? item.SenderName : AppCore.Client.Chats.DisplayName(_jid));
            reply.Click += delegate { StartReply(source, who); };
            menu.Items.Add(reply);

            if (!Demo.On)
            {
                MenuFlyoutSubItem react = new MenuFlyoutSubItem { Text = "reagir" };
                foreach (string emoji in new[] { "👍", "❤️", "😂", "😮", "😢", "🙏" })
                {
                    string chosen = emoji;
                    MenuFlyoutItem one = new MenuFlyoutItem { Text = emoji, FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI Emoji") };
                    one.Click += delegate { Change(source, "a reagir...", c => c.ReactAsync(source, chosen)); };
                    react.Items.Add(one);
                }
                if (!string.IsNullOrEmpty(source.Reactions) && source.Reactions.Contains(AppCore.Client.MyJid + "="))
                {
                    MenuFlyoutItem none = new MenuFlyoutItem { Text = "tirar a reação" };
                    none.Click += delegate { Change(source, "a tirar a reação...", c => c.ReactAsync(source, string.Empty)); };
                    react.Items.Add(none);
                }
                menu.Items.Add(react);
            }

            string plain = source.Media != null ? source.Media.Caption : source.Text;
            if (!string.IsNullOrEmpty(plain))
            {
                MenuFlyoutItem copy = new MenuFlyoutItem { Text = "copiar" };
                copy.Click += delegate
                {
                    Windows.ApplicationModel.DataTransfer.DataPackage package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                    package.SetText(plain);
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                };
                menu.Items.Add(copy);
            }

            if (source.FromMe && !Demo.On)
            {
                // WhatsApp takes an edit for 15 minutes after the message was sent
                bool fresh = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - source.Timestamp < 15 * 60;
                if (fresh && source.Media == null)
                {
                    MenuFlyoutItem edit = new MenuFlyoutItem { Text = "editar" };
                    edit.Click += delegate { StartEdit(source); };
                    menu.Items.Add(edit);
                }
                MenuFlyoutItem delete = new MenuFlyoutItem { Text = "apagar para todos" };
                delete.Click += delegate { Change(source, "a apagar...", c => c.DeleteForEveryoneAsync(source)); };
                menu.Items.Add(delete);
            }
            menu.ShowAt(element);
            e.Handled = true;
        }

        // a reaction, an edit or a deletion: sent off the UI thread, and the page says so if WhatsApp refuses it
        private async void Change(ZapMessage source, string doing, Func<ZapClient, Task> act)
        {
            ZapClient client = AppCore.Client;
            if (client == null || !client.IsSocketConnected) { StatusText.Text = "Sem ligação ao WhatsApp."; return; }
            StatusText.Text = doing;
            try
            {
                await Task.Run(() => act(client));
                StatusText.Text = StateLight.Words(client);
                Refresh();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Não deu: " + ex.GetBaseException().Message;
                AppCore.Log.Warn("conversa: " + doing + " falhou", ex);
            }
        }

        // ---- editar ----

        private ZapMessage _editing;

        private void StartEdit(ZapMessage source)
        {
            ClearReply();
            _editing = source;
            ReplyWho.Text = "a editar";
            ReplyText.Text = source.Text ?? string.Empty;
            ReplyBar.Visibility = Visibility.Visible;
            InputBox.Text = source.Text ?? string.Empty;
            InputBox.SelectionStart = InputBox.Text.Length;
            InputBox.Focus(FocusState.Programmatic);
        }

        // ---- enviar ficheiro ----

        private const int MaxFileBytes = 48 * 1024 * 1024;   // the whole file is in memory while it is encrypted and sent

        private async void File_Click(object sender, RoutedEventArgs e)
        {
            if (Demo.On) return;
            Windows.Storage.Pickers.FileOpenPicker picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.ViewMode = Windows.Storage.Pickers.PickerViewMode.List;
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
            picker.FileTypeFilter.Add("*");
            StorageFile file = await picker.PickSingleFileAsync();
            if (file == null) return;
            string jid = _jid;
            try
            {
                Windows.Storage.FileProperties.BasicProperties size = await file.GetBasicPropertiesAsync();
                if (size.Size > MaxFileBytes) { StatusText.Text = "Ficheiro grande demais (máximo 48 MB)."; return; }
                ZapClient client = AppCore.Client;
                if (client == null || !client.IsSocketConnected) { StatusText.Text = "Sem ligação ao WhatsApp."; return; }
                StatusText.Text = "a enviar " + file.Name + "...";
                IBuffer buffer = await FileIO.ReadBufferAsync(file);
                byte[] data = buffer.ToArray();
                string name = file.Name, mime = file.ContentType;
                await Task.Run(() => client.SendFileAsync(jid, data, name, mime, null));
                StatusText.Text = StateLight.Words(client);
                Refresh();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Falhou o envio do ficheiro: " + ex.GetBaseException().Message;
                AppCore.Log.Warn("ficheiro: envio falhou", ex);
            }
        }

        private void StartReply(ZapMessage source, string who)
        {
            if (_editing != null) ClearReply();
            _replyTo = source;
            ReplyWho.Text = who;
            ReplyText.Text = string.IsNullOrEmpty(source.Text) ? "mensagem" : source.Text;
            ReplyBar.Visibility = Visibility.Visible;
            InputBox.Focus(FocusState.Programmatic);
        }

        private void CancelReply_Click(object sender, RoutedEventArgs e)
        {
            ClearReply();
        }

        private void ClearReply()
        {
            _replyTo = null;
            if (_editing != null) { _editing = null; InputBox.Text = string.Empty; }
            ReplyBar.Visibility = Visibility.Collapsed;
        }

        private async void DeleteChat_Click(object sender, RoutedEventArgs e)
        {
            string jid = _jid;
            if (Demo.On || jid == null) return;
            bool yes = false;
            Windows.UI.Popups.MessageDialog dialog = new Windows.UI.Popups.MessageDialog("A conversa é apagada deste telemóvel. O WhatsApp principal não é afetado.", "Apagar conversa?");
            dialog.Commands.Add(new Windows.UI.Popups.UICommand("apagar", delegate { yes = true; }));
            dialog.Commands.Add(new Windows.UI.Popups.UICommand("cancelar"));
            dialog.CancelCommandIndex = 1;
            await dialog.ShowAsync();
            if (!yes) return;
            AppCore.Client.Chats.RemoveChat(jid);
            if (Frame.CanGoBack) Frame.GoBack();
        }

        private async void SendButton_Click(object sender, RoutedEventArgs e)
        {
            string text = InputBox.Text.Trim();
            if (text.Length == 0) return;

            if (_editing != null)
            {
                ZapMessage edited = _editing;
                _editing = null;
                ReplyBar.Visibility = Visibility.Collapsed;
                InputBox.Text = string.Empty;
                if (text != edited.Text) Change(edited, "a editar...", c => c.EditTextAsync(edited, text));
                return;
            }

            InputBox.Text = string.Empty;
            SendButton.IsEnabled = false;
            string jid = _jid;
            ZapMessage replyTo = _replyTo;
            ClearReply();
            try
            {
                await Task.Run(() => AppCore.Client.SendTextAsync(jid, text, replyTo));
            }
            catch (Exception ex)
            {
                StatusText.Text = "Falhou o envio: " + ex.Message;
                InputBox.Text = text;
            }
            UpdateSendState();
            Refresh();   // a mensagem enviada aparece logo, sem esperar pelo aviso do armazem
        }
    }
}
