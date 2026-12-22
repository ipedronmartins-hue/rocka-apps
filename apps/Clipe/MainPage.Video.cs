using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Clipe.Efeitos;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Data.Json;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.Media.Capture;
using Windows.Media.Editing;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;

namespace Clipe
{
    /// <summary>One part of the video: a video file cut, or a photo shown for some seconds.</summary>
    public sealed class Part
    {
        public bool Photo;
        public string Token;        // in the FutureAccessList (a file of the phone) or "local:" + a path in the app's folder
        public string Name { get; set; }
        public double Source;       // the file's length (a photo: 0)
        public double Start;
        public double Length;
        public string Sub { get { return Photo ? MainPage.L("foto") + " · " + Length.ToString("0.#") + " s" : Start.ToString("0.#") + " s → " + (Start + Length).ToString("0.#") + " s · " + Length.ToString("0.#") + " s"; } }

        public JsonObject ToJson()
        {
            JsonObject o = new JsonObject();
            o["p"] = JsonValue.CreateBooleanValue(Photo);
            o["t"] = JsonValue.CreateStringValue(Token ?? string.Empty);
            o["n"] = JsonValue.CreateStringValue(Name ?? string.Empty);
            o["src"] = JsonValue.CreateNumberValue(Source);
            o["s"] = JsonValue.CreateNumberValue(Start);
            o["l"] = JsonValue.CreateNumberValue(Length);
            return o;
        }

        public static Part FromJson(JsonObject o)
        {
            return new Part { Photo = o.GetNamedBoolean("p", false), Token = o.GetNamedString("t", string.Empty), Name = o.GetNamedString("n", string.Empty), Source = o.GetNamedNumber("src", 0), Start = o.GetNamedNumber("s", 0), Length = o.GetNamedNumber("l", 1) };
        }

        public async Task<StorageFile> FileAsync()
        {
            if (Token.StartsWith("local:", StringComparison.Ordinal)) return await StorageFile.GetFileFromPathAsync(Token.Substring(6));
            return await StorageApplicationPermissions.FutureAccessList.GetFileAsync(Token);
        }
    }

    public sealed partial class MainPage
    {
        private const double MaxTotal = 90;
        private static readonly string[] VideoShapeNames = { "história 9:16 (stories, reels, estados)", "quadrado 1:1 (feed)", "vertical 4:5 (feed)", "horizontal 16:9", "como o primeiro vídeo" };
        private static readonly uint[,] VideoSizes = { { 720, 1280 }, { 720, 720 }, { 720, 900 }, { 1280, 720 }, { 0, 0 } };
        private static readonly string[] TitlePlaces = { "em baixo", "ao meio", "em cima" };

        private readonly ObservableCollection<Part> _parts = new ObservableCollection<Part>();
        private StorageFile _music, _voice;
        private double _musicSeconds;
        private bool _videoReady, _restoring, _partSetting;
        private MediaCapture _mic;

        private void SetUpVideo()
        {
            Parts.ItemsSource = _parts;
            Fill(VideoShape, VideoShapeNames, 0);
            Fill(VideoFilter, FilterNames, 0);
            Fill(TitlePlace, TitlePlaces, 0);
            _videoReady = true;
        }

        private double Total { get { return _parts.Sum(p => p.Length); } }

        private void Refresh()
        {
            PartsHead.Text = L("partes") + (_parts.Count > 0 ? " · " + Total.ToString("0.#") + " s " + L("de") + " " + MaxTotal + " s" : string.Empty);
            PreviewButton.IsEnabled = SaveButton.IsEnabled = _parts.Count > 0 && !_busy;
            ShareButton.Visibility = Visibility.Collapsed;
            if (!_restoring) { var save = SaveDraftAsync(); }
        }

        // ---- adding parts ----

