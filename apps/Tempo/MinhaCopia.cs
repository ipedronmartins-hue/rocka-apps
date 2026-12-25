using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Tempo
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "tempo",
                Sections = new List<CopiaSeccao>
                {
                    Copia.SettingObjects("lugares", "places", o => o.GetNamedString("k", string.Empty)),
                    Copia.Asked(Copia.Settings("city", "cityName", "place", "imperial"))
                }
            };
        }
    }
}
