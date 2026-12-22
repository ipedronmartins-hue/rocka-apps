namespace Insta10.ProtocolProbe.Protocol
{
    public sealed class InstagramCompatibilityProfile
    {
        // Must stay as it is: this source parses the Bloks screens of Instagram 428. Taking the values of the newer 2.1.1.14 package (451, id 50b3ea81...)
        // made Instagram answer the two-step check in a layout this code cannot read ("no pending 2FA login"). They need the newer source with them.
        public static InstagramCompatibilityProfile Current { get; } = new InstagramCompatibilityProfile
        {
            // Fase 5.5.2 — par de versao atualizado.
            //
            // AppVersion e VersionCode formam um PAR que corresponde a um build
            // real do aplicativo Android. Na 5.4 eu cheguei a trocar so o
            // AppVersion e voltei atras: um par que nao existe e um sinalizador
            // pior do que uma versao velha.
            //
            // Fase 5.12 — REVERSAO DA 5.5.2, com causa identificada.
            //
            // Na 5.5.2 eu troquei AppVersion e VersionCode para 439.0.0.37.89 /
            // 384510796 e NAO troquei o BloksVersioningId, que continuou sendo o
            // do build 428. O trio ficou incoerente: aplicativo 439 declarando o
            // Bloks do 428.
            //
            // Isso passou despercebido porque LEITURA tolera a inconsistencia —
            // feed, Stories, Reels, Atividade e ate o envio de TEXTO continuaram
            // funcionando. Ja o `photo_attachment`, que e uma operacao de escrita
            // de midia na pilha do Messenger, valida o contexto do cliente e
            // responde HTTP 500 generico.
            //
            // A evidencia e direta: o unico envio de foto bem-sucedido deste
            // projeto (log de 21:19:55, com item_id e msg_id) rodou sob o trio
            // 428 coerente. Todos os que falharam rodaram sob o trio misturado.
            //
            // LICAO: AppVersion, VersionCode e BloksVersioningId formam UM trio.
            // Trocar um sem os outros e pior que nao trocar nenhum.
            AppVersion = "428.0.0.47.67",
            VersionCode = "961145276",
            BloksVersioningId = "7189b949425f9bf80ea8bd880cf5a3080b292d9b1c4b38a18d112f7c4b71e7a8",
            AppId = "567067343352427",
            AndroidVersion = "34",
            AndroidRelease = "14",
            Dpi = "480dpi",
            Resolution = "1344x2992",
            Manufacturer = "Google/google",
            Model = "Pixel 8 Pro",
            Device = "husky",
            Cpu = "husky"
        };

        public string AppVersion { get; set; }
        public string VersionCode { get; set; }
        public string BloksVersioningId { get; set; }
        public string AppId { get; set; }
        public string AndroidVersion { get; set; }
        public string AndroidRelease { get; set; }
        public string Dpi { get; set; }
        public string Resolution { get; set; }
        public string Manufacturer { get; set; }
        public string Model { get; set; }
        public string Device { get; set; }
        public string Cpu { get; set; }

        // =================================================================
        // Fase 5.61 — locale, país e código de país saíram daqui.
        //
        // Até a 5.60 estes três eram valores fixos no inicializador acima:
        // "pt_BR", "BR" e 55. Como o aplicativo é usado no mundo inteiro,
        // TODO usuário declarava Brasil — enquanto o `X-IG-Timezone-Offset`,
        // que sempre foi lido do aparelho, declarava a verdade. Ver o
        // comentário grande em Protocol/DeviceLocale.cs para o efeito disso
        // numa requisição de login.
        //
        // Continuam sendo propriedades de instância (e não campos de
        // `DeviceLocale` lidos direto pelo cliente) para que um perfil de
        // teste possa sobrescrevê-los sem mexer no aparelho.
        // =================================================================
        private string _locale;
        private string _country;
        private int _countryCallingCode;

        public string Locale
        {
            get { return string.IsNullOrWhiteSpace(_locale) ? DeviceLocale.Atual.Locale : _locale; }
            set { _locale = value; }
        }

        public string Country
        {
            get { return string.IsNullOrWhiteSpace(_country) ? DeviceLocale.Atual.Country : _country; }
            set { _country = value; }
        }

        public int CountryCallingCode
        {
            get { return _countryCallingCode > 0 ? _countryCallingCode : DeviceLocale.Atual.CallingCode; }
            set { _countryCallingCode = value; }
        }

        /// <summary>
        /// O que vai no cabeçalho `Accept-Language`. Montado a partir do
        /// locale, como o cliente de referência faz — até a 5.60 era literal
        /// em dois arquivos.
        /// </summary>
        public string AcceptLanguage
        {
            get
            {
                if (string.IsNullOrWhiteSpace(_locale)) return DeviceLocale.Atual.AcceptLanguage;
                var tag = _locale.Replace('_', '-');
                return tag.Equals("en-US", System.StringComparison.OrdinalIgnoreCase) ? "en-US" : tag + ", en-US";
            }
        }

        public string UserAgent => string.Format(
            "Instagram {0} Android ({1}/{2}; {3}; {4}; {5}; {6}; {7}; {8}; {9}; {10})",
            AppVersion, AndroidVersion, AndroidRelease, Dpi, Resolution, Manufacturer,
            Model, Device, Cpu, Locale, VersionCode);

        public string ToDisplayString()
        {
            return "App: " + AppVersion + " (" + VersionCode + ")\n" +
                   "Android: " + AndroidRelease + " / API " + AndroidVersion + "\n" +
                   "Dispositivo: " + Model + " / " + Device + "\n" +
                   "Locale: " + Locale + " | País: " + Country + " (+" + CountryCallingCode + ")\n" +
                   "Bloks: " + BloksVersioningId.Substring(0, 16) + "…";
        }
    }
}
