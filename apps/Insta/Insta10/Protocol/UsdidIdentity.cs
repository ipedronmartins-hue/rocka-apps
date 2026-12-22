using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.64 — a identidade de dispositivo que faltava.
    ///
    /// O QUE É
    ///
    /// O cliente Android moderno tem uma chave própria, gerada no aparelho,
    /// registrada no Instagram, e usada para assinar um cabeçalho
    /// (`X-Meta-Usdid`) em toda requisição. É o que diz "sou o mesmo aparelho
    /// da última vez" de um jeito que um cookie não diz.
    ///
    /// Este projeto nunca teve isso. Um POST de senha sem `X-Meta-Usdid`, de um
    /// dispositivo que o servidor nunca viu, para uma conta nova — é o perfil
    /// que o Instagram trata como automação, e foi o que sobrou depois que a
    /// 5.61 e a 5.62 eliminaram as outras causas.
    ///
    /// POR QUE ISTO É REPRODUZÍVEL, AO CONTRÁRIO DO QUE A 5.57 CONCLUIU
    ///
    /// A 5.57 registrou que o fluxo moderno "depende de atestação do Android
    /// Keystore" e por isso seria impossível num pacote UWP. A parte da
    /// atestação de HARDWARE está correta — e é justamente por isso que o
    /// protocolo prevê o caso de ela não existir. O cliente declara
    /// `errors: [-1013]` (keystore indisponível) com `signed_nonce` vazio, e o
    /// servidor aceita esse estado. Nenhuma chave de hardware é assinada; nada
    /// é falsificado.
    ///
    /// O que resta é criptografia comum, que a UWP tem desde o Windows 8:
    /// uma chave ECDSA P-256 e assinaturas SHA-256.
    ///
    /// A PEGADINHA
    ///
    /// O CNG do Windows devolve assinaturas ECDSA no formato bruto `r‖s`
    /// (P1363, 64 bytes para P-256). O servidor espera DER
    /// (`SEQUENCE { INTEGER r, INTEGER s }`). Sem a conversão, a assinatura é
    /// rejeitada sem explicação. Ver <see cref="ConverterParaDer"/>.
    /// </summary>
    public sealed class UsdidIdentity
    {
        private const string ChaveUsdid = "probe.usdid.id";
        private const string ChaveKid = "probe.usdid.kid";
        private const string ChavePrivada = "probe.usdid.key";
        private const string ChaveRegistrado = "probe.usdid.registered";

        // O cabeçalho vale uma hora; renovamos com folga antes disso.
        private const int ValidadeSegundos = 3600;
        private const int MargemDeRenovacaoSegundos = 300;

        private readonly object _trava = new object();
        private CryptographicKey _par;
        private string _cabecalhoEmCache;
        private long _cabecalhoExpiraEm;

        public string Usdid { get; private set; }
        public string Kid { get; private set; }
        public bool Registrado { get; set; }

        public bool Existe
        {
            get { return !string.IsNullOrWhiteSpace(Usdid) && _par != null; }
        }

        private static AsymmetricKeyAlgorithmProvider AbrirProvedor()
        {
            return AsymmetricKeyAlgorithmProvider.OpenAlgorithm(AsymmetricAlgorithmNames.EcdsaP256Sha256);
        }

        /// <summary>
        /// Carrega a identidade do armazenamento local ou cria uma nova. A
        /// chave é persistida porque ela É a identidade: gerar outra a cada
        /// abertura seria declarar um aparelho novo toda vez — exatamente o
        /// defeito que a 5.32 corrigiu no Pigeon.
        /// </summary>
        public static UsdidIdentity ObterOuCriar()
        {
            var identidade = new UsdidIdentity();
            var values = ApplicationData.Current.LocalSettings.Values;

            var usdid = values[ChaveUsdid] as string;
            var kid = values[ChaveKid] as string;
            var privadaBase64 = values[ChavePrivada] as string;

            if (!string.IsNullOrWhiteSpace(usdid) &&
                !string.IsNullOrWhiteSpace(kid) &&
                !string.IsNullOrWhiteSpace(privadaBase64))
            {
                try
                {
                    var blob = CryptographicBuffer.DecodeFromBase64String(privadaBase64);
                    identidade._par = AbrirProvedor().ImportKeyPair(
                        blob, CryptographicPrivateKeyBlobType.Pkcs8RawPrivateKeyInfo);
                    identidade.Usdid = usdid;
                    identidade.Kid = kid;
                    object registrado;
                    identidade.Registrado = values.TryGetValue(ChaveRegistrado, out registrado) &&
                                            registrado is bool && (bool)registrado;
                    return identidade;
                }
                catch
                {
                    // Chave ilegível (formato mudou, armazenamento corrompido):
                    // gerar outra é melhor que ficar sem nenhuma.
                }
            }

            identidade.Gerar();
            return identidade;
        }

        private void Gerar()
        {
            var provedor = AbrirProvedor();
            _par = provedor.CreateKeyPair(256);
            Usdid = Guid.NewGuid().ToString();
            Kid = Base64Url(CryptographicBuffer.GenerateRandom(32));
            Registrado = false;
            _cabecalhoEmCache = null;
            _cabecalhoExpiraEm = 0;

            var values = ApplicationData.Current.LocalSettings.Values;
            values[ChaveUsdid] = Usdid;
            values[ChaveKid] = Kid;
            values[ChavePrivada] = CryptographicBuffer.EncodeToBase64String(
                _par.Export(CryptographicPrivateKeyBlobType.Pkcs8RawPrivateKeyInfo));
            values[ChaveRegistrado] = false;
        }

        public void MarcarRegistrado(bool registrado)
        {
            Registrado = registrado;
            try { ApplicationData.Current.LocalSettings.Values[ChaveRegistrado] = registrado; }
            catch { }
        }

        public static void Apagar()
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            values.Remove(ChaveUsdid);
            values.Remove(ChaveKid);
            values.Remove(ChavePrivada);
            values.Remove(ChaveRegistrado);
        }

        /// <summary>DER SubjectPublicKeyInfo da chave pública.</summary>
        public byte[] ChavePublicaDer()
        {
            var buffer = _par.ExportPublicKey(CryptographicPublicKeyBlobType.X509SubjectPublicKeyInfo);
            byte[] bytes;
            CryptographicBuffer.CopyToByteArray(buffer, out bytes);
            return bytes;
        }

        /// <summary>
        /// Assina uma mensagem e devolve a assinatura em DER — que é o que o
        /// servidor espera. Ver o comentário sobre a pegadinha, no topo.
        /// </summary>
        public byte[] Assinar(string mensagem)
        {
            var dados = CryptographicBuffer.ConvertStringToBinary(mensagem ?? string.Empty, BinaryStringEncoding.Utf8);
            var assinatura = CryptographicEngine.Sign(_par, dados);
            byte[] bruta;
            CryptographicBuffer.CopyToByteArray(assinatura, out bruta);
            return ConverterParaDer(bruta);
        }

        /// <summary>
        /// O cabeçalho `X-Meta-Usdid`: `<usdid>.<expiração>.<assinatura>`, onde
        /// a assinatura cobre as duas primeiras partes.
        /// </summary>
        public string Cabecalho()
        {
            lock (_trava)
            {
                var agora = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (_cabecalhoEmCache != null && _cabecalhoExpiraEm - agora > MargemDeRenovacaoSegundos)
                    return _cabecalhoEmCache;

                var expira = agora + ValidadeSegundos;
                var assinado = Usdid + "." + expira.ToString(CultureInfo.InvariantCulture);
                _cabecalhoEmCache = assinado + "." + Base64Url(Assinar(assinado));
                _cabecalhoExpiraEm = expira;
                return _cabecalhoEmCache;
            }
        }

        /// <summary>
        /// O token de registro, no formato JWS achatado que o aplicativo usa.
        /// O JSON é montado à mão de propósito: a ordem das chaves precisa ser
        /// estável entre a parte assinada e a enviada, e `JsonObject` não
        /// garante ordem.
        /// </summary>
        public string TokenDeRegistro(string appId)
        {
            var agora = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var publica = Convert.ToBase64String(ChavePublicaDer());

            var payloadJson =
                "{\"sub\":" + Json(Usdid) +
                ",\"iat\":" + agora.ToString(CultureInfo.InvariantCulture) +
                ",\"aud\":" + Json(appId) +
                ",\"exp\":" + (agora + ValidadeSegundos).ToString(CultureInfo.InvariantCulture) +
                ",\"pub\":" + Json(publica) +
                ",\"alg\":\"ES256\"}";

            var protectedJson =
                "{\"typ\":\"JWT\",\"alg\":\"ES256\",\"kid\":" + Json(Kid) +
                ",\"aid\":" + Json(appId) + ",\"ver\":\"1\"}";

            var payload = Base64Url(Encoding.UTF8.GetBytes(payloadJson));
            var protegido = Base64Url(Encoding.UTF8.GetBytes(protectedJson));
            var assinatura = Base64Url(Assinar(protegido + "." + payload));

            var token =
                "{\"payload\":" + Json(payload) +
                ",\"signatures\":[{\"protected\":" + Json(protegido) +
                ",\"signature\":" + Json(assinatura) + "}]}";

            return Base64Url(Encoding.UTF8.GetBytes(token));
        }

        // =================================================================
        // r‖s (P1363, o que o CNG devolve)  ->  DER SEQUENCE{INTEGER, INTEGER}
        //
        // Cada INTEGER em DER é complemento de dois com o menor comprimento
        // possível. Na prática, duas regras:
        //
        //   - zeros à esquerda são removidos;
        //   - se o primeiro byte restante tiver o bit alto ligado (>= 0x80),
        //     um 0x00 é acrescentado na frente, senão o valor seria lido como
        //     negativo.
        //
        // Esquecer a segunda regra produz uma assinatura que falha em cerca de
        // metade das vezes, de forma aparentemente aleatória — é o tipo de bug
        // que custa dias se não estiver escrito aqui.
        // =================================================================
        internal static byte[] ConverterParaDer(byte[] bruta)
        {
            if (bruta == null || bruta.Length == 0 || bruta.Length % 2 != 0)
                throw new InvalidOperationException("Assinatura ECDSA com tamanho inesperado.");

            var metade = bruta.Length / 2;
            var r = CodificarInteiro(bruta, 0, metade);
            var s = CodificarInteiro(bruta, metade, metade);

            var conteudo = r.Length + s.Length;
            var saida = new List<byte>(conteudo + 4) { 0x30 };
            saida.AddRange(CodificarComprimento(conteudo));
            saida.AddRange(r);
            saida.AddRange(s);
            return saida.ToArray();
        }

        private static byte[] CodificarInteiro(byte[] origem, int inicio, int tamanho)
        {
            var primeiro = inicio;
            var fim = inicio + tamanho;
            while (primeiro < fim - 1 && origem[primeiro] == 0) primeiro++;

            var corpo = new List<byte>(tamanho + 1);
            if ((origem[primeiro] & 0x80) != 0) corpo.Add(0x00);
            for (var i = primeiro; i < fim; i++) corpo.Add(origem[i]);

            var saida = new List<byte>(corpo.Count + 2) { 0x02 };
            saida.AddRange(CodificarComprimento(corpo.Count));
            saida.AddRange(corpo);
            return saida.ToArray();
        }

        private static IEnumerable<byte> CodificarComprimento(int comprimento)
        {
            // Assinaturas P-256 nunca passam de 127 bytes de conteúdo, mas a
            // forma longa está aqui para não ser uma armadilha silenciosa se
            // uma curva maior for usada um dia.
            if (comprimento < 0x80) return new byte[] { (byte)comprimento };
            if (comprimento <= 0xFF) return new byte[] { 0x81, (byte)comprimento };
            return new byte[] { 0x82, (byte)(comprimento >> 8), (byte)(comprimento & 0xFF) };
        }

        internal static string Base64Url(byte[] bytes)
        {
            return Convert.ToBase64String(bytes)
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');
        }

        private static string Base64Url(IBuffer buffer)
        {
            byte[] bytes;
            CryptographicBuffer.CopyToByteArray(buffer, out bytes);
            return Base64Url(bytes);
        }

        private static string Json(string valor)
        {
            var sb = new StringBuilder("\"");
            foreach (var c in valor ?? string.Empty)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
