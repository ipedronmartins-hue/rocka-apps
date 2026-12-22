namespace Zap.Host.Models
{
    /// <summary>Uma conversa na lista.</summary>
    public sealed class ZapChat
    {
        public string Jid { get; set; }

        /// <summary>Nome conhecido (agenda ou grupo). Pode ser nulo: usar <see cref="ChatStore.DisplayName"/>.</summary>
        public string Name { get; set; }

        public string LastText { get; set; }

        /// <summary>Segundos Unix da ultima mensagem.</summary>
        public long LastTimestamp { get; set; }

        public int Unread { get; set; }

        public bool IsGroup { get; set; }

        public bool Archived { get; set; }

        public bool Pinned { get; set; }

        /// <summary>O utilizador fixou/arquivou aqui: a sincronizacao do historico deixa de mexer nestas duas marcas.</summary>
        public bool LocalPrefs { get; set; }
    }

    /// <summary>Uma mensagem de uma conversa.</summary>
    public sealed class ZapMessage
    {
        public string Id { get; set; }

        public string ChatJid { get; set; }

        public bool FromMe { get; set; }

        public string SenderJid { get; set; }

        public string SenderName { get; set; }

        public string Text { get; set; }

        /// <summary>Segundos Unix.</summary>
        public long Timestamp { get; set; }

        /// <summary>"enviando", "enviada", "entregue", "lida", "falhou" ou nulo para recebidas.</summary>
        public string Status { get; set; }

        /// <summary>Recebida: o recibo de leitura ja foi enviado (ou nao ha que enviar: historico, mensagens antigas).</summary>
        public bool ReadSent { get; set; }

        /// <summary>Foto, video, audio ou documento: o que e preciso para mostrar a miniatura e descarregar o ficheiro. Nulo em texto.</summary>
        public ZapMedia Media { get; set; }

        /// <summary>Resposta a uma mensagem: identificador da citada (nulo se nao for uma resposta).</summary>
        public string QuotedId { get; set; }

        /// <summary>Quem escreveu a mensagem citada (JID).</summary>
        public string QuotedSender { get; set; }

        /// <summary>Texto (ou etiqueta, para anexos) da mensagem citada.</summary>
        public string QuotedText { get; set; }

        /// <summary>Reacoes: uma linha "jid=emoji" por pessoa (nulo se nao ha nenhuma).</summary>
        public string Reactions { get; set; }

        /// <summary>O texto foi editado depois de enviado.</summary>
        public bool Edited { get; set; }

        /// <summary>Apagada para todos: fica o lugar, sem conteudo.</summary>
        public bool Deleted { get; set; }

        /// <summary>Sondagem: as opcoes, a chave dos votos e quem votou em que (nulo nas outras mensagens).</summary>
        public ZapPoll Poll { get; set; }

        /// <summary>Poe, troca ou tira (emoji vazio) a reacao de uma pessoa. Devolve true se mudou alguma coisa.</summary>
        public bool SetReaction(string sender, string emoji)
        {
            string who = (sender ?? "?") + "=";
            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrEmpty(Reactions))
            {
                foreach (string line in Reactions.Split('\n'))
                {
                    if (line.Length > 0 && !line.StartsWith(who, System.StringComparison.Ordinal)) lines.Add(line);
                }
            }
            if (!string.IsNullOrEmpty(emoji)) lines.Add(who + emoji);
            string joined = lines.Count == 0 ? null : string.Join("\n", lines);
            if (joined == Reactions) return false;
            Reactions = joined;
            return true;
        }

        /// <summary>Os emojis das reacoes, cada um uma vez, com a contagem quando ha mais de uma pessoa ("👍 2  ❤").</summary>
        public string ReactionSummary()
        {
            if (string.IsNullOrEmpty(Reactions)) return null;
            System.Collections.Generic.List<string> order = new System.Collections.Generic.List<string>();
            System.Collections.Generic.Dictionary<string, int> count = new System.Collections.Generic.Dictionary<string, int>();
            foreach (string line in Reactions.Split('\n'))
            {
                int at = line.IndexOf('=');
                if (at < 0 || at == line.Length - 1) continue;
                string emoji = line.Substring(at + 1);
                if (!count.ContainsKey(emoji)) { count[emoji] = 0; order.Add(emoji); }
                count[emoji]++;
            }
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            foreach (string emoji in order)
            {
                if (text.Length > 0) text.Append("  ");
                text.Append(emoji);
                if (count[emoji] > 1) text.Append(' ').Append(count[emoji]);
            }
            return text.Length == 0 ? null : text.ToString();
        }
    }

    /// <summary>Referencia a um anexo (o ficheiro fica nos servidores do WhatsApp, cifrado).</summary>
    public sealed class ZapMedia
    {
        /// <summary>"image", "video", "audio" ou "document".</summary>
        public string Kind { get; set; }

        public string MimeType { get; set; }

        public string FileName { get; set; }

        /// <summary>Legenda, sem a etiqueta do tipo.</summary>
        public string Caption { get; set; }

        /// <summary>Miniatura JPEG em base64 (vem dentro da mensagem, nao precisa de descarga).</summary>
        public string Thumb { get; set; }

        public string MediaKey { get; set; }     // base64
        public string DirectPath { get; set; }
        public string Url { get; set; }
        public string MediaType { get; set; }    // chave de derivacao: image, video, audio, ptt, document
        public long Length { get; set; }

        public bool CanDownload
        {
            get { return !string.IsNullOrEmpty(MediaKey) && (!string.IsNullOrEmpty(DirectPath) || !string.IsNullOrEmpty(Url)); }
        }
    }
}

