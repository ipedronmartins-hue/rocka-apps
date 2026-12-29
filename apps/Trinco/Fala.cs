using System;
using System.Linq;
using Casa;

namespace Trinco
{
    public enum Pedido { Abrir, Horas, Tempo, Dia, Lanterna, Nota, Tocar, Seguinte, Anterior }

    /// <summary>What the Aura answers with the phone still locked, with nothing of Windows in it (tests/Trinco.Tests). Whatever is not clearly one of these asks for the unlock: a wrong guess here would show what is private.</summary>
    public static class Fala
    {
        private static readonly string[] Aponta = { "toma nota", "toma nota de", "nota", "aponta", "anota", "lembra-me", "lembra me", "take a note", "note", "remind me" };
        // of another day the lock knows nothing: the forecast it has is today's
        private static readonly string[] Outro = { "amanha", "segunda", "terca", "quarta", "quinta", "sexta", "sabado", "domingo", "semana", "tomorrow", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday", "week", "ontem", "yesterday" };

        public static Pedido Entender(string said, out string text)
        {
            text = string.Empty; string raw = (said ?? string.Empty).Trim().TrimEnd('.', '?', '!').Trim(), s = Nucleo.Simples(raw); if (s.Length == 0) return Pedido.Abrir;
            foreach (string a in Aponta.OrderByDescending(x => x.Length))
                if (s.StartsWith(a + " ", StringComparison.Ordinal) && s.Length == raw.Length)
                {
                    text = raw.Substring(a.Length).Trim(' ', ':', ','); if (text.Length > 0) return Pedido.Nota;
                }
            string[] w = s.Split(new[] { ' ', ',', '?', '.', ';', '-' }, StringSplitOptions.RemoveEmptyEntries); Func<string[], bool> has = l => l.Any(x => w.Contains(x));
            if (w.Length > 9) return Pedido.Abrir;
            if (has(new[] { "lanterna", "torch", "flashlight" })) return Pedido.Lanterna;
            if (w.Length <= 3 && has(new[] { "pausa", "para", "pause", "toca", "play", "continua" })) return Pedido.Tocar;
            if (w.Length <= 3 && has(new[] { "seguinte", "proxima", "next", "passa" })) return Pedido.Seguinte;
            if (w.Length <= 3 && has(new[] { "anterior", "previous" })) return Pedido.Anterior;
            if (s.Contains("que horas") && w.Length <= 4 || s == "horas" || s.StartsWith("what time is it", StringComparison.Ordinal)) return Pedido.Horas;
            if (has(new[] { "agenda", "compromisso", "compromissos", "reuniao", "appointment", "calendar" }) || s.Contains("meu dia") || s.Contains("my day")) return Pedido.Dia;
            if (!has(Outro) && !has(new[] { "quanto", "em", "no", "na", "in" }) && has(new[] { "tempo", "chuva", "chove", "chover", "frio", "calor", "graus", "weather", "rain", "raining", "cold", "hot" })) return Pedido.Tempo;
            return Pedido.Abrir;
        }

        /// <summary>How long ago, short: "agora", "5 min", "3 h", "2 d". Nothing when the clock was set back.</summary>
        public static string Ha(TimeSpan t, bool pt)
        {
            if (t.TotalMinutes < -1) return string.Empty;
            return t.TotalMinutes < 1 ? (pt ? "agora" : "now") : t.TotalHours < 1 ? (int)t.TotalMinutes + " min" : t.TotalDays < 1 ? (int)t.TotalHours + " h" : (int)t.TotalDays + " d";
        }

        /// <summary>One line for an app with things unread: only how many, or what it says when the person chose to show it (the apps' "private" lines have names in them, so they are not used here).</summary>
        public static string Linha(int count, System.Collections.Generic.IList<string> lines, bool open, bool pt)
        {
            string first = !open ? null : lines.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
            if (first != null) return first.Replace('\n', ' ').Trim();
            return count == 1 ? (pt ? "1 por ler" : "1 unread") : count + (pt ? " por ler" : " unread");
        }
    }
}
