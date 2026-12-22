using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Direct
{
    /// <summary>
    /// Fase 5.82 — uma nota do Direct: recado curto que dura 24 horas,
    /// mostrado no balao sobre a foto de quem escreveu.
    /// </summary>
    public sealed class InstagramNota
    {
        public string Id { get; set; }
        public string Texto { get; set; }
        public string UserId { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string ProfilePictureUrl { get; set; }
        public bool SomenteEmoji { get; set; }
        public DateTimeOffset? CriadaEm { get; set; }

        /// <summary>A nota e da propria conta — a primeira da fileira.</summary>
        public bool EhMinha { get; set; }

        /// <summary>
        /// Fase 5.82 — a imagem ja resolvida, quando quem monta a nota tem uma
        /// em maos (o avatar que a barra inferior carregou, por exemplo). Tem
        /// prioridade sobre a URL.
        /// </summary>
        public ImageSource FotoPronta { get; set; }

        public ImageSource FotoDoAutor
        {
            get
            {
                if (FotoPronta != null) return FotoPronta;
                if (string.IsNullOrWhiteSpace(ProfilePictureUrl)) return null;
                try { return new BitmapImage(new Uri(ProfilePictureUrl)); }
                catch { return null; }
            }
        }

        /// <summary>O rotulo sob a foto: "Sua nota" para a propria.</summary>
        public string Rotulo
        {
            get { return EhMinha ? "Sua nota" : (Username ?? string.Empty); }
        }

        /// <summary>
        /// Emoji sozinho aparece maior, sem o fundo do balao — e como o
        /// aplicativo oficial trata nota de um emoji so.
        /// </summary>
        public double TamanhoDoTexto { get { return SomenteEmoji ? 20 : 11; } }

        public Visibility BalaoVisibility
        {
            get { return string.IsNullOrWhiteSpace(Texto) ? Visibility.Collapsed : Visibility.Visible; }
        }
    }

    public sealed class InstagramNotasPagina
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }

        /// <summary>Itens da bandeja antes do filtro — nem todos sao notas.</summary>
        public int Brutos { get; set; }

        /// <summary>
        /// Fase 5.84 — pedaco da resposta quando a bandeja nao veio. E o que
        /// permite distinguir "o servidor recusou" de "a estrutura mudou" sem
        /// precisar de outra rodada de testes.
        /// </summary>
        public string RespostaCrua { get; set; }

        public IList<InstagramNota> Notas { get; } = new List<InstagramNota>();

        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }

        public string ToSafeLog()
        {
            return "Notas: HTTP " + StatusCode + " | notas: " + Notas.Count + " | bruto: " + Brutos +
                   (string.IsNullOrWhiteSpace(Message) ? string.Empty : " | " + Message) +
                   (string.IsNullOrWhiteSpace(RespostaCrua) ? string.Empty : " | resposta: " + RespostaCrua);
        }
    }

    public sealed class InstagramNotaResultado
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public string Texto { get; set; }
        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }
    }
}
