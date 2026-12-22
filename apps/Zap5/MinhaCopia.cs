using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Zap
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "zap",
                Sections = new List<CopiaSeccao>
                {
                    Copia.Settings("notify", "notifyMode", "tilePrivate", "enterSends", "textSize"),
                    Copia.SettingWords("silenciadas", "muted", '|', Notify.ReadMutedAgain)
                }
            };
        }
    }
}