namespace Zap.Host.Models
{
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>A poll: its options, the secret its votes are encrypted with, and the latest vote of each person.</summary>
    public sealed class ZapPoll
    {
        public string Name { get; set; }

        public List<string> Options { get; set; }

        /// <summary>True when more than one option may be picked.</summary>
        public bool Multi { get; set; }

        /// <summary>The poll's messageSecret, base64.</summary>
        public string Secret { get; set; }

        /// <summary>Who wrote the poll (JID as the message carried it).</summary>
        public string Creator { get; set; }

        /// <summary>The other form of the creator's JID (phone number vs LID), when known.</summary>
        public string CreatorAlt { get; set; }

        /// <summary>voter JID -> indexes of the options picked; an empty list is a vote taken back.</summary>
        public Dictionary<string, List<int>> Votes { get; set; }

        public bool SetVote(string voter, List<int> picks)
        {
            if (Votes == null) Votes = new Dictionary<string, List<int>>();
            List<int> old;
            if (Votes.TryGetValue(voter, out old) && old.SequenceEqual(picks)) return false;
            if (picks.Count == 0) Votes.Remove(voter); else Votes[voter] = picks;
            return true;
        }

        public int Count(int option)
        {
            return Votes == null ? 0 : Votes.Values.Count(v => v.Contains(option));
        }

        public List<int> PicksOf(params string[] voters)
        {
            if (Votes != null)
                foreach (string v in voters)
                {
                    List<int> picks;
                    if (v != null && Votes.TryGetValue(v, out picks)) return picks;
                }
            return new List<int>();
        }

        /// <summary>The text shown in the bubble: each option with its count, the ones I picked filled in.</summary>
        public string Render(params string[] me)
        {
            List<int> mine = PicksOf(me);
            int voters = Votes == null ? 0 : Votes.Count;
            var lines = new List<string> { "\U0001F4CA " + Name };
            for (int i = 0; i < (Options == null ? 0 : Options.Count); i++)
            {
                int n = Count(i);
                lines.Add((mine.Contains(i) ? "● " : "○ ") + Options[i] + (n > 0 ? "  · " + n : string.Empty));
            }
            lines.Add("(" + (Multi ? "podes escolher várias" : "escolhe uma") + " · " + voters + (voters == 1 ? " voto" : " votos") + " · toca para votar)");
            return string.Join("\n", lines);
        }
    }
}
