using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rocka;
using Windows.ApplicationModel.AppService;
using Windows.Data.Json;
using Windows.Foundation.Collections;
using Windows.Storage;

namespace Cortana
{
    /// <summary>One app of the backup, and how it went.</summary>
    internal sealed class CopiaDe
    {
        public string Name, Package, Title;
        /// <summary>What it has (when keeping) or what the file brings (when putting back), in words.</summary>
        public string Said;
        /// <summary>Why it stayed out; null when it is in.</summary>
        public string Out;
        public int New, Different, Total;
        /// <summary>Things the app has and could not give, or that did not come back: never called "all".</summary>
        public int Missing;
        /// <summary>It is not on this phone, or it keeps its things closed by the person's choice: said, but nothing went wrong.</summary>
        public bool Absent;
        /// <summary>Absent because the person keeps it locked, not because it is not installed.</summary>
        public bool Closed;
        /// <summary>How many things went in.</summary>
        public int Items;
        /// <summary>The files to put back, and the ones that go over the phone's when the person says to swap.</summary>
        public string[] Files = new string[0], SwapFiles = new string[0];
        public bool Useful { get { return Out == null && New + Different + Files.Length > 0; } }
        public bool Chosen = true;
    }

    /// <summary>
    /// The backup's centre (docs/futuro-plano.md, phase 1): asks each app for its part through "rocka.copia", joins them in one file closed
    /// with the person's password, and the way back. The password stays in this class: it is never kept, logged or sent to an app.
    /// </summary>
    internal static class CopiaCentro
    {
        private const string LastKey = "copia.ultima", PendingKey = "copia.repostas";
        private const string Saved = "copia.rocka", Coming = "repor.rocka", Quiet = "auto.rocka";
        private const int Seconds = 20;
        public static bool Busy { get; private set; }

        public static List<CopiaDe> Apps()
        {
            return new List<CopiaDe>
            {
                new CopiaDe { Name = "cortana", Package = "Cortana", Title = "Aura" }, new CopiaDe { Name = "notas", Package = "Notas", Title = Rocka.Nomes.De("Notas", Profile.Lang) },
                new CopiaDe { Name = "agenda", Package = "Agenda", Title = "Agenda" }, new CopiaDe { Name = "metro", Package = "Navegador", Title = "Metro" },
                new CopiaDe { Name = "tubo", Package = "Tubo", Title = "Short" }, new CopiaDe { Name = "som", Package = "Som", Title = "Stream" },
                new CopiaDe { Name = "mapas", Package = "Mapas", Title = "Mapas" }, new CopiaDe { Name = "fotos", Package = "Fotos", Title = "Fotos" },
                new CopiaDe { Name = "noticias", Package = "Noticias", Title = "Notícias" }, new CopiaDe { Name = "tempo", Package = "Tempo", Title = "Tempo" },
                new CopiaDe { Name = "xis", Package = "Xis", Title = "Flock" },
                new CopiaDe { Name = "gram", Package = "Gram", Title = "Shutter" }, new CopiaDe { Name = "zap", Package = "Zap5", Title = "Relay" },
                new CopiaDe { Name = "codigos", Package = "Codigos", Title = L.T("Códigos", "Codes") }, new CopiaDe { Name = "cofre", Package = "Cofre", Title = Rocka.Nomes.De("Cofre", Profile.Lang) }
            };
        }

        // ---- what is remembered ----

        private static IPropertySet Values { get { return ApplicationData.Current.LocalSettings.Values; } }

        /// <summary>Days since the last backup that reached a file; -1 when there is none.</summary>
        public static int DaysSince
        {
            get
            {
                object v;
                if (!Values.TryGetValue(LastKey, out v) || !(v is long)) return -1;
                return Math.Max(0, (int)(DateTime.Now.Date - new DateTime((long)v, DateTimeKind.Utc).ToLocalTime().Date).TotalDays);
            }
        }

