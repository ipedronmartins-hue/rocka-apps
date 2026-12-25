using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ferramentas
{
    /// <summary>One unit: so many of the base one of its kind, and for temperatures where its zero is.</summary>
    internal sealed class Unidade { public string Pt, En, Sinal; public double Vezes = 1, Mais; }
    internal sealed class Grandeza { public string Pt, En; public Unidade[] Todas; }

    /// <summary>The sums of the app, with nothing of the screen or of the phone.</summary>
    internal static class Contas
    {
        private static Unidade U(string sign, string pt, string en, double times, double plus = 0) { return new Unidade { Sinal = sign, Pt = pt, En = en, Vezes = times, Mais = plus }; }

        public static readonly Grandeza[] Grandezas =
        {
            new Grandeza { Pt = "comprimento", En = "length", Todas = new[] { U("cm", "centímetros", "centimetres", .01), U("mm", "milímetros", "millimetres", .001), U("m", "metros", "metres", 1), U("km", "quilómetros", "kilometres", 1000), U("in", "polegadas", "inches", .0254), U("ft", "pés", "feet", .3048), U("yd", "jardas", "yards", .9144), U("mi", "milhas", "miles", 1609.344), U("nmi", "milhas náuticas", "nautical miles", 1852) } },
            new Grandeza { Pt = "peso", En = "weight", Todas = new[] { U("kg", "quilos", "kilograms", 1), U("g", "gramas", "grams", .001), U("mg", "miligramas", "milligrams", 1e-6), U("t", "toneladas", "tonnes", 1000), U("lb", "libras", "pounds", .45359237), U("oz", "onças", "ounces", .028349523125), U("st", "stones", "stones", 6.35029318) } },
            new Grandeza { Pt = "temperatura", En = "temperature", Todas = new[] { U("°C", "Celsius", "Celsius", 1), U("°F", "Fahrenheit", "Fahrenheit", 5 / 9.0, -160 / 9.0), U("K", "Kelvin", "Kelvin", 1, -273.15) } },
            new Grandeza { Pt = "área", En = "area", Todas = new[] { U("m²", "metros quadrados", "square metres", 1), U("ha", "hectares", "hectares", 10000), U("km²", "quilómetros quadrados", "square kilometres", 1e6), U("cm²", "centímetros quadrados", "square centimetres", 1e-4), U("ft²", "pés quadrados", "square feet", .09290304), U("ac", "acres", "acres", 4046.8564224) } },
            new Grandeza { Pt = "volume", En = "volume", Todas = new[] { U("l", "litros", "litres", 1), U("ml", "mililitros", "millilitres", .001), U("cl", "centilitros", "centilitres", .01), U("m³", "metros cúbicos", "cubic metres", 1000), U("gal", "galões (EUA)", "gallons (US)", 3.785411784), U("gal UK", "galões (RU)", "gallons (UK)", 4.54609), U("cup", "chávenas (EUA)", "cups (US)", .2365882365), U("fl oz", "onças líquidas (EUA)", "fluid ounces (US)", .0295735295625) } },
            new Grandeza { Pt = "velocidade", En = "speed", Todas = new[] { U("km/h", "quilómetros por hora", "kilometres per hour", 1 / 3.6), U("m/s", "metros por segundo", "metres per second", 1), U("mph", "milhas por hora", "miles per hour", .44704), U("kn", "nós", "knots", 1852 / 3600.0) } },
            new Grandeza { Pt = "energia", En = "energy", Todas = new[] { U("kcal", "quilocalorias", "kilocalories", 4184), U("kJ", "quilojoules", "kilojoules", 1000), U("Wh", "watt-hora", "watt-hours", 3600), U("kWh", "quilowatt-hora", "kilowatt-hours", 3.6e6) } },
            new Grandeza { Pt = "dados", En = "data", Todas = new[] { U("MB", "megabytes", "megabytes", 1e6), U("GB", "gigabytes", "gigabytes", 1e9), U("TB", "terabytes", "terabytes", 1e12), U("KB", "quilobytes", "kilobytes", 1000), U("MiB", "mebibytes", "mebibytes", 1048576), U("GiB", "gibibytes", "gibibytes", 1073741824), U("Mb", "megabits", "megabits", 125000) } },
        };

        public static double Converter(double v, Unidade from, Unidade to) { return ReferenceEquals(from, to) ? v : (v * from.Vezes + from.Mais - to.Mais) / to.Vezes; }

        /// <summary>A number as people write it: with a comma or a point, with or without spaces and thousands.</summary>
        public static bool Ler(string s, CultureInfo c0, out double v)
        {
            v = 0; s = new string((s ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '\'').ToArray()).Replace('−', '-'); int comma = s.LastIndexOf(','), dot = s.LastIndexOf('.');
            char dec = comma >= 0 && dot >= 0 ? comma > dot ? ',' : '.' : comma >= 0 ? s.IndexOf(',') == comma ? ',' : '\0' : dot >= 0 && s.IndexOf('.') == dot ? '.' : '\0';   // the same sign twice parts thousands
            // one alone, as this phone writes its thousands and with three digits after it: 1,500 in English
            if (dec != '\0' && (comma < 0 || dot < 0) && c0 != null && c0.NumberFormat.NumberGroupSeparator == dec.ToString() && Regex.IsMatch(s, "^-?[1-9]\\d{0,2}[.,]\\d{3}$")) dec = '\0';
            StringBuilder b = new StringBuilder(); foreach (char c in s) if (c == dec) b.Append('.'); else if (c != ',' && c != '.') b.Append(c);
            return double.TryParse(b.ToString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v) && !double.IsInfinity(v);
        }

        /// <summary>Six digits that matter, and no tail of zeros.</summary>
        public static string Mostrar(double v, CultureInfo c, bool money = false)
        {
            if (v == 0) return "0"; double a = Math.Abs(v); if (a >= 1e15 || a < 1e-6) return v.ToString("0.#####E+0", c);
            if (money) return v.ToString(a < 1 ? "0.0000" : "#,0.00", c);
            int places = Math.Max(0, Math.Min(12, 5 - (int)Math.Floor(Math.Log10(a)))); return v.ToString("#,0." + new string('#', places), c);
        }

        public static string Tamanho(double bytes, CultureInfo c) { string[] n = { "B", "KB", "MB", "GB", "TB" }; int i = 0; while (bytes >= 1000 && i < 4) { bytes /= 1024; i++; } return bytes.ToString(i < 2 || bytes >= 100 ? "0" : "0.0", c) + " " + n[i]; }

        // ---- money ----

        /// <summary>The European Central Bank's daily list: how many of each coin one euro is worth. Null when it is not that.</summary>
        public static Dictionary<string, double> Cambios(string xml, out DateTime day)
        {
            day = default(DateTime); Dictionary<string, double> d = new Dictionary<string, double> { { "EUR", 1 } }; if (xml == null || xml.Length > 200000) return null;
            Match t = Regex.Match(xml, "time=['\"](\\d{4}-\\d{2}-\\d{2})['\"]"); if (!t.Success || !DateTime.TryParseExact(t.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return null;
            foreach (Match m in Regex.Matches(xml, "currency=['\"]([A-Z]{3})['\"]\\s+rate=['\"]([0-9.]+)['\"]")) { double r; if (double.TryParse(m.Groups[2].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out r) && r > 0) d[m.Groups[1].Value] = r; }
            return d.Count > 1 ? d : null;
        }

        // ---- numbers to block ----

        /// <summary>The number with only its digits and a + in front when it is of a country; null when it is no number. "home" is the country's code, such as 351.</summary>
        public static string Numero(string s, string home)
        {
            s = (s ?? string.Empty).Trim(); if (s.Any(c => char.IsLetter(c))) return null;
            bool plus = s.StartsWith("+", StringComparison.Ordinal); string d = new string(s.Where(c => c >= '0' && c <= '9').ToArray());
            if (!plus && d.StartsWith("00", StringComparison.Ordinal)) { plus = true; d = d.Substring(2); }
            if (d.Length < 3 || d.Length > 15) return null;
            return plus && home != null && d.StartsWith(home, StringComparison.Ordinal) && d.Length - home.Length >= 6 ? d.Substring(home.Length) : plus ? "+" + d : d;   // a number from here is always kept in its short form
        }

        /// <summary>The ways the same number can arrive from the network.</summary>
        public static string[] Formas(string number, string home)
        {
            if (number.StartsWith("+", StringComparison.Ordinal)) return new[] { number, "00" + number.Substring(1) };
            return number.Length < 7 || string.IsNullOrEmpty(home) ? new[] { number } : new[] { number, "+" + home + number, "00" + home + number };
        }

        // ---- the level ----

        /// <summary>How far from flat (0 to 180°) the phone lies, and the way the bubble goes, -1 to 1.</summary>
        public static double Inclinacao(double x, double y, double z, out double bx, out double by)
        {
            double n = Math.Sqrt(x * x + y * y + z * z); bx = by = 0; if (n < 1e-6) return 0;
            bx = Math.Max(-1, Math.Min(1, -x / n * 4)); by = Math.Max(-1, Math.Min(1, y / n * 4)); double r = Math.Sqrt(bx * bx + by * by); if (r > 1) { bx /= r; by /= r; }
            return Math.Acos(Math.Max(-1, Math.Min(1, -z / n))) * 180 / Math.PI;
        }
        /// <summary>Standing on its side: how many degrees its nearest edge is off the horizontal.</summary>
        public static double Aresta(double x, double y) { double a = Math.Atan2(x, -y) * 180 / Math.PI; return a - Math.Round(a / 90) * 90; }
        public static int Rumo(double heading) { int i = (int)Math.Round(((heading % 360 + 360) % 360) / 45) % 8; return i; }
    }
}
