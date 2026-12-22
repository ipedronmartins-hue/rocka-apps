using Insta10.ProtocolProbe.Feed;
using Insta10.ProtocolProbe.Imaging;
using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Discovery
{
    public class InstagramUserSummary
    {
        public string Id { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string ProfilePictureUrl { get; set; }
        public bool IsPrivate { get; set; }
        public bool IsVerified { get; set; }
        public bool IsFollowing { get; set; }
        public bool IsFollowedBy { get; set; }

        /// <summary>
        /// Fase 5.95 — pedido de seguir enviado e ainda nao respondido.
        ///
        /// Ate aqui este estado nao existia no perfil: a Fase 5.75 dobrava
        /// pedido pendente dentro de `IsFollowing` para o botao nao voltar
        /// para "Seguir". Funcionava como remendo, mas apagava a diferenca
        /// entre "ja sigo" e "pedi e estou esperando" — que sao coisas
        /// distintas e o aplicativo oficial mostra com palavras diferentes.
        /// </summary>
        public bool IsOutgoingRequest { get; set; }

        public string DisplayName { get { return string.IsNullOrWhiteSpace(FullName) ? "@" + Username : FullName; } }
        public string UsernameText { get { return "@" + (Username ?? string.Empty); } }
        public BitmapImage ProfileImageSource { get { return RemoteImage.Create(ProfilePictureUrl, RemoteImage.SmallAvatarWidth); } }
        // avatar grande do cabecalho do perfil (86 px)
        public BitmapImage LargeProfileImageSource { get { return RemoteImage.Create(ProfilePictureUrl, RemoteImage.AvatarWidth); } }
        public Visibility VerifiedVisibility { get { return IsVerified ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility PrivateVisibility { get { return IsPrivate ? Visibility.Visible : Visibility.Collapsed; } }
        /// <summary>
        /// Fase 5.95 — os quatro estados do botao, como no Android:
        ///
        ///   ja sigo ....................... "Seguindo"
        ///   pedi e aguardo resposta ....... "Pedido feito"
        ///   me segue e eu nao sigo ........ "Seguir de volta"
        ///   nenhuma relacao ............... "Seguir"
        ///
        /// A ordem importa: quem ja e seguido nao pode cair no caso de
        /// "seguir de volta" so porque tambem me segue.
        /// </summary>
        public string FollowButtonText
        {
            get
            {
                if (IsFollowing) return "Seguindo";
                if (IsOutgoingRequest) return Insta10.ProtocolProbe.Localization.LocalizationService.Text("Pedido feito");
                if (IsFollowedBy) return Insta10.ProtocolProbe.Localization.LocalizationService.Text("Seguir de volta");
                return "Seguir";
            }
        }

        /// <summary>
        /// O botao so e de acao (azul) quando ha algo a fazer. Ja seguindo ou
        /// com pedido pendente, ele fica cinza — como no aplicativo oficial.
        /// </summary>
        public bool BotaoDeSeguirEmDestaque
        {
            get { return !IsFollowing && !IsOutgoingRequest; }
        }

        /// <summary>
        /// Perfil privado do qual nao se ve o conteudo. Perfil privado que
        /// EU sigo mostra as publicacoes normalmente.
        /// </summary>
        public bool ConteudoBloqueado
        {
            get { return IsPrivate && !IsFollowing; }
        }
        public Visibility FollowedByVisibility { get { return IsFollowedBy ? Visibility.Visible : Visibility.Collapsed; } }

    }

    public sealed class InstagramUserProfile : InstagramUserSummary
    {
        public string Biography { get; set; }
        public string ExternalUrl { get; set; }
        public string Category { get; set; }
        public long MediaCount { get; set; }
        public long FollowerCount { get; set; }
        public long FollowingCount { get; set; }
        public bool IsBusiness { get; set; }
        public bool HasAnonymousProfilePicture { get; set; }
        public string Pronouns { get; set; }
        public string ThreadsUsername { get; set; }
        // Fase 5.50.1 — dados publicos usados no perfil de terceiros.
        public string PublicEmail { get; set; }
        public string FacebookPageName { get; set; }
        public int ExternalUrlCount { get; set; }

        // O Instagram exibe o numero de POSTS sem abreviar (1.274), enquanto
        // seguidores/seguindo usam abreviacao (801,9 mil). A versao anterior
        // aplicava a mesma formatacao aos tres e gerava "1,3 mil posts".
        public string PostsText { get { return FormatExactCount(MediaCount); } }
        public string FollowersText { get { return FormatCount(FollowerCount); } }
        public string FollowingText { get { return FormatCount(FollowingCount); } }
        public string ExternalUrlDisplayText
        {
            get
            {
                if (string.IsNullOrWhiteSpace(ExternalUrl)) return string.Empty;
                string display = ExternalUrl;
                try
                {
                    var uri = new Uri(ExternalUrl);
                    display = uri.Host + uri.AbsolutePath;
                    if (display.EndsWith("/", StringComparison.Ordinal))
                        display = display.Substring(0, display.Length - 1);
                }
                catch { }
                if (ExternalUrlCount > 1) display += " e outros " + (ExternalUrlCount - 1);
                return display;
            }
        }
        public Visibility BiographyVisibility { get { return string.IsNullOrWhiteSpace(Biography) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility CategoryVisibility { get { return string.IsNullOrWhiteSpace(Category) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ExternalUrlVisibility { get { return string.IsNullOrWhiteSpace(ExternalUrl) ? Visibility.Collapsed : Visibility.Visible; } }

        private static string FormatExactCount(long value)
        {
            return Formatacao.Contadores.Exato(value);
        }

        // Fase 5.76 — delega ao formatador unico. Esta copia abreviava a
        // partir de MIL e com ponto decimal: um perfil com 1.234 seguidores
        // mostrava "1.2 mil" onde o oficial mostra "1.234".
        private static string FormatCount(long value)
        {
            return Formatacao.Contadores.Abreviado(value);
        }
    }

    public sealed class InstagramSocialListPage
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public string NextMaxId { get; set; }
        public bool MoreAvailable { get; set; }
        public IList<InstagramUserSummary> Users { get; } = new List<InstagramUserSummary>();
        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }
        public string ToSafeLog(string kind)
        {
            return (kind ?? "Social") + ": HTTP " + StatusCode + " | usuários: " + Users.Count +
                   (string.IsNullOrWhiteSpace(NextMaxId) ? string.Empty : " | próxima página disponível") +
                   (string.IsNullOrWhiteSpace(Message) ? string.Empty : " | " + Message);
        }
    }

    public sealed class InstagramProfileHighlight
    {
        public string Id { get; set; }
        public string ReelId { get; set; }
        public string Title { get; set; }
        public string CoverUrl { get; set; }
        public BitmapImage CoverImageSource { get { return RemoteImage.Create(CoverUrl, RemoteImage.AvatarWidth); } }
        public string DisplayTitle { get { return string.IsNullOrWhiteSpace(Title) ? "Destaque" : Title; } }
    }

    public sealed class InstagramProfileHighlightsResult
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public IList<InstagramProfileHighlight> Items { get; } = new List<InstagramProfileHighlight>();
        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }
        public string ToSafeLog()
        {
            return "Destaques: HTTP " + StatusCode + " | itens: " + Items.Count +
                   (string.IsNullOrWhiteSpace(Message) ? string.Empty : " | " + Message);
        }
    }

    public sealed class InstagramUserSearchResult
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public IList<InstagramUserSummary> Users { get; } = new List<InstagramUserSummary>();
        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }
        public string ToSafeLog() { return "Pesquisa: HTTP " + StatusCode + " | usuários: " + Users.Count; }
    }

    public sealed class InstagramUserProfileResult
    {
        /// <summary>
        /// Fase 5.75 — o servidor devolveu `friendship_status` nesta resposta?
        /// Falso significa "nao sabemos", nao "nao segue" — a diferenca entre
        /// as duas coisas era o defeito do botao voltando para "Seguir".
        /// </summary>
        public bool TemRelacionamento { get; set; }

        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public InstagramUserProfile User { get; set; }
        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300 && User != null; } }
        public string ToSafeLog() { return "Perfil: HTTP " + StatusCode + " | " + (User == null ? "sem usuário" : "@" + User.Username); }
    }

    public sealed class InstagramUserMediaPage
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public string NextMaxId { get; set; }
        public bool MoreAvailable { get; set; }
        public IList<InstagramFeedItem> Items { get; } = new List<InstagramFeedItem>();

        // Fase 5.2: a grade do perfil vinha com "itens: 0" e nao havia como saber
        // se a conta nao tem publicacoes ou se o parser nao achou a lista. Os
        // mesmos contadores que resolveram o Feed (4.5.1) e os Reels (5.0.1).
        public bool TimelineFound { get; set; }
        public int RawItemCount { get; set; }
        public int DroppedCount { get; set; }
        public IList<string> RootKeys { get; set; } = new List<string>();
        public IList<string> TimelineKeys { get; set; } = new List<string>();

        /// <summary>
        /// Fase 5.98.1 - qual caminho trouxe estes itens: "graphql", "rest",
        /// ou "graphql+rest" quando os dois foram somados.
        ///
        /// Sem isto, uma grade incompleta era indistinguivel de uma grade
        /// vazia: o log dizia "itens: 1" e nao dizia se o segundo item nunca
        /// veio, veio e foi descartado, ou nem chegou a ser pedido.
        /// </summary>
        public string Fonte { get; set; }

        /// <summary>
        /// Quantas publicacoes o proprio perfil declara ter (`media_count`).
        /// Serve de conferencia: se vieram menos, falta alguma.
        /// </summary>
        public long TotalDeclarado { get; set; }

        /// <summary>
        /// Fase 5.98.2 - o que a consulta GraphQL respondeu, mesmo quando ela
        /// nao foi a fonte usada.
        ///
        /// Sem isto, uma grade que cai para o REST tem log identico ao de uma
        /// grade que sempre usou REST: nao da para saber se o GraphQL falhou,
        /// respondeu vazio, ou nem foi tentado. E o GraphQL e o unico caminho
        /// que traz publicacao em colaboracao.
        /// </summary>
        public string TentativaGraph { get; set; }

        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }

        public string ToSafeLog()
        {
            var text = "Mídias do perfil: HTTP " + StatusCode + " | itens: " + Items.Count +
                       " | bruto: " + RawItemCount;
            if (!string.IsNullOrWhiteSpace(Fonte)) text += " | fonte: " + Fonte;
            if (TotalDeclarado > 0) text += " | perfil declara: " + TotalDeclarado;
            // Uma midia sem imagem nem video aparece como quadrado preto na
            // grade - indistinguivel de espaco vazio. Contar aqui separa
            // "nao veio" de "veio sem capa".
            var semCapa = 0;
            foreach (var item in Items)
                if (item != null && string.IsNullOrWhiteSpace(item.ImageUrl)) semCapa++;
            if (semCapa > 0) text += " | sem capa: " + semCapa;
            if (!string.IsNullOrWhiteSpace(TentativaGraph)) text += " | graph: " + TentativaGraph;
            if (DroppedCount > 0) text += " | descartados: " + DroppedCount;
            if (!TimelineFound) text += " | timeline não encontrada";
            if (RootKeys.Count > 0) text += " | raiz: " + string.Join(", ", RootKeys);
            if (TimelineFound && Items.Count == 0 && TimelineKeys.Count > 0)
                text += " | timeline: " + string.Join(", ", TimelineKeys);
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            return text;
        }
    }
}
