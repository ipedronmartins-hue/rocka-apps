using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace Fotos
{
    // The albums of the person: a name and the paths of the pictures in it. The pictures stay where they are; an album only points to them,
    // so deleting an album deletes nothing. Kept in one small file, written whole at each change.
    internal static class Albums
    {
        private const string FileName = "albuns.json";
        private static readonly List<string> Order = new List<string>();
        private static readonly Dictionary<string, List<string>> Items = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private static bool _loaded;

        /// <summary>Throws when the file is there and could not be read: the albums are not empty then, and nothing is written over them.</summary>
        public static async Task LoadAsync()
        {
            if (_loaded) return;
            string text = await Rocka.Guarda.ReadAsync(FileName);
            JsonObject root = null;
            if (!string.IsNullOrEmpty(text) && !JsonObject.TryParse(text, out root)) { root = null; await Rocka.Guarda.AsideAsync(FileName); }
            if (_loaded) return;   // someone else read it meanwhile
            Order.Clear();
            Items.Clear();
            if (root != null)
                foreach (var pair in root)
                {
                    List<string> paths = new List<string>();
                    if (pair.Value.ValueType == JsonValueType.Array)
                        foreach (IJsonValue v in pair.Value.GetArray()) if (v.ValueType == JsonValueType.String) paths.Add(v.GetString());
                    Order.Add(pair.Key);
                    Items[pair.Key] = paths;
                }
            _loaded = true;
        }

        private static async Task SaveAsync()
        {
            JsonObject root = new JsonObject();
            foreach (string name in Order)
            {
                JsonArray a = new JsonArray();
                foreach (string p in Items[name]) a.Add(JsonValue.CreateStringValue(p));
                root[name] = a;
            }
            try { await Rocka.Guarda.WriteAsync(FileName, root.Stringify()); }
            catch (Exception) { _loaded = false; throw; }   // not kept: the albums go back to what the file has
        }

        // ---- the backup: only the lists, the pictures are not in it ----

        public static async Task<List<JsonObject>> ToCopyAsync()
        {
            await LoadAsync();
            return Order.Select(n => { JsonObject o = Rocka.Copia.Word(n); JsonArray a = new JsonArray(); foreach (string p in Items[n]) a.Add(JsonValue.CreateStringValue(p)); o["p"] = a; return o; }).ToList();
        }

        public static async Task FromCopyAsync(List<JsonObject> put, List<string> gone)
        {
            await LoadAsync();
            foreach (string n in gone) { Items.Remove(n); Order.RemoveAll(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)); }
            foreach (JsonObject o in put)
            {
                string n = Rocka.Copia.Word(o);
                if (!Items.ContainsKey(n)) Order.Add(n);
                Items[n] = o.GetNamedArray("p", new JsonArray()).Where(x => x.ValueType == JsonValueType.String).Select(x => x.GetString()).ToList();
            }
            await SaveAsync();
        }

        public static IList<string> Names { get { return Order.ToList(); } }

        public static IList<string> Paths(string album)
        {
            List<string> list;
            return Items.TryGetValue(album, out list) ? list.ToList() : new List<string>();
        }

        public static bool Has(string album) { return Items.ContainsKey(album); }

        /// <summary>Makes an album, if the name is free. Returns the name as it was kept.</summary>
        public static async Task<string> CreateAsync(string name)
        {
            await LoadAsync();
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0) return null;
            if (name.Length > 40) name = name.Substring(0, 40);
            if (!Items.ContainsKey(name)) { Order.Add(name); Items[name] = new List<string>(); await SaveAsync(); }
            return Order.First(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        }

        public static async Task DeleteAsync(string album)
        {
            await LoadAsync();
            Items.Remove(album);
            Order.RemoveAll(n => string.Equals(n, album, StringComparison.OrdinalIgnoreCase));
            await SaveAsync();
        }

        public static async Task AddAsync(string album, string path)
        {
            await LoadAsync();
            List<string> list;
            if (!Items.TryGetValue(album, out list)) return;
            if (!list.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))) { list.Insert(0, path); await SaveAsync(); }
        }

        public static async Task RemoveAsync(string album, string path)
        {
            await LoadAsync();
            List<string> list;
            if (Items.TryGetValue(album, out list) && list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0) await SaveAsync();
        }

        /// <summary>A picture that was deleted from the phone leaves every album.</summary>
        public static async Task RemoveEverywhereAsync(string path)
        {
            await LoadAsync();
            bool changed = false;
            foreach (List<string> list in Items.Values) if (list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0) changed = true;
            if (changed) await SaveAsync();
        }
    }

    // a line of the list of albums: the name, how many pictures, and the cover (the newest one that is still there)
    public sealed class AlbumRow : INotifyPropertyChanged
    {
        private BitmapImage _cover;
        private string _count = string.Empty;

        public AlbumRow(string name) { Name = name; }

        public string Name { get; private set; }
        public string Count { get { return _count; } private set { _count = value; Notify("Count"); } }
        public BitmapImage Cover { get { return _cover; } private set { _cover = value; Notify("Cover"); } }

        public async void LoadAsync()
        {
            try
            {
                IList<string> paths = Albums.Paths(Name);
                Count = paths.Count == 0 ? Rocka.Lang.L("vazio") : paths.Count == 1 ? "1 item" : paths.Count + Rocka.Lang.L(" itens");
                foreach (string path in paths)
                {
                    StorageFile file;
                    try { file = await StorageFile.GetFileFromPathAsync(path); }
                    catch (Exception) { continue; }
                    using (StorageItemThumbnail t = await file.GetThumbnailAsync(Library.IsVideoFile(file) ? ThumbnailMode.VideosView : ThumbnailMode.PicturesView, 200))
                    {
                        if (t == null) continue;
                        BitmapImage bmp = new BitmapImage();
                        await bmp.SetSourceAsync(t);
                        Cover = bmp;
                    }
                    return;
                }
            }
            catch (Exception) { }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Notify(string name)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    internal static class AlbumDialogs
    {
        /// <summary>Asks for the name of a new album. Null when the person gives up.</summary>
        public static async Task<string> AskNameAsync()
        {
            TextBox box = new TextBox { PlaceholderText = "nome do álbum", MaxLength = 40 };
            ContentDialog dialog = new ContentDialog { Title = "Novo álbum", Content = box, PrimaryButtonText = "criar", SecondaryButtonText = "cancelar" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
            return await Albums.CreateAsync(box.Text);
        }

        /// <summary>Which album a picture goes to: one of the existing ones, or a new one written here. Null when the person gives up.</summary>
        public static async Task<string> PickAsync()
        {
            await Albums.LoadAsync();
            StackPanel panel = new StackPanel();
            ListView list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 220 };
            foreach (string name in Albums.Names) list.Items.Add(name);
            TextBox box = new TextBox { PlaceholderText = list.Items.Count == 0 ? "nome do primeiro álbum" : "ou o nome de um álbum novo", MaxLength = 40, Margin = new Thickness(0, 8, 0, 0) };
            if (list.Items.Count > 0) panel.Children.Add(list);
            panel.Children.Add(box);
            ContentDialog dialog = new ContentDialog { Title = "Adicionar a um álbum", Content = panel, PrimaryButtonText = "adicionar", SecondaryButtonText = "cancelar" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
            if (!string.IsNullOrWhiteSpace(box.Text)) return await Albums.CreateAsync(box.Text);
            return list.SelectedItem as string;
        }
    }
}
