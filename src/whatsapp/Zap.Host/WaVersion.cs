using System;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Zap.Host
{
    /// <summary>
    /// O servidor recusa clientes com a versao do WhatsApp Web muito antiga. A versao atual vem de um ficheiro
    /// publico mantido pela comunidade (wppconnect-team/wa-version) e, se nao der, usa-se a de recurso.
    /// So le texto: nao envia nada.
    /// </summary>
    public static class WaVersion
    {
        private const string Url = "https://raw.githubusercontent.com/wppconnect-team/wa-version/main/versions.json";

        /// <summary>Valida em 2026-10-12. Envelhece: serve so quando a internet nao deixa ir buscar a atual.</summary>
        public static readonly int[] Fallback = { 2, 3000, 1050029226 };

        public static async Task<int[]> FetchAsync()
        {
            try
            {
                using (HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    string json = await http.GetStringAsync(Url).ConfigureAwait(false);
                    Match m = Regex.Match(json, "\"currentVersion\"\\s*:\\s*\"(\\d+)\\.(\\d+)\\.(\\d+)");
                    if (m.Success)
                    {
                        return new[] { int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value) };
                    }
                }
            }
            catch (Exception)
            {
                // sem internet ou sem acesso ao GitHub: usa a de recurso
            }
            return (int[])Fallback.Clone();
        }
    }
}
