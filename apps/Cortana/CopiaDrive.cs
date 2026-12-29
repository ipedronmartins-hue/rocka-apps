using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Foundation.Collections;
using Windows.Networking.Connectivity;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage;
using Windows.UI.Xaml;

namespace Cortana
{
    /// <summary>One backup in the Drive.</summary>
    internal sealed class CopiaNoDrive
    {
        public string Id, Name, Phone, Owner;
        public long Bytes;
        public DateTimeOffset When;
        public bool Whole;
        public int Items;
        public string Size { get { return Bytes < 1024 * 1024 ? Math.Max(1, Bytes / 1024) + " KB" : (Bytes / 1048576.0).ToString("0.0") + " MB"; } }
    }

    /// <summary>
    /// The backup that makes itself (docs/copia-drive-e-contactos-plano.md): once a day, with Aura in front and on Wi-Fi, the same sealed
    /// file of <see cref="CopiaCentro"/> goes to the person's own Drive. The password is not kept: what is kept is a key made from it, in a
    /// file only this user on this phone can open. In the Drive only our own files, of this phone, are ever tidied away, and to the bin.
    /// </summary>
    internal static class CopiaDrive
    {
        public const int Least = 12;
        private const string Folder = "Copias Aura", Mark = "rockaCopia", KeyFile = "copia-auto.bin";
        private const string LastKey = "copia.drive.ultima", TryKey = "copia.drive.tentativa", WhoKey = "copia.drive.conta", WrongKey = "copia.drive.erro", MeKey = "copia.drive.telemovel", SinceKey = "copia.drive.desde", LeftKey = "copia.drive.fora", HadKey = "copia.drive.apps";

        private static IPropertySet Values { get { return ApplicationData.Current.LocalSettings.Values; } }
        private static string Word(string key) { object v; return Values.TryGetValue(key, out v) ? v as string ?? string.Empty : string.Empty; }
        private static DateTime Time(string key) { object v; return Values.TryGetValue(key, out v) && v is long ? new DateTime((long)v, DateTimeKind.Utc) : DateTime.MinValue; }

        // ---- on and off ----

        public static bool On { get { return Word(WhoKey).Length > 0; } }

        public static Task<bool> SignInAsync() { return HasAsync(true); }
        private static async Task<bool> HasAsync(bool ask)
        {
#if DEBUG
            if (Rocka.Ui.Retratos.On) return true;   // the pictures made on the PC: no account and no internet
#endif
            await ContaGoogle.ReadAsync();
            if (ContaGoogle.SignedIn && ContaGoogle.Can(ContaGoogle.Drive)) return true;
            return ask && await EntrarGoogle.AbrirAsync(ContaGoogle.Drive);
        }

