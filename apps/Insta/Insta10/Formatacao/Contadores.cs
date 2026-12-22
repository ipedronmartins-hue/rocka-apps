using System.Globalization;

namespace Insta10.ProtocolProbe.Formatacao
{
    /// <summary>
    /// Fase 5.76 — a formatacao de contadores, num lugar so.
    ///
    /// POR QUE ESTE ARQUIVO EXISTE
    ///
    /// Havia tres copias de `FormatCount` (perfil, comentario, publicacao),
    /// e nenhuma delas era usada no lugar mais visivel do aplicativo: a linha
    /// de curtidas do feed mostrava o numero cru — "300511 curtidas" — enquanto
    /// o Instagram mostra "300 mil curtidas".
    ///
    /// As tres copias tambem estavam erradas de dois jeitos:
    ///
    ///   - `ToString("0.#")` usa a cultura invariante, entao o separador
    ///     decimal saia PONTO: "61.5 mil" em vez de "61,5 mil";
    ///   - o corte ficava em 1.000, entao 1.234 virava "1,2 mil". O Instagram
    ///     so abrevia a partir de 10.000; abaixo disso mostra o numero inteiro
    ///     com separador de milhar.
    ///
    /// AS REGRAS
    ///
    ///        999  ->  "999"
    ///      1.234  ->  "1.234"
    ///     10.000  ->  "10 mil"
    ///     61.500  ->  "61,5 mil"
    ///    300.511  ->  "300 mil"
    ///  1.200.000  ->  "1,2 mi"
    ///
    /// A casa decimal so aparece quando ela diz alguma coisa: "10 mil", nao
    /// "10,0 mil".
    /// </summary>
    public static class Contadores
    {
        // =================================================================
        // Fase 5.117b - o separador de milhar segue o IDIOMA da interface.
        //
        // Este campo era `new CultureInfo("pt-BR")` fixo, usado em todo
        // `Abreviado`. Em portugues "1.029" esta certo. Em ingles o MESMO
        // texto sai "1.029 likes", e ali o ponto e separador DECIMAL: mil
        // curtidas viram uma. Em frances e russo o separador e espaco.
        //
        // O nome `Brasil` continua nas chamadas para nao espalhar a mudanca
        // por dezenas de linhas; o que mudou e de onde ele vem.
        // =================================================================
        private static readonly CultureInfo PtBr = new CultureInfo("pt-BR");

        private static readonly System.Collections.Generic.Dictionary<string, CultureInfo> Culturas =
            new System.Collections.Generic.Dictionary<string, CultureInfo>();

        private static CultureInfo Brasil
        {
            get
            {
                try
                {
                    switch (Insta10.ProtocolProbe.Localization.LocalizationService.Familia)
                    {
                        case "en": return CulturaDe("en-US");        // 1,029
                        case "ja": return CulturaDe("ja-JP");        // 1,029
                        case "ko": return CulturaDe("ko-KR");        // 1,029
                        case "zh-Hans": return CulturaDe("zh-CN");   // 1,029
                        case "zh-Hant": return CulturaDe("zh-TW");   // 1,029
                        case "fr": return CulturaDe("fr-FR");        // 1 029
                        case "ru": return CulturaDe("ru-RU");        // 1 029
                        case "es": return CulturaDe("es-ES");        // 1.029
                        case "de": return CulturaDe("de-DE");        // 1.029
                        case "it": return CulturaDe("it-IT");        // 1.029
                    }
                }
                catch { }
                return PtBr;
            }
        }

        /// <summary>
        /// Uma cultura pode faltar no aparelho — o Lumia carrega um conjunto
        /// menor que o do PC. Faltando, o portugues serve: melhor um
        /// separador estranho do que uma excecao ao desenhar o feed.
        /// </summary>
        private static CultureInfo CulturaDe(string nome)
        {
            CultureInfo achada;
            lock (Culturas)
            {
                if (Culturas.TryGetValue(nome, out achada)) return achada;
                try { achada = new CultureInfo(nome); }
                catch { achada = PtBr; }
                Culturas[nome] = achada;
            }
            return achada;
        }

        /// <summary>Contador abreviado, como o aplicativo oficial mostra.</summary>
        public static string Abreviado(long valor)
        {
            if (valor < 0) valor = 0;

            // TRUNCA, nao arredonda. O Instagram mostra "300 mil" para
            // 300.511 e "999 mil" para 999.999 — arredondar produziria
            // "301 mil" e o constrangedor "1000 mil".
            if (valor >= 1000000)
            {
                // Uma casa so ate 10 milhoes; acima disso a fracao e ruido.
                return valor < 10000000
                    // Fase 5.116 - a frase inteira e a chave. Em portugues sai
                    // "1,2 mi"; em ingles "1.2M", sem espaco. Concatenar um
                    // sufixo traduzido deixaria "1.2 M" em ingles.
                    ? Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} mi", TruncadoComUmaCasa(valor, 1000000))
                    : Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} mi", (valor / 1000000).ToString(Brasil));
            }

            if (valor >= 10000)
            {
                return valor < 100000
                    ? Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} mil", TruncadoComUmaCasa(valor, 1000))
                    : Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} mil", (valor / 1000).ToString(Brasil));
            }

            // Abaixo de 10.000 o numero cabe inteiro, com separador de milhar.
            return valor.ToString("#,##0", Brasil);
        }

        /// <summary>
        /// Uma casa decimal, truncada. A casa some quando nao diz nada:
        /// 10.000 vira "10", nao "10,0".
        /// </summary>
        private static string TruncadoComUmaCasa(long valor, long unidade)
        {
            var inteiro = valor / unidade;
            var decimo = (valor % unidade) * 10 / unidade;
            return decimo == 0
                ? inteiro.ToString(Brasil)
                : inteiro.ToString(Brasil) + "," + decimo.ToString(Brasil);
        }

        /// <summary>
        /// Contador exato com separador de milhar. Para onde o numero preciso
        /// importa — a contagem de publicacoes do perfil, por exemplo.
        /// </summary>
        public static string Exato(long valor)
        {
            if (valor < 0) valor = 0;
            return valor.ToString("#,##0", Brasil);
        }

        /// <summary>Contador com a palavra no singular ou no plural.</summary>
        public static string Com(long valor, string singular, string plural)
        {
            // Fase 5.117 - singular e plural chegam como chave de dicionario,
            // e a frase montada tambem: em ingles "1 like" e "1.029 likes";
            // em russo o plural muda de forma conforme o numero, e por isso a
            // frase inteira precisa ser traduzivel, nao so o substantivo.
            return valor == 1
                ? Insta10.ProtocolProbe.Localization.LocalizationService.Formato("1 {0}", Insta10.ProtocolProbe.Localization.LocalizationService.Text(singular))
                : Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} {1}", Abreviado(valor), Insta10.ProtocolProbe.Localization.LocalizationService.Text(plural));
        }
    }
}
