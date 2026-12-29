using System;

namespace Trinco
{
    /// <summary>What a finger over a notice means, and which notices were put away. Nothing of Windows in it (tests/Trinco.Tests).</summary>
    internal static class Deslize
    {
        /// <summary>'x' the notice moves, 'y' the lock moves, ' ' too soon to tell. In doubt the lock wins: opening the phone always works.</summary>
        internal static char Eixo(double x, double y) { x = Math.Abs(x); y = Math.Abs(y); return Math.Max(x, y) < 6 ? ' ' : x > y * 1.2 ? 'x' : 'y'; }

        /// <summary>1 opens the app (to the right), -1 puts the notice away (to the left), 0 it goes back. A third of the way, or a quick throw the same way.</summary>
        internal static int Fim(double x, double speed, double width) { return Math.Abs(x) >= width / 3 || Math.Abs(x) >= 30 && Math.Abs(speed) >= .5 && Math.Sign(speed) == Math.Sign(x) ? Math.Sign(x) : 0; }

        /// <summary>What is kept of a notice put away: how many it was and a number made from its line, never the line.</summary>
        internal static string Marca(int count, string line)
        {
            ulong h = 14695981039346656037; foreach (char c in line ?? string.Empty) h = (h ^ c) * 1099511628211;
            return count + "|" + h.ToString("x");
        }

        /// <summary>
        /// Whether it stays away: the same number and the same line as when it was put away. Anything else shows again,
        /// even when it is only that some were read elsewhere: a repeated notice is better than a lost one.
        /// </summary>
        internal static bool Fora(string kept, int count, string line) { return count > 0 && kept == Marca(count, line); }
    }
}