        private async void RecordPart_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                CameraCaptureUI cam = new CameraCaptureUI();
                cam.VideoSettings.Format = CameraCaptureUIVideoFormat.Mp4;
                cam.VideoSettings.MaxResolution = CameraCaptureUIMaxVideoResolution.HighDefinition;
                StorageFile f = await cam.CaptureFileAsync(CameraCaptureUIMode.Video);
                if (f == null) return;
                // the camera's file is temporary: kept in the app's folder so the draft still has it tomorrow
                StorageFolder dir = await ApplicationData.Current.LocalFolder.CreateFolderAsync("partes", CreationCollisionOption.OpenIfExists);
                StorageFile kept = await f.CopyAsync(dir, "gravado.mp4", NameCollisionOption.GenerateUniqueName);
                await AddPartAsync(kept, false);
            }
            catch (Exception ex) { Status.Text = L("A câmara não abriu: ") + Rocka.Falhas.Say(ex); }
        }

        private async void AddVideo_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                FileOpenPicker p = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.VideosLibrary };
                foreach (string t in new[] { ".mp4", ".mov", ".m4v", ".wmv" }) p.FileTypeFilter.Add(t);
                IReadOnlyList<StorageFile> files = await p.PickMultipleFilesAsync();
                foreach (StorageFile f in files) await AddPartAsync(f, false);
            }
            catch (Exception ex) { Status.Text = L("Não consegui abrir o vídeo: ") + Rocka.Falhas.Say(ex); }
        }

        private async void AddPhoto_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                FileOpenPicker p = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                foreach (string t in new[] { ".jpg", ".jpeg", ".png" }) p.FileTypeFilter.Add(t);
                IReadOnlyList<StorageFile> files = await p.PickMultipleFilesAsync();
                foreach (StorageFile f in files) await AddPartAsync(f, true);
            }
            catch (Exception ex) { Status.Text = L("Não consegui abrir a foto: ") + Rocka.Falhas.Say(ex); }
        }

        private async Task AddPartAsync(StorageFile f, bool photo)
        {
            double left = MaxTotal - Total;
            if (left < 1) { Status.Text = L("O vídeo já tem 90 segundos. Encurta ou tira uma parte."); return; }
            Part part = new Part { Photo = photo, Name = f.Name };
            if (photo) part.Length = Math.Min(3, left);
            else
            {
                VideoProperties vp = await f.Properties.GetVideoPropertiesAsync();
                if (vp.Duration.TotalSeconds < 0.5) { Status.Text = L("Esse vídeo é curto demais ou não se consegue ler."); return; }
                part.Source = vp.Duration.TotalSeconds;
                part.Length = Math.Min(part.Source, left);
            }
            string local = ApplicationData.Current.LocalFolder.Path;
            part.Token = f.Path.StartsWith(local, StringComparison.OrdinalIgnoreCase) ? "local:" + f.Path : StorageApplicationPermissions.FutureAccessList.Add(f);
            _parts.Add(part);
            Status.Text = string.Empty;
            Refresh();
        }

        // ---- the part chosen: its cut, its place ----

        private Part Chosen { get { return Parts.SelectedItem as Part; } }

        private void Parts_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            Part p = Chosen;
            PartEdit.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
            if (p == null) return;
            _partSetting = true;
            PartStart.Visibility = p.Photo ? Visibility.Collapsed : Visibility.Visible;
            PartStart.Maximum = Math.Max(0, p.Source - 0.5);
            PartStart.Value = p.Start;
            PartLength.Minimum = p.Photo ? 1 : 0.5;
            PartLength.Maximum = p.Photo ? 8 : Math.Max(0.5, p.Source - p.Start);
            PartLength.Value = p.Length;
            _partSetting = false;
        }

        private void Part_Slid(object sender, RangeBaseValueChangedEventArgs e)
        {
            Part p = Chosen;
            if (p == null || _partSetting) return;
            if (!p.Photo)
            {
                p.Start = Math.Min(PartStart.Value, Math.Max(0, p.Source - 0.5));
                PartLength.Maximum = Math.Max(0.5, p.Source - p.Start);
            }
            double others = Total - p.Length;
            p.Length = Math.Max(0.5, Math.Min(PartLength.Value, MaxTotal - others));
            if (!p.Photo) p.Length = Math.Min(p.Length, p.Source - p.Start);
            Redraw(p);
        }

        // a row's words are fixed once drawn: the part is put back in its place to be drawn again
        private void Redraw(Part p)
        {
            int i = _parts.IndexOf(p);
            if (i < 0) return;
            _partSetting = true;
            _parts[i] = p;
            Parts.SelectedIndex = i;
            _partSetting = false;
            Refresh();
        }

        private void PartUp_Click(object sender, RoutedEventArgs e) { Move(-1); }
        private void PartDown_Click(object sender, RoutedEventArgs e) { Move(1); }

        private void Move(int by)
        {
            Part p = Chosen;
            if (p == null) return;
            int i = _parts.IndexOf(p), j = i + by;
            if (j < 0 || j >= _parts.Count) return;
            _parts.Move(i, j);
            Parts.SelectedIndex = j;
            Refresh();
        }

        private void PartRemove_Click(object sender, RoutedEventArgs e)
        {
            Part p = Chosen;
            if (p == null) return;
            _parts.Remove(p);
            ForgetToken(p);
            Refresh();
        }

        private static void ForgetToken(Part p)
        {
            try { if (!p.Token.StartsWith("local:", StringComparison.Ordinal)) StorageApplicationPermissions.FutureAccessList.Remove(p.Token); } catch (Exception) { }
        }

        private void Video_Changed(object sender, RoutedEventArgs e) { if (_videoReady) Refresh(); }
        private void Video_Slid(object sender, RangeBaseValueChangedEventArgs e) { if (_videoReady && !_restoring) { var save = SaveDraftAsync(); } }
        private void Video_LostFocus(object sender, RoutedEventArgs e) { if (_videoReady) { var save = SaveDraftAsync(); } }

        // ---- sound ----

        private async void PickMusic_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                FileOpenPicker p = new FileOpenPicker { ViewMode = PickerViewMode.List, SuggestedStartLocation = PickerLocationId.MusicLibrary };
                foreach (string t in new[] { ".mp3", ".m4a", ".aac", ".wma", ".wav" }) p.FileTypeFilter.Add(t);
                StorageFile f = await p.PickSingleFileAsync();
                if (f != null) await TakeMusicAsync(f, 0);
            }
            catch (Exception ex) { Status.Text = L("Não consegui abrir a música: ") + Rocka.Falhas.Say(ex); }
        }

        private async Task TakeMusicAsync(StorageFile f, double start)
        {
            MusicProperties m = await f.Properties.GetMusicPropertiesAsync();
            _music = f;
            _musicSeconds = m.Duration.TotalSeconds;
            MusicNote.Text = (string.IsNullOrWhiteSpace(m.Title) ? f.DisplayName : m.Title) + (string.IsNullOrWhiteSpace(m.Artist) ? string.Empty : " · " + m.Artist) + " · " + TimeSpan.FromSeconds(_musicSeconds).ToString(@"m\:ss");
            MusicStart.Maximum = Math.Max(1, Math.Floor(_musicSeconds - 1));
            MusicStart.Value = Math.Min(start, MusicStart.Maximum);
            NoMusic.IsEnabled = true;
            Refresh();
        }

        private void NoMusic_Click(object sender, RoutedEventArgs e)
        {
            _music = null;
            MusicNote.Text = L("Sem música.");
            NoMusic.IsEnabled = false;
            Refresh();
        }

        // the owner's voice over the video, recorded with the microphone
        private async void Narrate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_mic == null)
                {
                    _mic = new MediaCapture();
                    await _mic.InitializeAsync(new MediaCaptureInitializationSettings { StreamingCaptureMode = StreamingCaptureMode.Audio });
                    StorageFile f = await ApplicationData.Current.LocalFolder.CreateFileAsync("voz.m4a", CreationCollisionOption.GenerateUniqueName);
                    _recording = f;
                    _mic.Failed += (s2, a2) => { var go = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => DropRecording(L("O microfone falhou: ") + a2.Message)); };
                    await _mic.StartRecordToStorageFileAsync(MediaEncodingProfile.CreateM4a(AudioEncodingQuality.Medium), f);
                    _voice = null;
                    NarrateButton.Content = L("parar de gravar");
                    NarrateNote.Text = L("A gravar... fala por cima do vídeo e toca em parar.");
                }
                else
                {
                    await _mic.StopRecordAsync();
                    _mic.Dispose();
                    _mic = null;
                    _voice = _recording;
                    _recording = null;
                    NarrateButton.Content = L("gravar de novo a minha voz");
                    MusicProperties m = await _voice.Properties.GetMusicPropertiesAsync();
                    NarrateNote.Text = L("Voz gravada: ") + m.Duration.TotalSeconds.ToString("0.0") + " s.";
                    NarrateVolume.Visibility = Visibility.Visible;
                    Refresh();
                }
            }
            catch (Exception ex) { DropRecording(L("O microfone não abriu: ") + Rocka.Falhas.Say(ex)); }
        }

        private StorageFile _recording;   // the voice being recorded: it becomes the voice only when the recording ends well

        private async void DropRecording(string why)
        {
            try { _mic?.Dispose(); } catch (Exception) { }
            _mic = null;
            NarrateButton.Content = L("gravar a minha voz");
            NarrateNote.Text = why;
            StorageFile bad = _recording;
            _recording = null;
            if (bad != null) { try { await bad.DeleteAsync(); } catch (Exception) { } }
        }

        /// <summary>The app is put away while recording: the recording stops and is dropped (half a file would break the video).</summary>
        public void Suspending() { if (_mic != null) DropRecording(L("A gravação parou porque a app saiu do ecrã.")); }

        // ---- the video ----

        private void OutputSize(out uint w, out uint h, VideoProperties first)
        {
            int s = Math.Max(0, VideoShape.SelectedIndex);
            w = VideoSizes[s, 0]; h = VideoSizes[s, 1];
            if (w > 0) return;
            double sw = 1280, sh = 720;
            if (first != null && first.Width > 0)
            {
                bool turned = first.Orientation == VideoOrientation.Rotate90 || first.Orientation == VideoOrientation.Rotate270;
                sw = turned ? first.Height : first.Width; sh = turned ? first.Width : first.Height;
            }
            double k = Math.Min(1.0, 720.0 / Math.Min(sw, sh));
            w = (uint)Math.Max(2, Math.Round(sw * k / 2) * 2);
            h = (uint)Math.Max(2, Math.Round(sh * k / 2) * 2);
        }

        private PropertySet LookSet(double start, double length)
        {
            PropertySet p = new PropertySet();
            p["filter"] = (double)Math.Max(0, VideoFilter.SelectedIndex);
            p["amount"] = VideoAmount.Value / 100;
            p["start"] = start;
            p["length"] = length;
            if (VideoFade.IsChecked == true) { p["fadeIn"] = Math.Min(0.5, length / 3); p["fadeOut"] = Math.Min(0.5, length / 3); }
            return p;
        }

        // a photo cut to the video's shape (else it would sit in black bars), written beside the app's other files
        private async Task<StorageFile> PhotoForAsync(StorageFile f, uint w, uint h)
        {
            StorageFolder tmp = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("fotos", CreationCollisionOption.OpenIfExists);
            StorageFile o = await tmp.CreateFileAsync("p.jpg", CreationCollisionOption.GenerateUniqueName);
            CanvasDevice dev = CanvasDevice.GetSharedDevice();
            using (CanvasBitmap b = await LoadSmallAsync(dev, f, Math.Max(w, h)))
            using (CanvasRenderTarget rt = new CanvasRenderTarget(dev, w, h, 96))
            {
                Rect cut = Cut(b.Size.Width, b.Size.Height, (double)w / h, 0);
                using (CanvasDrawingSession ds = rt.CreateDrawingSession())
                {
                    ds.Clear(Colors.Black);
                    ds.DrawImage(b, new Rect(0, 0, w, h), cut, 1, CanvasImageInterpolation.HighQualityCubic);
                }
                using (IRandomAccessStream s = await o.OpenAsync(FileAccessMode.ReadWrite)) await rt.SaveAsync(s, CanvasBitmapFileFormat.Jpeg, 0.9f);
            }
            return o;
        }

        // the title as a picture with a clear background, the size of the video
        private async Task<StorageFile> TitlePictureAsync(uint w, uint h)
        {
            StorageFile o = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("titulo.png", CreationCollisionOption.ReplaceExisting);
            using (CanvasRenderTarget rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), w, h, 96))
            {
                using (CanvasDrawingSession ds = rt.CreateDrawingSession())
                {
                    ds.Clear(Colors.Transparent);
                    float y = TitlePlace.SelectedIndex == 2 ? 0.14f : TitlePlace.SelectedIndex == 1 ? 0.5f : 0.84f;
                    DrawWords(ds, new Rect(0, 0, w, h), TitleText.Text, 1, Colors.White, 0.075, new Vector2(0.5f, y));
                }
                using (IRandomAccessStream s = await o.OpenAsync(FileAccessMode.ReadWrite)) await rt.SaveAsync(s, CanvasBitmapFileFormat.Png);
            }
            return o;
        }

        private async Task<Tuple<MediaComposition, uint, uint>> ComposeAsync()
        {
            MediaComposition c = new MediaComposition();
            VideoProperties first = null;
            foreach (Part p in _parts) if (!p.Photo) { try { first = await (await p.FileAsync()).Properties.GetVideoPropertiesAsync(); } catch (Exception) { } break; }
            uint w, h;
            OutputSize(out w, out h, first);

            foreach (Part p in _parts)
            {
                StorageFile f;
                try { f = await p.FileAsync(); }
                catch (Exception) { throw new Exception(L("Uma parte já não está no telemóvel: ") + p.Name); }
                MediaClip clip;
                if (p.Photo) clip = await MediaClip.CreateFromImageFileAsync(await PhotoForAsync(f, w, h), TimeSpan.FromSeconds(p.Length));
                else
                {
                    clip = await MediaClip.CreateFromFileAsync(f);
                    clip.TrimTimeFromStart = TimeSpan.FromSeconds(p.Start);
                    clip.TrimTimeFromEnd = TimeSpan.FromSeconds(Math.Max(0, clip.OriginalDuration.TotalSeconds - p.Start - p.Length));
                    clip.Volume = VoiceVolume.Value / 100;
                }
                bool plain = VideoFilter.SelectedIndex <= 0 && VideoFade.IsChecked != true;
                if (!plain) clip.VideoEffectDefinitions.Add(new VideoEffectDefinition(typeof(VideoLook).FullName, LookSet(p.Photo ? 0 : p.Start, p.Length)));
                c.Clips.Add(clip);
            }

            double total = c.Duration.TotalSeconds;
            if (_music != null)
            {
                BackgroundAudioTrack t = await BackgroundAudioTrack.CreateFromFileAsync(_music);
                double from = Math.Min(MusicStart.Value, Math.Max(0, t.OriginalDuration.TotalSeconds - 1));
                t.TrimTimeFromStart = TimeSpan.FromSeconds(from);
                t.TrimTimeFromEnd = TimeSpan.FromSeconds(Math.Max(0, t.OriginalDuration.TotalSeconds - from - total));
                t.Volume = MusicVolume.Value / 100;
                c.BackgroundAudioTracks.Add(t);
            }
            if (_voice != null && _mic == null)
            {
                BackgroundAudioTrack v = await BackgroundAudioTrack.CreateFromFileAsync(_voice);
                v.TrimTimeFromEnd = TimeSpan.FromSeconds(Math.Max(0, v.OriginalDuration.TotalSeconds - total));
                v.Volume = NarrateVolume.Value / 100;
                c.BackgroundAudioTracks.Add(v);
            }
            if (!string.IsNullOrWhiteSpace(TitleText.Text) && TitleFrom.Value < total)
            {
                double length = Math.Max(0.5, Math.Min(TitleFor.Value, total - TitleFrom.Value));
                MediaClip title = await MediaClip.CreateFromImageFileAsync(await TitlePictureAsync(w, h), TimeSpan.FromSeconds(length));
                MediaOverlayLayer layer = new MediaOverlayLayer();
                layer.Overlays.Add(new MediaOverlay(title, new Rect(0, 0, w, h), 1) { Delay = TimeSpan.FromSeconds(TitleFrom.Value) });
                c.OverlayLayers.Add(layer);
            }
            return Tuple.Create(c, w, h);
        }

        private async void Preview_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _parts.Count == 0) return;
            _busy = true;
            Status.Text = L("A preparar...");
            try
            {
                var made = await ComposeAsync();
                // small: it is for the cut and the ear, not for the detail
                Player.SetMediaStreamSource(made.Item1.GeneratePreviewMediaStreamSource((int)made.Item2 / 3, (int)made.Item3 / 3));
                PlayerBox.Visibility = Visibility.Visible;
                Status.Text = string.Empty;
            }
            catch (Exception ex) { Status.Text = L("Não consegui mostrar: ") + Rocka.Falhas.Say(ex); }
            finally { _busy = false; }
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _parts.Count == 0) return;
            if (_mic != null) { Status.Text = L("Para primeiro a gravação da voz."); return; }
            _busy = true;
            SaveButton.IsEnabled = PreviewButton.IsEnabled = false;
            ShareButton.Visibility = Visibility.Collapsed;
            Player.Stop();
            Player.Source = null;   // the preview lets go of the files and its memory first
            PlayerBox.Visibility = Visibility.Collapsed;
            Progress.Value = 0;
            Progress.Visibility = Visibility.Visible;
            Status.Text = L("A gravar o vídeo... Não saias da app. Pode demorar um ou dois minutos.");
            StorageFile file = null;
            try
            {
                var made = await ComposeAsync();
                MediaEncodingProfile profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
                profile.Video.Width = made.Item2;
                profile.Video.Height = made.Item3;
                profile.Video.Bitrate = 4000000;
                StorageFolder dir = await KnownFolders.VideosLibrary.CreateFolderAsync("Clipe", CreationCollisionOption.OpenIfExists);
                file = await dir.CreateFileAsync("clipe " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss") + ".mp4", CreationCollisionOption.GenerateUniqueName);
                IAsyncOperationWithProgress<TranscodeFailureReason, double> writing = made.Item1.RenderToFileAsync(file, MediaTrimmingPreference.Precise, profile);
                writing.Progress = (info, percent) => { var ignore = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => Progress.Value = percent); };
                TranscodeFailureReason why = await writing;
                if (why != TranscodeFailureReason.None)
                {
                    try { await file.DeleteAsync(); } catch (Exception) { }
                    Status.Text = why == TranscodeFailureReason.CodecNotFound ? L("O telemóvel não consegue ler uma das partes ou a música. Experimenta outro ficheiro.") : L("O vídeo não ficou gravado (") + why + ").";
                }
                else
                {
                    _shareFile = file;
                    BasicProperties size = await file.GetBasicPropertiesAsync();
                    Status.Text = L("Guardado em Vídeos > Clipe: ") + file.Name + " · " + made.Item1.Duration.TotalSeconds.ToString("0.0") + " s · " + (size.Size / 1048576.0).ToString("0.0") + " MB.";
                    ShareButton.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex)
            {
                if (file != null) { try { await file.DeleteAsync(); } catch (Exception) { } }
                Status.Text = L("O vídeo não ficou gravado: ") + Rocka.Falhas.Say(ex);
            }
            finally
            {
                Progress.Visibility = Visibility.Collapsed;
                _busy = false;
                SaveButton.IsEnabled = PreviewButton.IsEnabled = _parts.Count > 0;
                try { foreach (IStorageItem i in await ApplicationData.Current.TemporaryFolder.GetItemsAsync()) await i.DeleteAsync(); } catch (Exception) { }
            }
        }

        private async void Restart_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            ContentDialog d = new ContentDialog { Title = L("Começar de novo?"), Content = L("As partes, a música e a voz saem do vídeo. Os ficheiros do telemóvel ficam."), PrimaryButtonText = L("sim"), SecondaryButtonText = L("não") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            foreach (Part p in _parts) ForgetToken(p);
            _parts.Clear();
            _music = null; _voice = null;
            MusicNote.Text = L("Sem música.");
            NoMusic.IsEnabled = false;
            NarrateNote.Text = string.Empty;
            NarrateButton.Content = L("gravar a minha voz");
            NarrateVolume.Visibility = Visibility.Collapsed;
            TitleText.Text = string.Empty;
            PlayerBox.Visibility = Visibility.Collapsed;
            Player.Source = null;
            Status.Text = string.Empty;
            try { foreach (IStorageItem i in await (await ApplicationData.Current.LocalFolder.CreateFolderAsync("partes", CreationCollisionOption.OpenIfExists)).GetItemsAsync()) await i.DeleteAsync(); } catch (Exception) { }
            try { foreach (StorageFile f in await ApplicationData.Current.LocalFolder.GetFilesAsync()) if (f.Name.StartsWith("voz", StringComparison.Ordinal)) await f.DeleteAsync(); } catch (Exception) { }
            Refresh();
        }

        // ---- the draft: the work is kept at each change, and comes back when the app opens again ----

        private bool _saving, _saveAgain;

        // one writing at a time; a change during it is written right after (never an older draft over a newer one)
        private async Task SaveDraftAsync()
        {
            if (_saving) { _saveAgain = true; return; }
            _saving = true;
            try { do { _saveAgain = false; await WriteDraftAsync(); } while (_saveAgain); }
            finally { _saving = false; }
        }

        private async Task WriteDraftAsync()
        {
            try
            {
                JsonObject o = new JsonObject();
                JsonArray parts = new JsonArray();
                foreach (Part p in _parts) parts.Add(p.ToJson());
                o["parts"] = parts;
                o["shape"] = JsonValue.CreateNumberValue(VideoShape.SelectedIndex);
                o["filter"] = JsonValue.CreateNumberValue(VideoFilter.SelectedIndex);
                o["amount"] = JsonValue.CreateNumberValue(VideoAmount.Value);
                o["fade"] = JsonValue.CreateBooleanValue(VideoFade.IsChecked == true);
                o["title"] = JsonValue.CreateStringValue(TitleText.Text ?? string.Empty);
                o["place"] = JsonValue.CreateNumberValue(TitlePlace.SelectedIndex);
                o["from"] = JsonValue.CreateNumberValue(TitleFrom.Value);
                o["for"] = JsonValue.CreateNumberValue(TitleFor.Value);
                o["mvol"] = JsonValue.CreateNumberValue(MusicVolume.Value);
                o["vvol"] = JsonValue.CreateNumberValue(VoiceVolume.Value);
                o["nvol"] = JsonValue.CreateNumberValue(NarrateVolume.Value);
                o["mstart"] = JsonValue.CreateNumberValue(MusicStart.Value);
                if (_music != null)
                {
                    StorageApplicationPermissions.FutureAccessList.AddOrReplace("musica", _music);
                    o["music"] = JsonValue.CreateBooleanValue(true);
                }
                if (_voice != null && _mic == null) o["voice"] = JsonValue.CreateStringValue(_voice.Path);
                StorageFile tmp = await ApplicationData.Current.LocalFolder.CreateFileAsync("rascunho.tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, o.Stringify());
                await tmp.RenameAsync("rascunho.json", NameCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
        }

        private async Task RestoreDraftAsync()
        {
            if (_parts.Count > 0) return;
            _restoring = true;
            try
            {
                StorageFile f = await ApplicationData.Current.LocalFolder.GetFileAsync("rascunho.json");
                JsonObject o = JsonObject.Parse(await FileIO.ReadTextAsync(f));
                foreach (IJsonValue v in o.GetNamedArray("parts", new JsonArray())) _parts.Add(Part.FromJson(v.GetObject()));
                VideoShape.SelectedIndex = (int)o.GetNamedNumber("shape", 0);
                VideoFilter.SelectedIndex = (int)o.GetNamedNumber("filter", 0);
                VideoAmount.Value = o.GetNamedNumber("amount", 100);
                VideoFade.IsChecked = o.GetNamedBoolean("fade", false);
                TitleText.Text = o.GetNamedString("title", string.Empty);
                TitlePlace.SelectedIndex = (int)o.GetNamedNumber("place", 0);
                TitleFrom.Value = o.GetNamedNumber("from", 0);
                TitleFor.Value = o.GetNamedNumber("for", 3);
                MusicVolume.Value = o.GetNamedNumber("mvol", 80);
                VoiceVolume.Value = o.GetNamedNumber("vvol", 60);
                NarrateVolume.Value = o.GetNamedNumber("nvol", 100);
                if (o.GetNamedBoolean("music", false))
                {
                    try { await TakeMusicAsync(await StorageApplicationPermissions.FutureAccessList.GetFileAsync("musica"), o.GetNamedNumber("mstart", 0)); } catch (Exception) { }
                }
                string voice = o.GetNamedString("voice", string.Empty);
                if (voice.Length > 0)
                {
                    try
                    {
                        _voice = await StorageFile.GetFileFromPathAsync(voice);
                        NarrateNote.Text = L("Voz gravada.");
                        NarrateButton.Content = L("gravar de novo a minha voz");
                        NarrateVolume.Visibility = Visibility.Visible;
                    }
                    catch (Exception) { }
                }
                if (_parts.Count > 0) { if (!_askedPhoto) Tabs.SelectedItem = VideoTab; Status.Text = L("O vídeo que estavas a fazer voltou."); }
            }
            catch (Exception) { }
            finally { _restoring = false; Refresh(); }
        }
    }
}
