using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Navegador
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "metro",
                Sections = new List<CopiaSeccao>
                {
                    Copia.FileList("favoritos", "favoritos.json", o => o.GetNamedString("u", string.Empty), Library.ReadFavoritesAgainAsync),
                    Copia.SettingObjects("sitios", "sites", o => o.GetNamedString("u", string.Empty), Browser.TellSitesPutBack),
                    Copia.SettingWords("com som", "sound", '|'),
                    Copia.Settings("rsize", "rtheme", "scale", "engine", "theme", "openlast", "desktop", "AdBlock", "askdown", "keeptabs")
                }
            };
        }
    }
}
