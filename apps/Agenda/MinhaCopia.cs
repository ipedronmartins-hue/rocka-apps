using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Agenda
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "agenda",
                Sections = new List<CopiaSeccao>
                {
                    new CopiaSeccao { Name = "eventos", Key = Copia.Word, Read = Cal.ToCopyAsync, Change = Cal.FromCopyAsync }
                }
            };
        }
    }
}
