using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Data.Json;

namespace Contactos
{
    /// <summary>Someone as Google has them: the card (its Uid is Google's own name for them), the mark of that version, and where the picture is.</summary>
    public sealed class Vindo
    {
        public Cartao Cartao;
        public string Etag = string.Empty;
        public string Foto = string.Empty;   // empty: none, or only the letter Google draws
    }

    /// <summary>What was noted when somebody was written: the version and the picture's address, as a mark.</summary>
    public sealed class Nota { public string Etag = string.Empty, Foto = string.Empty; }

    /// <summary>Google's people as cards, and what has to change in the phone to have the same. No phone, no internet: tested on the PC.</summary>
    public static class GooglePessoas
    {
        // ---- the answer of people/me/connections ----

        private static string S(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.String ? o[k].GetString().Trim() : string.Empty; }
        private static bool B(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Boolean && o[k].GetBoolean(); }
        private static int N(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Number ? (int)o[k].GetNumber() : 0; }
        private static JsonObject O(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Object ? o[k].GetObject() : null; }
        private static List<JsonObject> All(JsonObject o, string k)
        {
            if (o == null || !o.ContainsKey(k) || o[k].ValueType != JsonValueType.Array) return new List<JsonObject>();
            return o[k].GetArray().Where(v => v.ValueType == JsonValueType.Object).Select(v => v.GetObject()).ToList();
        }
        private static JsonObject First(JsonObject o, string k) { List<JsonObject> all = All(o, k); return all.FirstOrDefault(x => B(O(x, "metadata"), "primary")) ?? all.FirstOrDefault(); }

        private static Onde Where(string type, bool phone)
        {
            switch (type.ToLowerInvariant())
            {
                case "home": return Onde.Casa;
                case "work": return Onde.Trabalho;
                case "mobile": case "workmobile": case "main": case "googlevoice": return phone ? Onde.Movel : Onde.Outro;
                case "workfax": return Onde.Fax;
                case "homefax": return Onde.FaxCasa;
                case "pager": case "workpager": return Onde.Pager;
                default: return Onde.Outro;
            }
        }

        /// <summary>Null when there is nothing in it that a phone could show.</summary>
        public static Vindo De(JsonObject p)
        {
            string id = S(p, "resourceName");
            if (id.Length == 0) return null;
            Cartao c = new Cartao { Uid = id };
            JsonObject name = First(p, "names"), job = All(p, "organizations").FirstOrDefault(x => B(x, "current")) ?? First(p, "organizations"), born = All(p, "birthdays").Select(b => O(b, "date")).FirstOrDefault(d => N(d, "day") > 0 && N(d, "month") > 0);
            c.Nome = S(name, "givenName"); c.Meio = S(name, "middleName"); c.Apelido = S(name, "familyName"); c.Antes = S(name, "honorificPrefix"); c.Depois = S(name, "honorificSuffix");
            if (c.Completo.Length == 0) c.Nome = S(name, "displayName");
            c.Alcunha = S(First(p, "nicknames"), "value");
            c.Empresa = S(job, "name"); c.Seccao = S(job, "department"); c.Cargo = S(job, "title");
            c.Nota = S(First(p, "biographies"), "value");
            if (born != null) { c.Dia = N(born, "day"); c.Mes = N(born, "month"); c.Ano = N(born, "year"); }
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonObject x in All(p, "phoneNumbers")) { string v = S(x, "value"); if (v.Length > 0 && seen.Add(v)) c.Telefones.Add(new Valor { Texto = v, Onde = Where(S(x, "type"), true) }); }
            foreach (JsonObject x in All(p, "emailAddresses")) { string v = S(x, "value"); if (v.Length > 0 && seen.Add(v)) c.Correios.Add(new Valor { Texto = v, Onde = Where(S(x, "type"), false) }); }
            foreach (JsonObject x in All(p, "addresses"))
            {
                string street = string.Join(", ", new[] { S(x, "streetAddress"), S(x, "extendedAddress"), S(x, "poBox") }.Where(s => s.Length > 0));
                Morada m = new Morada { Rua = street, Cidade = S(x, "city"), Regiao = S(x, "region"), Codigo = S(x, "postalCode"), Pais = S(x, "country"), Onde = Where(S(x, "type"), false) };
                if (m.Vazia) m.Rua = S(x, "formattedValue");
                if (!m.Vazia) c.Moradas.Add(m);
            }
            foreach (JsonObject x in All(p, "urls")) { string v = S(x, "value"); if (v.Length > 0 && seen.Add(v)) c.Sites.Add(v); }
            // a company, or somebody written down only by the address
            if (c.Completo.Length == 0) c.Nome = c.Alcunha.Length > 0 ? c.Alcunha : c.Empresa.Length > 0 ? c.Empresa : c.Correios.Count > 0 ? c.Correios[0].Texto : c.Telefones.Count > 0 ? c.Telefones[0].Texto : string.Empty;
            if (c.Completo.Length == 0) return null;
            JsonObject photo = All(p, "photos").FirstOrDefault(x => !B(x, "default") && S(x, "url").StartsWith("https://", StringComparison.Ordinal));
            return new Vindo { Cartao = c, Etag = S(p, "etag"), Foto = S(photo, "url") };
        }

        // ---- the same in the phone ----

        public sealed class Mudancas
        {
            public List<Vindo> Novos = new List<Vindo>(), Mudados = new List<Vindo>();
            public List<string> Saem = new List<string>();
            public int Iguais, Fora;
            /// <summary>So many would leave that something may be wrong at the other end: only with the person's word.</summary>
            public bool Estranho(int here) { return Saem.Count > 10 && Saem.Count * 2 > here; }
        }

        /// <param name="here">Who is in the phone's list now, by Google's name for them.</param>
        /// <param name="elsewhere">Who the phone has already in another list; null: bring everybody. It counts only for who is new.</param>
        public static Mudancas Comparar(List<Vindo> google, Dictionary<string, Nota> notes, HashSet<string> here, HashSet<Cartao> elsewhere, bool photos)
        {
            Mudancas m = new Mudancas();
            HashSet<string> there = new HashSet<string>(StringComparer.Ordinal);
            foreach (Vindo v in google)
            {
                string id = v.Cartao.Uid;
                if (!there.Add(id)) continue;
                if (!here.Contains(id)) { if (elsewhere != null && elsewhere.Contains(v.Cartao)) m.Fora++; else m.Novos.Add(v); continue; }
                Nota n;
                bool same = notes.TryGetValue(id, out n) && v.Etag.Length > 0 && n.Etag == v.Etag && (!photos || n.Foto == MarcaFoto(v));
                if (same) m.Iguais++; else m.Mudados.Add(v);
            }
            m.Saem = here.Where(id => !there.Contains(id)).ToList();
            return m;
        }

        /// <summary>The picture's address as a mark, without the size asked for.</summary>
        public static string MarcaFoto(Vindo v)
        {
            if (v.Foto.Length == 0) return string.Empty;
            return Cartao.Marca(System.Text.Encoding.UTF8.GetBytes(Base(v.Foto)));
        }

        // "https://.../photo=s100"
        private static string Base(string url) { int eq = url.LastIndexOf("=s", StringComparison.Ordinal); return eq > url.LastIndexOf('/') ? url.Substring(0, eq) : url; }
        public static string FotoDe(Vindo v, int size) { string b = Base(v.Foto); return b == v.Foto ? b : b + "=s" + size; }
    }
}
