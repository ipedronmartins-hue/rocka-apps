using System;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Insta10.ProtocolProbe.Imaging
{
    /// <summary>
    /// Fase 5.9 — prepara uma imagem do aparelho para envio.
    ///
    /// Por que nao mandar o arquivo cru: o `rupload_igphoto` espera JPEG, e a
    /// galeria de um Lumia tem PNG, e as fotos da propria camera passam de
    /// 3000 px de largura. Subir isso num aparelho ARM32 com 1 GB de RAM e em
    /// rede movel e pedir para falhar — por memoria, por tempo, ou pela franquia
    /// do usuario.
    ///
    /// Entao sempre transcodificamos para JPEG e limitamos a dimensao maior:
    /// 1080 px no modo normal (que e o que o Instagram usa de qualquer forma) e
    /// 1440 px no modo HD.
    /// </summary>
    public static class ImagePreparer
    {
        public sealed class PreparedImage
        {
            public IBuffer Bytes { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public int OriginalWidth { get; set; }
            public int OriginalHeight { get; set; }
            public bool WasResized { get; set; }

            // O servico aceita, para foto, proporcoes entre 4:5 (0,8) e 1.91:1.
            // A foto que falhou no aparelho era 1080x608 — proporcao 1,78, dentro
            // da faixa, mas vale sinalizar quando estiver fora, porque e a causa
            // mais comum de recusa sem mensagem.
            public bool AspectRatioOutOfRange
            {
                get
                {
                    if (Width <= 0 || Height <= 0) return false;
                    var razao = Width / (double)Height;
                    return razao < 0.8 || razao > 1.91;
                }
            }

            public string Describe()
            {
                var texto = Width + "x" + Height + " | " + (Bytes == null ? 0 : Bytes.Length / 1024) + " KB";
                if (WasResized) texto += " (original " + OriginalWidth + "x" + OriginalHeight + ")";
                if (AspectRatioOutOfRange) texto += " | ATENÇÃO: proporção fora da faixa aceita (4:5 a 1.91:1)";
                return texto;
            }
        }

        public static async Task<PreparedImage> PrepareAsync(StorageFile file, bool highQuality)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            try
            {
                return await RunAsync(file, highQuality ? 1440u : 1080u);
            }
            catch (OutOfMemoryException)
            {
                // a 1 GB phone with a big photo: once more at a smaller size before giving up
                GC.Collect();
                try { return await RunAsync(file, 720u); }
                catch (OutOfMemoryException) { throw new InvalidOperationException("A foto é grande demais para a memória do telemóvel. Reduz-la na app Fotos e tenta de novo."); }
            }
        }

        // The photo is decoded already scaled and already turned the right way up (so no orientation tag is left to disagree with the
        // size) and written again as a new JPEG: one path for JPEG, PNG and anything else, with no transcoding quirks.
        private static async Task<PreparedImage> RunAsync(StorageFile file, uint maiorLado)
        {
            using (var origem = await file.OpenAsync(FileAccessMode.Read))
            {
                var decoder = await BitmapDecoder.CreateAsync(origem);
                // the size as it is seen: a portrait photo may be stored sideways with a tag that turns it
                bool tombada = false;
                try
                {
                    var props = await decoder.BitmapProperties.GetPropertiesAsync(new[] { "System.Photo.Orientation" });
                    BitmapTypedValue v;
                    if (props.TryGetValue("System.Photo.Orientation", out v) && v.Value != null)
                    {
                        int o = Convert.ToInt32(v.Value);
                        tombada = o >= 5 && o <= 8;
                    }
                }
                catch (Exception) { }
                var larguraOriginal = tombada ? decoder.PixelHeight : decoder.PixelWidth;
                var alturaOriginal = tombada ? decoder.PixelWidth : decoder.PixelHeight;

                var largura = larguraOriginal;
                var altura = alturaOriginal;
                var redimensionou = false;
                if (largura > maiorLado || altura > maiorLado)
                {
                    var escala = Math.Min(maiorLado / (double)largura, maiorLado / (double)altura);
                    largura = (uint)Math.Max(1, Math.Round(largura * escala));
                    altura = (uint)Math.Max(1, Math.Round(altura * escala));
                    redimensionou = true;
                }

                // the transform scales in the stored orientation
                uint tw = tombada ? altura : largura, th = tombada ? largura : altura;
                var pixels = await decoder.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                    new BitmapTransform { ScaledWidth = tw, ScaledHeight = th, InterpolationMode = BitmapInterpolationMode.Fant },
                    ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage);
                byte[] dados = pixels.DetachPixelData();

                using (var destino = new InMemoryRandomAccessStream())
                {
                    var opcoes = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(0.9, Windows.Foundation.PropertyType.Single) } };
                    var jpeg = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, destino, opcoes);
                    jpeg.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, largura, altura, 96, 96, dados);
                    await jpeg.FlushAsync();
                    dados = null;

                    destino.Seek(0);
                    var buffer = new Windows.Storage.Streams.Buffer((uint)destino.Size);
                    await destino.ReadAsync(buffer, (uint)destino.Size, InputStreamOptions.None);

                    return new PreparedImage
                    {
                        Bytes = buffer,
                        Width = (int)largura,
                        Height = (int)altura,
                        OriginalWidth = (int)larguraOriginal,
                        OriginalHeight = (int)alturaOriginal,
                        WasResized = redimensionou
                    };
                }
            }
        }
    }
}
