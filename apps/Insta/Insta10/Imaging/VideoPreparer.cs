using System;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Insta10.ProtocolProbe.Imaging
{
    /// <summary>
    /// Fase 5.30 — prepara um video do aparelho para publicacao no feed.
    ///
    /// POR QUE ISTO EXISTE, e por que e mais cuidadoso que o ImagePreparer
    ///
    /// Um Lumia ARM32 com 1 GB de RAM nao pode simplesmente ler um video
    /// inteiro para a memoria: um MP4 de 30 segundos gravado pela camera do
    /// proprio aparelho passa de 60 MB. Entao aqui nada e carregado em
    /// buffer — trabalhamos sempre com StorageFile, e o envio le do arquivo
    /// em fluxo.
    ///
    /// TRANSCODIFICAR CUSTA CARO. Numa Lumia 640 transcodificar 30 segundos
    /// leva minutos e esquenta o aparelho. Por isso a regra aqui e:
    /// **so transcodifica quando precisa**. Se o video ja e MP4 dentro dos
    /// limites do Instagram, ele passa direto (passe livre), e a publicacao
    /// vira so upload.
    ///
    /// LIMITES DO INSTAGRAM PARA VIDEO DE FEED (confirmados no app oficial)
    ///   - duracao entre 3 e 60 segundos
    ///   - proporcao entre 4:5 (0,8) e 1.91:1
    ///   - largura maxima util 1080 px
    ///   - container MP4, video H.264, audio AAC
    /// </summary>
    public static class VideoPreparer
    {
        public const int MinDurationSeconds = 3;
        public const int MaxDurationSeconds = 60;
        private const uint MaxWidth = 1080;

        public sealed class PreparedVideo
        {
            /// <summary>Arquivo pronto para envio (o original, se passou livre).</summary>
            public StorageFile File { get; set; }
            /// <summary>Capa JPEG — o Instagram exige uma junto do video.</summary>
            public IBuffer CoverBytes { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public int DurationMs { get; set; }
            public long ByteCount { get; set; }
            public bool WasTranscoded { get; set; }
            public int OriginalWidth { get; set; }
            public int OriginalHeight { get; set; }

            public double DurationSeconds { get { return DurationMs / 1000.0; } }

            public string Describe()
            {
                var texto = Width + "x" + Height + " | " +
                            DurationSeconds.ToString("0.0") + " s | " +
                            (ByteCount / 1024 / 1024) + " MB";
                if (WasTranscoded) texto += " (convertido de " + OriginalWidth + "x" + OriginalHeight + ")";
                return texto;
            }
        }

        /// <summary>
        /// Motivo pelo qual um video nao pode ser publicado. Devolvido em vez
        /// de excecao porque isto e informacao para o usuario, nao defeito.
        /// </summary>
        public sealed class VideoRejection : Exception
        {
            public VideoRejection(string mensagem) : base(mensagem) { }
        }

        public static async Task<PreparedVideo> PrepareAsync(
            StorageFile file, IProgress<double> progresso = null)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));

            var props = await file.Properties.GetVideoPropertiesAsync();
            var larguraOriginal = props.Width;
            var alturaOriginal = props.Height;
            var duracaoMs = (int)props.Duration.TotalMilliseconds;

            // Alguns arquivos nao expoem dimensao pelas propriedades (container
            // exotico). Sem largura nao da para decidir nada, entao paramos aqui
            // com uma mensagem util em vez de mandar lixo para o servidor.
            if (larguraOriginal == 0 || alturaOriginal == 0)
                throw new VideoRejection(
                    Insta10.ProtocolProbe.Localization.LocalizationService.Text(
                        "Nao foi possivel ler as dimensoes deste video. Tente um arquivo MP4."));

            if (duracaoMs < MinDurationSeconds * 1000)
                throw new VideoRejection(
                    Insta10.ProtocolProbe.Localization.LocalizationService.Formato(
                        "O video tem menos de {0} segundos. O Instagram recusa videos muito curtos.",
                        MinDurationSeconds));

            if (duracaoMs > MaxDurationSeconds * 1000)
                throw new VideoRejection(
                    Insta10.ProtocolProbe.Localization.LocalizationService.Formato(
                        "O video tem {0} segundos. O limite para o feed e {1} segundos.",
                        duracaoMs / 1000, MaxDurationSeconds));

            var razao = larguraOriginal / (double)alturaOriginal;
            if (razao < 0.8 || razao > 1.91)
                throw new VideoRejection(
                    Insta10.ProtocolProbe.Localization.LocalizationService.Formato(
                        "A proporcao do video ({0}) esta fora da faixa aceita pelo Instagram, que vai de 4:5 a 1.91:1.",
                        razao.ToString("0.00")));

            var precisaConverter = PrecisaConverter(file, larguraOriginal, alturaOriginal);

            StorageFile arquivoFinal = file;
            uint largura = larguraOriginal;
            uint altura = alturaOriginal;

            if (precisaConverter)
            {
                // Alvo: cabe em 1080 de largura, mantendo a proporcao, e com
                // dimensoes pares (exigencia do H.264).
                var escala = Math.Min(1.0, MaxWidth / (double)larguraOriginal);
                largura = Par((uint)Math.Round(larguraOriginal * escala));
                altura = Par((uint)Math.Round(alturaOriginal * escala));

                arquivoFinal = await TranscodificarAsync(file, largura, altura, progresso);
            }

            var basicas = await arquivoFinal.GetBasicPropertiesAsync();

            return new PreparedVideo
            {
                File = arquivoFinal,
                CoverBytes = await ExtrairCapaAsync(file),
                Width = (int)largura,
                Height = (int)altura,
                DurationMs = duracaoMs,
                ByteCount = (long)basicas.Size,
                WasTranscoded = precisaConverter,
                OriginalWidth = (int)larguraOriginal,
                OriginalHeight = (int)alturaOriginal
            };
        }

        /// <summary>
        /// Passe livre: MP4 dentro do limite de largura sai sem conversao. E a
        /// diferenca entre publicar em segundos e publicar em minutos.
        /// </summary>
        private static bool PrecisaConverter(StorageFile file, uint largura, uint altura)
        {
            var extensao = (file.FileType ?? string.Empty).ToLowerInvariant();
            var containerOk = extensao == ".mp4" || extensao == ".m4v";
            if (!containerOk) return true;
            if (largura > MaxWidth || altura > MaxWidth) return true;
            // Dimensao impar quebra alguns decodificadores do lado do servidor.
            if (largura % 2 != 0 || altura % 2 != 0) return true;
            return false;
        }

        private static uint Par(uint valor)
        {
            var v = valor < 2 ? 2 : valor;
            return v % 2 == 0 ? v : v - 1;
        }

        private static async Task<StorageFile> TranscodificarAsync(
            StorageFile origem, uint largura, uint altura, IProgress<double> progresso)
        {
            var destino = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(
                "insta10_upload_" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + ".mp4",
                CreationCollisionOption.GenerateUniqueName);

            // Perfil montado na mao em vez de CreateMp4(VideoEncodingQuality):
            // os presets prontos forcam dimensoes fixas (720p, VGA) e ignorariam
            // a proporcao real do video, que o Instagram valida.
            var perfil = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
            perfil.Video.Width = largura;
            perfil.Video.Height = altura;
            perfil.Video.Bitrate = EstimarBitrate(largura, altura);
            perfil.Audio = AudioEncodingProperties.CreateAac(44100, 2, 96000);

            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
            var preparo = await transcoder.PrepareFileTranscodeAsync(origem, destino, perfil);

            if (!preparo.CanTranscode)
                throw new VideoRejection(
                    Insta10.ProtocolProbe.Localization.LocalizationService.Formato(
                        "Nao foi possivel converter este video ({0}). Tente um arquivo MP4 gravado pela camera do aparelho.",
                        preparo.FailureReason));

            if (progresso != null)
            {
                var operacao = preparo.TranscodeAsync();
                operacao.Progress = (info, percentual) => progresso.Report(percentual);
                await operacao;
            }
            else
            {
                await preparo.TranscodeAsync();
            }

            return destino;
        }

        // 4 Mbps em 1080, proporcional para baixo. Acima disso o proprio
        // Instagram recomprime, entao gastar banda de rede movel nao ajuda.
        private static uint EstimarBitrate(uint largura, uint altura)
        {
            var pixels = largura * (double)altura;
            var referencia = 1080.0 * 1080.0;
            var bitrate = 4000000 * (pixels / referencia);
            if (bitrate < 800000) bitrate = 800000;
            if (bitrate > 5000000) bitrate = 5000000;
            return (uint)bitrate;
        }

        /// <summary>
        /// Capa do video. O Instagram exige uma imagem junto do upload; sem ela
        /// o `configure` recusa. Usamos a miniatura do proprio sistema, que sai
        /// do primeiro quadro e nao custa decodificar o video inteiro.
        /// </summary>
        private static async Task<IBuffer> ExtrairCapaAsync(StorageFile file)
        {
            using (var thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 1080))
            {
                if (thumb == null)
                    throw new VideoRejection("Nao foi possivel gerar a capa deste video.");

                // A miniatura do sistema ja vem JPEG na maioria dos casos, mas
                // nao ha garantia — recodificamos para JPEG para ter certeza.
                var decoder = await BitmapDecoder.CreateAsync(thumb);
                var pixels = await decoder.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                    new BitmapTransform(),
                    ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage);

                using (var saida = new InMemoryRandomAccessStream())
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, saida);
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                        decoder.PixelWidth, decoder.PixelHeight, 96, 96, pixels.DetachPixelData());
                    await encoder.FlushAsync();

                    saida.Seek(0);
                    var buffer = new Windows.Storage.Streams.Buffer((uint)saida.Size);
                    await saida.ReadAsync(buffer, (uint)saida.Size, InputStreamOptions.None);
                    return buffer;
                }
            }
        }
    }
}
