#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;

namespace Cortana
{
    // On the PC, with no other app and no account: an invented day, so the hub can be seen and walked through. Never in a Release build.
    internal static class Fakes
    {
        private const string Picture = "ms-appdata:///local/demo/2.jpg";   // drawn by tools/shots.py

        public static void Setup()
        {
            Profile.Name = "Ana";
            Profile.CountryCode = "PT";
            Profile.Lang = L.PhoneLanguage();
            Profile.Done = true;
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().SetPreferredMinSize(new Windows.Foundation.Size(320, 500));
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().TryResizeView(new Windows.Foundation.Size(360, 616));
        }

        public static WeatherNow Weather()
        {
            List<Day> days = new List<Day>();
            for (int i = 0; i < 6; i++) days.Add(new Day { Name = i == 0 ? L.T("hoje", "today") : DateTime.Today.AddDays(i).ToString("dddd", L.Culture), Glyph = "\U0001F327", Max = "15°", Min = "9°", Rain = "60%" });
            return new WeatherNow { Place = "Porto", Temp = 14, Feels = 13, Min = 9, Max = 15, Code = 61, Wind = 12, RainNext12 = 60, Days = days };
        }

        // news of nobody: a real headline and its photograph belong to the paper
        public static List<Headline> News(int seed)
        {
            string[,] rows =
            {
                { "Festival de luzes volta à beira-rio este fim de semana", "The festival of lights returns to the riverside this weekend", "City Post" },
                { "Nova ciclovia liga o centro à praia em vinte minutos", "New cycle path links the centre to the beach in twenty minutes", "Coast Daily" },
                { "Equipa da casa vence nos descontos e sobe ao segundo lugar", "Home side wins in added time and climbs to second", "Match Day" },
                { "Biblioteca abre à noite na época de exames", "Library stays open at night during exams", "City Post" },
                { "Cientistas contam mais golfinhos ao largo da costa", "Scientists count more dolphins off the coast", "Open Science" },
                { "Mercado antigo reabre com trinta bancas", "Old market reopens with thirty stalls", "Coast Daily" },
                { "Maratona: as ruas cortadas no domingo", "Marathon: the streets closed on Sunday", "Match Day" },
                { "Um telemóvel de 2015 que ainda serve para o dia todo", "A phone from 2015 that still lasts the day", "Small Tech" }
            };
            List<Headline> list = new List<Headline>();
            for (int i = 0; i < 8; i++)
            {
                int k = (i + seed) % 8;
                list.Add(new Headline { Title = L.T(rows[k, 0], rows[k, 1]), Source = rows[k, 2], Link = "https://example.invalid/" + k, Date = DateTimeOffset.Now.AddMinutes(-7 - 23 * i), Summary = string.Empty, Thumb = i % 3 == 2 ? null : "ms-appdata:///local/demo/" + (k % 6 + 1) + ".jpg" });
            }
            return list;
        }

        public static List<GameRow> Games()
        {
            return new List<GameRow>();
        }

        public static List<Appt> Agenda()
        {
            return new List<Appt> { new Appt { Subject = "Reunião com a Inês", When = "10:30", Day = L.T("amanhã", "tomorrow"), Where = "sala 2", Start = DateTime.Now.AddHours(14) }, new Appt { Subject = L.T("Dentista", "Dentist"), When = "16:00", Day = DateTime.Today.AddDays(3).ToString("dddd", L.Culture), Start = DateTime.Now.AddDays(3) } };
        }

        public static List<Rocka.Resumo> Summaries()
        {
            return new List<Rocka.Resumo>
            {
                new Rocka.Resumo { App = "zap", Count = 2, Lines = { "Marta: Então, sábado sempre vais? O comboio das nove ainda tem lugares" } },
                new Rocka.Resumo { App = "x", Count = 1, Lines = { "Rui respondeu" } },
                new Rocka.Resumo { App = "gmail", Count = 3, Lines = { "Inês Duarte", "Biblioteca Municipal" } },
                new Rocka.Resumo { App = "bluesky", Count = 1, Lines = { "Joana gostou da tua publicação" } }
            };
        }

        public static List<Rocka.Passo> Ended() { return new List<Rocka.Passo> { new Rocka.Passo { Id = "x.entrar", Title = "X", Link = "rocka-x:", Expired = true } }; }

        public static List<Human> People()
        {
            string[] names = { "Marta", "Tiago", "Rui Inventado", "Inês", "Joana", "Vítor", "Beatriz", "Dona Alice", "Nuno", "Carla", "Pedro", "Sofia", "Zé" };
            return names.Select((n, i) => { Human h = new Human { Id = "f" + i, Name = n, Photo = i % 3 == 0 ? Picture : null }; h.Networks.Add(new KeyValuePair<string, Rocka.PessoaRede>("zap", new Rocka.PessoaRede { Id = "1", Name = n, Handle = "", Open = "rocka-zap:" })); return h; }).ToList();
        }

        public static List<SocialItem> Social()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return new List<Rocka.SocialPost>
            {
                new Rocka.SocialPost { App = "x", Who = "Joana", Handle = "@joana", Text = "Se a reunião cabe numa mensagem, é uma mensagem.", Link = "https://x.com/joana/status/12345", Time = now - 1300 },
                new Rocka.SocialPost { App = "gram", Who = "tiago", Text = "Água a 15 graus e valeu a pena.", Image = Picture, Link = "https://www.instagram.com/p/a", Time = now - 3600 },
                new Rocka.SocialPost { App = "zap", Who = "Marta", Handle = "conversa", Text = "Então, sábado sempre vais?", Link = "rocka-zap:?chat=1", Time = now - 5000 }
            }.Select(p => new SocialItem(p)).ToList();
        }
    }
}
#endif
