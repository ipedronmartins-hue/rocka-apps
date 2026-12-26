using System;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.ApplicationModel.Background;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace Notas
{
    /// <summary>
    /// A card that stays in the action center, with a box to write a note from there. It makes no sound and shows no banner; it says how many
    /// notes there are, never what is in them (the action center opens over the lock screen). There until the pin in the app takes it away.
    /// </summary>
    internal static class Cartao
    {
        private const string Tag = "cartao", Group = "fixo", Act = "cartao-escrever", Gone = "cartao-tirado", Again = "cartao-renovar", Back = "cartao-voltar";

        internal static bool On
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["cartao"]; return !(v is bool) || (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["cartao"] = value; }
        }

        /// <summary>The tasks are in place: a card with nobody to take what is written on it would lose the words, so without them there is none.</summary>
        private static bool Ready
        {
            get { return BackgroundTaskRegistration.AllTasks.Values.Any(t => t.Name == Act); }
        }

        /// <summary>Wanted, and with who takes what is written: what the pin shows.</summary>
        internal static bool Up { get { return On && Ready; } }

        /// <summary>The notifications of this app are off in Settings: Windows takes the card and shows nothing.</summary>
        internal static bool Muted
        {
            get { try { return ToastNotificationManager.CreateToastNotifier().Setting != NotificationSetting.Enabled; } catch (Exception) { return false; } }
        }

        private static readonly System.Threading.SemaphoreSlim One = new System.Threading.SemaphoreSlim(1, 1);   // two at once would register each task twice, and keep each note twice

        /// <summary>What was written on the card and could not be kept: it goes back in the box.</summary>
        private static string Pending
        {
            get { return ApplicationData.Current.LocalSettings.Values["cartao-texto"] as string ?? string.Empty; }
            set { if (string.IsNullOrEmpty(value)) ApplicationData.Current.LocalSettings.Values.Remove("cartao-texto"); else ApplicationData.Current.LocalSettings.Values["cartao-texto"] = value.Length > 3000 ? value.Substring(0, 3000) : value; }
        }

        /// <summary>At every start, and when the pin is touched. False: the phone does not let the app work on its own.</summary>
        internal static async Task<bool> SetAsync()
        {
            await One.WaitAsync();
            try { return await SetInsideAsync(); } catch (Exception) { Drop(); Take(); throw; } finally { One.Release(); }
        }

        private static async Task<bool> SetInsideAsync()
        {
            Drop();
            if (!On) { Take(); return true; }
            BackgroundAccessStatus s = await BackgroundExecutionManager.RequestAccessAsync();
#if DEBUG
            s = BackgroundAccessStatus.AlwaysAllowed;   // the development PC has them off for every app
#endif
            if (s == BackgroundAccessStatus.DeniedByUser || s == BackgroundAccessStatus.DeniedBySystemPolicy) { Take(); Rocka.Falhas.Write("cartao", null, "background: " + s); return false; }
            Add(Act, new ToastNotificationActionTrigger());
            Add(Gone, new ToastNotificationHistoryChangedTrigger());
            Add(Again, new TimeTrigger(60, false));   // Windows takes a notification away after three days
            try { Add(Back, new SystemTrigger(SystemTriggerType.UserPresent, false)); } catch (Exception) { }   // each time the phone is unlocked; the others do without it
            await ShowAsync();
            Rocka.Falhas.Write("cartao", null, "set: " + BackgroundTaskRegistration.AllTasks.Count + " tasks, " + s + (Muted ? ", notifications off" : string.Empty) + ", there: " + There());
            return true;
        }

        private static void Drop()
        {
            foreach (var t in BackgroundTaskRegistration.AllTasks.Values.Where(t => t.Name == Act || t.Name == Gone || t.Name == Again || t.Name == Back).ToList()) t.Unregister(false);
        }

        private static void Take() { try { ToastNotificationManager.History.Remove(Tag, Group); } catch (Exception) { } }

        private static void Add(string name, IBackgroundTrigger on)
        {
            BackgroundTaskBuilder b = new BackgroundTaskBuilder { Name = name }; b.SetTrigger(on); b.Register();
        }

        private static bool There() { return ToastNotificationManager.History.GetHistory().Any(t => t.Tag == Tag && t.Group == Group); }

        /// <summary>
        /// Puts the card back when it is not there. Looked at three times: just after "clear all" Windows still lists what it is taking away,
        /// and a card shown at that moment can go with the others.
        /// </summary>
        internal static async Task EnsureAsync()
        {
            // two of these at once do no harm: the same card, once
            foreach (int wait in new[] { 1000, 2500, 4000 })
            {
                await Task.Delay(wait);
                if (Up && !There()) { await ShowAsync(); Rocka.Falhas.Write("cartao", null, "put back" + (Muted ? ", notifications off" : string.Empty)); }
            }
        }

        internal static async Task ShowAsync()
        {
            if (!Up) return;
            string left = Pending, line; bool fits = left.Length > 0 && Fits(left);
            if (left.Length > 0 && !fits) line = Lingua.T("Uma nota não ficou guardada. Abre as Notas.", "A note was not saved. Open Notas.");
            else if (left.Length > 0) line = Lingua.T("Não ficou guardada. Tenta outra vez.", "It was not saved. Try again.");
            else
            {
                var all = await Store.AllAsync(); int notes = all.Count(n => n.When == 0 && !n.Done), later = Store.Upcoming(all).Count();
                line = string.Format(Lingua.T("{0} notas · {1} lembretes", "{0} notes · {1} reminders"), notes, later);
            }
            // the hard space after the title tells the Trinco (Fontes.cs) that this one is a tool and not news
            XmlDocument x = new XmlDocument();
            x.LoadXml("<toast launch=\"cartao\"><visual><binding template=\"ToastGeneric\"><text>" + Lingua.T("Escrever uma nota", "Write a note") + "\u00A0</text><text>" + line + "</text></binding></visual><actions>"
                + "<input id=\"texto\" type=\"text\" placeHolderContent=\"" + Lingua.T("nota ou lembrete", "note or reminder") + "\"" + (fits ? " defaultInput=\"" + Whole(left) + "\"" : string.Empty) + "/>"
                + "<action activationType=\"background\" arguments=\"cartao\" hint-inputId=\"texto\" content=\"" + Lingua.T("guardar", "save") + "\"/></actions><audio silent=\"true\"/></toast>");
            if (!Up) return;   // taken away with the pin while the notes were being read
            ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(x) { Tag = Tag, Group = Group, SuppressPopup = true });
        }

        // the whole text, for an attribute: Lembretes.Esc cuts at 200, and what was cut would be lost at the next "guardar"
        private static string Whole(string s)
        {
            var b = new System.Text.StringBuilder();
            foreach (char c in s)
                if (c == '&') b.Append("&amp;"); else if (c == '<') b.Append("&lt;"); else if (c == '>') b.Append("&gt;"); else if (c == '"') b.Append("&quot;"); else if (c == '\n' || c == '\r') b.Append("&#10;"); else if (c == '\t') b.Append(' '); else if (c >= ' ') b.Append(c);
            return b.ToString();
        }
        private static bool Fits(string s) { return System.Text.Encoding.UTF8.GetByteCount(Whole(s)) < 3500; }   // Windows takes 5 KB for the whole card

        /// <summary>What a card could not keep, tried again when the app opens.</summary>
        internal static async Task AgainAsync()
        {
            if (Pending.Length == 0) return;
            await One.WaitAsync();   // the card may be keeping the same one right now
            try { string left = Pending; if (left.Length == 0) return; await Servico.KeepAsync(left, 0, 0); Pending = null; } finally { One.Release(); }
            await ShowAsync();
        }

        /// <summary>True when the task was one of this card.</summary>
        internal static bool Serve(IBackgroundTaskInstance task)
        {
            string name = task.Task.Name;
            if (name != Act && name != Gone && name != Again && name != Back) return false;
            RunAsync(task, name); return true;
        }

        private static async void RunAsync(IBackgroundTaskInstance task, string name)
        {
            BackgroundTaskDeferral d = task.GetDeferral();
            try
            {
                if (name == Act)
                {
                    var a = task.TriggerDetails as ToastNotificationActionTriggerDetail; object text;
                    if (a == null || a.Argument != "cartao") return;
                    if (a.UserInput.TryGetValue("texto", out text) && text != null && text.ToString().Trim().Length > 0) 
                    {
                        await One.WaitAsync();
                        try
                        {
                            string now = text.ToString().Trim(), was = Pending;
                            if (was.Length > 0 && !Fits(was)) now = was + "\n" + now;   // that one was not in the box: both stay
                            Pending = now;   // before trying: it is only forgotten once the note is kept
                            try { await Servico.KeepAsync(now, 0, 0); Pending = null; } catch (Exception) { }
                        }
                        finally { One.Release(); }
                    }
                    await Task.Delay(600);   // Windows takes the answered card away first
                    await ShowAsync(); await EnsureAsync();
                }
                else
                {
                    var h = task.TriggerDetails as ToastNotificationHistoryChangedTriggerDetail;
                    if (h == null || h.ChangeType != ToastHistoryChangedType.Added) await EnsureAsync();   // our own card arriving is no news
                }
            }
            catch (Exception x) { Rocka.Falhas.Write("cartao", null, name + ": " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            finally { d.Complete(); }
        }
    }
}