        /// <summary>The apps with a restore that can still be taken back.</summary>
        public static List<string> Pending
        {
            get { object v; return ((Values.TryGetValue(PendingKey, out v) ? v as string : null) ?? string.Empty).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList(); }
            private set { Values[PendingKey] = string.Join("|", value); }
        }

        // ---- asking an app ----

        private static async Task<ValueSet> AskAsync(CopiaDe app, ValueSet m)
        {
            ValueSet r = null;
            if (app.Package == "Cortana") r = await Copia.AnswerAsync(MinhaCopia.Make(), m);
            else
            {
                string late = L.T("não respondeu a tempo. Abre-a uma vez e tenta outra vez.", "it did not answer in time. Open it once and try again.");
                using (AppServiceConnection c = new AppServiceConnection { AppServiceName = Copia.Service, PackageFamilyName = "Rocka." + app.Package + "_dq4cmwdyh1fdt" })
                using (CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromSeconds(Seconds)))
                {
                    try
                    {
                        AppServiceConnectionStatus s = await c.OpenAsync().AsTask(stop.Token);
                        if (s == AppServiceConnectionStatus.AppNotInstalled) { app.Absent = true; throw new CopiaErro(L.T("não está instalada.", "it is not installed.")); }
                        if (s != AppServiceConnectionStatus.Success) throw new CopiaErro(L.T("a versão instalada ainda não sabe fazer a cópia. Atualiza-a.", "the installed version cannot do backups yet. Update it."));
                        AppServiceResponse answer = await c.SendMessageAsync(m).AsTask(stop.Token);
                        if (answer.Status != AppServiceResponseStatus.Success) throw new CopiaErro(late);
                        r = answer.Message;
                    }
                    catch (OperationCanceledException) { throw new CopiaErro(late); }
                }
            }
            object ok, why;
            if (r.TryGetValue("ok", out ok) && ok is bool && (bool)ok) return r;
            if (r.ContainsKey("fechada")) app.Absent = app.Closed = true;
            throw new CopiaErro(r.TryGetValue("erro", out why) && why is string ? (string)why : L.T("recusou o pedido.", "it refused the request."));
        }

