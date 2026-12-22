using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Rocka.Ui;
using Windows.Data.Json;
using Windows.Storage;

namespace Cortana
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "cortana",
                Sections = new List<CopiaSeccao>
                {
                    Copia.Asked(Copia.Settings("p_done", "p_name", "p_club", "p_lang", "p_country", "place", "lat", "lon", "useGps", "alertWeather", "alertNews", "alertSport")),
                    Copia.SettingWords("fontes desligadas", "p_off", '|'),
                    Copia.SettingWords("fontes minhas", "p_custom", '\n'),
                    Copia.SettingObjects("temas", "p_topics", o => o.GetNamedString("k", string.Empty), Topics.ReadAgain),
                    Copia.SettingWords("pessoas separadas", "pessoas.separadas", '\n'),
                    Copia.SettingWords("pessoas confirmadas", "pessoas.confirmadas", '\n'),
                    Copia.FileList("ler mais tarde", "ler-mais-tarde.json", o => o.GetNamedString("l", string.Empty), ReadLater.ReadAgainAsync),
                    new CopiaSeccao { Name = "aspeto", Ask = true, Key = Copia.Word, Read = LookAsync, Change = ChangeLookAsync, FileOf = o => o.GetNamedNumber("fundo", 0) == Aparencia.FundoMinha ? Aparencia.PhotoName : null }
                },
                Files = () => Task.FromResult(ApplicationData.Current.GetPublisherCacheFolder(Aparencia.Folder))
            };
        }

        // the look every app shares has no app of its own: it goes with the Cortana. Only when something was chosen, so a new phone takes it
        private static Task<List<JsonObject>> LookAsync()
        {
            List<JsonObject> list = new List<JsonObject>();
            if (Aparencia.Escolhida)
            {
                JsonObject o = Copia.Word("aspeto");
                o["tema"] = JsonValue.CreateNumberValue(Aparencia.Tema);
                o["fundo"] = JsonValue.CreateNumberValue(Aparencia.Fundo);
                o["veu"] = JsonValue.CreateNumberValue(Aparencia.Veu);
                list.Add(o);
            }
            return Task.FromResult(list);
        }

        private static Task ChangeLookAsync(List<JsonObject> put, List<string> gone)
        {
            foreach (string g in gone) Aparencia.Repor();
            foreach (JsonObject o in put) Aparencia.Mudar((int)o.GetNamedNumber("tema", 0), (int)o.GetNamedNumber("fundo", 0), (int)o.GetNamedNumber("veu", 0));
            return Task.FromResult(0);
        }
    }
}