        public static async Task TurnOnAsync(string password)
        {
            CopiaFecho with = await Task.Run(() => CopiaCentro.Close(password));
            JsonObject o = new JsonObject();
            o["sal"] = JsonValue.CreateStringValue(Convert.ToBase64String(with.Salt));
            o["voltas"] = JsonValue.CreateNumberValue(with.Turns);
            o["chave"] = JsonValue.CreateStringValue(Convert.ToBase64String(with.Key));
            byte[] shut = (await new DataProtectionProvider("LOCAL=user").ProtectAsync(Encoding.UTF8.GetBytes(o.Stringify()).AsBuffer())).ToArray();
            StorageFile f = await ApplicationData.Current.LocalFolder.CreateFileAsync(KeyFile, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBytesAsync(f, shut);
            CopiaFecho back = await KeyAsync();
            if (!back.Key.SequenceEqual(with.Key)) throw new CopiaErro(L.T("O telemóvel não guardou a chave. Tenta outra vez.", "The phone did not keep the key. Try again."));
            Values.Remove(WrongKey);
            Values.Remove(LastKey);
            Values.Remove(LeftKey);
            Values[SinceKey] = DateTime.UtcNow.Ticks;
            Values[WhoKey] = ContaGoogle.Person;
        }

        public static async Task OffAsync()
        {
            foreach (string k in new[] { WhoKey, WrongKey, TryKey, LastKey, SinceKey, LeftKey, HadKey }) Values.Remove(k);
            StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(KeyFile) as StorageFile;
            if (f != null) await f.DeleteAsync(StorageDeleteOption.PermanentDelete);
        }

        private static async Task<CopiaFecho> KeyAsync()
        {
            try
            {
                byte[] shut = (await FileIO.ReadBufferAsync(await ApplicationData.Current.LocalFolder.GetFileAsync(KeyFile))).ToArray();
                JsonObject o = JsonObject.Parse(Encoding.UTF8.GetString((await new DataProtectionProvider().UnprotectAsync(shut.AsBuffer())).ToArray()));
                return new CopiaFecho { Salt = Convert.FromBase64String(o.GetNamedString("sal")), Turns = (int)o.GetNamedNumber("voltas"), Key = Convert.FromBase64String(o.GetNamedString("chave")) };
            }
            catch (Exception) { throw new CopiaErro(L.T("A chave das cópias já não está neste telemóvel. Desliga a cópia automática e liga-a outra vez.", "The key of the backups is no longer on this phone. Turn the automatic backup off and on again.")); }
        }

        // ---- what is said ----

        /// <summary>Days since the last one that got to the Drive; -1 when there is none or it is off.</summary>
        public static int DaysSince { get { DateTime t = Time(LastKey); return t == DateTime.MinValue ? -1 : Math.Max(0, (int)(DateTime.Now.Date - t.ToLocalTime().Date).TotalDays); } }

        /// <summary>It is on, and for more than a week nothing got there.</summary>
        public static bool Late { get { return On && DateTime.UtcNow - (Time(LastKey) > Time(SinceKey) ? Time(LastKey) : Time(SinceKey)) > TimeSpan.FromDays(7); } }

        public static string Line(out bool wrong)
        {
            wrong = Late;
            if (_going != null && _stop != null && _stop.IsCancellationRequested) return L.T("A parar a cópia de hoje…", "Stopping today's backup…");
            if (_going != null) return L.T("A fazer a cópia de hoje…", "Making today's backup…");
            int days = DaysSince;
            string s = days < 0 ? L.T("Ligada. Ainda não chegou nenhuma ao Drive.", "On. None has got to the Drive yet.") : days == 0 ? L.T("Ligada. A última chegou ao Drive hoje.", "On. The last one got to the Drive today.") : days == 1 ? L.T("Ligada. A última chegou ao Drive ontem.", "On. The last one got to the Drive yesterday.") : L.F("Ligada. A última chegou ao Drive há {0} dias.", "On. The last one got to the Drive {0} days ago.", days);
            string left = Word(LeftKey), why = Word(WrongKey);
            if (left.Length > 0) s += "\n" + L.T("Ficaram de fora: ", "Left out: ") + left + ".";
            if (why.Length > 0) { s += "\n" + why; wrong = true; }
            return s;
        }

        // ---- by itself ----

        private static CancellationTokenSource _stop;
        private static Task _going;
        private static DispatcherTimer _timer;

        /// <summary>Once, when the hub is made: a while after Aura comes to the front it sees whether a backup is due.</summary>
        public static void Watch()
        {
            if (_timer != null) return;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            _timer.Tick += (s, e) => { _timer.Stop(); var go = DueAsync(); };
            Window.Current.VisibilityChanged += (s, e) =>
            {
                if (e.Visible) { _timer.Start(); return; }
                _timer.Stop();
                if (_stop != null) _stop.Cancel();   // off the screen the system may freeze the app: better to stop cleanly
            };
            _timer.Start();
        }

        /// <summary>Stops the one going on by itself and waits for it: the person asked for something that needs the same place.</summary>
        public static async Task StopAsync()
        {
            Task t = _going;
            if (t == null) return;
            if (_stop != null) _stop.Cancel();
            CopiaPage.Refresh();
            await t;
        }

        private static bool Free()
        {
            try
            {
                ConnectionProfile p = NetworkInformation.GetInternetConnectionProfile();
                if (p == null || p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.InternetAccess || p.IsWwanConnectionProfile) return false;
                ConnectionCost c = p.GetConnectionCost();
                return c.NetworkCostType == NetworkCostType.Unrestricted && !c.Roaming;
            }
            catch (Exception) { return false; }
        }

        private static Task DueAsync()
        {
#if DEBUG
            if (Rocka.Ui.Retratos.On) return Task.FromResult(0);
#endif
            DateTime now = DateTime.UtcNow, last = Time(LastKey), tried = Time(TryKey);
            if (!On || _going != null || CopiaCentro.Busy || CopiaPage.Held || !Free()) return Task.FromResult(0);
            // a clock put back does not stop it for ever
            if (last <= now && now - last < TimeSpan.FromHours(20) || tried <= now && now - tried < TimeSpan.FromHours(3)) return Task.FromResult(0);
            return _going = QuietAsync();
        }

        private static async Task QuietAsync()
        {
            await Task.Yield();   // so that _going is set before anything runs
            CopiaPage.Refresh();
            try { await MakeAsync(t => { if (!Free()) _stop.Cancel(); }); }
            catch (Exception) { }   // already written down, for the page
            finally { _going = null; CopiaPage.Refresh(); }
        }

        /// <summary>Makes one and sends it. Throws, with words for the person, when it did not get there; that is written down too.</summary>
        public static async Task<List<CopiaDe>> MakeAsync(Action<string> tell)
        {
            _stop = new CancellationTokenSource();
            CancellationToken stop = _stop.Token;
            StorageFile made = null;
            Values[TryKey] = DateTime.UtcNow.Ticks;
            try
            {
                if (!await HasAsync(false)) throw new CopiaErro(L.T("A entrada na Google acabou. Toca em \"guardar agora no Drive\" para entrares.", "The Google sign-in ended. Touch \"keep now in the Drive\" to sign in."));
                if (ContaGoogle.Person != Word(WhoKey)) throw new CopiaErro(L.T("A conta Google agora é outra. Desliga a cópia automática e liga-a outra vez para usar esta.", "The Google account is another one now. Turn the automatic backup off and on again to use this one."));
                CopiaFecho with = await KeyAsync();
                List<CopiaDe> apps = CopiaCentro.Apps();
                made = await CopiaCentro.SaveQuietAsync(with, apps, a => tell(a.Title), stop);
                stop.ThrowIfCancellationRequested();
                tell(L.T("a enviar para o Drive…", "sending to the Drive…"));

                // whole: nothing failed, nothing was left unread, and no app that was in a whole one before is missing now
                string[] had = Word(HadKey).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                List<CopiaDe> gone = apps.Where(a => a.Out != null && (!a.Absent || a.Closed || had.Contains(a.Name))).ToList();
                bool whole = apps.All(a => a.Out == null || a.Absent && !had.Contains(a.Name)) && apps.All(a => a.Missing == 0);
                int items = apps.Sum(a => a.Items);
                JsonObject marks = new JsonObject();
                Action<string, string> mark = (k, v) => marks[k] = JsonValue.CreateStringValue(v);
                mark(Mark, "1"); mark("telemovel", Me()); mark("aparelho", Phone()); mark("inteira", whole ? "1" : "0"); mark("itens", items.ToString());
                string name = Phone() + " " + DateTime.Now.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture) + ".rocka";
                JsonObject got = await Nuvem.Drive.SendAsync(made, await Nuvem.Drive.FolderAsync(Folder, stop), new Progress<double>(x => tell(L.F("a enviar para o Drive: {0}%", "sending to the Drive: {0}%", (int)(x * 100)))), stop, name, marks);
                long size = (long)(await made.GetBasicPropertiesAsync()).Size, there;
                if (!long.TryParse(got.GetNamedString("size", string.Empty), out there) || there != size || !string.Equals(got.GetNamedString("md5Checksum", string.Empty), await Md5Async(made), StringComparison.OrdinalIgnoreCase))
                {
                    string bad = got.GetNamedString("id", string.Empty);
                    if (bad.Length > 0) try { await Nuvem.Drive.BinAsync(new Nuvem.Ficheiro { Id = bad }); } catch (Exception) { }   // or it would count as a good one
                    throw new CopiaErro(L.T("O ficheiro não chegou igual ao Drive. As cópias anteriores continuam lá.", "The file did not get to the Drive as it was. The backups before it are still there."));
                }

                Values[LastKey] = DateTime.UtcNow.Ticks;
                Values.Remove(WrongKey);
                List<string> left = gone.Select(a => a.Title).Concat(apps.Where(a => a.Out == null && a.Missing > 0).Select(a => a.Title + " (" + a.Missing + ")")).ToList();
                if (whole) Values[HadKey] = string.Join("|", apps.Where(a => a.Out == null && a.Items > 0).Select(a => a.Name).Union(had));
                if (left.Count > 0) Values[LeftKey] = string.Join(", ", left); else Values.Remove(LeftKey);
                try { await TidyAsync(items, stop); } catch (Exception ex) { Falhas.Write("copia no drive, arrumar", ex, null); }   // the backup is there; the tidying waits for the next
                return apps;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                Values[TryKey] = DateTime.UtcNow.AddMinutes(-150).Ticks;   // nothing failed: again in half an hour
                throw new CopiaErro(L.T("Parou a meio, porque a Aura saiu do ecrã ou a rede mudou. Tenta outra vez.", "It stopped halfway, because Aura left the screen or the network changed. Try again."));
            }
            catch (Exception ex)
            {
                Falhas.Write("copia no drive", ex, null);
                Values[WrongKey] = L.F("A última tentativa falhou: {0}", "The last try failed: {0}", Falhas.Say(ex));
                throw;
            }
            finally
            {
                if (made != null) try { await made.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
                _stop.Dispose();
                _stop = null;
            }
        }

        private static async Task<string> Md5Async(StorageFile f)
        {
            CryptographicHash h = HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Md5).CreateHash();
            using (var s = await f.OpenSequentialReadAsync())
                for (; ; )
                {
                    var b = await s.ReadAsync(new Windows.Storage.Streams.Buffer(256 * 1024), 256 * 1024, Windows.Storage.Streams.InputStreamOptions.None);
                    if (b.Length == 0) break;
                    h.Append(b);
                }
            return CryptographicBuffer.EncodeToHexString(h.GetValueAndReset());
        }

