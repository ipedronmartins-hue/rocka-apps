using Insta10.ProtocolProbe.Localization;
using System;
using System.Collections.Generic;
using System.Globalization;
using Windows.Globalization;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.61 — o aparelho para de dizer que é brasileiro.
    ///
    /// O QUE ESTAVA ERRADO
    ///
    /// `InstagramCompatibilityProfile` trazia `Locale = "pt_BR"`,
    /// `Country = "BR"` e `CountryCallingCode = 55` escritos no código, e o
    /// `Accept-Language` era literal em dois arquivos. Como o aplicativo é
    /// usado no mundo inteiro, todo usuário declarava Brasil.
    ///
    /// Isso não passaria despercebido nem que passasse: o
    /// `X-IG-Timezone-Offset` SEMPRE foi lido do aparelho de verdade. Para
    /// alguém na Alemanha, uma única requisição de login saía assim:
    ///
    ///   X-IG-App-Locale:          pt_BR      ← mentira
    ///   X-IG-Device-Locale:       pt_BR      ← mentira
    ///   X-IG-Mapped-Locale:       pt_BR      ← mentira
    ///   X-IG-App-Startup-Country: BR         ← mentira
    ///   country_codes:            [{"55"}]   ← mentira
    ///   Accept-Language:          pt-BR      ← mentira
    ///   X-IG-Timezone-Offset:     7200       ← verdade (Alemanha)
    ///   endereço IP:              alemão     ← verdade
    ///
    /// Seis sinais geográficos concordando entre si e dois discordando. Não é
    /// um engano de configuração: é o perfil que abre verificação de segurança
    /// em primeiro login. Explica por que o relato veio de "pessoas do mundo
    /// todo" e por que quem testa no Brasil nunca reproduziu.
    ///
    /// O dado certo já existia no aplicativo desde a 5.58: o
    /// `LocalizationService` tem 33 idiomas e já consulta `GeographicRegion`.
    /// A informação simplesmente nunca chegava até aqui.
    ///
    /// COMO É RESOLVIDO
    ///
    /// Idioma e região são coisas diferentes, e o Android as reporta
    /// separadamente. Um brasileiro morando na Alemanha, com o aplicativo em
    /// português, num aparelho configurado como alemão, legitimamente declara
    /// `pt_BR` de idioma e `DE` de região — e isso é consistente, não
    /// contraditório. Então:
    ///
    ///   - `Locale`      vem do idioma efetivo do aplicativo;
    ///   - `Country`     vem da região configurada no Windows;
    ///   - `CallingCode` vem do país.
    ///
    /// POR QUE NÃO É FIXADO NA SESSÃO
    ///
    /// A identidade do aparelho (`DeviceGuid`, `AndroidId`) é fixada e
    /// restaurada da sessão salva, porque um identificador que muda com
    /// cookies antigos é o padrão clássico de troca de aparelho. Idioma e
    /// região NÃO são identificadores: são atributos que mudam de verdade na
    /// vida real, e o aplicativo oficial passa a reportar o valor novo na
    /// mesma sessão quando a pessoa muda a configuração do telefone.
    ///
    /// Fixá-los na sessão congelaria `pt_BR/BR` justamente para quem já está
    /// com o problema. O valor é resolvido, guardado para não variar entre
    /// aberturas, e só recalculado quando a pessoa troca o idioma — o que é
    /// exatamente o ciclo de vida que o valor tem num aparelho de verdade.
    ///
    /// O que a sessão passa a guardar é o valor com que ela NASCEU, e serve só
    /// para o diagnóstico conseguir mostrar quando ele mudou.
    /// </summary>
    public static class DeviceLocale
    {
        private const string ChaveLocale = "probe.locale.locale";
        private const string ChaveCountry = "probe.locale.country";
        private const string ChaveCalling = "probe.locale.callingCode";

        private static readonly object Trava = new object();
        private static Resolvido _atual;

        public sealed class Resolvido
        {
            /// <summary>Formato do Android: `pt_BR`, `de_DE`, `zh_CN`.</summary>
            public string Locale { get; set; }
            /// <summary>ISO 3166-1 alfa-2 em maiúsculas: `BR`, `DE`.</summary>
            public string Country { get; set; }
            /// <summary>Código telefônico, sem o `+`.</summary>
            public int CallingCode { get; set; }

            /// <summary>
            /// O que vai no `Accept-Language`. Montado a partir do locale, com
            /// inglês como segunda opção — igual ao que o `instagrapi` faz em
            /// `base_headers`.
            /// </summary>
            public string AcceptLanguage
            {
                get
                {
                    var tag = (Locale ?? "en_US").Replace('_', '-');
                    return tag.Equals("en-US", StringComparison.OrdinalIgnoreCase)
                        ? "en-US"
                        : tag + ", en-US";
                }
            }

            public string ToDisplayString()
            {
                return "Locale: " + Locale + " | País: " + Country + " | +" +
                       CallingCode.ToString(CultureInfo.InvariantCulture);
            }
        }

        public static Resolvido Atual
        {
            get
            {
                lock (Trava)
                {
                    if (_atual == null) _atual = Resolver();
                    return _atual;
                }
            }
        }

        /// <summary>
        /// Chamada quando a pessoa troca o idioma do aplicativo. O cliente
        /// precisa ser recriado depois disto: os cabeçalhos de locale são
        /// definidos no construtor do <see cref="InstagramProbeClient"/>.
        /// </summary>
        public static void Invalidar()
        {
            lock (Trava) { _atual = null; }
        }

        private static Resolvido Resolver()
        {
            var locale = LocaleDoIdioma(LocalizationService.EffectiveTag);
            var pais = RegiaoDoAparelho();
            if (string.IsNullOrWhiteSpace(pais)) pais = RegiaoDoLocale(locale);
            if (string.IsNullOrWhiteSpace(pais)) pais = "US";

            var resolvido = new Resolvido
            {
                Locale = locale,
                Country = pais.ToUpperInvariant(),
                CallingCode = CodigoTelefonico(pais)
            };

            Lembrar(resolvido);
            return resolvido;
        }

        /// <summary>
        /// Guarda o último valor resolvido. Não é usado para decidir nada — o
        /// valor que vale é sempre o recalculado. Serve para o diagnóstico
        /// conseguir mostrar o que mudou entre uma abertura e outra.
        /// </summary>
        private static void Lembrar(Resolvido resolvido)
        {
            try
            {
                var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
                values[ChaveLocale] = resolvido.Locale;
                values[ChaveCountry] = resolvido.Country;
                values[ChaveCalling] = resolvido.CallingCode;
            }
            catch
            {
                // Diagnóstico não pode derrubar a resolução do locale.
            }
        }

        /// <summary>
        /// O valor guardado na abertura anterior, ou null se não houver. Só
        /// para diagnóstico.
        /// </summary>
        public static string Anterior()
        {
            try
            {
                var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
                object locale, country;
                if (!values.TryGetValue(ChaveLocale, out locale) ||
                    !values.TryGetValue(ChaveCountry, out country)) return null;
                var texto = Convert.ToString(locale) + "/" + Convert.ToString(country);
                return string.IsNullOrWhiteSpace(texto) || texto == "/" ? null : texto;
            }
            catch { return null; }
        }

        /// <summary>
        /// A região configurada no Windows. É a mesma fonte que o
        /// `LocalizationService` já consulta para escolher o idioma quando o
        /// usuário deixa em "Automático".
        /// </summary>
        private static string RegiaoDoAparelho()
        {
            try
            {
                var codigo = new GeographicRegion().CodeTwoLetter;
                return string.IsNullOrWhiteSpace(codigo) || codigo.Length != 2 ? null : codigo;
            }
            catch { return null; }
        }

        /// <summary>
        /// Converte a etiqueta do <see cref="LocalizationService"/> para o
        /// formato que o Android usa. As 33 etiquetas já trazem região, com
        /// duas exceções: `zh-Hans` e `zh-Hant` identificam a ESCRITA, não o
        /// país, e precisam de uma região concreta.
        /// </summary>
        internal static string LocaleDoIdioma(string tag)
        {
            var normalizada = (tag ?? string.Empty).Replace('_', '-').Trim();
            if (normalizada.Length == 0) return "en_US";

            if (normalizada.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                return normalizada.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       normalizada.EndsWith("-TW", StringComparison.OrdinalIgnoreCase) ||
                       normalizada.EndsWith("-HK", StringComparison.OrdinalIgnoreCase)
                    ? "zh_TW" : "zh_CN";
            }

            var partes = normalizada.Split('-');
            var idioma = partes[0].ToLowerInvariant();
            // A partir do fim: a região é o último trecho com duas letras.
            // Isso ignora corretamente a escrita em etiquetas como `sr-Latn-RS`.
            for (var i = partes.Length - 1; i >= 1; i--)
            {
                if (partes[i].Length == 2)
                    return idioma + "_" + partes[i].ToUpperInvariant();
            }
            return idioma + "_" + RegiaoPadraoDoIdioma(idioma);
        }

        private static string RegiaoDoLocale(string locale)
        {
            var partes = (locale ?? string.Empty).Split('_');
            return partes.Length == 2 && partes[1].Length == 2 ? partes[1] : null;
        }

        /// <summary>
        /// Só para etiquetas sem região. Nenhuma das 33 do aplicativo cai
        /// aqui hoje; existe para o caso de uma nova ser acrescentada sem
        /// região, e para etiquetas vindas do sistema.
        /// </summary>
        private static string RegiaoPadraoDoIdioma(string idioma)
        {
            switch (idioma)
            {
                case "pt": return "BR";
                case "en": return "US";
                case "es": return "ES";
                case "fr": return "FR";
                case "de": return "DE";
                case "it": return "IT";
                case "nl": return "NL";
                case "pl": return "PL";
                case "cs": return "CZ";
                case "ro": return "RO";
                case "el": return "GR";
                case "sv": return "SE";
                case "da": return "DK";
                case "nb": case "no": return "NO";
                case "fi": return "FI";
                case "tr": return "TR";
                case "ru": return "RU";
                case "uk": return "UA";
                case "ar": return "SA";
                case "he": case "iw": return "IL";
                case "fa": return "IR";
                case "hi": return "IN";
                case "bn": return "BD";
                case "id": case "in": return "ID";
                case "ms": return "MY";
                case "fil": case "tl": return "PH";
                case "vi": return "VN";
                case "th": return "TH";
                case "ja": return "JP";
                case "ko": return "KR";
                default: return "US";
            }
        }

        /// <summary>
        /// Código telefônico do país. Cobre as regiões dos 33 idiomas do
        /// aplicativo e os países de uso mais provável. Fora da tabela cai em
        /// 1 — não porque seja o certo, mas porque um valor de país existente
        /// mente menos que 55 para todo mundo, e o campo não pode ir vazio.
        /// </summary>
        internal static int CodigoTelefonico(string pais)
        {
            int codigo;
            return Codigos.TryGetValue((pais ?? string.Empty).ToUpperInvariant(), out codigo) ? codigo : 1;
        }

        private static readonly Dictionary<string, int> Codigos =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            // Américas
            { "US", 1 }, { "CA", 1 }, { "BR", 55 }, { "MX", 52 }, { "AR", 54 },
            { "CL", 56 }, { "CO", 57 }, { "PE", 51 }, { "VE", 58 }, { "EC", 593 },
            { "BO", 591 }, { "PY", 595 }, { "UY", 598 }, { "CR", 506 }, { "PA", 507 },
            { "GT", 502 }, { "DO", 1 }, { "CU", 53 }, { "HN", 504 }, { "SV", 503 },
            { "NI", 505 }, { "PR", 1 },
            // Europa
            { "PT", 351 }, { "ES", 34 }, { "FR", 33 }, { "DE", 49 }, { "IT", 39 },
            { "GB", 44 }, { "IE", 353 }, { "NL", 31 }, { "BE", 32 }, { "CH", 41 },
            { "AT", 43 }, { "PL", 48 }, { "CZ", 420 }, { "SK", 421 }, { "HU", 36 },
            { "RO", 40 }, { "BG", 359 }, { "GR", 30 }, { "SE", 46 }, { "DK", 45 },
            { "NO", 47 }, { "FI", 358 }, { "IS", 354 }, { "EE", 372 }, { "LV", 371 },
            { "LT", 370 }, { "RU", 7 }, { "UA", 380 }, { "BY", 375 }, { "MD", 373 },
            { "RS", 381 }, { "HR", 385 }, { "SI", 386 }, { "BA", 387 }, { "MK", 389 },
            { "AL", 355 }, { "TR", 90 }, { "CY", 357 }, { "MT", 356 }, { "LU", 352 },
            // Oriente Médio e África
            { "SA", 966 }, { "AE", 971 }, { "EG", 20 }, { "MA", 212 }, { "DZ", 213 },
            { "TN", 216 }, { "LY", 218 }, { "IL", 972 }, { "IR", 98 }, { "IQ", 964 },
            { "JO", 962 }, { "LB", 961 }, { "KW", 965 }, { "QA", 974 }, { "BH", 973 },
            { "OM", 968 }, { "YE", 967 }, { "NG", 234 }, { "ZA", 27 }, { "KE", 254 },
            { "GH", 233 }, { "AO", 244 }, { "MZ", 258 }, { "CV", 238 },
            // Ásia e Oceania
            { "IN", 91 }, { "PK", 92 }, { "BD", 880 }, { "LK", 94 }, { "NP", 977 },
            { "CN", 86 }, { "TW", 886 }, { "HK", 852 }, { "MO", 853 }, { "JP", 81 },
            { "KR", 82 }, { "ID", 62 }, { "MY", 60 }, { "SG", 65 }, { "PH", 63 },
            { "VN", 84 }, { "TH", 66 }, { "MM", 95 }, { "KH", 855 }, { "LA", 856 },
            { "AU", 61 }, { "NZ", 64 }, { "KZ", 7 }, { "UZ", 998 }, { "AZ", 994 },
            { "GE", 995 }, { "AM", 374 }
        };
    }
}
