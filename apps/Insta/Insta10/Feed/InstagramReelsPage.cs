using System.Collections.Generic;

namespace Insta10.ProtocolProbe.Feed
{
    public sealed class InstagramReelsPage
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public string RequestMode { get; set; }
        public string NextMaxId { get; set; }
        public bool MoreAvailable { get; set; }
        public IList<InstagramFeedItem> Items { get; set; } = new List<InstagramFeedItem>();

        // Mesmos contadores que salvaram o diagnostico do Feed na 4.5.1: sem eles
        // "0 Reels" nao distingue resposta vazia de resposta que o parser recusou.
        public int RawItemCount { get; set; }
        public int DroppedCount { get; set; }
        public int WithoutVideoCount { get; set; }
        public IList<string> UnitKinds { get; set; } = new List<string>();
        public IList<string> RootKeys { get; set; } = new List<string>();
        public int HarvestedCount { get; set; }
        public int PreloadDistance { get; set; }
        public string ItemsKey { get; set; }
        public string RawBodyPreview { get; set; }

        public bool IsSuccess
        {
            get
            {
                return StatusCode >= 200 && StatusCode < 300 &&
                       !string.Equals(Status, "fail", System.StringComparison.OrdinalIgnoreCase);
            }
        }

        public string ToSafeLog()
        {
            var text = "Reels: HTTP " + StatusCode +
                       " | via: " + (string.IsNullOrWhiteSpace(RequestMode) ? "desconhecida" : RequestMode) +
                       " | itens: " + Items.Count + " | bruto: " + RawItemCount;
            if (DroppedCount > 0) text += " | descartados: " + DroppedCount;
            if (WithoutVideoCount > 0) text += " | sem vídeo: " + WithoutVideoCount;
            if (MoreAvailable) text += " | próxima página disponível";
            if (!string.IsNullOrWhiteSpace(ItemsKey)) text += " | lista: " + ItemsKey;
            if (PreloadDistance > 0) text += " | preload: " + PreloadDistance;
            if (HarvestedCount > 0) text += " | recuperados por varredura: " + HarvestedCount;
            if (UnitKinds.Count > 0) text += " | blocos: " + string.Join(", ", UnitKinds);
            if (RootKeys.Count > 0) text += " | raiz: " + string.Join(", ", RootKeys);
            if (!string.IsNullOrWhiteSpace(RawBodyPreview)) text += "\nResposta: " + RawBodyPreview;
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            return text;
        }
    }
}
