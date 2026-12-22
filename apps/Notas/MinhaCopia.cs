using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Notas
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "notas",
                Sections = new List<CopiaSeccao>
                {
                    new CopiaSeccao
                    {
                        Name = "notas", Key = o => o.GetNamedString("id", string.Empty), Read = Store.ToCopyAsync, Change = Store.FromCopyAsync,
                        Newer = (mine, theirs) => theirs.GetNamedNumber("updated", 0) > mine.GetNamedNumber("updated", 0),
                        FileOf = o => o.GetNamedString("photo", string.Empty)
                    }
                },
                Files = async () => await ApplicationData.Current.LocalFolder.CreateFolderAsync("fotos", CreationCollisionOption.OpenIfExists)
            };
        }
    }
}
