using System;
using System.Text;

namespace Zap
{
    // Gerador de codigos QR (modo de bytes, versoes 1 a 40), sem dependencias.
    //
    // Segue o algoritmo da norma ISO/IEC 18004, na mesma estrutura do conhecido gerador de Nayuki (licenca MIT).
    // Foi escrito aqui porque o otimizador de instalacao do Windows Phone 8.1 recusa a biblioteca ZXing.
    // A correcao verifica-se no PC (tests/Zap.Host.Tests): as tabelas sao comparadas com as do ZXing e cada codigo
    // gerado tem de ser lido de volta, igual, por um descodificador independente.
    internal static class QrEncoder
    {
        // Nivel de correcao de erros: o indice nas tabelas, e os 2 bits que vao no formato.
        public enum Ecc { Low = 0, Medium = 1, Quartile = 2, High = 3 }

        private static readonly int[] FormatBits = { 1, 0, 3, 2 };

        // indice 0 e preenchimento; depois versoes 1..40
        private static readonly int[][] EccCodewordsPerBlock =
        {
            new[] { -1, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
            new[] { -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 },
            new[] { -1, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
            new[] { -1, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 }
        };

        private static readonly int[][] NumErrorCorrectionBlocks =
        {
            new[] { -1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25 },
            new[] { -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 },
            new[] { -1, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68 },
            new[] { -1, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81 }
        };

        // ---- API ----

        /// <summary>Devolve a grelha de modulos [x, y]; true = preto. Sem margem (a margem desenha-se a quem mostra).</summary>
        public static bool[,] Encode(string text, Ecc level)
        {
            byte[] data = Encoding.UTF8.GetBytes(text ?? string.Empty);
            return Encode(data, level);
        }

        public static bool[,] Encode(byte[] data, Ecc level)
        {
            int version = ChooseVersion(data.Length, level);
            byte[] codewords = BuildCodewords(data, version, level);
            byte[] all = AddEccAndInterleave(codewords, version, level);
            return BuildMatrix(all, version, level);
        }

        /// <summary>O numero de modulos de lado para uma versao.</summary>
        public static int SizeOf(int version)
        {
            return version * 4 + 17;
        }

        public static int ChooseVersion(int byteCount, Ecc level)
        {
            for (int version = 1; version <= 40; version++)
            {
                int capacityBits = NumDataCodewords(version, level) * 8;
                int usedBits = 4 + (version < 10 ? 8 : 16) + 8 * byteCount;
                if (usedBits <= capacityBits) return version;
            }
            throw new ArgumentException("O texto e demasiado grande para um codigo QR.");
        }

        // ---- tabelas (expostas para os testes compararem com um descodificador independente) ----

        public static int EccPerBlock(int version, Ecc level)
        {
            return EccCodewordsPerBlock[(int)level][version];
        }

        public static int BlockCount(int version, Ecc level)
        {
            return NumErrorCorrectionBlocks[(int)level][version];
        }

        // ---- dados ----

        private static int NumRawDataModules(int version)
        {
            int result = (16 * version + 128) * version + 64;
            if (version >= 2)
            {
                int numAlign = version / 7 + 2;
                result -= (25 * numAlign - 10) * numAlign - 55;
                if (version >= 7) result -= 36;
            }
            return result;
        }

        private static int NumDataCodewords(int version, Ecc level)
        {
            return NumRawDataModules(version) / 8 - EccCodewordsPerBlock[(int)level][version] * NumErrorCorrectionBlocks[(int)level][version];
        }

        private static byte[] BuildCodewords(byte[] data, int version, Ecc level)
        {
            // fluxo de bits: modo (0100 = bytes), contagem, dados, terminador, enchimento
            System.Collections.Generic.List<bool> bits = new System.Collections.Generic.List<bool>();
            AppendBits(bits, 4, 4);
            AppendBits(bits, data.Length, version < 10 ? 8 : 16);
            foreach (byte b in data) AppendBits(bits, b, 8);

            int capacityBits = NumDataCodewords(version, level) * 8;
            AppendBits(bits, 0, Math.Min(4, capacityBits - bits.Count));
            AppendBits(bits, 0, (8 - bits.Count % 8) % 8);

            for (int pad = 0xEC; bits.Count < capacityBits; pad ^= 0xEC ^ 0x11)
            {
                AppendBits(bits, pad, 8);
            }

            byte[] result = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++)
            {
                if (bits[i]) result[i >> 3] |= (byte)(1 << (7 - (i & 7)));
            }
            return result;
        }

        private static void AppendBits(System.Collections.Generic.List<bool> bits, int value, int count)
        {
            for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        private static byte[] AddEccAndInterleave(byte[] data, int version, Ecc level)
        {
            int numBlocks = NumErrorCorrectionBlocks[(int)level][version];
            int blockEccLen = EccCodewordsPerBlock[(int)level][version];
            int rawCodewords = NumRawDataModules(version) / 8;
            int numShortBlocks = numBlocks - rawCodewords % numBlocks;
            int shortBlockLen = rawCodewords / numBlocks;

            byte[][] blocks = new byte[numBlocks][];
            byte[] divisor = ReedSolomonDivisor(blockEccLen);
            for (int i = 0, k = 0; i < numBlocks; i++)
            {
                int datLen = shortBlockLen - blockEccLen + (i < numShortBlocks ? 0 : 1);
                byte[] dat = new byte[datLen];
                Array.Copy(data, k, dat, 0, datLen);
                k += datLen;

                byte[] block = new byte[shortBlockLen + 1];
                Array.Copy(dat, 0, block, 0, datLen);
                byte[] ecc = ReedSolomonRemainder(dat, divisor);
                Array.Copy(ecc, 0, block, block.Length - blockEccLen, ecc.Length);
                blocks[i] = block;
            }

            byte[] result = new byte[rawCodewords];
            for (int i = 0, k = 0; i < blocks[0].Length; i++)
            {
                for (int j = 0; j < blocks.Length; j++)
                {
                    // os blocos curtos nao tem o ultimo byte de dados
                    if (i != shortBlockLen - blockEccLen || j >= numShortBlocks)
                    {
                        result[k] = blocks[j][i];
                        k++;
                    }
                }
            }
            return result;
        }

        // ---- Reed-Solomon sobre GF(2^8), polinomio 0x11D ----

        private static byte[] ReedSolomonDivisor(int degree)
        {
            byte[] result = new byte[degree];
            result[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    result[j] = (byte)Multiply(result[j], root);
                    if (j + 1 < degree) result[j] ^= result[j + 1];
                }
                root = Multiply(root, 0x02);
            }
            return result;
        }

        private static byte[] ReedSolomonRemainder(byte[] data, byte[] divisor)
        {
            byte[] result = new byte[divisor.Length];
            foreach (byte b in data)
            {
                int factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (int i = 0; i < result.Length; i++) result[i] ^= (byte)Multiply(divisor[i], factor);
            }
            return result;
        }

        private static int Multiply(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z;
        }

        // ---- matriz ----

        private static bool[,] BuildMatrix(byte[] codewords, int version, Ecc level)
        {
            int size = SizeOf(version);
            bool[,] modules = new bool[size, size];
            bool[,] isFunction = new bool[size, size];

            DrawFunctionPatterns(modules, isFunction, version, level);
            DrawCodewords(modules, isFunction, codewords, size);

            int bestMask = 0;
            int bestPenalty = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(modules, isFunction, mask);
                DrawFormatBits(modules, isFunction, level, mask);
                int penalty = Penalty(modules);
                if (penalty < bestPenalty)
                {
                    bestMask = mask;
                    bestPenalty = penalty;
                }
                ApplyMask(modules, isFunction, mask); // desfaz
            }

            ApplyMask(modules, isFunction, bestMask);
            DrawFormatBits(modules, isFunction, level, bestMask);
            return modules;
        }

