using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    public sealed partial class ChatsPage : Page
    {
        private const int MaxChats = 100;

        private volatile bool _refreshPending;

        public ChatsPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = NavigationCacheMode.Required;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            if (Demo.On)
            {
                Lists demo = new Lists();
                foreach (ChatItem c in Demo.Chats()) demo.Main.Add(c);
                demo.Archived.Add(Demo.Chats()[7]);
                Show(demo);
                Light.Fill = new Windows.UI.Xaml.Media.SolidColorBrush(StateLight.Green);
                StatusText.Text = string.Empty;
                return;
            }
            ZapClient client = AppCore.Client;
            client.Chats.Changed += OnChatsChanged;
            client.StatusChanged += OnStatusChanged;
            client.PairedChanged += OnPairedChanged;
            AvatarCache.Updated += OnChatsChanged;   // chegou uma foto: atualiza a lista (com o mesmo limite de frequencia)
            Refresh();
            ShowStatus(client);
        }

        // "desligado" diz o que fazer: tocar na linha religa
        private static bool SessionEnded(ZapClient client)
        {
            return client != null && client.State == ZapState.Disconnected
                && client.StatusText != null && client.StatusText.Contains("terminou esta sess");
        }

        private StateLight _light;

        // the light shows the state; words are kept for what a light cannot say
        private void ShowStatus(ZapClient client)
        {
            if (_light == null) _light = new StateLight(Light);
            _light.Show(client);
            StatusText.Text = StatusLine(client);
        }

        private static string StatusLine(ZapClient client)
        {
            if (client == null) return string.Empty;
            if (SessionEnded(client)) return "o telemóvel principal terminou esta sessão · toca aqui para emparelhar de novo";
            return StateLight.Words(client);
        }

        // the bar under the title grows and changes tone with each page, as in the Social Hub
        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            Windows.UI.Xaml.Media.Animation.Storyboard sb = new Windows.UI.Xaml.Media.Animation.Storyboard();
            Windows.UI.Xaml.Media.Animation.ColorAnimation color = new Windows.UI.Xaml.Media.Animation.ColorAnimation
            {
                From = Windows.UI.Color.FromArgb(255, 130, 240, 170),
                To = StateLight.Green,
                Duration = new Duration(TimeSpan.FromMilliseconds(420)),
                EnableDependentAnimation = true
            };
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(color, AccentBrush);
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(color, "Color");
            Windows.UI.Xaml.Media.Animation.DoubleAnimation width = new Windows.UI.Xaml.Media.Animation.DoubleAnimation
            {
                From = 22,
                To = 76,
                Duration = new Duration(TimeSpan.FromMilliseconds(380)),
                EnableDependentAnimation = true,
                EasingFunction = new Windows.UI.Xaml.Media.Animation.CubicEase { EasingMode = Windows.UI.Xaml.Media.Animation.EasingMode.EaseOut }
            };
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(width, AccentBar);
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(width, "Width");
            sb.Children.Add(color);
            sb.Children.Add(width);
            sb.Begin();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            AvatarCache.Updated -= OnChatsChanged;
            ZapClient client = AppCore.Client;
            if (client != null)
            {
                client.Chats.Changed -= OnChatsChanged;
                client.StatusChanged -= OnStatusChanged;
                client.PairedChanged -= OnPairedChanged;
            }
        }

        // a sessao terminou (no telemovel principal ou aqui): volta ao emparelhamento
        private void OnPairedChanged()
        {
            IAsyncAction ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, delegate
            {
                if (AppCore.Client.IsPaired) return;
                Task clear = AvatarCache.ClearAsync();   // as fotos pertencem a conta que acabou de sair
                Show(new Lists());
                Frame.Navigate(typeof(PairPage));
                Frame.BackStack.Clear();
            });
        }

        private void OnChatsChanged()
        {
            // no maximo uma atualizacao a cada poucos segundos: durante a sincronizacao chegam centenas de lotes
            if (_refreshPending) return;
            _refreshPending = true;
            Task.Run(async delegate
            {
                Lists built = null;
                try
                {
                    // com a sincronizacao a decorrer chegam centenas de lotes: espera mais; fora disso a lista acompanha quase em direto
                    ZapClient c = AppCore.Client;
                    await Task.Delay(c != null && c.IsSyncing ? 2000 : 350).ConfigureAwait(false);
                    built = BuildLists();
                }
                catch (Exception ex)
                {
                    AppCore.Log.Warn("lista: falhou a reconstruir", ex);
                }

                // mesmo com erro, a marca largava-se aqui: antes, uma falha deixava a lista sem nunca mais atualizar
                IAsyncAction ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Low, delegate
                {
                    _refreshPending = false;
                    if (built != null) Show(built);
                });
            });
        }

        private void OnStatusChanged()
        {
            IAsyncAction ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, delegate
            {
                ShowStatus(AppCore.Client);
            });
        }

        private void Refresh()
        {
            Show(BuildLists());
        }

        private sealed class Lists
        {
            public List<ChatItem> Main = new List<ChatItem>();
            public List<ChatItem> Archived = new List<ChatItem>();
        }

        // a pagina "conversas" e a pagina "arquivadas"
        private Lists BuildLists()
        {
            ChatStore store = AppCore.Client.Chats;
            IList<ZapChat> all = store.GetChats(true);
            Lists lists = new Lists();
            foreach (ZapChat chat in all.Where(c => !c.Archived).Take(MaxChats)) lists.Main.Add(NewItem(store, chat));
            foreach (ZapChat chat in all.Where(c => c.Archived).Take(MaxChats)) lists.Archived.Add(NewItem(store, chat));
            return lists;
        }

        // troca a lista de uma vez (uma so passagem de layout) em vez de limpar e acrescentar item a item
        private List<ChatItem> _lastBuilt = new List<ChatItem>();
        private List<ChatItem> _lastArchived = new List<ChatItem>();

        private void Search_Click(object sender, RoutedEventArgs e)
        {
            if (SearchBox.Visibility == Visibility.Visible)
            {
                SearchBox.Text = string.Empty;
                SearchBox.Visibility = Visibility.Collapsed;
                StatusRow.Visibility = Visibility.Visible;
            }
            else
            {
                SearchBox.Visibility = Visibility.Visible;
                StatusRow.Visibility = Visibility.Collapsed;
                SearchBox.Focus(FocusState.Programmatic);
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter();
        }

        // filtra pelo nome ou pelo inicio da ultima mensagem
        private static List<ChatItem> Filter(List<ChatItem> source, string q)
        {
            if (q.Length == 0) return source;
            return source.Where(i => (i.Name ?? string.Empty).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                                  || (i.Preview ?? string.Empty).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
        }

        private readonly System.Collections.ObjectModel.ObservableCollection<ChatItem> _mainItems = new System.Collections.ObjectModel.ObservableCollection<ChatItem>();
        private readonly System.Collections.ObjectModel.ObservableCollection<ChatItem> _archivedItems = new System.Collections.ObjectModel.ObservableCollection<ChatItem>();

        // brings a collection to the new list changing only the rows that differ: a list replaced as a whole is redrawn, photos and all
        private static void ApplyDiff(System.Collections.ObjectModel.ObservableCollection<ChatItem> target, List<ChatItem> built)
        {
            for (int i = 0; i < built.Count; i++)
            {
                if (i < target.Count)
                {
                    if (target[i].Key != built[i].Key) target[i] = built[i];
                }
                else target.Add(built[i]);
            }
            while (target.Count > built.Count) target.RemoveAt(target.Count - 1);
        }

        private void ApplyFilter()
        {
            string q = (SearchBox.Text ?? string.Empty).Trim();
            if (q.Length == 0)
            {
                ApplyDiff(_mainItems, _lastBuilt);
                ApplyDiff(_archivedItems, _lastArchived);
                if (!object.ReferenceEquals(ChatList.ItemsSource, _mainItems)) ChatList.ItemsSource = _mainItems;
                if (!object.ReferenceEquals(ArchivedList.ItemsSource, _archivedItems)) ArchivedList.ItemsSource = _archivedItems;
            }
            else
            {
                ChatList.ItemsSource = Filter(_lastBuilt, q);
                ArchivedList.ItemsSource = Filter(_lastArchived, q);
            }
        }

        private void Show(Lists lists)
        {
            _lastBuilt = lists.Main;
            _lastArchived = lists.Archived;
            ApplyFilter();
            EmptyText.Visibility = lists.Main.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ArchivedEmptyText.Visibility = lists.Archived.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            // as fotos que faltam pedem-se devagar, so das primeiras conversas
            if (!Demo.On) AvatarCache.Request(lists.Main.Take(30).Concat(lists.Archived.Take(10)).Select(i => i.Jid), AppCore.Client);
        }

        private static ChatItem NewItem(ChatStore store, ZapChat chat)
        {
            ChatItem item = ChatItem.From(chat, store.DisplayName(chat.Jid), store.ColorSlot(chat.Jid));
            item.PhotoPath = AvatarCache.PathFor(chat.Jid);
            return item;
        }

        private void ChatList_ItemClick(object sender, ItemClickEventArgs e)
        {
            ChatItem item = e.ClickedItem as ChatItem;
            if (item != null) Frame.Navigate(typeof(ChatPage), item.Jid);
        }

        // segurar numa conversa: fixar e arquivar (so neste telemovel)
        private void Row_Holding(object sender, Windows.UI.Xaml.Input.HoldingRoutedEventArgs e)
        {
            if (e.HoldingState != Windows.UI.Input.HoldingState.Started) return;
            FrameworkElement element = sender as FrameworkElement;
            ChatItem item = element != null ? element.DataContext as ChatItem : null;
            if (item == null) return;

            ChatStore store = AppCore.Client.Chats;
            string jid = item.Jid;
            MenuFlyout menu = new MenuFlyout();

            if (!item.Archived)
            {
                MenuFlyoutItem pin = new MenuFlyoutItem { Text = item.Pinned ? "desafixar" : "fixar no topo" };
                bool pinTo = !item.Pinned;
                pin.Click += delegate { store.SetPinned(jid, pinTo); Show(BuildLists()); };
                menu.Items.Add(pin);
            }
            MenuFlyoutItem archive = new MenuFlyoutItem { Text = item.Archived ? "desarquivar" : "arquivar" };
            bool archiveTo = !item.Archived;
            archive.Click += delegate
            {
                store.SetArchived(jid, archiveTo);
                Show(BuildLists());
            };
            menu.Items.Add(archive);

            MenuFlyoutItem delete = new MenuFlyoutItem { Text = "apagar conversa" };
            delete.Click += async delegate
            {
                if (!await ConfirmAsync("A conversa com \"" + item.Name + "\" é apagada deste telemóvel. O WhatsApp principal não é afetado.", "Apagar conversa?", "apagar")) return;
                store.RemoveChat(jid);
                Show(BuildLists());
            };
            menu.Items.Add(delete);
            menu.ShowAt(element);
            e.Handled = true;
        }

        private async void StatusText_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;

            if (SessionEnded(client))
            {
                // religar nao adianta: o WhatsApp principal removeu este aparelho. E preciso emparelhar outra vez (QR ou codigo)
                bool yes = false;
                Windows.UI.Popups.MessageDialog dialog = new Windows.UI.Popups.MessageDialog(
                    "O WhatsApp principal removeu este aparelho. Para voltar a usar, é preciso emparelhar outra vez. Isto apaga o que está guardado neste telemóvel (as conversas voltam a sincronizar depois).");
                dialog.Commands.Add(new Windows.UI.Popups.UICommand("emparelhar", delegate { yes = true; }));
                dialog.Commands.Add(new Windows.UI.Popups.UICommand("cancelar"));
                await dialog.ShowAsync();
                if (!yes) return;

                try
                {
                    await client.DisconnectAsync();
                    await AppCore.Folder.DeleteAllAsync();
                    AppCore.ResetStart();
                    Frame.Navigate(typeof(StartPage));
                    Frame.BackStack.Clear();
                }
                catch (Exception ex)
                {
                    AppCore.Log.Warn("emparelhar de novo falhou", ex);
                    StatusText.Text = "Não consegui limpar: " + ex.GetBaseException().Message;
                }
                return;
            }

            if (client.IsPaired && !client.IsSocketConnected) Reconnect_Click(sender, null);
        }

        // religa a mao: refaz a ligacao ao WhatsApp e a lista
        private void Reconnect_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            if (_light == null) _light = new StateLight(Light);
            _light.Show(StateLight.Amber, true);
            StatusText.Text = string.Empty;
            Task ignore = client.ConnectAsync();
            Refresh();
        }

        private static async Task<bool> ConfirmAsync(string text, string title, string yesLabel)
        {
            bool yes = false;
            Windows.UI.Popups.MessageDialog dialog = new Windows.UI.Popups.MessageDialog(text, title);
            dialog.Commands.Add(new Windows.UI.Popups.UICommand(yesLabel, delegate { yes = true; }));
            dialog.Commands.Add(new Windows.UI.Popups.UICommand("cancelar"));
            dialog.CancelCommandIndex = 1;
            await dialog.ShowAsync();
            return yes;
        }

        // starts a conversation with a phone number: digits only, with the country code (9 digits are taken as Portuguese)
        private async void New_Click(object sender, RoutedEventArgs e)
        {
            TextBox box = new TextBox { PlaceholderText = "ex.: 351912345678", InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.TelephoneNumber) } } };
            ContentDialog dialog = new ContentDialog
            {
                Title = "Nova conversa",
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = "Escreve o número de telefone, com o indicativo do país.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) },
                        box
                    }
                },
                PrimaryButtonText = "abrir",
                SecondaryButtonText = "cancelar"
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            string digits = new string((box.Text ?? string.Empty).Where(char.IsDigit).ToArray());
            if (digits.StartsWith("00")) digits = digits.Substring(2);
            if (digits.Length == 9) digits = "351" + digits;
            if (digits.Length < 8 || digits.Length > 15)
            {
                await new Windows.UI.Popups.MessageDialog("Esse número não parece válido. Usa só algarismos, com o indicativo (por exemplo 351912345678).", "Número inválido").ShowAsync();
                return;
            }
            Frame.Navigate(typeof(ChatPage), digits + "@s.whatsapp.net");
        }

        private void Diag_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(DiagPage));
        }
    }
}
