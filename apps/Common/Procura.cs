using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.AppService;
using Windows.ApplicationModel.Background;
using Windows.Data.Json;
using Windows.Foundation.Collections;

namespace Rocka
{
    /// <summary>
    /// The service "rocka.procura": this app looks in its own data for what was asked in the Aura (docs/pesquisa-resposta-video.md). Only
    /// the Aura is answered, and the Casa by the apps that say so (the Notas). Nothing of what was asked or found is written anywhere.
    /// In: do=procurar, texto, desde. Out: ok, achados (JSON), segue (0 when all was seen).
    /// </summary>
    internal static class Procura
    {
        public const string Service = "rocka.procura";
        private const string Cortana = "Rocka.Cortana_dq4cmwdyh1fdt", Casa = "Rocka.Casa_dq4cmwdyh1fdt";

        internal sealed class Volta { public List<Achado> Achados = new List<Achado>(); public int Segue; }

        /// <summary>In OnBackgroundActivated: true when it was this service and it is being answered.</summary>
        public static bool Serve(BackgroundActivatedEventArgs args, Func<string[], int, Task<Volta>> look, bool home = false)
        {
            AppServiceTriggerDetails details = args.TaskInstance.TriggerDetails as AppServiceTriggerDetails;
            if (details == null || details.Name != Service) return false;
            BackgroundTaskDeferral deferral = args.TaskInstance.GetDeferral();
            int done = 0;
            Action finish = () => { if (Interlocked.Exchange(ref done, 1) == 0) try { deferral.Complete(); } catch (Exception) { } };
            args.TaskInstance.Canceled += (s, r) => finish();
            bool ours = details.CallerPackageFamilyName == Cortana || home && details.CallerPackageFamilyName == Casa;
            details.AppServiceConnection.ServiceClosed += (s, e) => finish();
            details.AppServiceConnection.RequestReceived += async (c, e) =>
            {
                AppServiceDeferral d = e.GetDeferral();
                try { await e.Request.SendResponseAsync(ours ? await AnswerAsync(e.Request.Message, look) : new ValueSet { ["ok"] = false }); }
                catch (Exception) { }
                finally { d.Complete(); }
            };
            return true;
        }

        private static async Task<ValueSet> AnswerAsync(ValueSet m, Func<string[], int, Task<Volta>> look)
        {
            ValueSet r = new ValueSet { ["ok"] = false };
            try
            {
                object v;
                string text = m.TryGetValue("texto", out v) ? v as string : null;
                int from = m.TryGetValue("desde", out v) && v is int ? (int)v : 0;
                string[] words = Achar.Palavras(text);
                Volta found = words.Length == 0 ? new Volta() : await Task.Run(() => look(words, from));
                r["achados"] = Pack(found.Achados);
                r["segue"] = found.Segue;
                r["ok"] = true;
            }
            catch (Exception ex) { r["erro"] = ex.GetType().Name; }   // the kind only
            return r;
        }

        public static string Pack(List<Achado> list)
        {
            JsonArray a = new JsonArray();
            foreach (Achado x in list)
            {
                if (a.Count >= Achar.Most) break;
                JsonObject o = new JsonObject();
                o["t"] = JsonValue.CreateStringValue(x.Titulo ?? string.Empty);
                o["d"] = JsonValue.CreateStringValue(x.Diz ?? string.Empty);
                o["q"] = JsonValue.CreateNumberValue(x.Quando);
                o["a"] = JsonValue.CreateStringValue(x.Abre ?? string.Empty);
                a.Add(o);
            }
            return a.Stringify();
        }

        public static List<Achado> Unpack(string json)
        {
            List<Achado> list = new List<Achado>();
            JsonArray a;
            if (string.IsNullOrEmpty(json) || !JsonArray.TryParse(json, out a)) return list;
            foreach (IJsonValue v in a)
            {
                if (v.ValueType != JsonValueType.Object) continue;
                JsonObject o = v.GetObject();
                list.Add(new Achado { Titulo = o.GetNamedString("t", string.Empty), Diz = o.GetNamedString("d", string.Empty), Quando = (long)o.GetNamedNumber("q", 0), Abre = o.GetNamedString("a", string.Empty) });
            }
            return list;
        }
    }
}
