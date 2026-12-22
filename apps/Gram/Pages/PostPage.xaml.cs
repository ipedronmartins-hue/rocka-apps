using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    public sealed partial class PostPage : Page
    {
        private readonly ObservableCollection<Comment> _comments = new ObservableCollection<Comment>();
        private Post _post;

        private MediaElement _player;

        public PostPage()
        {
            Ui.Crumb("publicacao: a criar a pagina");
            this.InitializeComponent();
            Comments.ItemsSource = _comments;
            Loaded += (s, e) => Ui.Crumb(null);   // drawn: whatever closes the app after this is not the page being made
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Perf.PageOpened(Dispatcher, "post");   // measured: the diagnostics page shows it
            App.BackHandler = Back;
            Post p = e.Parameter as Post;
            if (p == null || p == _post) return;
            _post = p;
            Ui.Crumb("publicacao: a preencher (" + p.Slides.Count + " imagens)");
            AuthorFace.PersonName = p.User.Username; AuthorFace.PhotoUrl = p.User.Pic;
            AuthorName.Text = p.User.Username;
            When.Text = p.When;
            Slides.ItemsSource = p.Slides;
            Slides.Height = p.Slides.Max(s => s.Height);
            // a picture takes its real shape when it arrives; the strip grows to the tallest
            foreach (Slide slide in p.Slides)
                slide.PropertyChanged += (s, a) => { if (_post == p) Slides.Height = p.Slides.Max(x => x.Height); };
            CountBox.Visibility = p.Slides.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            Count.Text = "1/" + p.Slides.Count;
            Caption.Text = p.Caption ?? string.Empty;
            Caption.Visibility = string.IsNullOrEmpty(p.Caption) ? Visibility.Collapsed : Visibility.Visible;
            Paint();
            Ui.Crumb("publicacao: preenchida, a desenhar");
            LoadComments();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            App.BackHandler = null;
            CloseVideo();
        }

        private bool Back()
        {
            if (VideoLayer.Visibility != Visibility.Visible) return false;
            CloseVideo();
            return true;
        }

        private void Paint()
        {
            LikeButton.Content = _post.LikeGlyph;
            LikeButton.Foreground = _post.LikeBrush;
            SaveButton.Content = _post.SaveGlyph;
            Likes.Text = _post.LikesText;
            Likes.Visibility = _post.Likes > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void LoadComments()
        {
            CommentsTitle.Text = "a carregar comentários...";
            try
            {
                List<Comment> list = await Ig.CommentsAsync(_post);
                Ui.Crumb("publicacao: a mostrar " + list.Count + " comentarios");
                _comments.Clear();
                foreach (Comment c in list) _comments.Add(c);
                Ui.Crumb(null);
                CommentsTitle.Text = list.Count == 0 ? "sem comentários" : "comentários";
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                CommentsTitle.Text = Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { CommentsTitle.Text = "Os comentários não carregaram: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
        }

        private void Slides_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_post != null && Slides.SelectedIndex >= 0) Count.Text = (Slides.SelectedIndex + 1) + "/" + _post.Slides.Count;
        }

        private void Slide_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            Slide s = element != null ? element.DataContext as Slide : null;
            if (s == null || !s.IsVideo) return;
            Status.Text = string.Empty;
            Ui.Crumb("publicacao: a abrir o video");
            if (_player == null)
            {
                _player = new MediaElement { AutoPlay = true, AreTransportControlsEnabled = true };
                _player.MediaFailed += Player_Failed;
                _player.MediaOpened += (a, b) => Ui.Crumb(null);
                VideoLayer.Children.Add(_player);
            }
            VideoLayer.Visibility = Visibility.Visible;
            _player.Source = new Uri(s.VideoUrl);
        }

        private void CloseVideo()
        {
            if (_player != null)
            {
                _player.Stop();
                _player.Source = null;
            }
            VideoLayer.Visibility = Visibility.Collapsed;
        }

        private void Player_Failed(object sender, ExceptionRoutedEventArgs e)
        {
            CloseVideo();
            Ui.Crumb(null);
            Status.Text = "O telemóvel não conseguiu tocar este vídeo.";
        }

        private void Author_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_post != null) Frame.Navigate(typeof(ProfilePage), _post.User);
        }

        private void Comment_Click(object sender, ItemClickEventArgs e)
        {
            Comment c = e.ClickedItem as Comment;
            if (c != null) Frame.Navigate(typeof(ProfilePage), c.User);
        }

        private async void Like_Click(object sender, RoutedEventArgs e)
        {
            bool like = !_post.Liked;
            _post.SetLiked(like);
            Paint();
            try { await Ig.LikeAsync(_post, like); }
            catch (Exception ex) { _post.SetLiked(!like); Paint(); Status.Text = Rocka.Falhas.Say(ex); }
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            bool save = !_post.Saved;
            _post.SetSaved(save);
            Paint();
            try { await Ig.SaveAsync(_post, save); }
            catch (Exception ex) { _post.SetSaved(!save); Paint(); Status.Text = Rocka.Falhas.Say(ex); }
        }

        private void Share_Click(object sender, RoutedEventArgs e) { ShareSheet.Show(_post, sender as FrameworkElement, text => Status.Text = text ?? string.Empty); }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            string text = Input.Text.Trim();
            if (text.Length == 0) return;
            Send.IsEnabled = false;
            try
            {
                await Ig.CommentAsync(_post, text);
                Input.Text = string.Empty;
                _comments.Insert(0, new Comment { User = new User { Username = Ig.MyName ?? Rocka.Lang.L("tu") }, Text = text, When = Rocka.Lang.L("agora") });
                CommentsTitle.Text = "comentários";
            }
            catch (Exception ex) { Status.Text = Rocka.Falhas.Say(ex); }
            Send.IsEnabled = true;
        }
    }
}