        // this phone among the person's others: a name made by chance, that says nothing about it
        private static string Me() { string id = Word(MeKey); if (id.Length == 0) Values[MeKey] = id = Guid.NewGuid().ToString("N"); return id; }
        private static string Phone()
        {
            string n = string.Empty;
            try { n = new Windows.Security.ExchangeActiveSyncProvisioning.EasClientDeviceInformation().SystemProductName ?? string.Empty; } catch (Exception) { }
            n = new string(n.Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-').ToArray()).Trim();
            return n.Length == 0 ? "Windows Phone" : n.Length > 30 ? n.Substring(0, 30).Trim() : n;
        }

        // ---- what is there ----

        public static async Task<List<CopiaNoDrive>> ListAsync()
        {
            List<CopiaNoDrive> all = new List<CopiaNoDrive>();
#if DEBUG
            if (Rocka.Ui.Retratos.On) return Enumerable.Range(0, 3).Select(i => new CopiaNoDrive { Id = "x", Phone = "Lumia 950", Bytes = 2400000 - i * 90000, When = DateTimeOffset.Now.AddDays(-i) }).ToList();
#endif
            foreach (JsonObject o in await Nuvem.Drive.MarkedAsync(Mark))
            {
                JsonObject m = o.GetNamedObject("appProperties", new JsonObject());
                CopiaNoDrive c = new CopiaNoDrive { Id = o.GetNamedString("id", string.Empty), Name = o.GetNamedString("name", string.Empty), Phone = m.GetNamedString("aparelho", string.Empty), Owner = m.GetNamedString("telemovel", string.Empty), Whole = m.GetNamedString("inteira", "0") == "1" };
                long.TryParse(o.GetNamedString("size", "0"), out c.Bytes);
                int.TryParse(m.GetNamedString("itens", "0"), out c.Items);
                if (c.Id.Length > 0 && DateTimeOffset.TryParse(o.GetNamedString("createdTime", string.Empty), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out c.When)) all.Add(c);
            }
            return all.OrderByDescending(c => c.When).ToList();
        }

        private static async Task TidyAsync(int items, CancellationToken stop)
        {
            string me = Me();
            List<CopiaNoDrive> mine = (await ListAsync()).Where(c => c.Owner == me).ToList();
            if (mine.Count == 0 || items * 2 < mine.Max(c => c.Items)) return;   // much less than there was before: nothing is thrown away until it is understood
            foreach (CopiaLa old in CopiaArrumar.Fora(mine.Select(c => new CopiaLa { Id = c.Id, When = c.When, Whole = c.Whole, Items = c.Items }), DateTimeOffset.UtcNow))
            {
                if (stop.IsCancellationRequested) return;   // the next one goes on with it
                await Nuvem.Drive.BinAsync(new Nuvem.Ficheiro { Id = old.Id });
            }
        }

        public static async Task<StorageFile> BringAsync(CopiaNoDrive c, Action<string> tell)
        {
            tell(L.T("a trazer do Drive…", "bringing from the Drive…"));
            return await Nuvem.Drive.BringAsync(new Nuvem.Ficheiro { Id = c.Id, Target = c.Id, Type = "application/octet-stream", Name = c.Name, Size = c.Bytes }, new Progress<double>(x => tell(L.F("a trazer do Drive: {0}%", "bringing from the Drive: {0}%", (int)(x * 100)))), CancellationToken.None);
        }
    }
}
