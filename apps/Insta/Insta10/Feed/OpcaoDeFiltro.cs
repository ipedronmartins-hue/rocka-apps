using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace Insta10.ProtocolProbe.Feed
{
    /// <summary>
    /// Fase 5.94 — uma linha das folhas de filtro de "Sua atividade".
    ///
    /// Serve aos quatro filtros: ordenacao e data sao escolha unica (marca
    /// redonda), tipo de conteudo e autor sao multipla (marca quadrada). O
    /// que muda entre eles e o icone da marca e se ha avatar — por isso um
    /// tipo so cobre todos.
    /// </summary>
    public sealed class OpcaoDeFiltro
    {
        /// <summary>Valor interno: o que o filtro guarda quando esta opcao vence.</summary>
        public string Chave { get; set; }

        public string Texto { get; set; }

        /// <summary>Segunda linha — o nome real, na lista de autores.</summary>
        public string Detalhe { get; set; }

        public ImageSource Avatar { get; set; }

        public bool Marcada { get; set; }

        /// <summary>Escolha unica desenha circulo; multipla, quadrado.</summary>
        public bool EscolhaUnica { get; set; }

        public Visibility AvatarVisibility
        {
            get { return Avatar == null ? Visibility.Collapsed : Visibility.Visible; }
        }

        public Visibility DetalheVisibility
        {
            get { return string.IsNullOrWhiteSpace(Detalhe) ? Visibility.Collapsed : Visibility.Visible; }
        }

        public string IconeMarca
        {
            get
            {
                if (EscolhaUnica)
                    return Marcada
                        ? "ms-appx:///Assets/InstagramAndroid/radio_on.png"
                        : "ms-appx:///Assets/InstagramAndroid/radio_off.png";
                return Marcada
                    ? "ms-appx:///Assets/InstagramAndroid/check_on.png"
                    : "ms-appx:///Assets/InstagramAndroid/check_off.png";
            }
        }
    }
}
