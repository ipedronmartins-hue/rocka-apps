using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Casa;
using Conversa = Rocka.Conversa;
using Ida = Rocka.Ida;
using Windows.ApplicationModel.AppService;
using Windows.ApplicationModel.LockScreen;
using Windows.Foundation.Collections;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Trinco
{
    /// <summary>One app with something to say.</summary>
    internal sealed class Aviso { internal string Nome, Diz; internal int Quantos; internal ImageSource Icone; internal Uri Abre; internal DateTimeOffset Em, Lido = DateTimeOffset.Now;
        /// <summary>Chave: which app. Marca: how it is remembered when put away (the ones that are not the phone's own notifications). Familia: the package to open when there is no address. Ids: the phone's own.</summary>
        internal string Chave, Marca, Familia; internal readonly List<uint> Ids = new List<uint>();
        /// <summary>Who can be answered from here.</summary>
        internal readonly List<Conversa> Conversas = new List<Conversa>(); }

    internal sealed class Toca { internal string Titulo, Quem, Capa; internal double Vai, Dura; internal bool Anda; }

    /// <summary>Where the lock gets what it shows: the summaries of our apps, the phone's own notifications when it lets them be read, the Stream. Every one of them may fail alone; none writes what it read.</summary>
    internal static class Fontes
    {
        private static readonly string[][] Nossas = { new[] { "zap", "relay", "Relay", "rocka-zap:", "Rocka.Zap5_" }, new[] { "gmail", "gmail", "Gmail", "rocka-gmail:", "Rocka.Gmail_" }, new[] { "gram", "ping", "Ping", "rocka-gramdirect:", "Rocka.GramDirect_" }, new[] { "x", "flock", "Flock", "rocka-x:", "Rocka.Xis_" }, new[] { "reddit", "reddit", "Reddit", "rocka-reddit:", "Rocka.Reddit_" }, new[] { "bluesky", "bluesky", "Bluesky", "rocka-bluesky:", "Rocka.Bluesky_" }, new[] { "mastodon", "mastodon", "Mastodon", "rocka-mastodon:", "Rocka.Mastodon_" } };
        private static ApplicationDataContainer S { get { return ApplicationData.Current.LocalSettings; } }
        internal static bool Opcao(string k) { object v = S.Values[k]; return v is bool ? (bool)v : k == "noite" || k == "video"; }   // off until chosen, but the night one and the Short's window
        internal static void Opcao(string k, bool v) { S.Values[k] = v; }

        internal static List<Rocka.Resumo> Resumos = new List<Rocka.Resumo>();
        private static readonly Dictionary<string, bool> _there = new Dictionary<string, bool>();
        private static bool _listened = true;
        private static BitmapImage Icone(string k) { return new BitmapImage(new Uri("ms-appx:///Assets/i/" + k + ".png")) { DecodePixelWidth = 96 }; }

        internal static async Task<List<Aviso>> AvisosAsync(LockScreenInfo info)
        {
            List<Aviso> l = new List<Aviso>(); DateTimeOffset now = DateTimeOffset.UtcNow;
            try { Resumos = await Rocka.Resumo.ReadAllAsync(); } catch (Exception x) { App.Note("resumos: " + x.GetType().Name); }
            Task seen = Rocka.Vistos.LerAsync(); if (await Task.WhenAny(seen, Task.Delay(3000)) == seen) await seen; else App.Note("vistos: sem resposta");   // a folder that hangs: what is known already is enough
#if DEBUG
            if (Demo) Resumos = new List<Rocka.Resumo> { new Rocka.Resumo { App = "zap", Count = 3, Updated = now, Lines = { "Inês: Chegamos às oito" }, Private = { "2 mensagens da Inês" }, Chats = { "1@demo", "2@demo" }, Names = { "Inês", "Família" } }, new Rocka.Resumo { App = "gmail", Count = 5, Updated = now }, new Rocka.Resumo { App = "gram", Count = 2, Updated = now, Private = { "1 mensagem de Marta" } }, new Rocka.Resumo { App = "cortana", Updated = now, Lines = { "", "Amanhã às 10:30: Reunião com a Inês", "", "14|x|chuva fraca|9|15|70", "" } } };
#endif
            foreach (string[] n in Nossas)
            {
                // what an app said days ago, or an app that is gone, is no news
                Rocka.Resumo r = Resumos.FirstOrDefault(x => x.App == n[0]); if (r != null && r.Count <= 0) await Task.WhenAny(Rocka.Vistos.PorAsync(n[0], Rocka.Vistos.Lido), Task.Delay(1000));   // read: the next ones are new
                if (r == null || r.Count <= 0 || (now - r.Updated).TotalDays > 3 || !await ThereAsync(n[3])) continue;
                string line = string.Join("\n", r.Lines) + "\n" + string.Join("\n", r.Private); if (Rocka.Vistos.Fora(n[0], Deslize.Marca(r.Count, line))) continue;   // put away here, or in the Casa
                l.Add(new Aviso { Chave = n[0], Marca = Deslize.Marca(r.Count, line), Nome = n[2], Diz = Fala.Linha(r.Count, r.Lines, Opcao("texto"), Rocka.Lingua.Pt), Quantos = r.Count, Icone = Icone(n[1]), Abre = new Uri(n[3]), Em = r.Updated });
                if (n[0] == "zap" || n[0] == "gram") for (int i = 0; i < r.Chats.Count && i < r.Names.Count && i < 4; i++)
                {
                    string said = i < r.Lines.Count ? r.Lines[i] : string.Empty, start = r.Names[i] + ": "; if (r.Chats[i].Length == 0) continue;
                    l[l.Count - 1].Conversas.Add(new Conversa { App = n[0], Pela = n[2], Id = r.Chats[i], Nome = r.Names[i], Diz = said.StartsWith(start, StringComparison.Ordinal) ? said.Substring(start.Length) : said });
                }
            }
#if DEBUG
            if (Demo) { l.Add(new Aviso { Chave = "demo", Nome = "Telefone", Diz = "1 aviso", Quantos = 1, Icone = Icone("telefone"), Em = now.AddMinutes(-12) }); l[l.Count - 1].Ids.Add(4000000000); }
#endif
            if (Opcao("telemovel")) await DoTelemovelAsync(l);
            // the phone does not say whose they are: at least how many
            else if (info != null) try { uint t = 0; foreach (LockScreenBadge b in info.Badges) if (b.Number != null) t += b.Number.Value; if (!Fora("contadores", (int)t, null) && t > 0) l.Add(new Aviso { Chave = "contadores", Marca = Deslize.Marca((int)t, null), Nome = Rocka.Lingua.T("No telemóvel", "On the phone"), Diz = t + Rocka.Lingua.T(" por ver", " to see"), Quantos = (int)t, Icone = Icone("mensagens") }); } catch (Exception x) { App.Note("contadores: " + x.GetType().Name); }
            return l.OrderByDescending(a => a.Em).ToList();
        }

        private static async Task<bool> ThereAsync(string scheme)
        {
#if DEBUG
            if (Demo) return true;
#endif
            bool b; if (_there.TryGetValue(scheme, out b)) return b;
            try { b = await Launcher.QueryUriSupportAsync(new Uri(scheme), LaunchQuerySupportType.Uri) == LaunchQuerySupportStatus.Available; } catch (Exception) { b = true; }
            return _there[scheme] = b;
        }

        /// <summary>By app and by number only: the words of the others' notifications stay in the phone's own list.</summary>
        private static async Task DoTelemovelAsync(List<Aviso> l)
        {
            try
            {
                var all = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast);
                _gone.IntersectWith(all.Select(n => n.Id));   // Windows takes a moment to forget the ones put away
                foreach (var g in all.Where(n => !_gone.Contains(n.Id) && !Fixo(n)).GroupBy(De))
                {
                    if (g.Key.Length == 0 || g.Key.StartsWith("Rocka.", StringComparison.Ordinal) && !g.Key.StartsWith("Rocka.Notas", StringComparison.Ordinal)) continue;
                    UserNotification f = g.First(); int c = g.Count(); string id = g.Key.ToLowerInvariant(); ImageSource icon; Uri open = null;
                    if (id.Contains("commsphone")) { icon = Icone("telefone"); open = new Uri("ms-call:"); } else if (id.Contains("messaging")) { icon = Icone("mensagens"); open = new Uri("ms-chat:"); } else if (id.StartsWith("rocka.notas", StringComparison.Ordinal)) { icon = Icone("notas"); open = new Uri("rocka-notas:"); }
                    else if (!_logos.TryGetValue(g.Key, out icon)) { BitmapImage b = new BitmapImage(); icon = b; try { using (IRandomAccessStreamWithContentType s = await f.AppInfo.DisplayInfo.GetLogo(new Windows.Foundation.Size(48, 48)).OpenReadAsync()) await b.SetSourceAsync(s); _logos[g.Key] = b; } catch (Exception) { icon = Icone("mensagens"); } }   // read once, not every 20 seconds
                    l.Add(new Aviso { Nome = f.AppInfo.DisplayInfo.DisplayName, Chave = g.Key, Familia = g.Key.Split('!')[0], Diz = c + (c == 1 ? Rocka.Lingua.T(" aviso", " notification") : Rocka.Lingua.T(" avisos", " notifications")), Quantos = c, Icone = icon, Abre = open, Em = g.Max(n => n.CreationTime) }); l[l.Count - 1].Ids.AddRange(g.Select(n => n.Id));
                }
                _listened = true;
            }
            catch (Exception x) { if (_listened) App.Note("avisos do telemovel: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); _listened = false; }
        }

        private static readonly Dictionary<string, ImageSource> _logos = new Dictionary<string, ImageSource>();
        private static bool Fora(string key, int count, string line)
        {
            if (Deslize.Fora(S.Values["tirado:" + key] as string, count, line)) return true;
            S.Values.Remove("tirado:" + key); return false;
        }
        private static readonly HashSet<uint> _gone = new HashSet<uint>();
        private static string De(UserNotification n) { try { return n.AppInfo.AppUserModelId ?? string.Empty; } catch (Exception) { return string.Empty; } }
        // the card of the Notas in the action center is a tool that is always there, not news: its title ends in a hard space (apps/Notas/Cartao.cs)
        private static bool Fixo(UserNotification n)
        {
            if (!De(n).StartsWith("Rocka.Notas_", StringComparison.Ordinal)) return false;
            try { NotificationBinding b = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric); AdaptiveNotificationText t = b == null ? null : b.GetTextElements().FirstOrDefault(); return t != null && t.Text.EndsWith("\u00A0", StringComparison.Ordinal); } catch (Exception) { return false; }
        }

        /// <summary>Put away: out of the phone's list too, when it lets us; what our apps say of themselves stays away until they say something else.</summary>
        internal static async Task TirarAsync(Aviso a)
        {
            if (a.Marca != null && a.Chave == "contadores") S.Values["tirado:" + a.Chave] = a.Marca;
            if (a.Marca != null && a.Chave != "contadores") await Rocka.Vistos.PorAsync(a.Chave, a.Marca);   // and in the Casa
            List<uint> ids = new List<uint>(a.Ids);
            string[] ours = Nossas.FirstOrDefault(n => n[0] == a.Chave);
            if (ours != null && Opcao("telemovel")) try { ids.AddRange((await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast)).Where(n => n.CreationTime <= a.Lido && De(n).StartsWith(ours[4], StringComparison.Ordinal)).Select(n => n.Id)); } catch (Exception x) { App.Note("tirar: " + x.GetType().Name); }
            foreach (uint id in ids) _gone.Add(id);
            // away from the page: Windows can take seconds to answer for one it no longer has (6 s seen on 25/12/2026)
            int bad = await Task.Run(() => { int no = 0; foreach (uint id in ids) try { UserNotificationListener.Current.RemoveNotification(id); } catch (Exception) { no++; } return no; });
            App.Note("tirados: " + ids.Count + (bad > 0 ? ", recusados " + bad : string.Empty));
        }

        /// <summary>The app of a notice: by its address, or by its package. False: neither opened.</summary>
        private static readonly Uri Casa = new Uri("rocka-casa:"); private const string DaCasa = "Rocka.Casa_dq4cmwdyh1fdt";
        internal static async Task<bool> TemCasaAsync() { try { return await Launcher.QueryUriSupportAsync(Casa, LaunchQuerySupportType.Uri, DaCasa) == LaunchQuerySupportStatus.Available; } catch (Exception x) { App.Note("casa: " + x.GetType().Name); return false; } }
        /// <summary>Asked first: opening an app that is gone would make the phone offer the Store at every unlock.</summary>
        internal static async Task<bool> CasaAsync() { return await TemCasaAsync() && await Launcher.LaunchUriAsync(Casa, new LauncherOptions { TargetApplicationPackageFamilyName = DaCasa }); }

        internal static async Task<bool> AbrirAsync(Aviso a)
        {
            if (a.Abre != null) try { if (await Launcher.LaunchUriAsync(a.Abre)) return true; } catch (Exception x) { App.Note("endereco: " + x.GetType().Name); }
            if (string.IsNullOrEmpty(a.Familia)) return false;
            foreach (var p in new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty, a.Familia))
            {
                // the id inside the package is not given on this Windows: with more than one app, the one with the same name
                var e = await p.GetAppListEntriesAsync(); if (e.Count == 0) continue;
                return await (e.FirstOrDefault(x => x.DisplayInfo.DisplayName == a.Nome) ?? e[0]).LaunchAsync();
            }
            return false;
        }

        /// <summary>Our camera; the phone's when ours is not there.</summary>
        internal static async Task<bool> CamaraAsync()
        {
            try { if (await AbrirAsync(new Aviso { Nome = string.Empty, Familia = "Rocka.Camara_dq4cmwdyh1fdt" })) return true; } catch (Exception x) { App.Note("camara: " + x.GetType().Name); }
            return await Launcher.LaunchUriAsync(new Uri("microsoft.windows.camera:"));
        }

        internal static async Task<bool> PedirAvisosAsync()
        {
            try { bool ok = await UserNotificationListener.Current.RequestAccessAsync() == UserNotificationListenerAccessStatus.Allowed; App.Note("ler avisos: " + ok); return ok; }
            catch (Exception x) { App.Note("ler avisos: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); return false; }
        }

        /// <summary>What the Aura left, while it still holds.</summary>
        internal static string DaAura(int line) { Rocka.Resumo r = Resumos.FirstOrDefault(x => x.App == "cortana"); return r != null && r.Lines.Count > line && Nucleo.Vale(r.Updated, DateTimeOffset.UtcNow, line == 1) ? r.Lines[line] : string.Empty; }

        // ---- the other apps, through their services ----

        internal static async Task<ValueSet> PedirAsync(string app, string service, ValueSet m)
        {
            try
            {
                using (AppServiceConnection c = new AppServiceConnection { AppServiceName = service, PackageFamilyName = "Rocka." + app + "_dq4cmwdyh1fdt" })
                {
                    // an app that hangs must not hold the lock
                    Task<AppServiceConnectionStatus> o = c.OpenAsync().AsTask(); if (await Task.WhenAny(o, Task.Delay(3000)) != o || o.Result != AppServiceConnectionStatus.Success) return null;
                    Task<AppServiceResponse> a = c.SendMessageAsync(m).AsTask(); if (await Task.WhenAny(a, Task.Delay(4000)) != a) { App.Note(service + ": sem resposta"); return null; }
                    AppServiceResponse r = a.Result; return r.Status == AppServiceResponseStatus.Success ? r.Message : null;
                }
            }
            catch (Exception x) { App.Note(service + ": " + x.GetType().Name); return null; }
        }

        internal static string PorSaber { get { return Rocka.Resposta.PorSaber; } set { Rocka.Resposta.PorSaber = value; } }
        internal static async Task<Ida> ResponderAsync(Conversa to, string text)
        {
#if DEBUG
            if (Demo) { await Task.Delay(1500); return text.Contains("?") ? Ida.NaoSei : text.StartsWith("Sim", StringComparison.Ordinal) ? Ida.Nao : Ida.Enviada; }
#endif
            return await Rocka.Resposta.EnviarAsync(to, text, App.Note);
        }

        private static bool _music; private static DateTimeOffset _silent;
        /// <summary>The Stream, only when it left word that it plays (or was playing here a moment ago): asking wakes it up.</summary>
        internal static async Task<Toca> MusicaAsync(string what)
        {
#if DEBUG
            if (Demo && System.IO.File.Exists(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "video.demo"))) return null;
            if (Demo) return new Toca { Titulo = "Um dia de chuva", Quem = "Os Guarda-Chuvas", Vai = 84, Dura = 220, Anda = true };
#endif
            Rocka.Resumo r = Resumos.FirstOrDefault(x => x.App == "som"); if (!_music && (r == null || r.Lines.Count == 0 || r.Updated == _silent)) return null;
            ValueSet a = await PedirAsync("Som", "rocka.som", new ValueSet { { "do", what } }); object v; if (a == null || !a.TryGetValue("titulo", out v)) { _music = false; if (r != null && a != null) _silent = r.Updated; return null; }   // it was closed while it played: not asked again until it says something new
            Toca t = new Toca { Titulo = v as string ?? string.Empty, Quem = a["quem"] as string ?? string.Empty, Capa = a["capa"] as string ?? string.Empty, Vai = a["vai"] is double ? (double)a["vai"] : 0, Dura = a["dura"] is double ? (double)a["dura"] : 0, Anda = a["anda"] is bool && (bool)a["anda"] };
            _music = t.Titulo.Length > 0; return _music ? t : null;
        }
        internal static async Task<ImageSource> CapaAsync(string name)
        {
            try { StorageFile f = await ApplicationData.Current.GetPublisherCacheFolder("resumos").TryGetItemAsync(name) as StorageFile; if (f == null) return null; using (IRandomAccessStream s = await f.OpenReadAsync()) { BitmapImage b = new BitmapImage { DecodePixelWidth = 200 }; await b.SetSourceAsync(s); return b; } }
            catch (Exception) { return null; }
        }

        /// <summary>What was written on the glass, as a picture in the folder our apps share: the Notas take it in when they open.</summary>
        internal static async Task GuardarAsync(UIElement what, string name)
        {
            RenderTargetBitmap r = new RenderTargetBitmap(); await r.RenderAsync(what); IBuffer p = await r.GetPixelsAsync(); double dpi = Windows.Graphics.Display.DisplayInformation.GetForCurrentView().LogicalDpi;
            StorageFolder dir = ApplicationData.Current.GetPublisherCacheFolder("resumos"); // one name per drawing: a second try takes the place of the first
            StorageFile f = await dir.CreateFileAsync(name + ".tmp", CreationCollisionOption.GenerateUniqueName);
            using (IRandomAccessStream s = await f.OpenAsync(FileAccessMode.ReadWrite))
            {
                BitmapEncoder e = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, s); byte[] px = new byte[p.Length]; using (DataReader d = DataReader.FromBuffer(p)) d.ReadBytes(px);
                e.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)r.PixelWidth, (uint)r.PixelHeight, dpi, dpi, px); await e.FlushAsync();
            }
            await f.RenameAsync(name + ".jpg", NameCollisionOption.ReplaceExisting);
        }
#if DEBUG
        internal static bool Demo { get { return Opcao("demo"); } }
#endif
    }
}
