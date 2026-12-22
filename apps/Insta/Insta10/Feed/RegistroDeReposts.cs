using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Storage;

namespace Insta10.ProtocolProbe.Feed
{
    /// <summary>
    /// Fase 5.106 — o caderninho de reposts feitos por este cliente.
    ///
    /// POR QUE ISTO EXISTE
    ///
    /// Repostar funciona. Ler a lista de reposts de um perfil, nao: o caminho
    /// REST (`clips/reposts/user/`) responde 404, e a consulta que o Android
    /// usa (`FetchUserRepostTimelineQuery`) precisa de um `client_doc_id` que
    /// nao esta em nenhum dos dois binarios nem nos 215 endpoints do
    /// instagrapi 2.18.18 — conferido um a um.
    ///
    /// Ou seja: o usuario reposta, da certo, e a aba continua vazia. Isso e
    /// pior do que nao ter o botao.
    ///
    /// Este registro fecha metade do buraco de forma honesta. Toda vez que um
    /// repost e criado AQUI, guarda-se o id da midia e o id da nota. A aba,
    /// quando o servidor recusa a lista, monta a grade a partir desse registro
    /// buscando cada midia por `media/{id}/info/` — endpoint que ja funciona.
    ///
    /// O QUE ISTO NAO E
    ///
    /// Nao e a lista completa. Repost feito no celular nao entra aqui, e a aba
    /// diz isso em vez de fingir que a lista esta inteira. E uma solucao
    /// parcial com fronteira declarada, nao um remendo que se passa por
    /// completo.
    ///
    /// Guardar o `NoteId` tem um segundo uso, alias o principal: e o unico
    /// jeito de DESFAZER um repost depois de fechar o aplicativo.
    /// </summary>
    public static class RegistroDeReposts
    {
        private const string Chave = "reposts_locais";

        /// <summary>
        /// Teto de itens. LocalSettings guarda ate 8 KB por valor; cada linha
        /// tem cerca de 60 caracteres, entao 60 linhas ficam bem abaixo do
        /// limite mesmo com ids longos.
        /// </summary>
        private const int Teto = 60;

        public sealed class Registro
        {
            public string MediaId { get; set; }
            public string NoteId { get; set; }
            public DateTimeOffset Quando { get; set; }
        }

        /// <summary>
        /// Anota um repost. Repetir a mesma midia substitui a anotacao antiga,
        /// porque o `NoteId` novo e o unico que serve para desfazer.
        /// </summary>
        public static void Registrar(string usuarioId, string mediaId, string noteId)
        {
            if (string.IsNullOrWhiteSpace(mediaId)) return;
            var lista = Ler(usuarioId);
            lista.RemoveAll(x => x != null && string.Equals(x.MediaId, mediaId, StringComparison.Ordinal));
            lista.Insert(0, new Registro
            {
                MediaId = mediaId,
                NoteId = noteId ?? string.Empty,
                Quando = DateTimeOffset.UtcNow
            });
            if (lista.Count > Teto) lista.RemoveRange(Teto, lista.Count - Teto);
            Gravar(usuarioId, lista);
        }

        public static void Esquecer(string usuarioId, string mediaId)
        {
            if (string.IsNullOrWhiteSpace(mediaId)) return;
            var lista = Ler(usuarioId);
            var antes = lista.Count;
            lista.RemoveAll(x => x != null && string.Equals(x.MediaId, mediaId, StringComparison.Ordinal));
            if (lista.Count != antes) Gravar(usuarioId, lista);
        }

        /// <summary>O id da nota de um repost ja feito, ou nulo.</summary>
        public static string NotaDe(string usuarioId, string mediaId)
        {
            if (string.IsNullOrWhiteSpace(mediaId)) return null;
            var achado = Ler(usuarioId).FirstOrDefault(
                x => x != null && string.Equals(x.MediaId, mediaId, StringComparison.Ordinal));
            return achado == null || string.IsNullOrWhiteSpace(achado.NoteId) ? null : achado.NoteId;
        }

        public static List<Registro> Ler(string usuarioId)
        {
            var lista = new List<Registro>();
            try
            {
                object bruto;
                if (!ApplicationData.Current.LocalSettings.Values.TryGetValue(ChaveDe(usuarioId), out bruto)) return lista;
                var texto = bruto as string;
                if (string.IsNullOrWhiteSpace(texto)) return lista;

                // Formato proprio, uma linha por repost: "mediaId|noteId|ticks".
                // JSON aqui seria peso sem ganho: sao tres campos sem
                // aninhamento, e LocalSettings guarda texto simples.
                foreach (var linha in texto.Split('\n'))
                {
                    if (string.IsNullOrWhiteSpace(linha)) continue;
                    var partes = linha.Split('|');
                    // Tres campos E o primeiro preenchido. Uma linha como
                    // "|algo|" tem tres partes e passaria pelo tamanho, mas
                    // entraria na lista sem id de midia - um item que nao
                    // aponta para nada.
                    if (partes.Length < 3 || string.IsNullOrWhiteSpace(partes[0])) continue;
                    long ticks;
                    if (!long.TryParse(partes[2], out ticks)) ticks = 0;
                    lista.Add(new Registro
                    {
                        MediaId = partes[0],
                        NoteId = partes[1],
                        Quando = ticks > 0
                            ? new DateTimeOffset(ticks, TimeSpan.Zero)
                            : DateTimeOffset.MinValue
                    });
                }
            }
            catch { /* registro corrompido nao pode derrubar a aba */ }
            return lista;
        }

        private static void Gravar(string usuarioId, IEnumerable<Registro> lista)
        {
            try
            {
                var linhas = lista
                    .Where(x => x != null && !string.IsNullOrWhiteSpace(x.MediaId))
                    .Select(x => x.MediaId + "|" + (x.NoteId ?? string.Empty) + "|" +
                                 x.Quando.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture));
                ApplicationData.Current.LocalSettings.Values[ChaveDe(usuarioId)] = string.Join("\n", linhas);
            }
            catch { }
        }

        /// <summary>
        /// Uma chave por conta: trocar de conta nao pode mostrar os reposts da
        /// anterior.
        /// </summary>
        private static string ChaveDe(string usuarioId)
        {
            return string.IsNullOrWhiteSpace(usuarioId) ? Chave : Chave + "_" + usuarioId;
        }
    }
}
