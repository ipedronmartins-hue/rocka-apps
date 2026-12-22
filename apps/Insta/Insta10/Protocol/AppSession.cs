using System;
using System.Globalization;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.32 — a sessao de APLICATIVO, separada da sessao de conta.
    ///
    /// MOTIVO: a conta recebeu a restricao "Voce nao pode criar varias sessoes".
    /// Nao era multi-dispositivo. Era esta linha, dentro de `CreateRequest`, que
    /// roda em TODA requisicao:
    ///
    ///     request.Headers.TryAppendWithoutValidation(
    ///         "X-Pigeon-Session-Id", "UFS-" + Guid.NewGuid() + "-1");
    ///
    /// Um GUID novo por requisicao. Esse cabecalho e o identificador de sessao
    /// de aplicativo na telemetria do Instagram, e no aplicativo oficial ele so
    /// muda quando o usuario FECHA e REABRE o aplicativo, ou troca de conta.
    /// E um valor estavel, que dura uma sessao inteira de uso.
    ///
    /// A abertura registrada as 16:34 fez mais de 40 requisicoes em dois
    /// minutos — ou seja, declarou mais de 40 sessoes, todas do mesmo aparelho,
    /// para a mesma conta. Nao e preciso classificador nenhum para marcar isso:
    /// e o texto literal da restricao.
    ///
    /// Esta classe centraliza os dois identificadores de sessao e da a cada um
    /// o ciclo de vida que ele deveria ter desde sempre:
    ///
    ///   - nascem juntos na abertura fria (campos estaticos = um por processo);
    ///   - sobrevivem a `RecreateClient()`, que antes gerava um `session_id`
    ///     novo a cada restauracao;
    ///   - rodam de novo quando o aplicativo volta de um tempo longo em segundo
    ///     plano — que e o equivalente a "fechou e reabriu";
    ///   - rodam de novo na troca de conta e no logout.
    ///
    /// O que esta classe NAO faz: tornar o cliente indistinguivel do aplicativo
    /// oficial. Ela corrige um identificador que estava sendo emitido errado —
    /// nao e disfarce, e a mesma logica do `X-IG-Connection-Type` na 5.5:
    /// informacao errada saindo do cliente e defeito, independente de quem
    /// esteja lendo do outro lado.
    /// </summary>
    public static class AppSession
    {
        private static readonly object Trava = new object();

        private static string _pigeonSessionId;
        private static string _sessionId;

        // Tempo em segundo plano a partir do qual a volta conta como uma
        // abertura nova. 30 minutos e o mesmo criterio que o proprio
        // aplicativo usa para considerar uma sessao encerrada por
        // inatividade — abaixo disso o usuario so trocou de aplicativo.
        private static readonly TimeSpan LimiteSegundoPlano = TimeSpan.FromMinutes(30);

        /// <summary>
        /// Vai no cabecalho `X-Pigeon-Session-Id`, ja no formato UFS-...-1.
        /// </summary>
        public static string PigeonSessionId
        {
            get { lock (Trava) { Garantir(); return _pigeonSessionId; } }
        }

        /// <summary>
        /// Vai no campo `session_id` do corpo (Feed, Reels, Stories).
        /// </summary>
        public static string SessionId
        {
            get { lock (Trava) { Garantir(); return _sessionId; } }
        }

        /// <summary>
        /// Chamada quando o aplicativo volta do segundo plano. Se ficou fora
        /// tempo demais, a sessao anterior acabou e comeca uma nova — que e o
        /// que o aplicativo oficial faz.
        /// </summary>
        /// <returns>true se os identificadores foram trocados.</returns>
        public static bool NotarRetorno(TimeSpan tempoFora)
        {
            lock (Trava)
            {
                if (_pigeonSessionId != null && tempoFora < LimiteSegundoPlano) return false;
                Rodar();
                return true;
            }
        }

        /// <summary>
        /// Troca de conta ou logout: a sessao de aplicativo anterior nao vale
        /// mais. Este e o outro momento em que o aplicativo oficial troca o
        /// Pigeon.
        /// </summary>
        public static void Rotacionar()
        {
            lock (Trava) { Rodar(); }
        }

        // =================================================================
        // Fase 5.61 — os cabeçalhos de banda, medidos de verdade.
        //
        // O cliente Android manda `X-IG-Bandwidth-Speed-KBPS`,
        // `-TotalBytes-B` e `-TotalTime-MS` em toda requisição, e este
        // projeto nunca mandou nenhum dos três. A referência preenche os
        // três com números aleatórios.
        //
        // Aqui não: números aleatórios são o mesmo defeito que a 5.5 corrigiu
        // no `X-IG-Connection-Type` e a 5.32 no `battery_level` — informação
        // falsa saindo do cliente. E não é preciso inventar: o cliente já
        // sabe quantos bytes leu e em quanto tempo. Basta somar.
        //
        // Antes da primeira medição valem `-1.000`, `0` e `0`, que é o que um
        // aplicativo recém-aberto de fato tem para declarar.
        // =================================================================
        private static long _bytesTransferidos;
        private static double _milissegundosDeTransferencia;

        public static void NotarTransferencia(long bytes, double milissegundos)
        {
            if (bytes <= 0 || milissegundos <= 0) return;
            lock (Trava)
            {
                _bytesTransferidos += bytes;
                _milissegundosDeTransferencia += milissegundos;
            }
        }

        /// <summary>Bytes acumulados nesta sessão de aplicativo.</summary>
        public static string BandwidthTotalBytes
        {
            get { lock (Trava) { return _bytesTransferidos.ToString(CultureInfo.InvariantCulture); } }
        }

        /// <summary>Tempo de transferência acumulado, em milissegundos.</summary>
        public static string BandwidthTotalTimeMs
        {
            get
            {
                lock (Trava)
                {
                    return ((long)_milissegundosDeTransferencia).ToString(CultureInfo.InvariantCulture);
                }
            }
        }

        /// <summary>
        /// Velocidade média observada, em kbps, com três casas — o formato que
        /// o cliente oficial usa. `-1.000` significa "ainda não medi".
        /// </summary>
        public static string BandwidthSpeedKbps
        {
            get
            {
                lock (Trava)
                {
                    if (_bytesTransferidos <= 0 || _milissegundosDeTransferencia <= 0) return "-1.000";
                    // bytes/ms * 8 = kilobits por segundo. (bytes por
                    // milissegundo já é "kilo por segundo"; falta só passar de
                    // bytes para bits.)
                    var kbps = _bytesTransferidos * 8.0 / _milissegundosDeTransferencia;
                    return kbps.ToString("0.000", CultureInfo.InvariantCulture);
                }
            }
        }

        // =================================================================
        // Fase 5.61 — `X-IG-SALT-IDS`.
        //
        // Identificador opaco que o cliente oficial manda em toda requisição.
        // A referência sorteia um novo A CADA requisição; aqui ele nasce com a
        // sessão de aplicativo e dura o que ela durar, pelo mesmo motivo que o
        // Pigeon (ver o comentário no topo desta classe).
        // =================================================================
        private static string _saltIds;

        public static string SaltIds
        {
            get { lock (Trava) { Garantir(); return _saltIds; } }
        }

        public static string Descrever()
        {
            lock (Trava)
            {
                Garantir();
                var curto = _pigeonSessionId.Length <= 20
                    ? _pigeonSessionId
                    : _pigeonSessionId.Substring(0, 20) + "…";
                return "sessão de app: " + curto;
            }
        }

        private static void Garantir()
        {
            if (_pigeonSessionId == null) Rodar();
        }

        private static void Rodar()
        {
            _pigeonSessionId = "UFS-" + Guid.NewGuid() + "-1";
            _sessionId = Guid.NewGuid().ToString();
            // Fase 5.61 — o salt acompanha a sessao de aplicativo.
            _saltIds = Sorteador.Next(1061162222, 1061262222).ToString(CultureInfo.InvariantCulture);
            // A medicao de banda e da sessao: uma sessao nova comeca sem
            // historico, exatamente como um aplicativo recem-aberto.
            _bytesTransferidos = 0;
            _milissegundosDeTransferencia = 0;
        }

        private static readonly Random Sorteador = new Random();
    }
}
