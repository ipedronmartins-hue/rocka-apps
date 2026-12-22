using System.Collections.Generic;
using System.Linq;

namespace Insta10.ProtocolProbe.Feed
{
    public sealed class InstagramFeedPage
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public string ErrorType { get; set; }
        public string NextMaxId { get; set; }
        public bool MoreAvailable { get; set; }

        // Ajuste 5.30.5 — diagnostico de PAGINACAO.
        //
        // O log da 5.30.4 mostrava "itens: 4 | novos: 1" pagina apos pagina e
        // nao dava para saber se o servidor estava andando ou devolvendo
        // sempre a mesma primeira pagina. Faltavam exatamente dois dados: o
        // max_id que MANDAMOS e o pk da primeira publicacao que VOLTOU.
        //
        // Se o `1o` de duas paginas seguidas for o mesmo, o servidor esta
        // ignorando o nosso max_id — foi assim que a causa raiz apareceu.
        public string RequestedMaxId { get; set; }

        // =============================================================
        // Fase 5.31 — composicao da pagina.
        //
        // O log da 5.30.5 mostrava "novos: 1" pagina apos pagina, mas nao
        // dizia o que era aquele 1: post de quem a conta segue, anuncio ou
        // sugestao do Explorar. Sem esses tres contadores nao da para
        // responder a pergunta que importa — "meu feed e meu feed?".
        // =============================================================
        public int OrganicCount { get; set; }
        public int AdCount { get; set; }
        public int SuggestedCount { get; set; }

        /// <summary>
        /// Fase 5.74 — a superficie que o SERVIDOR disse estar servindo
        /// (`feed_recs` para conta sem feed organico, ausente para feed
        /// normal). Precisa voltar na paginacao, senao a pagina 2 vem vazia.
        /// </summary>
        public string PaginationSource { get; set; }

        /// <summary>
        /// O Instagram mandou `end_of_feed_demarcator` nesta pagina: o feed
        /// organico acabou aqui. Tudo depois e preenchimento.
        /// </summary>
        public bool EndOfFeedReached { get; set; }
        public IList<InstagramFeedItem> Items { get; set; } = new List<InstagramFeedItem>();
        // Diagnostico 4.5.1: sem estes contadores nao da para distinguir
        // "o Instagram mandou um feed vazio" de "o Instagram mandou 20 posts e
        // o parser descartou todos". Sao situacoes com causas opostas.
        public int RawFeedItemCount { get; set; }   // elementos em feed_items
        public int MediaObjectCount { get; set; }   // que continham media_or_ad ou media
        public int DroppedCount { get; set; }       // objetos de midia recusados por ParseMedia

        // Nomes das chaves encontradas nos elementos de feed_items que NAO tinham
        // midia. E o que diz se o feed veio cheio de blocos de sugestao/anuncio
        // (conta sem ninguem para seguir) ou se o formato da resposta mudou.
        public IList<string> UnitKinds { get; set; } = new List<string>();

        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }

        public string ToSafeLog()
        {
            var text = "Feed: HTTP " + StatusCode + " | itens: " + Items.Count;
            text += " | bruto: " + RawFeedItemCount + " | com mídia: " + MediaObjectCount;
            if (DroppedCount > 0) text += " | descartados: " + DroppedCount;
            if (UnitKinds.Count > 0) text += " | blocos: " + string.Join(", ", UnitKinds);

            // Ajuste 5.30.5 — os tres campos que faltavam para diagnosticar
            // paginacao sem fazer conta de cabeca.
            text += " | pedido: " + Curto(RequestedMaxId, "cold start");
            text += " | próximo: " + Curto(NextMaxId, "—");
            var primeiro = Items.Count > 0 ? Items[0] : null;
            if (primeiro != null)
                text += " | 1o: " + Curto(string.IsNullOrWhiteSpace(primeiro.Pk) ? primeiro.Id : primeiro.Pk, "—");

            // Fase 5.31 — a composicao da pagina, e os marcadores que
            // levaram a essa classificacao. Os marcadores existem para
            // calibrar: se um item vier "org" com marcadores estranhos, ou
            // "sug" sem marcador nenhum, a regra e que esta errada.
            if (Items.Count > 0)
            {
                text += " | org: " + OrganicCount + " sug: " + SuggestedCount + " ads: " + AdCount;
                var marcas = new List<string>();
                foreach (var item in Items)
                {
                    if (item == null) continue;
                    var m = (item.OrigemEnvelope ?? "?") +
                            (string.IsNullOrWhiteSpace(item.OrigemMarcadores) ? string.Empty : ":" + item.OrigemMarcadores);
                    if (!marcas.Contains(m)) marcas.Add(m);
                }
                if (marcas.Count > 0) text += " | origem: " + string.Join(" / ", marcas);
            }

            if (EndOfFeedReached) text += " | FIM DO FEED ORGÂNICO";
            if (MoreAvailable) text += " | próxima página disponível";
            if (!string.IsNullOrWhiteSpace(ErrorType)) text += " | tipo: " + ErrorType;
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            return text;
        }

        // Um max_id do Instagram tem dezenas de caracteres. No log de um
        // aparelho, a linha inteira precisa caber na tela para ser lida — os
        // 12 primeiros ja distinguem uma pagina da outra.
        private static string Curto(string valor, string quandoVazio)
        {
            if (string.IsNullOrWhiteSpace(valor)) return quandoVazio;
            return valor.Length <= 12 ? valor : valor.Substring(0, 12) + "…";
        }
    }
}
