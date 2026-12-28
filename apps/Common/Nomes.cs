using System;

namespace Rocka
{
    /// <summary>The apps' names in the phone's language, as in their manifests. Written by tools/nomes.py: change them there.</summary>
    public static class Nomes
    {
        private static readonly string[] Langs = { "pt", "en", "de", "es", "fr", "it", "uk" };
        private static readonly string[][] All =
        {
            new[] { "Agenda", "Agenda", "Agenda", "Agenda", "Agenda", "Agenda", "Розклад" },
            new[] { "Bloqueio", "Lock", "Sperre", "Bloqueo", "Verrou", "Blocco", "Блокування" },
            new[] { "Clipe", "Clip", "Clip", "Clip", "Clip", "Clip", "Кліп" },
            new[] { "Códigos", "Codes", "Codes", "Códigos", "Codes", "Codici", "Коди" },
            new[] { "Cofre", "Vault", "Tresor", "Caja fuerte", "Coffre", "Cassaforte", "Сейф" },
            new[] { "Contactos", "Contacts", "Kontakte", "Contactos", "Contacts", "Contatti", "Контакти" },
            new[] { "Documentos", "Documents", "Dokumente", "Documentos", "Documents", "Documenti", "Документи" },
            new[] { "Ferramentas", "Tools", "Werkzeuge", "Herramientas", "Outils", "Strumenti", "Інструменти" },
            new[] { "Fotos", "Photos", "Fotos", "Fotos", "Photos", "Foto", "Фото" },
            new[] { "Fundos", "Wallpapers", "Hintergründe", "Fondos", "Fonds d'écran", "Sfondi", "Шпалери" },
            new[] { "Loja", "Store", "Store", "Tienda", "Boutique", "Negozio", "Крамниця" },
            new[] { "Mapas", "Maps", "Karten", "Mapas", "Cartes", "Mappe", "Карти" },
            new[] { "Notas", "Notes", "Notizen", "Notas", "Notes", "Note", "Нотатки" },
            new[] { "Notícias", "News", "Nachrichten", "Noticias", "Actualités", "Notizie", "Новини" },
            new[] { "Nuvem", "Cloud", "Cloud", "Nube", "Cloud", "Nuvola", "Хмара" },
            new[] { "Passar", "Send", "Senden", "Enviar", "Envoyer", "Invia", "Передати" },
            new[] { "Tempo", "Weather", "Wetter", "Tiempo", "Météo", "Meteo", "Погода" },
            new[] { "Transportes", "Transit", "Nahverkehr", "Transporte", "Transports", "Trasporti", "Транспорт" },
            new[] { "Metro", "Metro", "Metro", "Metro", "Metro", "Metro", "Metro" }
        };

        /// <summary>The name to show for an app we call by its Portuguese name; a name that is not in the list stays as it is.</summary>
        public static string De(string pt, string code)
        {
            if (string.IsNullOrEmpty(pt) || code == "pt") return pt;
            string[] row = Array.Find(All, x => x[0] == pt);
            return row == null ? pt : row[Math.Max(1, Array.IndexOf(Langs, code))];
        }
    }
}
