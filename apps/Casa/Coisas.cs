using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml.Media.Imaging;

namespace Casa
{
    /// <summary>What the home can open: our apps, by their own address, and what Windows opens by an address of its own.</summary>
    public sealed class Coisa
    {
        public string Chave, Nome, Outras, Endereco, Familia, Resumo, Desenho; public int Nota;
        public BitmapImage Icone { get { return Coisas.Imagem(Desenho ?? (Chave == null || Chave == "perguntar" ? "aura" : Chave)); } }
        /// <summary>Ours are drawn in colour and stand on their own; the logo of another app is often white, and needs something behind it.</summary>
        public bool SemDesenho { get { return Desenho == null && Chave != null && Chave[0] == '@'; } }
        public Windows.UI.Xaml.Media.Brush Fundo { get { return SemDesenho ? (Windows.UI.Xaml.Media.Brush)Windows.UI.Xaml.Application.Current.Resources["SystemControlBackgroundAccentBrush"] : null; } }
        public string Titulo { get { return Nome; } }
        public string Por { get; set; } public Windows.UI.Xaml.Visibility PorVista { get { return string.IsNullOrEmpty(Por) ? Windows.UI.Xaml.Visibility.Collapsed : Windows.UI.Xaml.Visibility.Visible; } }   // a second line: the words of a note
        public override string ToString() { return Nome; }
    }

    internal static class Coisas
    {
        private const string Pub = "_dq4cmwdyh1fdt";
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        private static readonly Dictionary<string, BitmapImage> Imagens = new Dictionary<string, BitmapImage>();
        internal static BitmapImage Imagem(string key) { BitmapImage b; if (!Imagens.TryGetValue(key, out b)) { if (key[0] == '@') { b = new BitmapImage(); Instaladas.Logo(key, b); } else b = new BitmapImage(new Uri("ms-appx:///Assets/i/" + key + ".png")) { DecodePixelWidth = 176 }; Imagens[key] = b; } return b; }

        /// <summary>That logo did not come: it is asked for again the next time it is drawn.</summary>
        internal static void Esquecer(string key) { Imagens.Remove(key); }

        private static Coisa Nossa(string key, string name, string package, string scheme, string resumo, string other) { return new Coisa { Chave = key, Nome = name, Familia = "Rocka." + package + Pub, Endereco = scheme + ":", Resumo = resumo, Outras = other }; }
        private static Coisa Dele(string key, string name, string address, string other) { return new Coisa { Chave = key, Nome = name, Endereco = address, Outras = other }; }

