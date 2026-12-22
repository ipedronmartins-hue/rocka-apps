using System;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Imaging
{
    /// <summary>
    /// Fase 4.4 — ponto unico de criacao de BitmapImage a partir de URL remota.
    ///
    /// Motivo: ate a 4.3 todo modelo fazia `new BitmapImage(uri)` direto. Sem
    /// DecodePixelWidth, o XAML decodifica a imagem na resolucao original — uma
    /// foto de feed do Instagram costuma vir em 1080x1350, ou seja ~5,8 MB de
    /// bitmap descomprimido (1080*1350*4 bytes) para ser exibida num espaco de
    /// menos de 500 px de largura. Num Lumia ARM32 com 1 GB de RAM, algumas
    /// dezenas dessas na rolagem do feed levam a OutOfMemoryException ou ao
    /// encerramento silencioso pelo gerenciador de memoria do aparelho.
    ///
    /// Definindo DecodePixelWidth, o decodificador ja entrega o bitmap na escala
    /// necessaria. DecodePixelType.Logical faz o valor ser interpretado em pixels
    /// logicos (independentes de DPI), que e a mesma unidade usada nas larguras
    /// do XAML — assim o numero aqui corresponde ao tamanho real do controle.
    /// </summary>
    public static class RemoteImage
    {
        // Larguras logicas alinhadas com o layout do MainPage.xaml.
        public const int MediaWidth = 420;      // foto do feed / carrossel (largura da tela)
        public const int StoryWidth = 420;      // midia do visualizador de Stories
        public const int GridThumbWidth = 130;  // celula da grade do perfil (117 px + folga)
        public const int AvatarWidth = 96;      // avatar do perfil (86 px + folga)
        public const int SmallAvatarWidth = 44; // avatar do feed, bandeja e comentarios

        public static BitmapImage Create(string url, int decodePixelWidth)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return null;
            // `ms-appdata:` aparece na previa de uma foto que acabamos de
            // enviar, gravada no cache do aplicativo. Nao passa por cache de rede
            // nem por download.
            //
            // `file:` foi tentado antes e NAO funciona: o BitmapImage do UWP nao
            // carrega caminho de sistema de arquivos arbitrario, e o resultado
            // era um balao preto.
            var local = string.Equals(uri.Scheme, "ms-appdata", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(uri.Scheme, "file", StringComparison.OrdinalIgnoreCase);
            if (!local &&
                !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
                return null;

            var image = new BitmapImage();
            if (decodePixelWidth > 0)
            {
                // A ordem importa: definir DecodePixelWidth ANTES da fonte, senao
                // o decodificador ja terá processado a imagem inteira.
                image.DecodePixelType = DecodePixelType.Logical;
                image.DecodePixelWidth = decodePixelWidth;
            }

            // Fase 5.4.1: tenta o disco primeiro. Se a imagem ja estiver em cache,
            // ela aparece sem tocar na rede — mais rapido para o usuario e uma
            // requisicao a menos no historico da conta.
            //
            // Como este metodo e chamado de dentro de getters de binding (que sao
            // sincronos), a resolucao do cache acontece em segundo plano e a fonte
            // e atribuida quando ficar pronta. Qualquer falha cai de volta para a
            // URL remota — cache nunca deve impedir a exibicao.
            if (local)
            {
                image.UriSource = uri;
                return image;
            }

            AttachSourceAsync(image, url, uri);
            return image;
        }

        private static async void AttachSourceAsync(BitmapImage image, string url, Uri uri)
        {
            // Rede de seguranca: se a decodificacao falhar por qualquer motivo
            // (arquivo de cache ruim, download cortado, memoria apertada), a
            // imagem tenta de novo direto da URL em vez de ficar preta.
            //
            // Ajuste 5.30.2 — antes disso, falha de decodificacao era
            // SILENCIOSA: sobrava um retangulo preto no meio do feed e nada no
            // log. Foi o sintoma relatado no aparelho.
            image.ImageFailed += (remetente, argumentos) =>
            {
                try
                {
                    var alvo = remetente as BitmapImage;
                    if (alvo != null && alvo.UriSource == null) alvo.UriSource = uri;
                }
                catch { }
            };

            try
            {
                var arquivo = await ImageCache.TryGetAsync(url);
                if (arquivo != null)
                {
                    using (var stream = await arquivo.OpenReadAsync())
                    {
                        await image.SetSourceAsync(stream);
                    }
                    return;
                }

                // Ainda nao esta em disco.
                //
                // Ate a 5.30.1 isto fazia DOIS downloads simultaneos da mesma
                // foto: um pela UriSource (o XAML baixa sozinho) e outro pelo
                // EnsureAsync. Com 4 publicacoes na tela passava despercebido;
                // com 12+ satura a rede movel do aparelho, e download cortado
                // no meio vira imagem preta.
                //
                // Agora e um download so: baixa para o cache e exibe do
                // arquivo. Se o cache falhar, cai para a URL remota.
                var baixado = await ImageCache.EnsureAsync(url);
                if (baixado != null)
                {
                    using (var stream = await baixado.OpenReadAsync())
                    {
                        await image.SetSourceAsync(stream);
                    }
                    return;
                }

                image.UriSource = uri;
            }
            catch
            {
                try { image.UriSource = uri; } catch { }
            }
        }
    }
}
