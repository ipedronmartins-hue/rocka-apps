namespace Loja
{
    /// <summary>What the store says of one app: its page is written here, the package and its version come from GitHub.</summary>
    internal sealed class Ficha
    {
        public readonly string File, Id, Name, Colour, Shelf, Short, Long; public readonly int Shots;
        public Ficha(string file, string id, string name, string colour, string shelf, int shots, string brief, string text)
        { File = file; Id = "Rocka." + id; Name = name; Colour = colour; Shelf = shelf; Shots = shots; Short = brief; Long = text; }
    }

    /// <summary>
    /// The apps there are. The icons are in Assets/apps and the pictures in Assets/shots, under the name of the package's file.
    /// An app that is published and is not here shows all the same, with its name alone, on the last shelf.
    /// </summary>
    internal static class Catalogo
    {
        // in the order they are on the first page
        public static readonly string[][] Shelves =
        {
            new[] { "falar", "falar" }, new[] { "dia", "o dia" }, new[] { "ver", "ver e ouvir" }, new[] { "usar", "ferramentas" }, new[] { "jogar", "jogos" }, new[] { "", "outras" }
        };

        // one of these is on top of the first page, another each day
        public static readonly string[] Stars = { "Aura", "Relay", "Shutter", "Metro", "Stream", "Notas", "Documentos" };

        public static readonly Ficha[] All =
        {
            new Ficha("Aura", "Cortana", "Aura", "#0F5EA8", "dia", 3,
                "O teu dia numa página: tempo, agenda, notícias e pesquisa por voz",
                "Tempo, notícias, o próximo compromisso, lembretes e o que está à espera nas outras apps. Pergunta por voz ou a escrever, e procura nos contactos, na agenda, nas notas e nas conversas. Não é um chat de IA e não precisa de conta."),
            new Ficha("Casa", "Casa", "Home", "#1B2230", "dia", 0,
                "Um início nosso: mosaicos, novidades e pesquisa de tudo",
                "Os teus mosaicos, grupos e pastas, o dia de hoje, o que está à espera nas outras apps, as últimas abertas e uma pesquisa de apps e definições. Abre como as outras apps: não substitui o ecrã inicial do Windows. Por agora em português e inglês."),
            new Ficha("Notas", "Notas", "Notas", "#8A6A00", "dia", 2,
                "Notas rápidas e lembretes com hora marcada",
                "Notas e lembretes numa lista, com hora e repetição. Pode ter um cartão no centro de ações, para escreveres uma nota dali. Abre-a de duas em duas semanas, para os lembretes diários continuarem a tocar."),
            new Ficha("Agenda", "Agenda", "Agenda", "#B03A2E", "dia", 2,
                "Calendário e tarefas, do telemóvel e da Google",
                "Mostra o calendário do próprio telemóvel, com todas as contas que juntaste ao Windows, e também os calendários e as tarefas da Google. Vê os próximos dias ou o mês, cria e muda compromissos, e abre convites. Para a Google precisas de um cliente Google Cloud teu: a app explica como."),
            new Ficha("Tempo", "Tempo", "Tempo", "#2F6E9E", "dia", 2,
                "Previsão do tempo, hora a hora e para os próximos dias",
                "O tempo agora, hora a hora e nos próximos dias. Usa o IPMA em Portugal e o Open-Meteo no resto do mundo."),
            new Ficha("Noticias", "Noticias", "Notícias", "#9E2A2A", "dia", 0,
                "Notícias e resultados de futebol, para ler sem sair da app",
                "Notícias e jogos de nove países, ou internacionais, para leres dentro da app. Não precisa de conta."),
            new Ficha("Mapas", "Mapas", "Mapas", "#2E7D46", "dia", 0,
                "Mapas e navegação por voz, com o OpenStreetMap",
                "Mapas do OpenStreetMap, com percursos falados, procura de sítios e ficheiros GPX."),
            new Ficha("Transportes", "Transportes", "Transportes", "#2E7D32", "dia", 2,
                "Próximos autocarros e metros no Grande Porto",
                "Quanto falta para o próximo autocarro ou metro no Grande Porto, com as paragens perto de ti, as linhas e os horários guardados. Só serve em Portugal."),
            new Ficha("Bloqueio", "Bloqueio", "Bloqueio", "#1F5FA8", "dia", 0,
                "Põe o tempo, a agenda e as mensagens no ecrã de bloqueio",
                "Desenha a imagem do ecrã de bloqueio com tempo, agenda e mensagens. Precisa da Aura para o tempo e a agenda, e de cada app de mensagens para o cartão dela. O texto das mensagens começa escondido."),
            new Ficha("Trinco", "Trinco", "Latch", "#1F5FA8", "dia", 3,
                "Um ecrã de bloqueio nosso, com avisos, música e vídeo",
                "Substitui o ecrã de bloqueio: hora, tempo, próximo compromisso, avisos com ações e resposta, o leitor do Stream e o vídeo do Loop. Instalar não chega: é preciso escrever um valor no registo, com interop unlock. Lê primeiro o APPS.md, e repõe o valor antes de a desinstalar."),
            new Ficha("Relay", "Zap5", "Relay", "#0B7A5B", "falar", 2,
                "WhatsApp: conversas, grupos e estados, ligado ao teu telemóvel principal",
                "Conversas e grupos do WhatsApp, sondagens e estados. Liga-se ao WhatsApp do teu telemóvel principal, por QR ou por um código de 8 letras. Não faz chamadas e não tem canais. Não é uma app oficial: usa-a por tua conta e risco."),
            new Ficha("Shutter", "Gram", "Shutter", "#A02C78", "falar", 2,
                "Instagram: publicações, histórias, reels e mensagens",
                "Instagram com publicações, histórias, reels e mensagens. Entras dentro da app. Não é uma app oficial: usa-a por tua conta e risco."),
            new Ficha("Ping", "GramDirect", "Ping", "#5B45B8", "falar", 1,
                "Só as mensagens do Instagram. Precisa do Shutter",
                "As mensagens do Instagram, mais nada. Instala primeiro o Shutter: o Ping usa a sessão dele. Carrega sem largar numa conversa para a silenciar."),
            new Ficha("Flock", "Xis", "Flock", "#3A3F47", "falar", 2,
                "X (o antigo Twitter): publicações, tendências e perfis",
                "O X, com as publicações, as tendências e os perfis. Para entrar precisas de um PC uma vez: a app explica passo a passo. Não é uma app oficial: usa-a por tua conta e risco."),
            new Ficha("Reddit", "Reddit", "Reddit", "#C2410C", "falar", 0,
                "O site completo do Reddit como app, com fundo escuro",
                "O site completo do Reddit como app, com fundo escuro. Entras na página do próprio Reddit. Traz um motor de navegador, por isso ocupa mais de 100 MB."),
            new Ficha("Bluesky", "Bluesky", "Bluesky", "#1467C8", "falar", 0,
                "A rede social Bluesky, com avisos e mosaico",
                "A rede Bluesky, com avisos e mosaico. Entras no site deles, através do Metro, ou com uma palavra-passe de app."),
            new Ficha("Mastodon", "Mastodon", "Mastodon", "#4F3FC4", "falar", 1,
                "A rede social Mastodon, em qualquer servidor",
                "A rede Mastodon, em qualquer servidor. Entras na página do servidor, e a app nunca vê a tua palavra-passe."),
            new Ficha("Metro", "Navegador", "Metro", "#1565A8", "ver", 0,
                "Navegador de internet que abre os sites de hoje",
                "Navegador com o motor Chromium do Venetium, que abre os sites de hoje. As ligações das outras apps abrem aqui. Ocupa mais de 100 MB."),
            new Ficha("Short", "Tubo", "Loop", "#B01E1E", "ver", 1,
                "YouTube: ver vídeos sem precisar de conta",
                "Vídeos do YouTube sem precisares de conta. Alguns vídeos abrem no Metro, por isso instala-o também."),
            new Ficha("Stream", "Som", "Stream", "#B4501E", "ver", 0,
                "Rádio, podcasts e música, a do telemóvel e a do YouTube",
                "Rádio, podcasts, a música que tens no telemóvel e a do YouTube."),
            new Ficha("Fotos", "Fotos", "Fotos", "#2B6CB0", "ver", 0,
                "As fotografias do telemóvel, por data, álbum ou pasta",
                "As fotografias do telemóvel, por data, álbum ou pasta, com favoritas."),
            new Ficha("Clipe", "Clipe", "Clipe", "#A03070", "ver", 1,
                "Editor de vídeo e fotografia: junta, corta e põe filtros",
                "Junta vídeos e fotografias, corta, põe filtros e título, e guarda no formato das histórias ou deitado."),
            new Ficha("Fundos", "Fundos", "Fundos", "#7A3FA0", "ver", 1,
                "Cria fundos para o ecrã inicial e o ecrã de bloqueio",
                "Desenha fundos ou usa uma fotografia tua, e põe-nos no início ou no ecrã de bloqueio."),
            new Ficha("Codigos", "Codigos", "Códigos", "#6B3FA0", "usar", 2,
                "Códigos de verificação para entrares nas contas, cartões de loja e leitor de QR",
                "Códigos de dois passos, cartões de loja e leitor de QR e códigos de barras. O que guardas fica no telemóvel, e só sai dele cifrado, se fizeres uma cópia na Aura."),
            new Ficha("Cofre", "Cofre", "Cofre", "#A87400", "usar", 2,
                "Guarda as tuas palavras-passe num cofre fechado, compatível com o KeePass",
                "Guarda as palavras-passe num cofre do formato KeePass, no telemóvel. Só sai dele fechado, se o passares ou fizeres uma cópia na Aura. Se esqueceres a palavra-passe do cofre, ninguém o consegue abrir."),
            new Ficha("Documentos", "Documentos", "Documentos", "#4A6072", "usar", 2,
                "Abre PDF, Word, Excel e PowerPoint, e digitaliza papel com a câmara",
                "Lê PDF, Word, Excel, PowerPoint e texto, e digitaliza papel para PDF com a câmara."),
            new Ficha("Passar", "Passar", "Passar", "#2A7A3A", "usar", 1,
                "Passa ficheiros por Wi-Fi entre o telemóvel e o PC",
                "Passa ficheiros entre o telemóvel, o PC e outros telemóveis na mesma rede Wi-Fi, com o LocalSend ou um navegador."),
            new Ficha("Nuvem", "Nuvem", "Nuvem", "#1E6FC0", "usar", 1,
                "Google Drive: envia os teus ficheiros para lá",
                "Envia ficheiros para o teu Google Drive e mostra só os que as nossas apps lá puseram. Precisa de um cliente Google Cloud teu: a app explica como."),
            new Ficha("Contactos", "Contactos", "Contactos", "#0E7C7B", "usar", 0,
                "Traz para o telemóvel os contactos de um Android ou da Google",
                "Traz para as Pessoas os contactos de um Android, a partir de um ficheiro .vcf, ou os da tua conta Google. Na Google só lê, nunca muda nada, e precisa de um cliente Google Cloud teu: a app explica como."),
            new Ficha("Ferramentas", "Ferramentas", "Ferramentas", "#1F7A86", "usar", 2,
                "Lanterna, bússola, nível e conversor de medidas e moedas",
                "Lanterna, bússola, nível, conversão de medidas e moedas, números bloqueados e o estado do telemóvel."),
            new Ficha("Loja", "Loja", "Loja", "#0A6AD0", "usar", 0,
                "Esta loja: instala e atualiza as nossas apps",
                "Mostra as nossas apps, descarrega-as do GitHub, confirma que chegaram inteiras e abre o instalador do sistema. Não precisa de conta."),
            new Ficha("Pista95", "Pista", "Pista 95", "#7A2048", "jogar", 0,
                "Jogo de corridas de carros, em circuito e rali",
                "Um jogo de corridas. Funciona sem internet."),
            new Ficha("CostaNeon", "CostaNeon", "Costa Neon", "#6A2A80", "jogar", 0,
                "Jogo de mundo aberto, numa cidade dos anos 80",
                "Um jogo. Funciona sem internet."),
            new Ficha("Marginal", "Marginal", "Marginal", "#1A2040", "jogar", 0,
                "Jogo de cidade aberta, com fugas e perseguições da polícia",
                "Um jogo. Funciona sem internet.")
        };
    }
}
