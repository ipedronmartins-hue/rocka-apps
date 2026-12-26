using System;
using System.Threading;
using System.Threading.Tasks;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.4 — espacamento de requisicoes.
    ///
    /// MOTIVO: a conta de teste recebeu o aviso de "comportamento automatizado".
    /// Parte disso e inerente a um cliente de terceiros, mas parte era nossa: ate
    /// a 5.3 o aplicativo disparava cinco chamadas em ~8 segundos ao abrir, sempre
    /// na mesma ordem e sem intervalo, e um toque repetido em "Carregar mais"
    /// virava uma requisicao por toque. Isso e exatamente a assinatura de um bot.
    ///
    /// O que esta classe faz:
    ///  - garante um intervalo minimo entre requisicoes;
    ///  - soma um atraso ALEATORIO a cada uma, porque o que denuncia automacao nao
    ///    e a velocidade e sim a REGULARIDADE: um humano nunca produz intervalos
    ///    identicos;
    ///  - aplica recuo exponencial quando o servidor responde 429 ou 400, em vez
    ///    de insistir no mesmo ritmo.
    ///
    /// O que ela NAO faz: tornar o cliente indistinguivel do aplicativo oficial.
    /// Isso nao e possivel, e nenhum ajuste aqui substitui usar uma conta
    /// secundaria para desenvolvimento.
    /// </summary>
    public sealed class RequestPacer
    {
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly Random _random = new Random();
        private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;
        private int _consecutiveRejections;

        // Fase 5.4.1 — CORRECAO DE PROJETO DA 5.4.
        //
        // Na 5.4 eu apliquei 700 ms + jitter a TODA requisicao, inclusive as que o
        // usuario dispara tocando num botao. Isso foi erro meu: quando o usuario
        // toca, o intervalo desde a chamada anterior ja e o tempo de reacao humano
        // — nao ha nada a espacar, e o atraso so atrapalhava ele sem mudar nada do
        // lado do servidor.
        //
        // O que pesa na deteccao e o VOLUME e o PADRAO das requisicoes, nao o
        // intervalo entre duas quaisquer. Por isso o espacamento agora vale so
        // para rajadas automaticas, e o trabalho pesado de reducao de volume
        // ficou com o cache (ImageCache + tempo de vida por tela), que deixa o
        // aplicativo MAIS rapido e faz MENOS chamadas ao mesmo tempo.
        // Fase 5.32 — 220 ms era rapido demais.
        //
        // Esse numero saiu da 5.4.1, quando uma "rajada automatica" eram cinco
        // chamadas na abertura. Depois vieram a rolagem infinita (5.30) e o
        // priming, e o mesmo intervalo passou a permitir 4-5 requisicoes por
        // segundo, dezenas seguidas — o log de 16:34 tem 40 em dois minutos.
        //
        // 900 ms + jitter mantem o aplicativo confortavel de usar (a carga
        // acontece atras do usuario, enquanto ele le) e derruba o pico de
        // volume, que e o que pesa na deteccao. O toque do usuario continua
        // sem espera nenhuma — a regra da 5.4.1 nao muda.
        private const int MinimumIntervalMs = 900;
        private const int JitterMinMs = 120;
        private const int JitterMaxMs = 640;

        // Fase 5.89 — piso para a requisicao nascida de um toque.
        //
        // Ate aqui o toque do usuario tinha espera ZERO. A intencao era boa —
        // o aplicativo responde na hora —, mas uma unica acao dispara varias
        // chamadas: abrir o Direct busca a caixa de entrada E as notas; abrir
        // um perfil busca informacao, midias e relacionamento. Todas saiam no
        // mesmo instante, e a rajada e justamente o que se destaca na
        // deteccao.
        //
        // Um quarto de segundo entre elas nao e percebido por quem usa (o
        // limiar do "instantaneo" fica perto de 100 ms POR ACAO, nao por
        // requisicao dentro dela) e desmancha o pico.
        private const int InteractiveFloorMs = 250;
        private const int InteractiveJitterMs = 180;
        // Teto do recuo, para o aplicativo nunca ficar preso indefinidamente.
        private const int MaximumBackoffMs = 30000;

        /// <param name="interactive">
        /// true quando a chamada nasceu de um gesto do usuario. Nesse caso a
        /// espera e minima — um quarto de segundo, o suficiente para varias
        /// chamadas da mesma acao nao sairem todas no mesmo instante.
        /// </param>
        public async Task WaitTurnAsync(bool interactive, System.Threading.CancellationToken stop = default(System.Threading.CancellationToken))
        {
            await _gate.WaitAsync(stop);
            try
            {
                var espera = interactive
                    ? InteractiveFloorMs + _random.Next(0, InteractiveJitterMs)
                    : MinimumIntervalMs + _random.Next(JitterMinMs, JitterMaxMs);

                // O recuo vale sempre, inclusive no toque do usuario: 429 e o
                // servidor pedindo para diminuir o ritmo, e ignorar isso e o que
                // leva a bloqueio de verdade.
                if (_consecutiveRejections > 0)
                {
                    // 2^n segundos, limitado pelo teto, mais jitter para varias
                    // instalacoes nao voltarem todas no mesmo instante.
                    var recuo = (int)Math.Min(MaximumBackoffMs,
                        1000 * Math.Pow(2, Math.Min(_consecutiveRejections, 5)));
                    espera += recuo + _random.Next(0, 900);
                }

                var desde = DateTimeOffset.UtcNow - _lastRequest;
                var restante = espera - (int)desde.TotalMilliseconds;
                if (restante > 0) await Task.Delay(restante, stop);

                _lastRequest = DateTimeOffset.UtcNow;
            }
            finally
            {
                _gate.Release();
            }
        }

        public void NoteResponse(uint statusCode)
        {
            if (statusCode == 429 || statusCode == 400 || statusCode == 403)
                _consecutiveRejections++;
            else if (statusCode >= 200 && statusCode < 300)
                _consecutiveRejections = 0;
        }

        /// <summary>
        /// Fase 5.59 — nem todo HTTP 400 e um pedido para ir mais devagar.
        ///
        /// `accounts/login/` responde 400 no caso NORMAL de 2FA, de checkpoint
        /// e de senha recusada. Ate aqui cada um desses desfechos somava uma
        /// "recusa" no recuo exponencial, e o efeito aparecia justamente em
        /// quem mais precisa de varias etapas para entrar: depois de duas
        /// respostas dessas, TODA requisicao seguinte — inclusive digitar o
        /// codigo do 2FA e concluir o checkpoint — comecava com 4, 8, 16
        /// segundos de espera, e a tela ficava parada como se o aplicativo
        /// tivesse travado.
        ///
        /// Quem chama e o codigo de login, depois de LER o corpo e concluir
        /// que aquele 400 era uma resposta de negocio, nao um limite.
        /// </summary>
        public void ForgetLastRejection()
        {
            if (_consecutiveRejections > 0) _consecutiveRejections--;
        }

        public string DescribeState()
        {
            return _consecutiveRejections == 0
                ? "ritmo normal"
                : "recuo ativo (" + _consecutiveRejections + " recusa(s) seguidas)";
        }
    }
}
