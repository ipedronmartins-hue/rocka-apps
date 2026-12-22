using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Fotos
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "fotos",
                Sections = new List<CopiaSeccao>
                {
                    new CopiaSeccao { Name = "albuns", Key = AnyCase, Read = Albums.ToCopyAsync, Change = Albums.FromCopyAsync },
                    new CopiaSeccao { Name = "favoritas", Key = AnyCase, Read = Favs.ToCopyAsync, Change = Favs.FromCopyAsync }
                }
            };
        }

        // the app takes "Férias" and "férias" for one album, and so must the backup
        private static string AnyCase(JsonObject o) { return Copia.Word(o).ToLowerInvariant(); }
    }
}
