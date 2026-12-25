#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;

namespace Fundos
{
    /// <summary>Drawings for the pictures of the app, and real photos put through the same road as the screens.</summary>
    internal static class Provas
    {
        public static async Task FazerAsync()
        {
            string at = ApplicationData.Current.LocalFolder.Path; if (Rocka.Ui.Retratos.On && (await Fundo.FeitosAsync()).Count == 0) { uint[,] c = { { 0x1F2A44, 0x00B7C3 }, { 0x744DA9, 0xFFB900 }, { 0x00677A, 0x000000 }, { 0x8A2B4F, 0xF7630C } }; for (int i = 0; i < 4; i++) { StorageFile f = await Fundo.GuardarAsync(Imagem.Desenhar((Forma)(1 + i % 3), c[i, 0], c[i, 1], i + 4, 540, 960)); if (i == 3) ApplicationData.Current.LocalSettings.Values["inicio"] = f.Name; } }
            string ask = Path.Combine(at, "real.txt"); if (!File.Exists(ask)) return; File.Delete(ask); StringBuilder o = new StringBuilder(); Directory.CreateDirectory(Path.Combine(at, "saida"));
            foreach (string n in Directory.GetFiles(Path.Combine(at, "fotos")).Select(Path.GetFileName))
            {
                var t = System.Diagnostics.Stopwatch.StartNew(); try
                {
                    StorageFile f = await StorageFile.GetFileFromPathAsync(Path.Combine(at, "fotos", n)); var size = await Fundo.TamanhoAsync(f); Pixeis small = await Fundo.LerAsync(f, 1, .7e6); Corte cut = new Corte(small.W, small.H, 360, 640); cut.Mexer(0, 0, 2, 90, 160);
                    double use = cut.Largura / small.W; Pixeis all = await Fundo.LerAsync(f, 1080 / (use * size.Width), 12e6); Pixeis p = Imagem.Cortar(all, cut.Esquerda / small.W * all.W, cut.Topo / small.H * all.H, use * all.W, cut.Altura / small.H * all.H, 1080, 1920); StorageFile made = await Fundo.GuardarAsync(p); File.Copy(made.Path, Path.Combine(at, "saida", n + ".jpg"), true); await made.DeleteAsync();
                    o.Append(n + ": " + size.Width + "x" + size.Height + " pequena " + small.W + "x" + small.H + " lida " + all.W + "x" + all.H + " canto " + Math.Round(cut.Esquerda / small.W, 4) + "," + Math.Round(cut.Topo / small.H, 4) + " tamanho " + Math.Round(use, 4) + "," + Math.Round(cut.Altura / small.H, 4) + " " + t.ElapsedMilliseconds + " ms\n");
                }
                catch (Exception ex) { o.Append(n + " ERRO " + ex.GetType().Name + " " + ex.Message + "\n"); }
            }
            File.WriteAllText(Path.Combine(at, "real-out.txt"), o.ToString());
        }
    }
}
#endif
