using System;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Foundation.Collections;

namespace Clipe.Efeitos
{
    /// <summary>
    /// The looks of Clipe, drawn by Win2D on the graphics chip: the same for a photo and for every frame of a video.
    /// Filter 0 is none; "amount" (0..1) mixes the filter with the picture as it was; then light, contrast, colour and warmth.
    /// </summary>
    public sealed class Look
    {
        internal const int Count = 11;

        public static ICanvasImage Apply(ICanvasImage source, int filter, double amount, double light, double contrast, double saturation, double warmth)
        {
            ICanvasImage img = source;
            if (filter > 0 && amount > 0)
            {
                ICanvasImage f = Filter(source, filter);
                img = amount >= 0.999 ? f : new CrossFadeEffect { Source1 = f, Source2 = source, CrossFade = (float)amount };
            }
            if (Math.Abs(light) > 0.01) img = new ExposureEffect { Source = img, Exposure = (float)Math.Max(-2, Math.Min(2, light)) };
            if (Math.Abs(contrast) > 0.01) img = new ContrastEffect { Source = img, Contrast = (float)Math.Max(-1, Math.Min(1, contrast)) };
            if (Math.Abs(saturation - 1) > 0.01) img = new SaturationEffect { Source = img, Saturation = (float)Math.Max(0, Math.Min(2, saturation)) };
            if (Math.Abs(warmth) > 0.01) img = new TemperatureAndTintEffect { Source = img, Temperature = (float)Math.Max(-1, Math.Min(1, warmth)) };
            return img;
        }

        /// <summary>The same, with the settings in a property set (keys filter, amount, light, contrast, sat, warm).</summary>
        public static ICanvasImage ApplySet(ICanvasImage source, IPropertySet p)
        {
            return Apply(source, (int)D(p, "filter", 0), D(p, "amount", 1), D(p, "light", 0), D(p, "contrast", 0), D(p, "sat", 1), D(p, "warm", 0));
        }

        internal static double D(IPropertySet p, string key, double fallback)
        {
            object v;
            if (p == null || !p.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToDouble(v); } catch (Exception) { return fallback; }
        }

        private static ICanvasImage Filter(ICanvasImage s, int filter)
        {
            switch (filter)
            {
                case 1: return new ContrastEffect { Source = new SaturationEffect { Source = s, Saturation = 1.5f }, Contrast = 0.15f };          // vivo
                case 2: return new TemperatureAndTintEffect { Source = s, Temperature = 0.45f, Tint = 0.05f };                                    // quente
                case 3: return new TemperatureAndTintEffect { Source = s, Temperature = -0.45f };                                                 // frio
                case 4: return new ContrastEffect { Source = new GrayscaleEffect { Source = s }, Contrast = 0.15f };                                // preto e branco
                case 5: return new SepiaEffect { Source = s, Intensity = 0.85f };                                                                  // sépia
                case 6: return Faded(new SaturationEffect { Source = s, Saturation = 0.6f }, 0.12f);                                               // desbotado
                case 7: return new ContrastEffect { Source = s, Contrast = 0.55f };                                                                // contraste
                case 8: return new VignetteEffect { Source = s, Amount = 0.6f, Curve = 0.5f };                                                     // vinheta
                case 9: return new SharpenEffect { Source = s, Amount = 4f, Threshold = 0f };                                                       // nítido
                case 10: return new VignetteEffect { Source = Faded(new SepiaEffect { Source = new TemperatureAndTintEffect { Source = s, Temperature = 0.3f }, Intensity = 0.35f }, 0.08f), Amount = 0.45f }; // retro
                default: return s;
            }
        }

        // blacks lifted: the washed look of old prints
        private static ICanvasImage Faded(ICanvasImage s, float lift)
        {
            float k = 1 - lift;
            return new ColorMatrixEffect
            {
                Source = s,
                ColorMatrix = new Matrix5x4
                {
                    M11 = k, M22 = k, M33 = k, M44 = 1,
                    M51 = lift, M52 = lift, M53 = lift
                }
            };
        }
    }
}
