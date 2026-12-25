using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Fundos
{
    public sealed class Feito { internal StorageFile F; public BitmapImage Imagem { get; internal set; } public string Onde { get; internal set; } public Visibility Tem { get { return Onde.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } } public override string ToString() { return Rocka.Lingua.T("fundo", "background") + " " + Onde; } }

    public sealed partial class MainPage : Page
    {
        private bool _busy; private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        public MainPage() { this.InitializeComponent(); Head.AppName = T("Fundos", "Backgrounds"); PhotoButton.Label = T("fotografia", "photo"); DrawButton.Label = T("desenhar", "draw"); LookButton.Label = T("aspeto e agradecimentos", "look and thanks"); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            Windows.Graphics.Display.DisplayInformation.AutoRotationPreferences = Windows.Graphics.Display.DisplayOrientations.Portrait;
            try
            {
#if DEBUG
                await Provas.FazerAsync();
#endif
                await Fundo.LimparAsync(); await ShowAsync((e.NavigationMode == NavigationMode.Back ? AjustarPage.Dito : null) ?? ""); AjustarPage.Dito = null;
            }
            catch (Exception ex) { Rocka.Falhas.Write("fundos", ex, "start"); SayText.Text = Rocka.Falhas.Say(ex); }
        }

        private async Task ShowAsync(string say)
        {
            List<Feito> l = new List<Feito>(); ApplicationDataContainer s = ApplicationData.Current.LocalSettings;
            foreach (StorageFile f in await Fundo.FeitosAsync()) { bool a = s.Values["inicio"] as string == f.Name, b = s.Values["bloqueio"] as string == f.Name; l.Add(new Feito { F = f, Imagem = new BitmapImage(new Uri("ms-appdata:///local/feitos/" + f.Name)) { DecodePixelWidth = 220 }, Onde = a && b ? T("início e bloqueio", "start and lock") : a ? T("início", "start") : b ? T("bloqueio", "lock") : "" }); }
            Rows.ItemsSource = l; SayText.Text = say.Length > 0 ? say : l.Count > 0 ? T("Toca num fundo para o usares outra vez.", "Touch a background to use it again.") : T("Faz fundos para o ecrã inicial e o de bloqueio.\n\nToca em fotografia para usares uma tua, ou em desenhar para fazeres um a partir de duas cores.", "Make backgrounds for the start and lock screens.\n\nTouch photo to use one of yours, or draw to make one from two colours.");
        }

        private async void Photo_Click(object sender, RoutedEventArgs e)
        {
#if DEBUG
            if (Rocka.Ui.Retratos.On) { Fundo.Foto = await StorageFile.GetFileFromPathAsync(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "fotos", "a.jpg")); Frame.Navigate(typeof(AjustarPage)); return; }
#endif
            if (_busy) return; _busy = true;
            try { FileOpenPicker p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail }; foreach (string x in new[] { ".jpg", ".jpeg", ".png", ".bmp" }) p.FileTypeFilter.Add(x); StorageFile f = await p.PickSingleFileAsync(); if (f != null) { Fundo.Foto = f; Frame.Navigate(typeof(AjustarPage)); } }
            catch (Exception ex) { Rocka.Falhas.Write("fundos", ex, "pick"); SayText.Text = Rocka.Falhas.Say(ex); }
            finally { _busy = false; }
        }
        private void Draw_Click(object sender, RoutedEventArgs e) { if (_busy) return; Fundo.Foto = null; Frame.Navigate(typeof(AjustarPage)); }
        private void Look_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        private void Row_Click(object sender, ItemClickEventArgs e)
        {
            Feito f = (Feito)e.ClickedItem; MenuFlyout m = new MenuFlyout(); Action<string, Func<Task<string>>> add = (t, what) => { MenuFlyoutItem i = new MenuFlyoutItem { Text = t }; i.Click += async (a, b) => await DoAsync(what); m.Items.Add(i); };
            add(T("pôr no ecrã inicial", "set on the start screen"), () => Fundo.PorAsync(f.F, true, false)); add(T("pôr no ecrã de bloqueio", "set on the lock screen"), () => Fundo.PorAsync(f.F, false, true)); add(T("pôr nos dois", "set on both"), () => Fundo.PorAsync(f.F, true, true)); add(T("guardar numa pasta", "save to a folder"), () => Fundo.CopiarAsync(f.F));
            add(T("apagar", "delete"), async () => { MessageDialog d = new MessageDialog(f.Onde.Length > 0 ? T("Este fundo está em uso. Se o apagares, o telemóvel pode ficar sem imagem nesse ecrã.", "This background is in use. If you delete it, the phone may be left without a picture on that screen.") : T("Apagar este fundo?", "Delete this background?")); d.Commands.Add(new UICommand(T("apagar", "delete"), null, 1)); d.Commands.Add(new UICommand(T("cancelar", "cancel"), null, 0)); d.CancelCommandIndex = 1; IUICommand c = await d.ShowAsync(); if (c != null && c.Id != null && (int)c.Id == 1) await Fundo.ApagarAsync(f.F); return ""; });
            m.ShowAt((FrameworkElement)Rows.ContainerFromItem(f) ?? Rows);
        }
        private async Task DoAsync(Func<Task<string>> what) { if (_busy) return; _busy = true; try { await ShowAsync(await what()); } catch (Exception ex) { Rocka.Falhas.Write("fundos", ex, "do"); SayText.Text = Rocka.Falhas.Say(ex); } finally { _busy = false; } }
    }
}
