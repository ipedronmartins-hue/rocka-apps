using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Imaging
{
    /// <summary>
    /// Fase 5.4.1 — cache de imagem em disco.
    ///
    /// Ate aqui, cada BitmapImage apontava direto para a URL remota. Sair de uma
    /// aba e voltar rebaixava TODAS as fotos de novo. Isso custava duas coisas ao
    /// mesmo tempo: lentidao para o usuario e volume de requisicoes repetidas —
    /// que e justamente o que pesa na deteccao de comportamento automatizado.
    ///
    /// Cache resolve os dois de uma vez. E o unico ponto deste projeto onde ficar
    /// mais rapido e chamar menos sao a mesma mudanca, e nao um compromisso entre
    /// duas coisas opostas.
    ///
    /// Politica: arquivos por hash da URL, teto de tamanho, limpeza dos mais
    /// antigos quando estoura. Falha de cache NUNCA quebra a exibicao: o chamador
    /// cai de volta na URL remota.
    /// </summary>
    public static class ImageCache
    {
        private const string FolderName = "imgcache";
        private const long MaximumBytes = 40L * 1024 * 1024; // 40 MB
        private static readonly SemaphoreSlim _gate = new SemaphoreSlim(4, 4);
        private static readonly HashSet<string> _emAndamento = new HashSet<string>(StringComparer.Ordinal);
        private static StorageFolder _folder;
        private static HttpClient _http;

        private static async Task<StorageFolder> GetFolderAsync()
        {
            if (_folder != null) return _folder;
            _folder = await ApplicationData.Current.LocalCacheFolder
                .CreateFolderAsync(FolderName, CreationCollisionOption.OpenIfExists);
            return _folder;
        }

        /// <summary>Nome de arquivo estavel e curto a partir da URL.</summary>
        public static string KeyFor(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            unchecked
            {
                // FNV-1a de 64 bits: barato e suficiente para nomear arquivo.
                ulong hash = 14695981039346656037;
                foreach (var c in url)
                {
                    hash ^= c;
                    hash *= 1099511628211;
                }
                return hash.ToString("x16") + ".img";
            }
        }

        /// <summary>
        /// Devolve o arquivo local se ja existir; caso contrario null (sem baixar).
        /// </summary>
        public static async Task<StorageFile> TryGetAsync(string url)
        {
            var key = KeyFor(url);
            if (key == null) return null;
            try
            {
                var folder = await GetFolderAsync();
                var item = await folder.TryGetItemAsync(key);
                return item as StorageFile;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Garante que a imagem esteja em disco e devolve o arquivo, ou null se
        /// nao foi possivel. Chamadas simultaneas para a mesma URL nao duplicam o
        /// download.
        /// </summary>
        public static async Task<StorageFile> EnsureAsync(string url)
        {
            var existente = await TryGetAsync(url);
            if (existente != null) return existente;

            var key = KeyFor(url);
            if (key == null) return null;

            lock (_emAndamento)
            {
                if (_emAndamento.Contains(key)) return null;
                _emAndamento.Add(key);
            }

            await _gate.WaitAsync();
            try
            {
                Uri uri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return null;

                if (_http == null) _http = new HttpClient();
                IBuffer buffer;
                using (var response = await _http.GetAsync(uri))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    buffer = await response.Content.ReadAsBufferAsync();
                }
                if (buffer == null || buffer.Length == 0) return null;

                var folder = await GetFolderAsync();

                // Grava com nome temporario e so depois renomeia: um arquivo
                // parcial em disco seria pior que nenhum arquivo.
                //
                // Ajuste 5.30.3 — o nome temporario agora e UNICO por
                // download. Antes era `key + ".part"`, fixo: dois downloads da
                // mesma imagem em paralelo (o que acontece o tempo todo quando
                // a mesma foto aparece em dois lugares, ou quando a lista
                // recicla o item) escreviam no MESMO arquivo, e o resultado era
                // um arquivo meio de um, meio do outro — que decodifica como
                // um retangulo preto.
                var temporario = await folder.CreateFileAsync(
                    key + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part",
                    CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBufferAsync(temporario, buffer);

                // Se outro download terminou primeiro, o arquivo final ja
                // existe e esta bom: descartamos a copia em vez de renomear por
                // cima de um arquivo que pode estar sendo lido AGORA por um
                // BitmapImage. Renomear por cima de arquivo aberto foi a origem
                // do "arquivo em uso por outro processo" visto no log.
                var jaExiste = await folder.TryGetItemAsync(key) as StorageFile;
                if (jaExiste != null)
                {
                    try { await temporario.DeleteAsync(); } catch { }
                    return jaExiste;
                }

                await temporario.RenameAsync(key, NameCollisionOption.FailIfExists);
                return temporario;
            }
            catch
            {
                return null;
            }
            finally
            {
                _gate.Release();
                lock (_emAndamento) { _emAndamento.Remove(key); }
            }
        }

        /// <summary>
        /// Remove os arquivos mais antigos ate voltar abaixo do teto. Chamar de
        /// vez em quando, nao a cada imagem.
        /// </summary>
        public static async Task TrimAsync()
        {
            try
            {
                var folder = await GetFolderAsync();
                var arquivos = await folder.GetFilesAsync();

                long total = 0;
                var comData = new List<KeyValuePair<DateTimeOffset, StorageFile>>();
                foreach (var arquivo in arquivos)
                {
                    // `.part` e download em andamento — apagar no meio deixaria
                    // a imagem preta na tela.
                    if (arquivo.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) continue;

                    var props = await arquivo.GetBasicPropertiesAsync();
                    total += (long)props.Size;
                    comData.Add(new KeyValuePair<DateTimeOffset, StorageFile>(props.DateModified, arquivo));
                }
                if (total <= MaximumBytes) return;

                comData.Sort((a, b) => a.Key.CompareTo(b.Key));
                foreach (var par in comData)
                {
                    if (total <= MaximumBytes) break;
                    try
                    {
                        var props = await par.Value.GetBasicPropertiesAsync();
                        await par.Value.DeleteAsync();
                        total -= (long)props.Size;
                    }
                    catch { }
                }
            }
            catch { }
        }

        public static async Task ClearAsync()
        {
            try
            {
                var folder = await GetFolderAsync();
                foreach (var arquivo in await folder.GetFilesAsync())
                {
                    try { await arquivo.DeleteAsync(); } catch { }
                }
            }
            catch { }
        }
    }
}
