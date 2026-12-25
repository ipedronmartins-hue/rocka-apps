using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Media.Capture;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Navigation;

namespace Fotos
{
    // A video of the phone (recorded here or picked) or a photo, for at most ten seconds, with a music file of the phone over it.
    // The result is written to Videos\Clipe and can be shared with any app. Nothing goes to the network.
    // Opened from the start page with nothing, or from the viewer with the photo on screen.
    public sealed partial class ClipPage : Page
    {
        private const double MaxSeconds = 10;

        private StorageFile _video, _music, _saved;
        private double _videoSeconds, _musicSeconds;
        private uint _width, _height;
        private bool _busy, _isPhoto;

        public ClipPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;   // the frame decides when it loads the page: let go in OnNavigatedFrom
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            DataTransferManager.GetForCurrentView().DataRequested += OnShare;
            StorageFile given = e.Parameter as StorageFile;
            if (given != null && e.NavigationMode == NavigationMode.New) Open(given);
        }

        private async void Open(StorageFile file)
        {
            try { await TakeAsync(file); }
            catch (Exception ex) { Status.Text = "Não consegui abrir o ficheiro: " + Rocka.Falhas.Say(ex); }
        }

        private static bool IsPhoto(StorageFile file)
        {
            string ext = (file.FileType ?? string.Empty).ToLowerInvariant();
            return ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".bmp";
        }

        private Task TakeAsync(StorageFile file) { return IsPhoto(file) ? TakePhotoAsync(file) : TakeVideoAsync(file); }

        // a photo is a clip of itself, still, for as long as the length says
        private async Task TakePhotoAsync(StorageFile file)
        {
            ImageProperties p = await file.Properties.GetImagePropertiesAsync();
            _video = file;
            _isPhoto = true;
            _videoSeconds = MaxSeconds;
            bool turned = p.Orientation == PhotoOrientation.Rotate90 || p.Orientation == PhotoOrientation.Rotate270
                || p.Orientation == PhotoOrientation.Transpose || p.Orientation == PhotoOrientation.Transverse;
            _width = turned ? p.Height : p.Width;
            _height = turned ? p.Width : p.Height;
            StartSlider.Maximum = 0;
            StartSlider.Value = 0;
            StartSlider.Visibility = VoiceSlider.Visibility = Visibility.Collapsed;
            LengthSlider.Maximum = MaxSeconds;
            LengthSlider.Value = 6;
            CutBox.Visibility = Visibility.Visible;
            VideoNote.Text = file.Name + " · foto " + _width + "×" + _height + Rocka.Lang.L(" · escolhe quantos segundos fica no ecrã");
            PreviewButton.IsEnabled = SaveButton.IsEnabled = true;
            ShareButton.Visibility = Visibility.Collapsed;
            Status.Text = string.Empty;
            await ShowPreviewAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            DataTransferManager.GetForCurrentView().DataRequested -= OnShare;
            if (e.NavigationMode == NavigationMode.Back) NavigationCacheMode = NavigationCacheMode.Disabled;   // kept only while something is over it
        }

        // ---- video ----

