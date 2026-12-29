using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Media.SpeechRecognition;
using Windows.Media.SpeechSynthesis;
using Windows.UI.Xaml.Controls;

namespace Trinco
{
    /// <summary>The ears and the voice of the Aura on the lock. Whether a phone lets the microphone be used from its lock is not written anywhere: when not, the buttons still answer.</summary>
    internal static class Fala2
    {
        private static SpeechRecognizer _rec;

        internal static async Task<string> OuvirAsync()
        {
            Parar(); Windows.Globalization.Language lang = SpeechRecognizer.SupportedTopicLanguages.FirstOrDefault(l => l.LanguageTag.StartsWith(Rocka.Lingua.T("pt", "en"), StringComparison.OrdinalIgnoreCase));
            SpeechRecognizer r = lang != null ? new SpeechRecognizer(lang) : new SpeechRecognizer(); _rec = r;
            try
            {
                r.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.WebSearch, "web")); r.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
                if ((await r.CompileConstraintsAsync()).Status != SpeechRecognitionResultStatus.Success) throw new InvalidOperationException();
                if (_rec != r) return string.Empty;   // the screen went off meanwhile
                SpeechRecognitionResult a = await r.RecognizeAsync(); if (_rec != r) return string.Empty; return a.Status == SpeechRecognitionResultStatus.Success ? (a.Text ?? string.Empty).Trim() : string.Empty;
            }
            finally { if (_rec == r) _rec = null; try { r.Dispose(); } catch (Exception) { } }
        }
        internal static async void Parar() { SpeechRecognizer r = _rec; _rec = null; if (r != null) try { await r.StopRecognitionAsync(); } catch (Exception) { } }

        internal static string Porque(Exception x)
        {
            uint h = (uint)x.HResult;
            return h == 0x80045509 ? Rocka.Lingua.T("O Windows quer que ligues os serviços de voz, em Definições, Privacidade, Voz.", "Windows wants the speech services on, in Settings, Privacy, Speech.")
                : x is UnauthorizedAccessException ? Rocka.Lingua.T("O microfone não está autorizado para o Latch. Abre a app e toca em “experimentar a voz”.", "The microphone is not allowed for Latch. Open the app and tap “try the voice”.")
                : Rocka.Lingua.T("Aqui não consigo ouvir. Usa os botões.", "I cannot hear from here. Use the buttons.");
        }

        internal static async Task DizerAsync(MediaElement to, string text)
        {
            using (SpeechSynthesizer s = new SpeechSynthesizer()) { VoiceInformation v = SpeechSynthesizer.AllVoices.FirstOrDefault(x => x.Language.StartsWith(Rocka.Lingua.T("pt", "en"), StringComparison.OrdinalIgnoreCase)); if (v != null) s.Voice = v; SpeechSynthesisStream a = await s.SynthesizeTextToStreamAsync(text); to.SetSource(a, a.ContentType); }
        }
    }
}
