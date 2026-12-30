using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using Windows.UI.Xaml.Media.Imaging;

namespace Casa
{
    /// <summary>One line of the news: from an app of ours, or from the system's own list.</summary>
    public sealed class Aviso
    {
        internal Coisa De; internal string App; internal DateTimeOffset Em; internal uint Id; internal string Marca; internal readonly List<Rocka.Conversa> Conversas = new List<Rocka.Conversa>();
        public string Quem { get; internal set; } public string Que { get; internal set; } public string Quando { get; internal set; }
        public BitmapImage Icone { get { return De != null ? De.Icone : Coisas.Imagem("mensagens"); } }
        public override string ToString() { return Quem + ". " + Que; }
    }

    /// <summary>What is new, read from the folder our apps share and, when the person allows it, from the phone's own notifications. Nothing is kept nor written in the log: only which ones were seen.</summary>
    internal static class Avisos
    {
        private static ApplicationDataContainer S { get { return ApplicationData.Current.LocalSettings; } }
        internal static List<Rocka.Resumo> Resumos = new List<Rocka.Resumo>();
        internal static string SistemaDisse = string.Empty;

        internal static async Task LerAsync()
        {
            try { Resumos = await Rocka.Resumo.ReadAllAsync(); } catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "read"); }
#if DEBUG
            Rocka.Vistos.SoMemoria = Rocka.Ui.Retratos.On;
#endif
            await Rocka.Vistos.LerAsync();
#if DEBUG
            if (Rocka.Ui.Retratos.On)
            {
                DateTimeOffset n = DateTimeOffset.UtcNow;
                Resumos = new List<Rocka.Resumo> {
                    new Rocka.Resumo { App = "zap", Count = 3, Updated = n.AddMinutes(-7), Lines = { "Inês: Chegamos às oito, levo a sobremesa.", "Família: Rui: quem traz as cadeiras?" }, Chats = { "1@demo", "2@demo" }, Names = { "Inês", "Família" } }, new Rocka.Resumo { App = "gmail", Count = 5, Updated = n.AddMinutes(-52), Lines = { "Biblioteca Municipal", "Oficina Silva" } },
                    new Rocka.Resumo { App = "gram", Count = 2, Updated = n.AddHours(-3), Lines = { "Marta: gostou da tua fotografia" } }, new Rocka.Resumo { App = "som", Updated = n, Lines = { "Um dia de chuva", "Os Guarda-Chuvas" } },
                    new Rocka.Resumo { App = "noticias", Updated = n.AddHours(-2), Lines = { "Clube da Ribeira – União do Vale · domingo 18:00", "Nova ponte pedonal abre na primavera", "Mercado municipal volta a ter horário alargado", "Comboios regionais com mais lugares ao fim de semana" } },
                    new Rocka.Resumo { App = "cortana", Updated = n, Lines = { "Chuva\n14°", "Amanhã às 10:30: Reunião com a Inês", "", "14|x|chuva fraca|9|15|70", "" } } };
            }
#endif
        }
        internal static Rocka.Resumo Um(string app) { return Resumos.FirstOrDefault(r => r.App == app); }
        /// <summary>What the Aura left, while it is of today: an old forecast or a past appointment is worse than none.</summary>
        internal static string DaAura(int line) { Rocka.Resumo r = Um("cortana"); return r != null && r.Lines.Count > line && Nucleo.Vale(r.Updated, DateTimeOffset.UtcNow, line == 1) ? r.Lines[line] : string.Empty; }
        internal static int PorLer(Coisa c) { Rocka.Resumo r = c.Resumo == null ? null : Um(c.Resumo); return r == null ? 0 : r.Count; }

        internal static bool Sistema { get { return S.Values["sistema"] is bool && (bool)S.Values["sistema"]; } set { S.Values["sistema"] = value; } }

        /// <summary>The last one read, for whoever draws it.</summary>
        internal static List<Aviso> Lista = new List<Aviso>();

        internal static async Task ListaAsync(HashSet<string> here)
        {
            List<Aviso> l = new List<Aviso>(); DateTimeOffset now = DateTimeOffset.UtcNow;
            foreach (Rocka.Resumo r in Resumos)
            {
                Coisa c = Coisas.Todas.FirstOrDefault(x => x.Resumo == r.App && here.Contains(x.Chave)); if (r.App == "gram" && here.Contains("ping")) c = Coisas.De("ping"); if (c == null) continue;   // left by an app that is gone
                if (r.Count <= 0) { await Rocka.Vistos.PorAsync(r.App, Rocka.Vistos.Lido); continue; }   // read: the next ones are new
                // the same mark the lock makes (apps/Trinco/Fontes.cs): put away there, away here
                string mark = Trinco.Deslize.Marca(r.Count, string.Join("\n", r.Lines) + "\n" + string.Join("\n", r.Private)); if (Rocka.Vistos.Fora(r.App, mark)) continue;
                List<string> lines = r.Lines.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Replace('\n', ' ')).Take(3).ToList();
                l.Add(new Aviso { De = c, App = r.App, Marca = mark, Em = r.Updated, Quem = c.Nome + ", " + r.Count + T(" por ler", " unread"), Que = string.Join("\n", lines), Quando = Nucleo.Ha(r.Updated, now) });
                if (r.App == "zap" || r.App == "gram") for (int i = 0; i < r.Chats.Count && i < r.Names.Count && i < 4; i++)
                    if (r.Chats[i].Length > 0) { string said = i < r.Lines.Count ? r.Lines[i] : string.Empty, start = r.Names[i] + ": "; l[l.Count - 1].Conversas.Add(new Rocka.Conversa { App = r.App, Pela = c.Nome, Id = r.Chats[i], Nome = r.Names[i], Diz = said.StartsWith(start, StringComparison.Ordinal) ? said.Substring(start.Length) : said }); }
            }
            SistemaDisse = string.Empty; if (Sistema && !App.Simples) await DoSistemaAsync(l, now);
            Lista = l.OrderByDescending(a => a.Em).ToList();
        }
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        /// <summary>Whether a phone gives its notifications to an app is not written anywhere: asked, and said when it does not.</summary>
        internal static async Task<bool> PedirAsync()
        {
            try { Sistema = await UserNotificationListener.Current.RequestAccessAsync() == UserNotificationListenerAccessStatus.Allowed; if (!Sistema) SistemaDisse = T("O telemóvel não deu autorização. Podes mudá-la nas Definições, em Privacidade, Notificações.", "The phone did not allow it. You can change it in Settings, Privacy, Notifications."); }
            catch (Exception ex) { Sistema = false; Rocka.Falhas.Write("casa", ex, "listener"); SistemaDisse = T("Este telemóvel não deixa as apps ler os avisos das outras.", "This phone does not let apps read the notifications of others."); }
            return Sistema;
        }
        private static async Task DoSistemaAsync(List<Aviso> l, DateTimeOffset now)
        {
            try
            {
                var ask = UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast).AsTask(); if (await Task.WhenAny(ask, Task.Delay(5000)) != ask) return; var all = ask.Result; _told = false; lock (_gone) _gone.IntersectWith(all.Select(n => n.Id));   // Windows takes a moment to forget the ones put away
                foreach (UserNotification n in all)
                {
                    lock (_gone) if (_gone.Contains(n.Id)) continue;
                    try
                    {
                        // those of ours that leave a summary are already above; the others (a reminder of the Notas) are not
                        string id = n.AppInfo.AppUserModelId ?? string.Empty; Coisa ours = Coisas.Todas.FirstOrDefault(x => x.Familia != null && id.StartsWith(x.Familia + "!", StringComparison.Ordinal)); if (ours != null && (ours.Resumo != null || ours.Chave == "ping")) continue;
                        NotificationBinding b = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric); if (b == null) continue;
                        List<string> t = b.GetTextElements().Select(x => x.Text).Where(x => !string.IsNullOrWhiteSpace(x)).ToList(); if (t.Count == 0 || ours != null && ours.Chave == "notas" && t[0].EndsWith("\u00A0", StringComparison.Ordinal)) continue;   // the card of the Notas is a tool, not news (apps/Notas/Cartao.cs)
                        l.Add(new Aviso { De = ours ?? DoTelemovel(id), Id = n.Id, Em = n.CreationTime, Quem = t[0], Que = t.Count > 1 ? string.Join(" ", t.Skip(1)) : n.AppInfo.DisplayInfo.DisplayName, Quando = Nucleo.Ha(n.CreationTime, now) });
                    }
                    catch (Exception) { }   // one that cannot be read does not hide the others
                }
            }
            catch (Exception ex) { if (!_told) Rocka.Falhas.Write("casa", ex, "listener"); _told = true; SistemaDisse = T("Este telemóvel não deixa as apps ler os avisos das outras.", "This phone does not let apps read the notifications of others."); }
        }
        private static bool _told;   // the same failure at every look is written once

        // the phone and the messages have an address of their own; any other opens by its package
        private static Coisa DoTelemovel(string id)
        {
            string low = id.ToLowerInvariant(); if (low.Contains("commsphone")) return Coisas.De("telefone"); if (low.Contains("microsoft.messaging")) return Coisas.De("mensagens");
            int cut = id.IndexOf('!'); return cut <= 0 ? null : Instaladas.Todas.FirstOrDefault(x => x.Chave.StartsWith("@" + id.Substring(0, cut) + "!", StringComparison.OrdinalIgnoreCase));
        }
        private static readonly HashSet<uint> _gone = new HashSet<uint>();

        /// <summary>Put away here and on the lock, until the app says something newer. The app itself keeps it unread.</summary>
        internal static async Task TirarAsync(Aviso a)
        {
            if (a.App != null) { await Rocka.Vistos.PorAsync(a.App, a.Marca); return; }
            lock (_gone) _gone.Add(a.Id); uint id = a.Id;
            var go = Task.Run(() => { try { UserNotificationListener.Current.RemoveNotification(id); } catch (Exception) { } });   // it can take seconds: nobody waits for it
        }
    }
}
