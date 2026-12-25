using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Som
{
    // The first tab ("ouvir": what was left halfway, the new episodes, what was heard) and the podcasts.
    public sealed partial class MainPage
    {
        // ---- ouvir ----

        private int _homeRun;

        private async void LoadHome()
        {
            int run = ++_homeRun;
            List<Escuta.Heard> all;
            try { all = await Escuta.ListAsync(); }
            catch (Exception ex) { HomeStatus.Visibility = Visibility.Visible; HomeStatus.Text = Rocka.Falhas.Say(ex); return; }
            if (run != _homeRun) return;
            List<Track> go = new List<Track>();
            foreach (Escuta.Heard h in all.Where(x => x.Track.Kind == Kind.Episode && !x.Done && x.At >= 5).Take(6))
            {
                Track t = Track.FromJson(h.Track.ToJson());
                if (h.Length > h.At) { t.Note = Rocka.Lang.L("faltam") + " " + Math.Max(1, (int)((h.Length - h.At) / 60)) + " min"; t.Length = null; }
                go.Add(t);
            }
            List<Track> old = all.Where(x => !go.Any(g => g.Kind == x.Track.Kind && g.Id == x.Track.Id)).Select(x => x.Track).Take(15).ToList();
            Fill(GoTitle, GoList, go);
            Fill(OldTitle, OldList, old);
            try
            {
                List<Track> saved = await Podcasts.SavedAsync();
                if (run != _homeRun) return;
                Fill(KeptTitle, KeptList, saved);
            }
            catch (Exception ex) { Rocka.Falhas.Write("guardados", ex, null); }
            HomeStatus.Visibility = go.Count + old.Count + (KeptList.Items.Count) == 0 ? Visibility.Visible : Visibility.Collapsed;
            HomeStatus.Text = go.Count + old.Count == 0 ? Rocka.Lang.L("O que ouvires aparece aqui, para continuares onde ficaste. Começa por uma rádio, um podcast ou as tuas músicas.") : string.Empty;
            try
            {
                List<Track> fresh = await Podcasts.FreshAsync();
                if (run != _homeRun) return;
                Fill(NewTitle, NewList, fresh.Where(f => !all.Any(h => h.Track.Kind == Kind.Episode && h.Track.Id == f.Id)).Take(8).ToList());
                if (NewList.Visibility == Visibility.Visible) HomeStatus.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex) { Rocka.Falhas.Write("novos", ex, null); }
        }

        private static void Fill(TextBlock title, ListView list, List<Track> tracks)
        {
            list.ItemsSource = tracks;
            title.Visibility = list.Visibility = tracks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- podcasts: the followed ones, or a search; and the episodes of one ----

        private Track _show;              // the podcast that is open, or null
        private bool _found;              // the list is a search's
        private List<Track> _shows;       // the list behind the open podcast
        private bool _follows;

        private async void LoadShows()
        {
            await RunAsync(PodStatus, async () =>
            {
                List<Track> list = await Podcasts.FollowedAsync();
                if (_show != null || _found) return;
                PodList.ItemsSource = list;
                if (list.Count == 0) PodStatus.Text = Rocka.Lang.L("Procura um podcast pelo nome ou por um tema e segue-o. Os episódios novos aparecem em \"ouvir\".");
            }, true);
        }

        private void PodBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            PodList.Focus(FocusState.Programmatic);
            SearchPods(PodBox.Text);
        }

        /// <summary>From the Cortana, or the tests: a podcast search, already done.</summary>
        public void AskPodcast(string words)
        {
            _found = true;   // the followed ones do not need to come first
            Tabs.SelectedItem = PodTab;
            PodBox.Text = words ?? string.Empty;
            SearchPods(PodBox.Text);
        }

        private async void SearchPods(string words)
        {
            if (string.IsNullOrWhiteSpace(words)) { CloseShow(); _found = false; PodBack.Visibility = Visibility.Collapsed; LoadShows(); return; }
            await RunAsync(PodStatus, async () =>
            {
                List<Track> list = await Podcasts.SearchAsync(words);
                CloseShow();
                _found = true;
                PodList.ItemsSource = list;
                PodBack.Visibility = Visibility.Visible;
                PodBack.Content = Rocka.Lang.L("‹ os que sigo");
                if (list.Count == 0) PodStatus.Text = Rocka.Lang.L("Nenhum podcast aberto com esse nome.");
            }, true);
        }

        private async void OpenShow(Track show)
        {
            await RunAsync(PodStatus, async () =>
            {
                bool follows = (await Podcasts.FollowedAsync()).Any(x => x.Id == show.Id);
                List<Track> list;
                bool offline = false;
                try { list = await Podcasts.EpisodesAsync(show, 100); }
                catch (Exception)
                {
                    list = (await Podcasts.SavedAsync()).Where(x => x.Feed == show.Feed).ToList();   // no network: the ones that are here
                    if (list.Count == 0) throw;
                    offline = true;
                }
                List<Escuta.Heard> heard;
                try { heard = await Escuta.ListAsync(); } catch (Exception) { heard = new List<Escuta.Heard>(); }
                foreach (Track t in list) Mark(t, heard);
                if (_show == null) _shows = PodList.ItemsSource as List<Track>;
                _show = show;
                _follows = follows;
                PodList.ItemsSource = list;
                PodBack.Content = "‹ " + show.Title;
                PodBack.Visibility = FollowButton.Visibility = Visibility.Visible;
                FollowButton.Content = Rocka.Lang.L(follows ? "a seguir ✓" : "seguir");
                if (offline) Rocka.Falhas.Tell(Rocka.Lang.L("Sem ligação ao podcast: só os episódios guardados."), null);
                if (list.Count == 0) PodStatus.Text = Rocka.Lang.L("Este podcast não tem episódios para ouvir.");
            }, true);
        }

        private static void Mark(Track t, List<Escuta.Heard> heard)
        {
            Escuta.Heard h = heard.FirstOrDefault(x => x.Track.Kind == Kind.Episode && x.Track.Id == t.Id);
            List<string> says = new List<string>();
            if (h != null) says.Add(h.Done ? Rocka.Lang.L("ouvido") : Rocka.Lang.L("a meio"));
            if (Podcasts.Saved(t)) says.Add(Rocka.Lang.L("guardado"));
            t.Note = string.Join(" · ", says);
        }

        private void CloseShow()
        {
            _show = null;
            FollowButton.Visibility = Visibility.Collapsed;
        }

        private void PodBack_Click(object sender, RoutedEventArgs e)
        {
            PodStatus.Text = string.Empty;
            if (_show != null)
            {
                CloseShow();
                if (_found && _shows != null) { PodList.ItemsSource = _shows; PodBack.Content = Rocka.Lang.L("‹ os que sigo"); return; }
            }
            _found = false;
            PodBox.Text = string.Empty;
            PodBack.Visibility = Visibility.Collapsed;
            PodList.ItemsSource = null;
            LoadShows();
        }

        private async void Follow_Click(object sender, RoutedEventArgs e)
        {
            Track show = _show;
            if (show == null) return;
            FollowButton.IsEnabled = false;
            try
            {
                await Podcasts.FollowAsync(show, !_follows);
                _follows = !_follows;
                FollowButton.Content = Rocka.Lang.L(_follows ? "a seguir ✓" : "seguir");
            }
            catch (Exception ex) { Rocka.Falhas.Tell(Rocka.Falhas.Say(ex), ex); }
            FollowButton.IsEnabled = true;
        }

        // the state of the downloads, said in one line at the foot of the podcasts
        private async void Pod_Told(string url, string says)
        {
            try { await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { PodSaving.Text = Rocka.Lang.L("Episódio:") + " " + says; PodSaving.Visibility = Visibility.Visible; }); }
            catch (Exception) { }
        }

        private void EpisodeMenu(MenuFlyout m, Track t)
        {
            if (Podcasts.Saved(t)) Add(m, Rocka.Lang.L("apagar do telemóvel"), () => { if (Player.Current != null && Player.Current.Id == t.Id) throw new InvalidOperationException(Rocka.Lang.L("Está a tocar agora. Apaga-o depois.")); return ForgetAsync(t); });
            else if (!Podcasts.Saving(t)) Add(m, Rocka.Lang.L("descarregar para ouvir sem rede (só no Wi-Fi)"), () => Podcasts.SaveAsync(t));
        }

        private async Task ForgetAsync(Track t)
        {
            await Podcasts.ForgetAsync(t);
            if (Tabs.SelectedItem == HomeTab) LoadHome();
        }

        private void Now_Tapped(object sender, TappedRoutedEventArgs e) { if (!_youPlaying && Player.Current != null) Frame.Navigate(typeof(NowPage)); }
    }
}