        /// <summary>Ours and Windows' with an address, then every other app the phone told of.</summary>
        internal static IEnumerable<Coisa> Todas { get { return Nossas.Concat(Instaladas.Todas); } }
        private static List<Coisa> _todas;
        internal static List<Coisa> Nossas
        {
            get
            {
                if (_todas == null) _todas = new List<Coisa>
                {
                    new Coisa { Chave = "agora", Nome = T("Agora", "Now"), Desenho = "tempo", Endereco = string.Empty, Outras = "hoje tempo compromisso today" },
                    Nossa("relay", "Relay", "Zap5", "rocka-zap", "zap", "whatsapp mensagens conversas chat"), Nossa("gmail", "Gmail", "Gmail", "rocka-gmail", "gmail", "correio email mail"),
                    Nossa("metro", "Metro", "Navegador", "https", null, "internet navegador browser web"), Nossa("aura", "Aura", "Cortana", "rocka-aura", null, "cortana assistente assistant voz voice"),
                    Nossa("agenda", T("Agenda", "Calendar"), "Agenda", "rocka-agenda", null, "calendario compromissos calendar agenda"), Nossa("tempo", T("Tempo", "Weather"), "Tempo", "rocka-tempo", null, "meteorologia chuva weather tempo"),
                    Nossa("notas", T("Notas", "Notes"), "Notas", "rocka-notas", null, "lembretes listas notes reminders"), Nossa("shutter", "Shutter", "Gram", "rocka-gram", "gram", "instagram fotografias"),
                    Nossa("ping", "Ping", "GramDirect", "rocka-gramdirect", null, "instagram direct mensagens"), Nossa("flock", "Flock", "Xis", "rocka-x", "x", "twitter x"),
                    Nossa("reddit", "Reddit", "Reddit", "rocka-reddit", "reddit", "comunidades"), Nossa("bluesky", "Bluesky", "Bluesky", "rocka-bluesky", "bluesky", "social"), Nossa("mastodon", "Mastodon", "Mastodon", "rocka-mastodon", "mastodon", "social"),
                    Nossa("stream", "Stream", "Som", "rocka-som", null, "musica music som podcasts radio"), Nossa("short", "Loop", "Tubo", "rocka-tubo", null, "youtube videos"),
                    Nossa("noticias", T("Notícias", "News"), "Noticias", "rocka-noticias", null, "jornais desporto news sport"), Nossa("mapas", T("Mapas", "Maps"), "Mapas", "rocka-mapas", null, "gps navegacao caminho maps"),
                    Nossa("transportes", T("Transportes", "Transit"), "Transportes", "rocka-transportes", null, "autocarro metro comboio stcp bus train"), Nossa("fotos", T("Fotos", "Photos"), "Fotos", "rocka-fotos", null, "fotografias imagens photos"),
                    Nossa("documentos", T("Documentos", "Documents"), "Documentos", "rocka-documentos", null, "pdf word excel digitalizar scan"), Nossa("nuvem", T("Nuvem", "Cloud"), "Nuvem", "rocka-nuvem", null, "drive ficheiros files cloud"),
                    Nossa("cofre", T("Cofre", "Vault"), "Cofre", "rocka-cofre", null, "senhas palavras-passe passwords keepass"), Nossa("codigos", T("Códigos", "Codes"), "Codigos", "rocka-codigos", null, "qr barras cartoes autenticador 2fa"),
                    Nossa("ferramentas", T("Ferramentas", "Tools"), "Ferramentas", "rocka-ferramentas", null, "converter medir nivel chamadas tools"), Nossa("contactos", T("Contactos", "Contacts"), "Contactos", "rocka-contactos", null, "vcf importar pessoas"),
                    Nossa("passar", T("Passar", "Share"), "Passar", "rocka-passar", null, "enviar ficheiros localsend"), Nossa("clipe", T("Clipe", "Clip"), "Clipe", "rocka-clipe", null, "video editar cortar"), Nossa("fundos", T("Fundos", "Backgrounds"), "Fundos", "rocka-fundos", null, "imagem papel de parede wallpaper"),
                    Dele("telefone", T("Telefone", "Phone"), "ms-call:", "ligar chamadas call dial"), Dele("mensagens", T("Mensagens", "Messages"), "ms-chat:", "sms texto text"), Dele("pessoas", T("Pessoas", "People"), "ms-people:", "contactos contacts"),
                    Dele("alarme", T("Alarmes", "Alarms"), "ms-clock:", "despertador relogio temporizador clock timer"), Dele("calculadora", T("Calculadora", "Calculator"), "calculator:", "contas calculator"),
                    Dele("definicoes", T("Definições", "Settings"), "ms-settings:", "settings configuracoes"), Dele("def-wifi", T("Definições: Wi-Fi", "Settings: Wi-Fi"), "ms-settings:network-wifi", "rede internet"), Dele("def-bt", T("Definições: Bluetooth", "Settings: Bluetooth"), "ms-settings:bluetooth", "auricular coluna"),
                    Dele("def-bateria", T("Definições: bateria", "Settings: battery"), "ms-settings:batterysaver", "energia poupar"), Dele("def-ecra", T("Definições: ecrã e brilho", "Settings: display and brightness"), "ms-settings:display", "brilho luz"), Dele("def-atualizar", T("Definições: atualizações", "Settings: updates"), "ms-settings:windowsupdate", "windows update"),
                    Dele("def-rede", T("Definições: rede móvel e SIM", "Settings: mobile network and SIM"), "ms-settings:network-cellular", "dados sim 4g"), Dele("def-espaco", T("Definições: armazenamento", "Settings: storage"), "ms-settings:storagesense", "espaco cartao memoria")
                };
                foreach (Coisa c in _todas) if (c.Chave.StartsWith("def-", StringComparison.Ordinal) && !Imagens.ContainsKey(c.Chave)) Imagens[c.Chave] = Imagem("definicoes");
                return _todas;
            }
        }
        internal static Coisa De(string key) { return Todas.FirstOrDefault(c => c.Chave == key); }

        /// <summary>What was on the phone the last time: the home is drawn with it at once, and asks after.</summary>
        internal static HashSet<string> Guardadas() { return new HashSet<string>(((Windows.Storage.ApplicationData.Current.LocalSettings.Values["ca"] as string) ?? string.Empty).Split(',')); }

        internal static List<Coisa> Ultimas() { return ((Windows.Storage.ApplicationData.Current.LocalSettings.Values["ultimas"] as string) ?? string.Empty).Split(',').Where(k => k.Length > 0).Select(De).Where(c => c != null).ToList(); }
        private static void Lembrar(string key) { try { var v = Windows.Storage.ApplicationData.Current.LocalSettings.Values; v["ultimas"] = Nucleo.Ultima(v["ultimas"] as string, key, 6); } catch (Exception) { } }

