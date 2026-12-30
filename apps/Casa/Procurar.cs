using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.AppService;
using Windows.Foundation.Collections;

namespace Casa
{
    /// <summary>What was typed, looked for in the notes. The Notas looks and answers; an old Notas or none is no answer. Nothing asked or found is written.</summary>
    internal static class Procurar
    {
        internal static async Task<List<Coisa>> NotasAsync(string asked, int most)
        {
            List<Coisa> none = new List<Coisa>(); if (Rocka.Achar.Palavras(asked).Length == 0) return none;
#if DEBUG
            if (Rocka.Ui.Retratos.On) { await Task.Delay(100); return new[] { Uma("Comboio para o Porto", "sai às 9:40, linha 3", "rocka-notas:") }.Where(c => Rocka.Achar.Tem(c.Nome + c.Por, Rocka.Achar.Palavras(asked))).ToList(); }
#endif
            try
            {
                using (AppServiceConnection c = new AppServiceConnection { AppServiceName = Rocka.Procura.Service, PackageFamilyName = Coisas.De("notas").Familia })
                {
                    Task<AppServiceConnectionStatus> open = c.OpenAsync().AsTask(); if (await Task.WhenAny(open, Task.Delay(6000)) != open || open.Result != AppServiceConnectionStatus.Success) return none;
                    Task<AppServiceResponse> a = c.SendMessageAsync(new ValueSet { ["do"] = "procurar", ["texto"] = asked, ["desde"] = 0 }).AsTask(); if (await Task.WhenAny(a, Task.Delay(6000)) != a || a.Result.Status != AppServiceResponseStatus.Success) return none;
                    object ok, l; if (!a.Result.Message.TryGetValue("ok", out ok) || !(ok is bool) || !(bool)ok || !a.Result.Message.TryGetValue("achados", out l)) return none;
                    // only an address of the Notas: an answer is not trusted to open anything else
                    return Rocka.Procura.Unpack(l as string).Where(x => x.Abre.StartsWith("rocka-notas:", StringComparison.Ordinal)).Take(most).Select(x => Uma(x.Titulo, x.Diz, x.Abre)).ToList();
                }
            }
            catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "notes"); return none; }
        }
        private static Coisa Uma(string title, string says, string opens) { return new Coisa { Chave = "achado", Desenho = "notas", Nome = title, Por = says.Replace('\n', ' '), Endereco = opens }; }
    }
}
