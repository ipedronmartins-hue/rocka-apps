using Windows.Networking.Connectivity;

namespace Insta10.ProtocolProbe.Diagnostics
{
    /// <summary>
    /// Fase 4.4 — distingue "sem rede" de "o Instagram recusou".
    ///
    /// Sem isto, uma queda de Wi-Fi no meio de uma acao produzia apenas
    /// "COMException: 0x80072EFD" na tela, que nao diz nada ao usuario e leva a
    /// investigar o protocolo quando o problema era o roteador. Em Lumia, com
    /// troca constante entre Wi-Fi e dados moveis, isso acontece o tempo todo.
    /// </summary>
    public static class NetworkGuard
    {
        public static bool IsInternetAvailable
        {
            get
            {
                try
                {
                    var profile = NetworkInformation.GetInternetConnectionProfile();
                    if (profile == null) return false;
                    var level = profile.GetNetworkConnectivityLevel();
                    return level == NetworkConnectivityLevel.InternetAccess ||
                           level == NetworkConnectivityLevel.ConstrainedInternetAccess;
                }
                catch
                {
                    // Se nem consultamos o estado da rede, e melhor deixar a
                    // requisicao seguir e falhar de verdade do que bloquear o app.
                    return true;
                }
            }
        }

        /// <summary>
        /// Devolve uma mensagem amigavel quando a falha parece ser de rede,
        /// ou null quando o erro tem outra causa.
        /// </summary>
        public static string DescribeIfOffline()
        {
            return IsInternetAvailable
                ? null
                : Insta10.ProtocolProbe.Localization.LocalizationService.Text(
                      "Sem conexão com a internet. Verifique o Wi-Fi ou os dados móveis e tente de novo.");
        }
    }
}