        private static void Set(bool[,] modules, bool[,] isFunction, int x, int y, bool dark)
        {
            modules[x, y] = dark;
            isFunction[x, y] = true;
        }

        private static void DrawFunctionPatterns(bool[,] modules, bool[,] isFunction, int version, Ecc level)
        {
            int size = SizeOf(version);

            for (int i = 0; i < size; i++)
            {
                Set(modules, isFunction, 6, i, i % 2 == 0);
                Set(modules, isFunction, i, 6, i % 2 == 0);
            }

            DrawFinder(modules, isFunction, 3, 3, size);
            DrawFinder(modules, isFunction, size - 4, 3, size);
            DrawFinder(modules, isFunction, 3, size - 4, size);

            int[] align = AlignmentPositions(version, size);
            int numAlign = align.Length;
            for (int i = 0; i < numAlign; i++)
            {
                for (int j = 0; j < numAlign; j++)
                {
                    // nao desenhar sobre os tres localizadores
                    if ((i == 0 && j == 0) || (i == 0 && j == numAlign - 1) || (i == numAlign - 1 && j == 0)) continue;
                    DrawAlignment(modules, isFunction, align[i], align[j]);
                }
            }

            DrawFormatBits(modules, isFunction, level, 0); // reserva a area; reescrita depois da mascara
            DrawVersion(modules, isFunction, version, size);
        }

        private static void DrawFinder(bool[,] modules, bool[,] isFunction, int cx, int cy, int size)
        {
            for (int dy = -4; dy <= 4; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    int xx = cx + dx, yy = cy + dy;
                    if (xx >= 0 && xx < size && yy >= 0 && yy < size) Set(modules, isFunction, xx, yy, dist != 2 && dist != 4);
                }
            }
        }

        private static void DrawAlignment(bool[,] modules, bool[,] isFunction, int cx, int cy)
        {
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    Set(modules, isFunction, cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
            }
        }

