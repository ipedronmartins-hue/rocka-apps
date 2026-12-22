namespace Zap
{
    // Texto do QR de emparelhamento -> grelha de modulos (true = preto), com o gerador proprio.
    // Nivel de correcao M: com o L, o ZXing nao conseguiu ler certos codigos (medido), o M le sempre.
    internal static class QrMatrix
    {
        public static bool[,] Build(string text)
        {
            return QrEncoder.Encode(text, QrEncoder.Ecc.Medium);
        }
    }
}
