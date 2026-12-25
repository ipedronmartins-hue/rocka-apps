#if DEBUG
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;

namespace Documentos
{
    /// <summary>Invented documents and an invented photograph, for the development tour only. The files are put in LocalState\\provas by tools/shots.py.</summary>
    internal static class Provas
    {
        public static async void Encher()
        {
            try
            {
                StorageFolder f = await ApplicationData.Current.LocalFolder.GetFolderAsync("provas"); int day = 0;
                foreach (string n in new[] { "Lista de compras.txt", "Orçamento da casa.xlsx", "Ata da reunião.docx", "Contrato da luz.pdf" }) { Recente r = await Recentes.JuntarAsync(await f.GetFileAsync(n)); r.Quando = DateTime.Now.AddDays(-3 + day++); }
                Recentes.Todos[0].De = 3; Recentes.Todos[0].Onde = 1; Recentes.Guardar(); Changed?.Invoke();
            }
            catch (Exception ex) { Rocka.Falhas.Write("provas", ex, "fill"); }
        }
        public static Action Changed;

        // a crooked sheet with a shadow, on a dark table
        public static async Task FolhasAsync(Func<Imagem, Task> to)
        {
            int w = 900, h = 1200; byte[] p = new byte[w * h * 4];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                double u = (x - 130 + y * .06) / 660, v = (y - 110 - x * .05) / 930; bool sheet = u >= 0 && u <= 1 && v >= 0 && v <= 1, ink = u > .1 && u < (((int)(v * 36)) % 5 == 4 ? .6 : .9) && v > .1 && v < .9 && ((int)(v * 36)) % 2 == 0 && ((int)(u * 90) * 7 + (int)(v * 36) * 5) % 11 > 2;
                double g = (sheet ? ink ? 70 : 225 : 55) * (1 - .35 * x / w); int i = (y * w + x) * 4; p[i] = (byte)(g * (sheet ? .92 : .6)); p[i + 1] = (byte)(g * (sheet ? .97 : .75)); p[i + 2] = (byte)g; p[i + 3] = 255;
            }
            await to(new Imagem(w, h, p));
        }
    }
}
#endif
