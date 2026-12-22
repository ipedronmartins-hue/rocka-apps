using System;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;
using Insta10.ProtocolProbe.Protocol;

namespace Insta10.ProtocolProbe.Feed
{
    // =====================================================================
    // Fase 5.29 — modelos ligados apenas a interface da tela "Novo post".
    // Ficam no namespace `feed` porque e o namespace que o XAML importa
    // como `xmlns:feed`. Nada aqui fala com a rede: sao adaptadores de
    // binding.
    // =====================================================================

    /// <summary>
    /// Uma foto da galeria do aparelho, para a grade "Recentes". Guarda o
    /// arquivo real (usado depois pelo ImagePreparer) e a miniatura ja
    /// carregada, para a grade rolar sem reabrir cada arquivo.
    /// </summary>
    public sealed class DevicePhotoItem
    {
        public StorageFile File { get; set; }
        public BitmapImage Thumbnail { get; set; }

        /// <summary>Fase 5.30 — a grade agora mistura fotos e videos.</summary>
        public bool IsVideo { get; set; }
        public TimeSpan Duration { get; set; }

        // Selo de video no canto da miniatura, como no app oficial.
        public Visibility VideoBadgeVisibility
        {
            get { return IsVideo ? Visibility.Visible : Visibility.Collapsed; }
        }

        public string DurationText
        {
            get
            {
                if (!IsVideo) return string.Empty;
                var total = (int)Duration.TotalSeconds;
                return (total / 60).ToString() + ":" + (total % 60).ToString("00");
            }
        }
    }

    /// <summary>
    /// Linha da lista de resultados de localizacao. Embrulha um
    /// <see cref="InstagramLocation"/> e expoe o que o DataTemplate precisa.
    /// </summary>
    public sealed class LocationRow
    {
        public InstagramLocation Location { get; private set; }

        public LocationRow(InstagramLocation location)
        {
            Location = location ?? new InstagramLocation();
        }

        public string Name { get { return Location.Name ?? string.Empty; } }
        public string Subtitle { get { return Location.SubtitleText; } }
        public Visibility SubtitleVisibility { get { return Location.SubtitleVisibility; } }
    }
}