        private async void Record_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            try
            {
                // the phone's own camera screen records and hands the file back
                CameraCaptureUI camera = new CameraCaptureUI();
                camera.VideoSettings.Format = CameraCaptureUIVideoFormat.Mp4;
                camera.VideoSettings.MaxResolution = CameraCaptureUIMaxVideoResolution.HighDefinition;
                StorageFile file = await camera.CaptureFileAsync(CameraCaptureUIMode.Video);
                if (file != null) await TakeVideoAsync(file);
            }
            catch (Exception ex) { Status.Text = "A câmara não abriu: " + Rocka.Falhas.Say(ex) + Rocka.Lang.L(" Grava na app Câmara e escolhe o vídeo da galeria."); }
        }

        private async void PickVideo_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            try
            {
                FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.VideosLibrary };
                foreach (string type in new[] { ".mp4", ".mov", ".m4v", ".wmv", ".jpg", ".jpeg", ".png" }) picker.FileTypeFilter.Add(type);
                StorageFile file = await picker.PickSingleFileAsync();
                if (file != null) await TakeAsync(file);
            }
            catch (Exception ex) { Status.Text = "Não consegui abrir o ficheiro: " + Rocka.Falhas.Say(ex); }
        }

        private async Task TakeVideoAsync(StorageFile file)
        {
            VideoProperties p = await file.Properties.GetVideoPropertiesAsync();
            if (p.Duration.TotalSeconds < 1) { Status.Text = "Esse vídeo é curto demais ou não se consegue ler."; return; }
            _video = file;
            _isPhoto = false;
            StartSlider.Visibility = VoiceSlider.Visibility = Visibility.Visible;
            _videoSeconds = p.Duration.TotalSeconds;
            // a video recorded with the phone upright says so in its orientation, not in its width and height
            bool turned = p.Orientation == VideoOrientation.Rotate90 || p.Orientation == VideoOrientation.Rotate270;
            _width = turned ? p.Height : p.Width;
            _height = turned ? p.Width : p.Height;

            StartSlider.Maximum = Math.Max(0, Math.Floor((_videoSeconds - 1) * 2) / 2);
            StartSlider.Value = 0;
            LengthSlider.Maximum = Math.Min(MaxSeconds, _videoSeconds);
            LengthSlider.Value = LengthSlider.Maximum;
            CutBox.Visibility = Visibility.Visible;
            VideoNote.Text = file.Name + " · " + _videoSeconds.ToString("0.0") + " s · " + _width + "×" + _height
                + (_videoSeconds > MaxSeconds ? Rocka.Lang.L(" · escolhe onde começa; segundos no máximo: ") + MaxSeconds : string.Empty);
            PreviewButton.IsEnabled = SaveButton.IsEnabled = true;
            ShareButton.Visibility = Visibility.Collapsed;
            Status.Text = string.Empty;
            await ShowPreviewAsync();
        }

        // the start cannot leave less than a second, and the length cannot run past the end
        private void Cut_Changed(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_video == null || LengthSlider == null || StartSlider == null) return;
            double left = _videoSeconds - StartSlider.Value;
            LengthSlider.Maximum = Math.Max(1, Math.Min(MaxSeconds, left));
        }

        // ---- music ----

        private async void PickMusic_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            try
            {
                FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.List, SuggestedStartLocation = PickerLocationId.MusicLibrary };
                foreach (string type in new[] { ".mp3", ".m4a", ".aac", ".wma", ".wav", ".flac" }) picker.FileTypeFilter.Add(type);
                StorageFile file = await picker.PickSingleFileAsync();
                if (file == null) return;
                MusicProperties p = await file.Properties.GetMusicPropertiesAsync();
                _music = file;
                _musicSeconds = p.Duration.TotalSeconds;
                string title = string.IsNullOrWhiteSpace(p.Title) ? file.DisplayName : p.Title;
                MusicNote.Text = title + (string.IsNullOrWhiteSpace(p.Artist) ? string.Empty : " · " + p.Artist) + " · " + TimeSpan.FromSeconds(_musicSeconds).ToString(@"m\:ss");
                MusicStartSlider.Maximum = Math.Max(0, Math.Floor(_musicSeconds - 1));
                MusicStartSlider.Value = 0;
                MusicBox.Visibility = Visibility.Visible;
                NoMusic.IsEnabled = true;
                if (_video != null) await ShowPreviewAsync();
            }
            catch (Exception ex) { Status.Text = "Não consegui abrir a música: " + Rocka.Falhas.Say(ex); }
        }

        private async void NoMusic_Click(object sender, RoutedEventArgs e)
        {
            _music = null;
            MusicBox.Visibility = Visibility.Collapsed;
            NoMusic.IsEnabled = false;
            MusicNote.Text = "Sem música. Escolhe um ficheiro de música do telemóvel.";
            if (_video != null) await ShowPreviewAsync();
        }

        // ---- the clip ----

        private double Length { get { return Math.Max(1, Math.Min(LengthSlider.Value, _videoSeconds - StartSlider.Value)); } }

        private async Task<MediaComposition> ComposeAsync()
        {
            double length = Length;
            MediaClip clip;
            if (_isPhoto) clip = await MediaClip.CreateFromImageFileAsync(_video, TimeSpan.FromSeconds(length));
            else
            {
                clip = await MediaClip.CreateFromFileAsync(_video);
                double start = Math.Min(StartSlider.Value, Math.Max(0, _videoSeconds - 1));
                clip.TrimTimeFromStart = TimeSpan.FromSeconds(start);
                clip.TrimTimeFromEnd = TimeSpan.FromSeconds(Math.Max(0, clip.OriginalDuration.TotalSeconds - start - length));
                clip.Volume = VoiceSlider.Value / 100.0;
            }

            MediaComposition composition = new MediaComposition();
            composition.Clips.Add(clip);

            if (_music != null)
            {
                BackgroundAudioTrack track = await BackgroundAudioTrack.CreateFromFileAsync(_music);
                double from = Math.Min(MusicStartSlider.Value, Math.Max(0, track.OriginalDuration.TotalSeconds - 1));
                track.TrimTimeFromStart = TimeSpan.FromSeconds(from);
                // what is left of the music after the clip ends is cut, so that the clip is as long as the video and no longer
                track.TrimTimeFromEnd = TimeSpan.FromSeconds(Math.Max(0, track.OriginalDuration.TotalSeconds - from - length));
                track.Volume = MusicSlider.Value / 100.0;
                composition.BackgroundAudioTracks.Add(track);
            }
            return composition;
        }

        // the size the clip is written in: the video's own shape, with the short side at 720 at most and both sides even
        private void OutputSize(out uint w, out uint h)
        {
            double sw = _width > 0 ? _width : 1280, sh = _height > 0 ? _height : 720;
            double scale = Math.Min(1.0, 720.0 / Math.Min(sw, sh));
            w = (uint)Math.Max(2, Math.Round(sw * scale / 2) * 2);
            h = (uint)Math.Max(2, Math.Round(sh * scale / 2) * 2);
        }

        private async Task ShowPreviewAsync()
        {
            try
            {
                MediaComposition composition = await ComposeAsync();
                uint w, h;
                OutputSize(out w, out h);
                // the preview is drawn small: it is for the ear and the cut, not for the detail
                Player.SetMediaStreamSource(composition.GeneratePreviewMediaStreamSource((int)(w / 2), (int)(h / 2)));
                PlayerBox.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { Status.Text = "Não consegui mostrar o clipe: " + Rocka.Falhas.Say(ex); }
        }

        private async void Preview_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _video == null) return;
            await ShowPreviewAsync();
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _video == null) return;
            _busy = true;
            SaveButton.IsEnabled = PreviewButton.IsEnabled = false;
            ShareButton.Visibility = Visibility.Collapsed;
            Player.Stop();
            Player.Source = null;   // the preview lets go of the files and of its memory before the clip is written
            PlayerBox.Visibility = Visibility.Collapsed;
            Progress.Value = 0;
            Progress.Visibility = Visibility.Visible;
            Status.Text = "A gravar o clipe... Não saias da app.";
            try
            {
                MediaComposition composition = await ComposeAsync();
                uint w, h;
                OutputSize(out w, out h);
                MediaEncodingProfile profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
                profile.Video.Width = w;
                profile.Video.Height = h;
                profile.Video.Bitrate = 3500000;

                StorageFolder folder = await KnownFolders.VideosLibrary.CreateFolderAsync("Clipe", CreationCollisionOption.OpenIfExists);
                StorageFile file = await folder.CreateFileAsync("clipe " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss") + ".mp4", CreationCollisionOption.GenerateUniqueName);

                IAsyncOperationWithProgress<TranscodeFailureReason, double> writing = composition.RenderToFileAsync(file, MediaTrimmingPreference.Precise, profile);
                writing.Progress = (info, percent) =>
                {
                    var ignore = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => Progress.Value = percent);
                };
                TranscodeFailureReason why = await writing;
                if (why != TranscodeFailureReason.None)
                {
                    try { await file.DeleteAsync(); } catch (Exception) { }
                    Status.Text = why == TranscodeFailureReason.CodecNotFound
                        ? "O telemóvel não tem como ler este vídeo ou esta música. Experimenta outro ficheiro."
                        : "O clipe não ficou gravado (" + why + ").";
                }
                else
                {
                    _saved = file;
                    BasicProperties size = await file.GetBasicPropertiesAsync();
                    Status.Text = "Guardado em Vídeos > Clipe: " + file.Name + " · " + Length.ToString("0.0") + " s · " + (size.Size / 1048576.0).ToString("0.0") + " MB.";
                    ShareButton.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex) { Status.Text = "O clipe não ficou gravado: " + Rocka.Falhas.Say(ex); }
            Progress.Visibility = Visibility.Collapsed;
            _busy = false;
            SaveButton.IsEnabled = PreviewButton.IsEnabled = _video != null;
        }

        // ---- share ----

        private void Share_Click(object sender, RoutedEventArgs e)
        {
            if (_saved != null) DataTransferManager.ShowShareUI();
        }

        private void OnShare(DataTransferManager sender, DataRequestedEventArgs args)
        {
            if (_saved == null) { args.Request.FailWithDisplayText(Rocka.Lang.L("Guarda primeiro o clipe.")); return; }
            args.Request.Data.Properties.Title = "Clipe";
            args.Request.Data.SetStorageItems(new IStorageItem[] { _saved });
        }
    }
}
