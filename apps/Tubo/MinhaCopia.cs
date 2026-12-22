using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Tubo
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "tubo",
                Sections = new List<CopiaSeccao>
                {
                    Copia.FileList("ver depois", "later.json", o => o.GetNamedString("id", string.Empty)),
                    new CopiaSeccao { Name = "canais", Key = Copia.Word, Read = ChannelsAsync, Change = ChangeChannelsAsync }
                }
            };
        }

        private static Task<List<JsonObject>> ChannelsAsync()
        {
            var all = Api.Channels;
            if (Api.ChannelsBroken) throw new InvalidOperationException(Falhas.T("Não consegui ler os canais seguidos.", "The followed channels could not be read."));
            return Task.FromResult(all.Select(c => { JsonObject o = Copia.Word(c.Key); o["n"] = JsonValue.CreateStringValue(c.Value ?? string.Empty); return o; }).ToList());
        }

        private static Task ChangeChannelsAsync(List<JsonObject> put, List<string> gone)
        {
            Api.ChangeChannels(put.Select(o => new KeyValuePair<string, string>(Copia.Word(o), o.GetNamedString("n", string.Empty))), gone);
            return Task.FromResult(0);
        }
    }
}
