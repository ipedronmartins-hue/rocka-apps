using System;
using System.Collections.Generic;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Loja
{
    // The apps of the set, from the releases on GitHub: touch to download and install, touch again when a new version is there.
    public sealed partial class MainPage : Page
    {
        private bool _loading, _looking;

        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
            Loaded += async (s, e) =>
            {
                // back from the system's installer: what is installed may have changed
                Window.Current.Activated -= Back; Window.Current.Activated += Back;
                if (List.ItemsSource != null) return;
                try { await Store.CleanAsync(); } catch (Exception) { }
                Load();
            };
            Unloaded += (s, e) => { Window.Current.Activated -= Back; };
        }

        private async void Back(object sender, WindowActivatedEventArgs e)
        {
            List<Entry> list = List.ItemsSource as List<Entry>;
            if (_looking || list == null || e.WindowActivationState == CoreWindowActivationState.Deactivated) return;
            _looking = true;
            try { await Store.ReadInstalledAsync(list); Count(list); } catch (Exception) { }
            _looking = false;
        }

        private async void Load()
        {
            if (_loading) return;
            _loading = true;
            Busy.Visibility = Visibility.Visible;
            Say(string.Empty);
            try
            {
                List<Entry> list = await Store.LoadAsync();
                List.ItemsSource = list;
                if (Store.OldCopy != null) Say(Rocka.Lang.L("Esta é a última lista guardada. ") + Store.OldCopy);
                else Count(list);
            }
            catch (Exception ex) { Say(ex is InvalidOperationException ? ex.Message : Rocka.Falhas.Say(ex)); }
            Busy.Visibility = Visibility.Collapsed;
            _loading = false;
        }

        private void Count(List<Entry> list)
        {
            if (Store.OldCopy != null) return;
            int n = 0; foreach (Entry e in list) if (e.Outdated) n++;
            Say(list.Count == 0 ? Rocka.Lang.L("Ainda não há apps publicadas.") : n == 0 ? Rocka.Lang.L("As tuas apps estão atualizadas.") : n == 1 ? Rocka.Lang.L("1 app para atualizar") : n + Rocka.Lang.L(" apps para atualizar"));
        }

        // above the list, and no space taken when there is nothing to say
        private void Say(string text)
        {
            Status.Text = text;
            Status.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) { Load(); }

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            Entry entry = (sender as FrameworkElement).DataContext as Entry;
            if (entry == null || entry.Busy) return;
            // one at a time: the phone's installer takes one package at a time
            foreach (Entry other in List.ItemsSource as List<Entry> ?? new List<Entry>()) if (other.Busy) { entry.Note = Rocka.Lang.L("Espera que a outra app acabe de descarregar."); return; }
            await Store.InstallAsync(entry);
        }
    }
}