        private static ValueSet Order(string what, byte[] key) { ValueSet m = new ValueSet(); m["do"] = what; if (key != null) m["chave"] = key; return m; }
        private static string Text(ValueSet r, string name) { object v; return r.TryGetValue(name, out v) ? v as string ?? string.Empty : string.Empty; }
        private static long Number(ValueSet r, string name) { object v; return r.TryGetValue(name, out v) ? Convert.ToInt64(v) : 0; }
        private static string[] Names(ValueSet r, string name = "ficheiros") { return Text(r, name).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries); }

        // ---- the places ----

        private static async Task<string> PathOfAsync(string part) { return Path.Combine((await Copia.PlaceAsync()).Path, part); }
        private static string Temp(string name) { return Path.Combine(ApplicationData.Current.TemporaryFolder.Path, name); }

        /// <summary>The loose parts and the half-made files go away: at the end of each run, and when the app opens after one that was cut short.</summary>
        public static async Task CleanAsync()
        {
            if (Busy) return;
            _cleaned = true;
            await DropPartsAsync();
            foreach (string f in new[] { Saved, Coming, Quiet }) try { File.Delete(Temp(f)); } catch (Exception) { }
        }

        private static bool _cleaned;
        /// <summary>Only the first time the page is made: later there may be a backup made or open, waiting for the person.</summary>
        public static async Task CleanOnceAsync() { if (_cleaned) return; await Nuvem.Drive.TidyAsync(); await CleanAsync(); }

        private static async Task DropPartsAsync()
        {
            try { await (await Copia.PlaceAsync()).DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
        }

        private static async Task RoomForAsync(long bytes)
        {
            ulong free;
            try { free = (ulong)(await ApplicationData.Current.LocalFolder.Properties.RetrievePropertiesAsync(new[] { "System.FreeSpace" }))["System.FreeSpace"]; }
            catch (Exception) { return; }   // the phone does not say: the writing itself will
            if (free < (ulong)bytes + 20 * 1024 * 1024) throw new CopiaErro(L.T("O telemóvel não tem espaço para isto. Liberta algum e tenta outra vez.", "The phone has no room for this. Free some and try again."));
        }

        // ---- keeping ----

        /// <summary>Makes the backup in this app's temporary folder and reads it all back. An app that fails stays out, with the reason.</summary>
        public static async Task<StorageFile> SaveAsync(string password, List<CopiaDe> apps, Action<CopiaDe> tell)
        {
            if (Busy) throw Taken();
            await CleanAsync();
            return await MakeAsync(() => CopiaFecho.From(password, Turns()), f => CopiaFicheiro.Read(f, password), apps, tell, Saved, CancellationToken.None);
        }

        /// <summary>The same without the person, in a file of its own, closed with what was made from the password when it was turned on.</summary>
        public static Task<StorageFile> SaveQuietAsync(CopiaFecho with, List<CopiaDe> apps, Action<CopiaDe> tell, CancellationToken stop)
        {
            return MakeAsync(() => with, f => CopiaFicheiro.Read(f, with), apps, tell, Quiet, stop);
        }

        public static CopiaFecho Close(string password) { return CopiaFecho.From(password, Turns()); }
        private static CopiaErro Taken() { return new CopiaErro(L.T("Já há uma cópia a meio. Espera que acabe.", "A backup is already going on. Wait for it to end.")); }

        private static async Task<StorageFile> MakeAsync(Func<CopiaFecho> with, Func<Stream, CopiaFicheiro> read, List<CopiaDe> apps, Action<CopiaDe> tell, string name, CancellationToken stop)
        {
            if (Busy) throw Taken();
            Busy = true;
            try
            {
                await RoomForAsync(20 * 1024 * 1024);
                byte[] master = CopiaCifra.Random(32);
                List<CopiaParte> parts = new List<CopiaParte>();
                Dictionary<CopiaParte, string> where = new Dictionary<CopiaParte, string>();
                JsonObject said = new JsonObject();
                foreach (CopiaDe app in apps)
                {
                    stop.ThrowIfCancellationRequested();   // between requests only: one already made is waited for, so nothing writes in the folder after
                    tell(app);
                    try
                    {
                        byte[] key = CopiaCifra.KeyFor(master, app.Name);
                        ValueSet r = await AskAsync(app, Order("guardar", key));
                        List<CopiaParte> mine = new List<CopiaParte> { new CopiaParte { App = app.Name, File = Copia.Data, Size = Number(r, "tamanho") } };
                        where[mine[0]] = await PathOfAsync(app.Name + "-" + Copia.Data);
                        // its files, one request each; one that fails is counted and said, and three in a row mean the app is not answering
                        string[] files = Names(r);
                        int missing = (int)Number(r, "faltam"), row = 0;
                        for (int i = 0; i < files.Length; i++)
                        {
                            stop.ThrowIfCancellationRequested();
                            if (row >= 3) { missing += files.Length - i; break; }
                            try
                            {
                                string place = app.Name + "-" + i;
                                ValueSet m = Order("guardar-ficheiro", key);
                                m["ficheiro"] = files[i];
                                m["lugar"] = place;
                                CopiaParte p = new CopiaParte { App = app.Name, File = files[i], Size = Number(await AskAsync(app, m), "tamanho") };
                                where[p] = await PathOfAsync(place);
                                mine.Add(p);
                                row = 0;
                            }
                            catch (Exception ex) { Falhas.Write("copia, ficheiro de " + app.Name, ex, null); missing++; row++; }
                        }
                        foreach (CopiaParte p in mine) if (new FileInfo(where[p]).Length != p.Size) throw CopiaCifra.Damaged();
                        parts.AddRange(mine);
                        app.Missing = missing;
                        app.Items = Sum(Text(r, "contas"));
                        app.Said = Counts(Text(r, "contas"), missing > 0);
                        app.Said = app.Said.Length == 0 ? Unread(missing).Substring(2) : app.Said + Unread(missing);
                        said[app.Name] = JsonValue.CreateStringValue(Text(r, "contas"));
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { app.Out = Falhas.Say(ex); }
                    tell(app);
                }
                stop.ThrowIfCancellationRequested();
                if (parts.Count == 0) throw new CopiaErro(L.T("Nenhuma app entregou os seus dados. Não fiz a cópia.", "No app gave its data. No backup was made."));
                await RoomForAsync(parts.Sum(p => p.Size));
                JsonObject index = new JsonObject();
                index["feita"] = JsonValue.CreateStringValue(DateTimeOffset.Now.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
                index["contas"] = said;
                await Task.Run(() =>
                {
                    using (FileStream to = File.Create(Temp(name))) CopiaFicheiro.Write(to, with(), master, index, parts, p => File.OpenRead(where[p]));
                    using (FileStream back = File.OpenRead(Temp(name))) read(back).VerifyAll();
                });
                return await ApplicationData.Current.TemporaryFolder.GetFileAsync(name);
            }
            finally
            {
                await DropPartsAsync();
                Busy = false;
            }
        }

        // about a second of work for each guess at the password, on this phone
        private static int Turns()
        {
            const int Sample = 60000;
            Stopwatch w = Stopwatch.StartNew();
            CopiaCifra.FromPassword("medida", CopiaCifra.Random(16), Sample);
            return (int)Math.Max(CopiaFicheiro.LeastTurns, Math.Min(CopiaFicheiro.MostTurns, Sample * 1000.0 / Math.Max(1, w.ElapsedMilliseconds)));
        }

        /// <summary>Copies the backup to where the person chose. Only then is there a "last backup".</summary>
        public static async Task PutAsync(StorageFile made, StorageFile place)
        {
            await made.CopyAndReplaceAsync(place);
            if ((await place.GetBasicPropertiesAsync()).Size != (await made.GetBasicPropertiesAsync()).Size) throw new CopiaErro(L.T("O ficheiro não ficou completo. Escolhe outro sítio.", "The file was not written whole. Choose another place."));
            Values[LastKey] = DateTime.UtcNow.Ticks;
        }

        private static string Unread(int n) { return n > 0 ? L.F(". Ficou por copiar o que não se leu: {0}", ". Not copied because it could not be read: {0}", n) : string.Empty; }

        private static int Sum(string json) { JsonObject o; return JsonObject.TryParse(json, out o) ? (int)o.Sum(c => c.Value.GetNumber()) : 0; }

        private static string Counts(string json, bool unread)
        {
            JsonObject o;
            List<string> list = new List<string>();
            if (JsonObject.TryParse(json, out o))
                foreach (var c in o) if (c.Value.GetNumber() > 0) list.Add(c.Key == "definicoes" || c.Key == "aspeto" ? Section(c.Key) : c.Value.GetNumber() + " " + Section(c.Key));
            return list.Count == 0 && unread ? string.Empty : list.Count == 0 ? L.T("nada para guardar", "nothing to keep") : string.Join(", ", list);
        }

        private static string Section(string name)
        {
            switch (name)
            {
                case "definicoes": return L.T("definições", "settings");
                case "aspeto": return L.T("aspeto", "look");
                case "contas": return L.T("contas de dois passos", "two-step accounts");
                case "cartoes": return L.T("cartões", "cards");
                case "cofres": return L.T("cofres", "vaults");
                case "notas": return L.T("notas", "notes");
                case "eventos": return L.T("eventos", "events");
                case "favoritos": case "favoritas": case "guardadas": return L.T("favoritos", "favourites");
                case "sitios": return L.T("sítios", "sites");
                case "lugares": return L.T("lugares", "places");
                case "percursos": return L.T("percursos", "tracks");
                case "albuns": return L.T("álbuns", "albums");
                case "canais": return L.T("canais", "channels");
                case "ver depois": return L.T("para ver depois", "to watch later");
                case "ler mais tarde": return L.T("para ler mais tarde", "to read later");
                case "clubes": return L.T("clubes", "clubs");
                case "comunidades": return L.T("comunidades", "communities");
                case "silenciadas": return L.T("conversas silenciadas", "muted chats");
                case "temas": return L.T("temas", "topics");
                case "fontes minhas": return L.T("fontes tuas", "sources of yours");
                case "fontes desligadas": return L.T("fontes desligadas", "sources turned off");
                case "pessoas separadas": case "pessoas confirmadas": return L.T("correções de pessoas", "corrections to people");
                default: return L.T("escolhas por sítio", "choices by site");   // the browser's: sound, passwords never kept
            }
        }

        // ---- putting back ----

        /// <summary>A backup open and checked to the last byte, waiting for the person to say what to put back.</summary>
        internal sealed class Aberta : IDisposable
        {
            public CopiaFicheiro File;
            public List<CopiaDe> Apps;
            public DateTimeOffset Made;
            internal FileStream From;
            public void Dispose() { From.Dispose(); }
        }

        public static async Task<Aberta> OpenAsync(StorageFile file, string password, Action<string> tell)
        {
            if (Busy) throw Taken();
            await CleanAsync();
            Busy = true;
            FileStream from = null;
            try
            {
                tell(L.T("a verificar o ficheiro…", "checking the file…"));
                await RoomForAsync((long)(await file.GetBasicPropertiesAsync()).Size);
                await file.CopyAsync(ApplicationData.Current.TemporaryFolder, Coming, NameCollisionOption.ReplaceExisting);
                CopiaFicheiro c = await Task.Run(() =>
                {
                    from = File.OpenRead(Temp(Coming));
                    CopiaFicheiro f = CopiaFicheiro.Read(from, password);
                    f.VerifyAll();
                    return f;
                });
                Aberta open = new Aberta { File = c, From = from, Apps = new List<CopiaDe>() };
                DateTimeOffset.TryParse(c.Index.GetNamedString("feita", string.Empty), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out open.Made);
                List<CopiaDe> known = Apps();
                foreach (string name in c.Parts.Select(p => p.App).Distinct())
                {
                    CopiaDe app = known.FirstOrDefault(a => a.Name == name) ?? new CopiaDe { Name = name, Title = name, Out = L.T("esta versão ainda não a conhece. Atualiza a Aura.", "this version does not know it yet. Update Aura.") };
                    open.Apps.Add(app);
                    if (app.Out != null) { app.Chosen = false; continue; }
                    tell(app.Title);
                    try
                    {
                        await TakeOutAsync(open, name, Copia.Data, name + "-" + Copia.Data);
                        ValueSet r = await AskAsync(app, Order("ver", CopiaCifra.KeyFor(c.Master, name)));
                        app.Total = (int)Number(r, "total");
                        app.New = (int)(Number(r, "novos") + Number(r, "trocados"));
                        app.Different = (int)Number(r, "diferentes");
                        app.Files = Names(r);
                        app.SwapFiles = Names(r, "ficheiros-troca");
                        app.Chosen = app.Useful;
                        app.Said = app.Total == 0 ? L.T("nada guardado", "nothing kept")
                            : app.New == 0 && app.Files.Length > 0 ? L.F("{0} no ficheiro, faltam cá {1} imagens", "{0} in the file, {1} pictures missing here", app.Total, app.Files.Length)
                            : app.New == 0 ? L.F("{0} no ficheiro, nada a acrescentar", "{0} in the file, nothing to add", app.Total)
                            : L.F("{0} no ficheiro, {1} para repor", "{0} in the file, {1} to put back", app.Total, app.New);
                    }
                    catch (Exception ex) { app.Out = Falhas.Say(ex); app.Chosen = false; }
                }
                return open;
            }
            catch (Exception)
            {
                if (from != null) from.Dispose();
                Busy = false;
                await CleanAsync();
                throw;
            }
            finally { Busy = false; }
        }

        private static async Task TakeOutAsync(Aberta open, string app, string file, string place)
        {
            CopiaParte p = open.File.Parts.FirstOrDefault(x => x.App == app && x.File == file);
            if (p == null) throw CopiaCifra.Damaged();
            string to = await PathOfAsync(place);
            await Task.Run(() => { using (FileStream s = File.Create(to)) open.File.Extract(p, s); });
        }

        /// <summary>Puts back the chosen apps. "Swap": the person said the backup's name, city, clubs and look win over the phone's.</summary>
        public static async Task RestoreAsync(Aberta open, bool swap, Action<CopiaDe> tell)
        {
            Busy = true;
            try
            {
                foreach (CopiaDe app in open.Apps.Where(a => a.Chosen && a.Out == null))
                {
                    tell(app);
                    try
                    {
                        byte[] key = CopiaCifra.KeyFor(open.File.Master, app.Name);
                        int missing = 0;
                        string[] files = swap ? app.Files.Union(app.SwapFiles).ToArray() : app.Files;
                        // written before the first request: one that times out may have changed something, and must be possible to take back
                        Pending = Pending.Union(new[] { app.Name }).ToList();
                        for (int i = 0; i < files.Length; i++)
                        {
                            string place = app.Name + "-" + i;
                            try
                            {
                                await TakeOutAsync(open, app.Name, files[i], place);
                                ValueSet f = Order("repor-ficheiro", key);
                                f["ficheiro"] = files[i];
                                f["lugar"] = place;
                                await AskAsync(app, f);
                            }
                            catch (Exception ex) { Falhas.Write("reposicao, ficheiro de " + app.Name, ex, null); missing++; }
                            try { File.Delete(await PathOfAsync(place)); } catch (Exception) { }
                        }
                        ValueSet m = Order("repor", key);
                        m["trocar"] = swap;
                        ValueSet r = await AskAsync(app, m);
                        long done = Number(r, "novos") + Number(r, "trocados");
                        app.Missing = missing;
                        app.Said = done == 0 ? files.Length > missing ? L.F("{0} imagens repostas", "{0} pictures put back", files.Length - missing) : L.T("nada a acrescentar", "nothing to add") : L.F("{0} repostos", "{0} put back", done);
                        if (missing > 0) app.Said += L.F(". Imagens que não voltaram: {0}. Repõe outra vez para tentar", ". Pictures that did not come back: {0}. Put it back again to retry", missing);
                    }
                    catch (Exception ex) { app.Out = Falhas.Say(ex); }
                    tell(app);
                }
            }
            finally
            {
                open.Dispose();
                Busy = false;
                await CleanAsync();
            }
        }

        /// <summary>"Desfazer" (undo) or "está bem" (forget what was there before) in every app with a restore pending. Returns the ones that failed.</summary>
        public static async Task<List<CopiaDe>> SettleAsync(bool undo, Action<CopiaDe> tell)
        {
            if (Busy) throw Taken();
            Busy = true;
            List<CopiaDe> failed = new List<CopiaDe>();
            try
            {
                foreach (CopiaDe app in Apps().Where(a => Pending.Contains(a.Name)))
                {
                    tell(app);
                    try
                    {
                        await AskAsync(app, Order(undo ? "desfazer" : "esquecer", null));
                        Pending = Pending.Where(n => n != app.Name).ToList();
                    }
                    catch (Exception ex) { app.Out = Falhas.Say(ex); failed.Add(app); }
                }
            }
            finally { Busy = false; }
            return failed;
        }
    }
}
