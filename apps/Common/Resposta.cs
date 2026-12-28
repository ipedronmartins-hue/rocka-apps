using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.AppService;
using Windows.Foundation.Collections;
using Windows.Storage;

namespace Rocka
{
    /// <summary>Somebody who wrote. Pela: the app it goes through, as the person knows it.</summary>
    internal sealed class Conversa { internal string App, Pela, Id, Nome, Diz; }
    /// <summary>What became of an answer. Segue: the Relay keeps it and sends it by itself. NaoSei is never sent again without looking.</summary>
    internal enum Ida { Enviada, Segue, Fica, Nao, NaoSei, Velha }

    /// <summary>One answer from outside the app it belongs to: the lock (Trinco) and the action center of the Casa send the same way and tell the same truth.</summary>
    internal static class Resposta
    {
        /// <summary>An answer that was on its way when this app was last awake: through which app. Never who, nor what.</summary>
        internal static string PorSaber { get { return ApplicationData.Current.LocalSettings.Values["porsaber"] as string; } set { if (value == null) ApplicationData.Current.LocalSettings.Values.Remove("porsaber"); else ApplicationData.Current.LocalSettings.Values["porsaber"] = value; } }

        /// <summary>Sent once. Not reached: surely not sent. Reached and silent, or answered in a way not known: nobody can say.</summary>
        internal static async Task<Ida> EnviarAsync(Conversa to, string text, Action<string> nota)
        {
            bool zap = to.App == "zap", asked = false; string service = zap ? "rocka.zap" : "rocka.gram";
            try
            {
                using (AppServiceConnection c = new AppServiceConnection { AppServiceName = service, PackageFamilyName = (zap ? "Rocka.Zap5" : "Rocka.Gram") + "_dq4cmwdyh1fdt" })
                {
                    Task<AppServiceConnectionStatus> o = c.OpenAsync().AsTask(); if (await Task.WhenAny(o, Task.Delay(12000)) != o) { nota(service + ": nao acordou"); return Ida.Nao; }
                    if (o.Result == AppServiceConnectionStatus.AppServiceUnavailable || o.Result == AppServiceConnectionStatus.AppNotInstalled) return Ida.Velha; if (o.Result != AppServiceConnectionStatus.Success) { nota(service + ": " + o.Result); return Ida.Nao; }
                    // the app gives itself up to 25 s: closing the line before that would cut the sending halfway
                    asked = true; Task<AppServiceResponse> a = c.SendMessageAsync(new ValueSet { { "do", "reply" }, { "chat", to.Id }, { "text", text } }).AsTask();
                    if (await Task.WhenAny(a, Task.Delay(35000)) != a || a.Result.Status != AppServiceResponseStatus.Success) { nota(service + ": sem resposta"); return Ida.NaoSei; }
                    ValueSet m = a.Result.Message; object v; string how = m.TryGetValue("estado", out v) ? v as string : null; nota(service + ": " + (how ?? "versao antiga"));
                    if (how == null && m.TryGetValue("ok", out v) && v is bool && (bool)v) return Ida.Enviada;
                    if (how == null && m.TryGetValue("error", out v) && ((v as string) ?? string.Empty).StartsWith("guardada", StringComparison.Ordinal)) return Ida.Segue;
                    return how == "enviada" ? Ida.Enviada : how == "segue" ? Ida.Segue : how == "fica" ? Ida.Fica : how == "nao" ? Ida.Nao : Ida.NaoSei;
                }
            }
            catch (Exception x) { nota(service + ": " + x.GetType().Name); return asked ? Ida.NaoSei : Ida.Nao; }
        }

        /// <summary>Surely not sent: the words may stay, to try again.</summary>
        internal static bool Outra(Ida how) { return how == Ida.Nao || how == Ida.Velha; }
        internal static string Dizer(Ida how, Conversa to)
        {
            Func<string, string, string> T = Lingua.T;
            return how == Ida.Enviada ? T("Enviada.", "Sent.")
                : how == Ida.Segue ? T("Ainda não está confirmada. O Relay trata dela: não a repitas.", "Not confirmed yet. Relay takes care of it: do not send it again.")
                : how == Ida.Fica ? T("Ainda não está confirmada. Está no Relay: abre-o, e não a repitas.", "Not confirmed yet. It is in Relay: open it, and do not send it again.")
                : how == Ida.Nao ? T("Não saiu. Tenta outra vez.", "It was not sent. Try again.")
                : how == Ida.Velha ? T("Atualiza o ", "Update ") + (to.App == "zap" ? "Relay" : "Shutter") + T(" para responder daqui.", " to answer from here.")
                : T("Não sei se foi. Vê no ", "I do not know if it went. Look in ") + to.Pela + T(" antes de repetir.", " before sending it again.");
        }
    }
}
