using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.ApplicationModel.Appointments;
using Windows.ApplicationModel.AppService;
using Windows.ApplicationModel.Contacts;
using Windows.Foundation.Collections;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace Cortana
{
    /// <summary>One line of the answer: the name of an app, something found in it, or a word about it.</summary>
    public sealed class FindRow
    {
        public string Title { get; set; }
        public string Say { get; set; }
        public string When { get; set; }
        public string Name { get { return string.Join(". ", new[] { Title, Say, When }.Where(s => !string.IsNullOrEmpty(s))); } }
        internal int Place;            // which app, in the order they are shown
        internal bool Head;
        internal Func<Task> Go;        // null: nothing to open
        public Visibility SayShown { get { return string.IsNullOrEmpty(Say) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility HeadShown { get { return Head ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility BodyShown { get { return Head ? Visibility.Collapsed : Visibility.Visible; } }
    }

    /// <summary>
    /// The one search (docs/pesquisa-resposta-video.md): the Aura looks in what she can read herself and asks each app for its own part.
    /// Nothing of what was asked or found is kept or written.
    /// </summary>
    internal static class Procurar
    {
        /// <summary>How an app answered. Mute is not "nothing found", and is told as what it is.</summary>
        internal enum Fim { Found, Mute, Old, Absent }

        internal sealed class Part { internal Fim End = Fim.Found; internal List<FindRow> Rows = new List<FindRow>(); }

        internal static async Task<Part> PeopleAsync(string[] words, string asked)
        {
            Part p = new Part();
            try
            {
#if DEBUG
                await Task.Delay(100);
                foreach (string n in new[] { "Inês Comboio", "Marta Festa", "Pedro Alves" }) if (Achar.Tem(n, words)) p.Rows.Add(new FindRow { Title = n, Say = "+351 900 000 000", Go = () => Task.FromResult(0) });
#else
                ContactStore store = await ContactManager.RequestStoreAsync(ContactStoreAccessType.AllContactsReadOnly);
                if (store == null) { p.End = Fim.Mute; return p; }
                foreach (Contact c in (await store.GetContactReader(new ContactQueryOptions(asked, ContactQuerySearchFields.Name | ContactQuerySearchFields.Phone | ContactQuerySearchFields.Email)).ReadBatchAsync()).Contacts.Take(8))
                {
                    Contact one = c;
                    string phone = c.Phones.Count > 0 ? c.Phones[0].Number : c.Emails.Count > 0 ? c.Emails[0].Address : string.Empty;
                    p.Rows.Add(new FindRow { Title = c.DisplayName ?? string.Empty, Say = phone, Go = () => { ContactManager.ShowFullContactCard(one, new FullContactCardOptions()); return Task.FromResult(0); } });
                }
#endif
            }
            catch (Exception) { p.End = Fim.Mute; }
            return p;
        }

        internal static async Task<Part> CalendarAsync(string[] words)
        {
            Part p = new Part();
            try
            {
                DateTimeOffset now = DateTimeOffset.Now;
#if DEBUG
                await Task.Delay(200);
                List<Appointment> all = new List<Appointment> { new Appointment { Subject = "Comboio para o Porto", Location = "Santa Apolónia", StartTime = now.AddDays(3) }, new Appointment { Subject = "Festa da Inês", StartTime = now.AddDays(-9), AllDay = true } };
#else
                AppointmentStore store = await AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AllCalendarsReadOnly);
                if (store == null) { p.End = Fim.Mute; return p; }
                FindAppointmentsOptions o = new FindAppointmentsOptions { MaxCount = 1500 };
                foreach (string f in new[] { AppointmentProperties.Subject, AppointmentProperties.Location, AppointmentProperties.StartTime, AppointmentProperties.AllDay, AppointmentProperties.Details }) o.FetchProperties.Add(f);
                // in two halves, so that many old ones never take the place of the ones to come
                List<Appointment> all = (await store.FindAppointmentsAsync(now.Date, TimeSpan.FromDays(366), o)).ToList();
                all.AddRange(await store.FindAppointmentsAsync(now.Date.AddDays(-366), TimeSpan.FromDays(366), o));
#endif
                // what comes first, then what went by, the nearest first in both; one that repeats shows once
                HashSet<string> seen = new HashSet<string>();
                foreach (Appointment a in all.Where(a => Achar.Tem(a.Subject + " " + a.Location + " " + a.Details, words)).OrderBy(a => a.StartTime < now.Date ? 1 : 0).ThenBy(a => Math.Abs((a.StartTime - now).TotalMinutes)))
                {
                    if (!seen.Add((a.StartTime < now.Date ? "-" : "+") + a.Subject + "|" + a.Location) || p.Rows.Count >= Achar.Most) continue;
                    DateTimeOffset day = a.StartTime.LocalDateTime.Date;
                    p.Rows.Add(new FindRow { Title = string.IsNullOrWhiteSpace(a.Subject) ? L.T("(sem título)", "(no title)") : a.Subject, Say = a.Location ?? string.Empty, When = Ago(a.StartTime.ToUnixTimeSeconds(), !a.AllDay), Go = () => AppointmentManager.ShowTimeFrameAsync(day, TimeSpan.FromDays(1)).AsTask() });
                }
            }
            catch (Exception) { p.End = Fim.Mute; }
            return p;
        }

        internal static async Task<Part> LaterAsync(string[] words, Action<Headline> open)
        {
            Part p = new Part();
            try
            {
                foreach (Headline h in (await ReadLater.AllAsync()).Where(h => Achar.Tem(h.Title + " " + h.Source + " " + h.Summary, words)).Take(Achar.Most))
                {
                    Headline one = h;
                    p.Rows.Add(new FindRow { Title = h.Title, Say = h.Source, When = Ago(h.Date.ToUnixTimeSeconds(), false), Go = () => { open(one); return Task.FromResult(0); } });
                }
            }
            catch (Exception) { p.End = Fim.Mute; }
            return p;
        }

        /// <summary>
        /// One of our apps, through its service, round after round until it has seen everything. more: called with what each round brought;
        /// false stops it (the sheet was closed, or something else was asked).
        /// </summary>
        internal static async Task<Fim> AskAsync(string package, string asked, int firstWait, Func<List<FindRow>, bool> more)
        {
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                string family = "Rocka." + package + "_dq4cmwdyh1fdt";
                using (AppServiceConnection c = new AppServiceConnection { AppServiceName = Procura.Service, PackageFamilyName = family })
                {
                    Task<AppServiceConnectionStatus> open = c.OpenAsync().AsTask();
                    bool came = await Task.WhenAny(open, Task.Delay(Math.Max(5000, firstWait))) == open;   // it answers only once the app is up
#if DEBUG
                    Data.Note("procura " + package + ": " + (came ? open.Result.ToString() : "?") + " em " + clock.ElapsedMilliseconds + " ms");
#endif
                    if (!came) return Fim.Mute;
                    if (open.Result == AppServiceConnectionStatus.AppNotInstalled) return Fim.Absent;
                    if (open.Result == AppServiceConnectionStatus.AppServiceUnavailable) return Fim.Old;
                    if (open.Result != AppServiceConnectionStatus.Success) return Fim.Mute;
                    int from = 0, found = 0;
                    for (int round = 0; round < 400; round++)
                    {
                        Task<AppServiceResponse> a = c.SendMessageAsync(new ValueSet { ["do"] = "procurar", ["texto"] = asked, ["desde"] = from }).AsTask();
                        if (await Task.WhenAny(a, Task.Delay(round == 0 ? firstWait : 6000)) != a) return Fim.Mute;
#if DEBUG
                        Data.Note("procura " + package + ": " + a.Result.Status + " em " + clock.ElapsedMilliseconds + " ms");
#endif
                        object v;
                        if (a.Result.Status != AppServiceResponseStatus.Success || !a.Result.Message.TryGetValue("ok", out v) || !(v is bool) || !(bool)v) return Fim.Mute;
                        List<Achado> got = Procura.Unpack(a.Result.Message.TryGetValue("achados", out v) ? v as string : null);
                        found += got.Count;
                        if (!more(got.Select(Row).ToList())) return Fim.Found;
                        from = a.Result.Message.TryGetValue("segue", out v) && v is int ? (int)v : 0;
                        if (from <= 0 || found >= Achar.Most) return Fim.Found;
                    }
                    return Fim.Found;
                }
            }
            catch (Exception ex) { Data.Note("procura " + package + ": " + ex.GetType().Name); return Fim.Mute; }
        }

        private static FindRow Row(Achado x)
        {
            string open = x.Abre;
            FindRow r = new FindRow { Title = x.Titulo, Say = x.Diz, When = x.Quando > 0 ? Ago(x.Quando, false) : string.Empty };
            // only an address of our own: an answer is not trusted to open anything else
            Uri u;
            if (Uri.TryCreate(open, UriKind.Absolute, out u) && u.Scheme.StartsWith("rocka-", StringComparison.Ordinal)) r.Go = () => Windows.System.Launcher.LaunchUriAsync(u).AsTask();
            return r;
        }

        // the day, short; with the hour when it is worth it
        private static string Ago(long unix, bool hour)
        {
            DateTime d = DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
            string s = d.Date == DateTime.Today ? L.T("hoje", "today") : d.Date == DateTime.Today.AddDays(1) ? L.T("amanhã", "tomorrow") : d.Date == DateTime.Today.AddDays(-1) ? L.T("ontem", "yesterday") : d.ToString(d.Year == DateTime.Today.Year ? "d/M" : "d/M/yyyy", System.Globalization.CultureInfo.InvariantCulture);
            return hour ? s + " " + d.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : s;
        }
    }
}
