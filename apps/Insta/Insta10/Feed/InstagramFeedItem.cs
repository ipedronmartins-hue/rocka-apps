using Insta10.ProtocolProbe.Imaging;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Feed
{
    /// <summary>
    /// Fase 5.31 — separa o que a conta pediu para ver do que o Instagram
    /// resolveu enfiar no meio.
    /// </summary>
    public enum OrigemDoItem
    {
        /// <summary>Publicacao de quem a conta segue. O feed de verdade.</summary>
        Organico = 0,
        /// <summary>Anuncio pago (`injected` com `ad_id`, `is_paid_partnership`).</summary>
        Anuncio = 1,
        /// <summary>Sugestao do algoritmo (`explore`, `algorithm`, `injected` sem ad_id).</summary>
        Sugerido = 2
    }

    public sealed class InstagramFeedItem : INotifyPropertyChanged
    {
        private bool _hasLiked;
        private bool _hasViewerSaved;
        private long _likeCount;
        private long _commentCount;
        private int _currentCarouselIndex;

        public string Id { get; set; }
        public string Pk { get; set; }
        public string Code { get; set; }
        public string UserId { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string ProfilePictureUrl { get; set; }
        public string Caption { get; set; }
        public string ImageUrl { get; set; }
        public string VideoUrl { get; set; }
        /// <summary>Height over width of the original (0: unknown).</summary>
        public double Ratio { get; set; }
        public string ProductType { get; set; }
        public string LocationName { get; set; }
        public int MediaType { get; set; }
        public int CarouselCount { get; set; }
        public double VideoDuration { get; set; }
        public DateTimeOffset TakenAt { get; set; }
        public bool IsVerified { get; set; }
        public bool CommentsDisabled { get; set; }
        // Perfis atuais marcam publicacoes fixadas com is_pinned /
        // is_pinned_to_profile. A grade oficial prioriza o alfinete no canto.
        public bool IsPinnedToProfile { get; set; }
        public IList<InstagramCarouselItem> CarouselItems { get; set; } = new List<InstagramCarouselItem>();

        // =============================================================
        // Fase 5.98 - o que o Android mostra numa publicacao aberta e o
        // nosso modelo nao guardava.
        //
        // O video de referencia (perfil @maycon68295, Android 440) mostra
        // duas publicacoes que sao COLABORACOES: o cabecalho traz dois
        // avatares sobrepostos e "santos.gz_ e maycon68295". Sem
        // `coauthor_producers` o nosso cliente so via o dono da midia, e
        // a publicacao aparecia como se fosse de uma pessoa so.
        //
        // Os nomes dos campos foram conferidos no DEX do APK oficial
        // (440.1.0.46.86) e no binario do aplicativo de iOS, onde
        // `coauthorProducers` e um fragmento GraphQL de midia usado
        // inclusive por `IGProfileTimelineDeferrableItem` - ou seja, a
        // propria grade do perfil ja o carrega.
        // =============================================================
        public IList<InstagramCoautor> Coautores { get; set; } = new List<InstagramCoautor>();

        /// <summary>`caption_is_edited` - o "Editado" antes do tempo.</summary>
        public bool CaptionIsEdited { get; set; }

        // =============================================================
        // Fase 5.101 - repost.
        //
        // `is_reposted_by_viewer` e `repost_id` sao nomes confirmados no DEX
        // do APK oficial. O segundo e o id DO REPOST, que e coisa diferente
        // do id da midia: desfazer um repost usa o primeiro, e apontar para
        // o segundo apagaria a publicacao errada (ou, com sorte, nada).
        // =============================================================
        private bool _isRepostedByViewer;

        public bool IsRepostedByViewer
        {
            get { return _isRepostedByViewer; }
            set
            {
                if (_isRepostedByViewer == value) return;
                _isRepostedByViewer = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(RepostadoVisibility));
                OnPropertyChanged(nameof(NaoRepostadoVisibility));
            }
        }

        /// <summary>Id do repost em si, para desfaze-lo.</summary>
        public string RepostId { get; set; }

        public Visibility RepostadoVisibility { get { return IsRepostedByViewer ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility NaoRepostadoVisibility { get { return IsRepostedByViewer ? Visibility.Collapsed : Visibility.Visible; } }

        /// <summary>`facepile_top_likers` - os avatares da linha de curtidas.</summary>
        public IList<string> CurtidoresDestaque { get; set; } = new List<string>();

        /// <summary>Primeiro curtidor nomeado ("Curtido por X e outras N").</summary>
        public string CurtidorPrincipal { get; set; }

        /// <summary>`preview_comments` - os dois comentarios que o Android mostra.</summary>
        public IList<InstagramComment> ComentariosPrevia { get; set; } = new List<InstagramComment>();

        // =============================================================
        // Fase 5.31 — de onde este item veio.
        //
        // Ate a 5.30.5 o parser achava a midia, montava o item e jogava
        // fora a chave do envelope que a continha. Com isso, um anuncio e
        // um post de quem o usuario segue chegavam na lista exatamente
        // iguais — e o log nao tinha como dizer qual era qual.
        //
        // `media_or_ad` e o envelope que carrega AS DUAS COISAS. Por isso
        // a chave sozinha nao basta: a classificacao olha tambem os
        // marcadores dentro do proprio objeto de midia.
        //
        // Defensivo de proposito: campo que nao existir nesta versao da
        // API simplesmente nao marca nada, e o item cai em Organico. O
        // pior caso e classificar um sugerido como organico — que e
        // exatamente o comportamento de hoje, ou seja, nada piora.
        // =============================================================
        public OrigemDoItem Origem { get; set; } = OrigemDoItem.Organico;

        // A chave do envelope em `feed_items` (media_or_ad, media, ...).
        public string OrigemEnvelope { get; set; }

        // Quais marcadores de injecao foram encontrados. Existe para o log:
        // e o que permite calibrar a classificacao contra a resposta real
        // em vez de confiar no esquema de memoria.
        public string OrigemMarcadores { get; set; }

        public bool EhInjetado { get { return Origem != OrigemDoItem.Organico; } }

        public string OrigemRotulo
        {
            get
            {
                switch (Origem)
                {
                    case OrigemDoItem.Anuncio: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("Patrocinado");
                    case OrigemDoItem.Sugerido: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("Sugerido para você");
                    default: return string.Empty;
                }
            }
        }

        public Visibility OrigemVisibility
        {
            get { return EhInjetado ? Visibility.Visible : Visibility.Collapsed; }
        }

        public bool HasLiked
        {
            get { return _hasLiked; }
            set
            {
                if (_hasLiked == value) return;
                _hasLiked = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(LikedVisibility));
                OnPropertyChanged(nameof(NotLikedVisibility));
            }
        }

        public bool HasViewerSaved
        {
            get { return _hasViewerSaved; }
            set
            {
                if (_hasViewerSaved == value) return;
                _hasViewerSaved = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SavedVisibility));
                OnPropertyChanged(nameof(NotSavedVisibility));
            }
        }

        public long LikeCount
        {
            get { return _likeCount; }
            set
            {
                if (_likeCount == value) return;
                _likeCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(LikeCountText));
                OnPropertyChanged(nameof(LikeCountShort));
                // Fase 5.98 - a linha "Curtido por fulano e outras N" e
                // derivada do contador: curtir tem que mexer nela tambem,
                // senao o numero escrito por extenso congela no valor antigo.
                OnPropertyChanged(nameof(CurtidoPorTexto));
            }
        }

        public long CommentCount
        {
            get { return _commentCount; }
            set
            {
                if (_commentCount == value) return;
                _commentCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CommentCountText));
                OnPropertyChanged(nameof(CommentCountShort));
                OnPropertyChanged(nameof(CommentCountBadgeVisibility));
            }
        }

        public int CurrentCarouselIndex
        {
            get { return _currentCarouselIndex; }
            set
            {
                if (_currentCarouselIndex == value) return;
                _currentCarouselIndex = value;
                AtualizarPontos();
                OnPropertyChanged();
                OnPropertyChanged(nameof(CarouselBadge));
            }
        }

        public BitmapImage ProfileImageSource { get { return RemoteImage.Create(ProfilePictureUrl, RemoteImage.SmallAvatarWidth); } }
        public BitmapImage ImageSource { get { return RemoteImage.Create(ImageUrl, RemoteImage.MediaWidth); } }
        // usada pela grade do perfil, que exibe celulas de 117 px
        public BitmapImage ThumbnailSource { get { return RemoteImage.Create(ImageUrl, RemoteImage.GridThumbWidth); } }
        public string LikeCountText { get { return Formatacao.Contadores.Com(LikeCount, "curtida", "curtidas"); } }
        public string CommentCountText
        {
            get
            {
                // Fase 5.116 - a frase inteira e a chave, com {0} no lugar do
                // numero: em alemao e japones o numero nao fica onde fica aqui.
                return CommentCount == 1
                    ? Insta10.ProtocolProbe.Localization.LocalizationService.Text("Ver 1 comentário")
                    : Insta10.ProtocolProbe.Localization.LocalizationService.Formato("Ver todos os {0} comentários",
                          Formatacao.Contadores.Abreviado(CommentCount));
            }
        }
        public Visibility VideoVisibility { get { return string.IsNullOrWhiteSpace(VideoUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility PinnedVisibility { get { return IsPinnedToProfile ? Visibility.Visible : Visibility.Collapsed; } }
        // Fase 5.98 - os tres selos da miniatura sao exclusivos entre si, na
        // ordem do Android: alfinete > carrossel > video. Antes, um carrossel
        // cujo primeiro item fosse video desenhava DOIS icones no mesmo canto,
        // um por cima do outro.
        public Visibility ProfileVideoVisibility { get { return !IsPinnedToProfile && CarouselCount <= 1 && !string.IsNullOrWhiteSpace(VideoUrl) ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility ProfileCarouselVisibility { get { return !IsPinnedToProfile && CarouselCount > 1 ? Visibility.Visible : Visibility.Collapsed; } }

        /// <summary>
        /// Fase 5.98.1 - a publicacao chegou mas nao tem capa para desenhar.
        ///
        /// Sobre o fundo preto da grade, uma celula sem imagem era
        /// indistinguivel de espaco vazio: parecia que a publicacao nao tinha
        /// vindo, quando na verdade tinha vindo sem `image_versions2` (ou com
        /// uma URL que o servidor recusou). Com o marcador, a celula existe
        /// visivelmente e o problema fica sendo o que e - capa faltando, nao
        /// publicacao faltando.
        /// </summary>
        public Visibility SemCapaVisibility
        {
            get { return string.IsNullOrWhiteSpace(ImageUrl) ? Visibility.Visible : Visibility.Collapsed; }
        }

        // Fase 5.17 — usados pela grade do Explorar.
        public long ViewCount { get; set; }
        // Fase 5.48 — contadores que aparecem na coluna lateral do Explorar.
        // Nem toda resposta do Instagram inclui todos eles; zero simplesmente
        // deixa o texto vazio, sem inventar números.
        public long ShareCount { get; set; }
        public long RepostCount { get; set; }
        public long SaveCount { get; set; }
        public string AudioTitle { get; set; }
        public string CtaText { get; set; }
        public string CtaUrl { get; set; }


        public Visibility ViewCountVisibility
        {
            get { return ViewCount > 0 ? Visibility.Visible : Visibility.Collapsed; }
        }

        public string ViewCountText
        {
            get
            {
                // Fase 5.76 — o formatador unico. Antes daqui saia "1.2 mil"
                // (ponto decimal da cultura invariante) e ja abreviava a
                // partir de mil, os dois diferentes do aplicativo oficial.
                if (ViewCount <= 0) return string.Empty;
                return Formatacao.Contadores.Abreviado(ViewCount);
            }
        }
        public Visibility CarouselVisibility { get { return CarouselCount > 1 ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility SingleMediaVisibility { get { return CarouselCount > 1 ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility CaptionVisibility { get { return string.IsNullOrWhiteSpace(Caption) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility LocationVisibility { get { return string.IsNullOrWhiteSpace(LocationName) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility CommentsVisibility { get { return CommentsDisabled ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility VerifiedVisibility { get { return IsVerified ? Visibility.Visible : Visibility.Collapsed; } }

        // Fase 4.3: a barra de acoes usa dois Path sobrepostos em vez de glifo
        // de texto, entao o estado curtido/salvo vira Visibility.
        public Visibility LikedVisibility { get { return HasLiked ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility NotLikedVisibility { get { return HasLiked ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility SavedVisibility { get { return HasViewerSaved ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility NotSavedVisibility { get { return HasViewerSaved ? Visibility.Collapsed : Visibility.Visible; } }

        // Contadores ao lado do icone, no formato curto do Instagram.
        public string LikeCountShort { get { return FormatCount(LikeCount); } }
        public string CommentCountShort { get { return FormatCount(CommentCount); } }
        public string ViewCountShort { get { return FormatCount(ViewCount); } }
        public string ShareCountShort { get { return FormatCount(ShareCount); } }
        public string RepostCountShort { get { return FormatCount(RepostCount); } }
        public string SaveCountShort { get { return FormatCount(SaveCount); } }

        public string ExploreAudioText
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(AudioTitle)) return AudioTitle;
                return Insta10.ProtocolProbe.Localization.LocalizationService.Text("Áudio original") + (string.IsNullOrWhiteSpace(Username) ? string.Empty : " · " + Username);
            }
        }

        // Fase 5.76 — a regra que estava AQUI (abreviar so a partir de 10 mil,
        // com virgula decimal) era a correta, e virou o formatador unico do
        // projeto. As outras duas copias estavam erradas e foram alinhadas.
        private static string FormatCount(long value)
        {
            if (value <= 0) return string.Empty;
            return Formatacao.Contadores.Abreviado(value);
        }
        public string CarouselBadge { get { return CarouselCount > 1 ? (CurrentCarouselIndex + 1) + "/" + CarouselCount : string.Empty; } }

        // =============================================================
        // Fase 5.98 - atribuicao de autoria no cabecalho.
        // =============================================================

        /// <summary>
        /// "santos.gz_ e maycon68295" quando ha um coautor; "fulano e outras
        /// 3 pessoas" quando ha varios; so o nome do dono quando nao ha.
        /// </summary>
        public string AutoriaTexto
        {
            get
            {
                if (Coautores == null || Coautores.Count == 0) return Username ?? string.Empty;
                if (Coautores.Count == 1) return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} e {1}", Username ?? string.Empty, Coautores[0].Username);
                return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} e outras {1} pessoas", Username ?? string.Empty, Coautores.Count);
            }
        }

        public bool TemCoautoria { get { return Coautores != null && Coautores.Count > 0; } }

        /// <summary>O segundo avatar, sobreposto ao do dono.</summary>
        public Visibility CoautorAvatarVisibility
        {
            get { return TemCoautoria ? Visibility.Visible : Visibility.Collapsed; }
        }

        public BitmapImage CoautorImageSource
        {
            get
            {
                if (!TemCoautoria) return null;
                return RemoteImage.Create(Coautores[0].ProfilePictureUrl, RemoteImage.SmallAvatarWidth);
            }
        }

        /// <summary>
        /// "Editado - 57 sem" ou so "57 sem". O Android junta as duas coisas
        /// numa linha unica embaixo do nome quando a publicacao esta aberta.
        /// </summary>
        public string TempoComEdicao
        {
            get
            {
                var t = TimeText;
                if (!CaptionIsEdited) return t;
                return string.IsNullOrWhiteSpace(t) ? Insta10.ProtocolProbe.Localization.LocalizationService.Text("Editado") : Insta10.ProtocolProbe.Localization.LocalizationService.Text("Editado") + " · " + t;
            }
        }

        /// <summary>"23 de julho de 2025" - o rodape da publicacao aberta.</summary>
        public string DataCompletaText
        {
            get
            {
                if (TakenAt == DateTimeOffset.MinValue) return string.Empty;
                var d = TakenAt.ToLocalTime();
                var mes = MesPorExtenso(d.Month);
                if (d.Year == DateTimeOffset.Now.Year) return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} de {1}", d.Day, mes);
                return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} de {1} de {2}", d.Day, mes, d.Year.ToString(CultureInfo.InvariantCulture));
            }
        }

        public Visibility DataCompletaVisibility
        {
            get { return string.IsNullOrWhiteSpace(DataCompletaText) ? Visibility.Collapsed : Visibility.Visible; }
        }

        private static string MesPorExtenso(int mes)
        {
            switch (mes)
            {
                case 1: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("janeiro");
                case 2: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("fevereiro");
                case 3: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("março");
                case 4: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("abril");
                case 5: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("maio");
                case 6: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("junho");
                case 7: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("julho");
                case 8: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("agosto");
                case 9: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("setembro");
                case 10: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("outubro");
                case 11: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("novembro");
                default: return Insta10.ProtocolProbe.Localization.LocalizationService.Text("dezembro");
            }
        }

        // =============================================================
        // Fase 5.98 - a linha de curtidas com rostinhos, e os dois
        // comentarios de previa. Os dois vem prontos na resposta da midia
        // (`facepile_top_likers`, `preview_comments`); nao custam nenhuma
        // requisicao a mais.
        // =============================================================

        public Visibility FacepileVisibility
        {
            get { return CurtidoresDestaque != null && CurtidoresDestaque.Count > 0 ? Visibility.Visible : Visibility.Collapsed; }
        }

        public BitmapImage Curtidor1Source { get { return CurtidorEm(0); } }
        public BitmapImage Curtidor2Source { get { return CurtidorEm(1); } }
        public BitmapImage Curtidor3Source { get { return CurtidorEm(2); } }
        public Visibility Curtidor1Visibility { get { return CurtidorVisivel(0); } }
        public Visibility Curtidor2Visibility { get { return CurtidorVisivel(1); } }
        public Visibility Curtidor3Visibility { get { return CurtidorVisivel(2); } }

        private BitmapImage CurtidorEm(int i)
        {
            if (CurtidoresDestaque == null || i >= CurtidoresDestaque.Count) return null;
            return RemoteImage.Create(CurtidoresDestaque[i], RemoteImage.SmallAvatarWidth);
        }

        private Visibility CurtidorVisivel(int i)
        {
            return CurtidoresDestaque != null && i < CurtidoresDestaque.Count
                ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// "Curtido por santos.gz_ e outras 23 pessoas" - a forma do
        /// Android quando ele conhece um curtidor pelo nome. Sem nome,
        /// cai no contador simples que a lista ja usava.
        /// </summary>
        public string CurtidoPorTexto
        {
            get
            {
                if (string.IsNullOrWhiteSpace(CurtidorPrincipal)) return LikeCountText;
                var restante = LikeCount - 1;
                if (restante <= 0) return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("Curtido por {0}", CurtidorPrincipal);
                return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("Curtido por {0} e outras {1} pessoas",
                       CurtidorPrincipal, Formatacao.Contadores.Abreviado(restante));
            }
        }

        public InstagramComment ComentarioPrevia1
        {
            get { return ComentariosPrevia != null && ComentariosPrevia.Count > 0 ? ComentariosPrevia[0] : null; }
        }

        public InstagramComment ComentarioPrevia2
        {
            get { return ComentariosPrevia != null && ComentariosPrevia.Count > 1 ? ComentariosPrevia[1] : null; }
        }

        public string ComentarioPrevia1Autor { get { return ComentarioPrevia1 == null ? string.Empty : ComentarioPrevia1.Username; } }
        public string ComentarioPrevia1Texto { get { return ComentarioPrevia1 == null ? string.Empty : ComentarioPrevia1.Text; } }
        public string ComentarioPrevia2Autor { get { return ComentarioPrevia2 == null ? string.Empty : ComentarioPrevia2.Username; } }
        public string ComentarioPrevia2Texto { get { return ComentarioPrevia2 == null ? string.Empty : ComentarioPrevia2.Text; } }
        public Visibility ComentarioPrevia1Visibility { get { return ComentarioPrevia1 == null ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ComentarioPrevia2Visibility { get { return ComentarioPrevia2 == null ? Visibility.Collapsed : Visibility.Visible; } }

        /// <summary>
        /// Contadores ao lado dos icones de comentario e compartilhamento -
        /// no Android eles ficam colados no icone ("29" e "7" no video).
        /// </summary>
        public Visibility CommentCountBadgeVisibility { get { return CommentCount > 0 ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility ShareCountBadgeVisibility { get { return ShareCount > 0 ? Visibility.Visible : Visibility.Collapsed; } }

        // =============================================================
        // Fase 5.98 - os pontinhos embaixo do carrossel.
        //
        // Sao objetos observaveis porque o ponto ativo muda quando o dedo
        // vira a pagina do FlipView; recalcular a lista inteira a cada
        // arrasto seria caro no Lumia. Cada ponto so troca a propria cor.
        // =============================================================
        public IList<PontoDoCarrossel> PontosDoCarrossel { get; } = new List<PontoDoCarrossel>();

        public Visibility PontosVisibility
        {
            get { return CarouselCount > 1 && CarouselCount <= 12 ? Visibility.Visible : Visibility.Collapsed; }
        }

        /// <summary>Monta a fileira de pontos uma unica vez, apos o parse.</summary>
        public void PrepararPontosDoCarrossel()
        {
            PontosDoCarrossel.Clear();
            if (CarouselCount <= 1) return;
            for (var i = 0; i < CarouselCount; i++)
                PontosDoCarrossel.Add(new PontoDoCarrossel { Ativo = i == CurrentCarouselIndex });
        }

        private void AtualizarPontos()
        {
            for (var i = 0; i < PontosDoCarrossel.Count; i++)
                PontosDoCarrossel[i].Ativo = i == CurrentCarouselIndex;
        }
        public string Permalink { get { return string.IsNullOrWhiteSpace(Code) ? string.Empty : "https://www.instagram.com/p/" + Code + "/"; } }
        public string TimeText
        {
            get
            {
                if (TakenAt == DateTimeOffset.MinValue) return string.Empty;
                var elapsed = DateTimeOffset.Now - TakenAt.ToLocalTime();
                if (elapsed.TotalMinutes < 1) return Insta10.ProtocolProbe.Localization.LocalizationService.Text("agora");
                if (elapsed.TotalHours < 1) return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} min", (int)elapsed.TotalMinutes);
                if (elapsed.TotalDays < 1) return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} h", (int)elapsed.TotalHours);
                if (elapsed.TotalDays < 7) return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} d", (int)elapsed.TotalDays);
                // Fase 5.98 - o Android conta em SEMANAS depois da primeira, e
                // continua contando mesmo passando de um ano: o video de
                // referencia mostra "57 sem" numa publicacao de 23/07/2025.
                // Antes daqui saia "23/07/2025", que nenhuma tela do Instagram
                // usa no cabecalho de publicacao.
                return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} sem", (int)(elapsed.TotalDays / 7));
            }
        }

        public void ApplyLike(bool liked)
        {
            if (HasLiked == liked) return;
            HasLiked = liked;
            LikeCount = Math.Max(0, LikeCount + (liked ? 1 : -1));
        }

        public void ApplySaved(bool saved)
        {
            HasViewerSaved = saved;
        }

        public void AddCommentLocally()
        {
            CommentCount++;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public sealed class InstagramCarouselItem
    {
        public double Ratio { get; set; }
        public string ImageUrl { get; set; }
        public string VideoUrl { get; set; }
        public int MediaType { get; set; }
        public BitmapImage ImageSource { get { return RemoteImage.Create(ImageUrl, RemoteImage.MediaWidth); } }
        public Visibility VideoVisibility { get { return string.IsNullOrWhiteSpace(VideoUrl) ? Visibility.Collapsed : Visibility.Visible; } }

    }
}