        private static HashSet<string> _ca;
        /// <summary>The keys of what is on the phone. Asked once in a run, and again when the home comes back to the front.</summary>
        internal static async Task<HashSet<string>> CaAsync(bool again = false)
        {
            if (_ca != null && !again) return _ca;
            HashSet<string> l = new HashSet<string>(), was = _ca ?? Guardadas();
            await Task.WhenAll(Nossas.Select(async c =>
            {
                bool yes;
                try
                {
                    Uri u = new Uri(c.Chave == "metro" ? "https://example.com" : c.Endereco);
                    yes = c.Familia == null || await HaAsync(u, c.Familia);   // Windows' own come with the phone, and it does not answer for all of them
                }
                catch (Exception) { yes = c.Familia == null || was.Contains(c.Chave); }   // not answered is not "gone": as it was
#if DEBUG
                if (Rocka.Ui.Retratos.On) yes = true;
#endif
                if (yes) lock (l) l.Add(c.Chave);
            }));
            try { Windows.Storage.ApplicationData.Current.LocalSettings.Values["ca"] = string.Join(",", l); } catch (Exception) { }
            return _ca = l;
        }

        private static async Task<bool> HaAsync(Uri u, string family)
        {
            Task<LaunchQuerySupportStatus> q = Launcher.QueryUriSupportAsync(u, LaunchQuerySupportType.Uri, family).AsTask(); if (await Task.WhenAny(q, Task.Delay(5000)) != q) throw new TimeoutException();
            return q.Result == LaunchQuerySupportStatus.Available;
        }

        /// <summary>Opens it; empty when it opened, or the sentence to show.</summary>
        internal static async Task<string> AbrirAsync(Coisa c, string address = null)
        {
            try
            {
                if (c.Chave[0] == '@') { bool up = await Instaladas.AbrirAsync(c.Chave); if (up) Lembrar(c.Chave); return up ? string.Empty : T("O telemóvel não abriu ", "The phone did not open ") + c.Nome + "."; }
                LauncherOptions o = new LauncherOptions(); if (c.Familia != null) o.TargetApplicationPackageFamilyName = c.Familia;
                if (c.Chave == "metro" && address == null) address = "https://www.google.com";
                Uri u = new Uri(address ?? c.Endereco);
                // asked first: opening an app that is not there makes the phone offer the Store
                if (c.Familia != null && !await Rocka.Links.Installed(u, c.Familia)) return T("Esta versão da app ", "This version of ") + c.Nome + T(" ainda não abre daqui. Atualiza-a.", " does not open from here yet. Update it.");
                bool ok = await Launcher.LaunchUriAsync(u, o); if (ok) Lembrar(c.Chave); return ok ? string.Empty : T("O telemóvel não abriu ", "The phone did not open ") + c.Nome + ".";
            }
            catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "open"); return Rocka.Falhas.Say(ex); }
        }

        /// <summary>A tile on Windows' own start screen, with our icon, for any app: the phone asks the person, one at a time. The touch comes through the Casa, which opens it.</summary>
        internal static async Task<string> FixarAsync(Coisa c)
        {
            try
            {
                string id = "c" + Nucleo.Marca(0, new[] { c.Chave }).ToString("x"); if (Windows.UI.StartScreen.SecondaryTile.Exists(id)) return c.Nome + T(" já está no ecrã do Windows.", " is already on Windows' start screen.");
                Uri logo = c.Desenho == null && c.Chave[0] == '@' ? await Instaladas.LogoFicheiroAsync(c.Chave) : new Uri("ms-appx:///Assets/t/" + (c.Desenho ?? (c.Chave.StartsWith("def-", StringComparison.Ordinal) ? "definicoes" : c.Chave)) + ".png");
                Windows.UI.StartScreen.SecondaryTile t = new Windows.UI.StartScreen.SecondaryTile(id, c.Nome, c.Chave, logo, Windows.UI.StartScreen.TileSize.Square150x150);
                t.VisualElements.BackgroundColor = Windows.UI.Color.FromArgb(255, 27, 34, 48); t.VisualElements.Square71x71Logo = logo; t.VisualElements.ShowNameOnSquare150x150Logo = true; t.VisualElements.ForegroundText = Windows.UI.StartScreen.ForegroundText.Light;
                return await t.RequestCreateAsync() ? string.Empty : T("Não foi fixado.", "Not pinned.");
            }
            catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "pin"); return Rocka.Falhas.Say(ex); }
        }

        /// <summary>The question goes to the Aura, the one that thinks for every app.</summary>
        internal static Task<string> PerguntarAsync(string q) { return AbrirAsync(De("aura"), string.IsNullOrWhiteSpace(q) ? null : Nucleo.Pergunta(q)); }
    }
}
