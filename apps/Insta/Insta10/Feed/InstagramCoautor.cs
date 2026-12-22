using Insta10.ProtocolProbe.Imaging;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Windows.UI;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Feed
{
    /// <summary>
    /// Fase 5.98 — uma pessoa que assina a publicacao junto com o dono.
    ///
    /// No Instagram isso se chama "colaboracao": quem publica convida outra
    /// conta, e quando ela aceita a publicacao passa a aparecer no perfil das
    /// DUAS pessoas, com os dois nomes no cabecalho. Por isso o perfil do
    /// @maycon68295 conta "2 publicacoes" mesmo sem ele ter sido quem subiu
    /// as fotos: o dono da midia e o @santos.gz_.
    ///
    /// Na resposta REST isso vem em `coauthor_producers`, uma lista de
    /// usuarios reduzidos (pk, username, full_name, profile_pic_url) — a
    /// mesma forma que `extract_user_short` usa no instagrapi. Ha tambem
    /// `invited_coauthor_producers`, que sao os convites AINDA nao aceitos:
    /// esses nao entram no cabecalho, e por isso nao sao lidos aqui.
    /// </summary>
    public sealed class InstagramCoautor
    {
        public string UserId { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string ProfilePictureUrl { get; set; }
        public bool IsVerified { get; set; }

        public BitmapImage ImageSource
        {
            get { return RemoteImage.Create(ProfilePictureUrl, RemoteImage.SmallAvatarWidth); }
        }
    }

    /// <summary>
    /// Fase 5.98 — um dos pontinhos embaixo do carrossel.
    ///
    /// Existe como objeto observavel, e nao como uma string recalculada, por
    /// causa do Lumia: virar a pagina do carrossel muda UM ponto, e so esse
    /// ponto precisa ser redesenhado. Recriar a fileira inteira a cada
    /// arrasto do dedo custaria uma alocacao e um layout completo por quadro.
    /// </summary>
    public sealed class PontoDoCarrossel : INotifyPropertyChanged
    {
        private bool _ativo;

        public bool Ativo
        {
            get { return _ativo; }
            set
            {
                if (_ativo == value) return;
                _ativo = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Cor));
            }
        }

        /// <summary>
        /// Azul do Instagram no ponto atual, cinza escuro nos outros - as
        /// mesmas duas cores do carrossel do Android.
        /// </summary>
        public Brush Cor
        {
            get { return Ativo ? PontoAtivo : PontoInativo; }
        }

        // created when the screen first asks (on its own thread), never when the class is first touched: the parsing now runs in the
        // background, and a brush made there would fail
        private static Brush _pontoAtivo, _pontoInativo;
        private static Brush PontoAtivo { get { return _pontoAtivo ?? (_pontoAtivo = new SolidColorBrush(Color.FromArgb(255, 76, 93, 248))); } }
        private static Brush PontoInativo { get { return _pontoInativo ?? (_pontoInativo = new SolidColorBrush(Color.FromArgb(255, 62, 66, 71))); } }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
