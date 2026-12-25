using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Som
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "som",
                Sections = new List<CopiaSeccao>
                {
                    Copia.FileList("guardadas", "guardadas.json", o => (int)o.GetNamedNumber("k", 0) + ":" + o.GetNamedString("id", string.Empty)),
                    Copia.FileList("podcasts", "podcasts.json", o => o.GetNamedString("id", string.Empty))
                }
            };
        }
    }
}