        private static int[] AlignmentPositions(int version, int size)
        {
            if (version == 1) return new int[0];
            int numAlign = version / 7 + 2;
            int step = version == 32 ? 26 : (version * 4 + numAlign * 2 + 1) / (numAlign * 2 - 2) * 2;
            int[] result = new int[numAlign];
            result[0] = 6;
            for (int i = numAlign - 1, pos = size - 7; i >= 1; i--, pos -= step) result[i] = pos;
            return result;
        }

        private static void DrawFormatBits(bool[,] modules, bool[,] isFunction, Ecc level, int mask)
        {
            int size = modules.GetLength(0);
            int data = FormatBits[(int)level] << 3 | mask;
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = (data << 10 | rem) ^ 0x5412;

            for (int i = 0; i <= 5; i++) Set(modules, isFunction, 8, i, Bit(bits, i));
            Set(modules, isFunction, 8, 7, Bit(bits, 6));
            Set(modules, isFunction, 8, 8, Bit(bits, 7));
            Set(modules, isFunction, 7, 8, Bit(bits, 8));
            for (int i = 9; i < 15; i++) Set(modules, isFunction, 14 - i, 8, Bit(bits, i));

            for (int i = 0; i < 8; i++) Set(modules, isFunction, size - 1 - i, 8, Bit(bits, i));
            for (int i = 8; i < 15; i++) Set(modules, isFunction, 8, size - 15 + i, Bit(bits, i));
            Set(modules, isFunction, 8, size - 8, true); // modulo escuro fixo
        }

        private static void DrawVersion(bool[,] modules, bool[,] isFunction, int version, int size)
        {
            if (version < 7) return;
            int rem = version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = version << 12 | rem;

            for (int i = 0; i < 18; i++)
            {
                bool bit = Bit(bits, i);
                int a = size - 11 + i % 3;
                int b = i / 3;
                Set(modules, isFunction, a, b, bit);
                Set(modules, isFunction, b, a, bit);
            }
        }

        private static void DrawCodewords(bool[,] modules, bool[,] isFunction, byte[] data, int size)
        {
            int i = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - vert : vert;
                        if (!isFunction[x, y] && i < data.Length * 8)
                        {
                            modules[x, y] = Bit(data[i >> 3], 7 - (i & 7));
                            i++;
                        }
                    }
                }
            }
        }

        private static void ApplyMask(bool[,] modules, bool[,] isFunction, int mask)
        {
            int size = modules.GetLength(0);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = x * y % 2 + x * y % 3 == 0; break;
                        case 6: invert = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (invert && !isFunction[x, y]) modules[x, y] = !modules[x, y];
                }
            }
        }

        // pontuacao de penalizacao da norma, so serve para escolher a melhor mascara (qualquer mascara e valida)
        private static int Penalty(bool[,] m)
        {
            int size = m.GetLength(0);
            int result = 0;

            for (int pass = 0; pass < 2; pass++)
            {
                bool horizontal = pass == 0;
                for (int a = 0; a < size; a++)
                {
                    int run = 1;
                    for (int b = 1; b < size; b++)
                    {
                        bool prev = horizontal ? m[b - 1, a] : m[a, b - 1];
                        bool cur = horizontal ? m[b, a] : m[a, b];
                        if (cur == prev)
                        {
                            run++;
                            if (run == 5) result += 3;
                            else if (run > 5) result++;
                        }
                        else
                        {
                            run = 1;
                        }
                    }

                    // padroes 1:1:3:1:1 com 4 modulos claros de um dos lados
                    for (int b = 0; b + 11 <= size; b++)
                    {
                        if (Matches(m, horizontal, a, b, true) || Matches(m, horizontal, a, b, false)) result += 40;
                    }
                }
            }

            for (int y = 0; y < size - 1; y++)
            {
                for (int x = 0; x < size - 1; x++)
                {
                    bool c = m[x, y];
                    if (c == m[x + 1, y] && c == m[x, y + 1] && c == m[x + 1, y + 1]) result += 3;
                }
            }

            int dark = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (m[x, y]) dark++;
            int total = size * size;
            int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            if (k > 0) result += k * 10;
            return result;
        }

        private static bool Matches(bool[,] m, bool horizontal, int a, int start, bool darkFirst)
        {
            // 11 modulos: 0000 1011101 (ou ao contrario)
            bool[] pattern = darkFirst
                ? new[] { true, false, true, true, true, false, true, false, false, false, false }
                : new[] { false, false, false, false, true, false, true, true, true, false, true };
            for (int i = 0; i < 11; i++)
            {
                bool value = horizontal ? m[start + i, a] : m[a, start + i];
                if (value != pattern[i]) return false;
            }
            return true;
        }

        private static bool Bit(int value, int index)
        {
            return ((value >> index) & 1) != 0;
        }
    }
}
