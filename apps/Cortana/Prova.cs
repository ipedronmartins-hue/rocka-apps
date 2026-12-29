#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Rocka;
using Windows.Storage;

namespace Cortana
{
    /// <summary>
    /// Development only: with prova.txt in LocalState ("guardar", "repor", "desfazer" or "confirmar") the app runs that step of the backup
    /// for real, through the other apps' services, and writes what happened in prova-log.txt. Driven by tools\prova_copia.py.
    /// </summary>
    internal static class Prova
    {
        private const string Password = "só para a prova";

        public static async Task RunAsync()
        {
            string dir = ApplicationData.Current.LocalFolder.Path, asked = Path.Combine(dir, "prova.txt");
            if (!File.Exists(asked)) return;
            string[] what = File.ReadAllText(asked).Trim().Split(' ');
            // "=b" at the end: another file, for restores of two backups in a row
            string name = "prova" + (what.Last().StartsWith("=") ? what.Last().Substring(1) : string.Empty) + ".rocka";
            File.Delete(asked);
            StringBuilder log = new StringBuilder();
            try
            {
                if (what[0] == "guardar")
                {
                    var apps = CopiaCentro.Apps();
                    var w = System.Diagnostics.Stopwatch.StartNew();
                    StorageFile made = await CopiaCentro.SaveAsync(Password, apps, a => { });
                    await made.CopyAsync(ApplicationData.Current.LocalFolder, name, NameCollisionOption.ReplaceExisting);
                    foreach (var a in apps) log.AppendLine(a.Name + ": " + (a.Out != null ? "FORA " + a.Out : a.Said));
                    log.AppendLine("ms " + w.ElapsedMilliseconds);
                }
                else if (what[0] == "repor")
                {
                    // from where the ones of the Drive come: a wrong password and the opening itself must leave it there
                    StorageFolder box = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("abertos", CreationCollisionOption.OpenIfExists);
                    StorageFile file = await (await ApplicationData.Current.LocalFolder.GetFileAsync(name)).CopyAsync(box, name, NameCollisionOption.ReplaceExisting);
                    try { (await CopiaCentro.OpenAsync(file, "errada!!", t => { })).Dispose(); log.AppendLine("ERRO: abriu com a palavra-passe errada"); }
                    catch (CopiaErro ex) { log.AppendLine("errada recusada: " + ex.Password); }
                    var open = await CopiaCentro.OpenAsync(file, Password, t => { });
                    foreach (var a in open.Apps) log.AppendLine("ver " + a.Name + ": " + (a.Out != null ? "FORA " + a.Out : a.Said + " | dif " + a.Different));
                    await CopiaCentro.RestoreAsync(open, what.Length > 1 && what[1] == "trocar", a => { });
                    foreach (var a in open.Apps.Where(x => x.Chosen)) log.AppendLine("reposta " + a.Name + ": " + (a.Out != null ? "FORA " + a.Out : a.Said));
                }
                else
                {
                    foreach (var a in await CopiaCentro.SettleAsync(what[0] == "desfazer", a => { })) log.AppendLine("falhou " + a.Name + ": " + a.Out);
                }
                log.AppendLine("pendentes " + string.Join(",", CopiaCentro.Pending));
                string left = Path.Combine(ApplicationData.Current.GetPublisherCacheFolder("resumos").Path, Copia.Folder);
                log.AppendLine("partes soltas " + (Directory.Exists(left) ? Directory.GetFiles(left).Length : 0));
            }
            catch (Exception ex) { log.AppendLine("ERRO: " + ex); }
            File.WriteAllText(Path.Combine(dir, "prova-log.txt"), log + "FIM");
        }
    }
}
#endif
