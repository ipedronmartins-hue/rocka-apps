using System;
using System.Collections.Generic;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Foundation.Collections;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;

namespace Clipe.Efeitos
{
    /// <summary>
    /// The look of a clip, frame by frame, on the graphics chip (Win2D), plus a fade from and to black at the clip's ends
    /// (fadeIn / fadeOut seconds; "length" is the clip's length after its cut, "start" where the cut begins in the file).
    /// </summary>
    public sealed class VideoLook : IBasicVideoEffect
    {
        private CanvasDevice _device;
        private IPropertySet _set;

        public bool IsReadOnly { get { return false; } }
        public MediaMemoryTypes SupportedMemoryTypes { get { return MediaMemoryTypes.Gpu; } }
        public bool TimeIndependent { get { return false; } }

        public IReadOnlyList<VideoEncodingProperties> SupportedEncodingProperties
        {
            get
            {
                VideoEncodingProperties p = new VideoEncodingProperties { Subtype = "ARGB32" };
                return new List<VideoEncodingProperties> { p };
            }
        }

        public void SetProperties(IPropertySet configuration) { _set = configuration; }

        public void SetEncodingProperties(VideoEncodingProperties encodingProperties, IDirect3DDevice device)
        {
            if (_device != null) _device.Dispose();
            _device = CanvasDevice.CreateFromDirect3D11Device(device);
        }

        public void ProcessFrame(ProcessVideoFrameContext context)
        {
            using (CanvasBitmap input = CanvasBitmap.CreateFromDirect3D11Surface(_device, context.InputFrame.Direct3DSurface))
            using (CanvasRenderTarget output = CanvasRenderTarget.CreateFromDirect3D11Surface(_device, context.OutputFrame.Direct3DSurface))
            using (CanvasDrawingSession ds = output.CreateDrawingSession())
            {
                ICanvasImage img = Look.ApplySet(input, _set);
                double dark = Darkness(context);
                if (dark > 0.001)
                {
                    float k = (float)(1 - dark);
                    img = new ColorMatrixEffect { Source = img, ColorMatrix = new Matrix5x4 { M11 = k, M22 = k, M33 = k, M44 = 1 } };
                }
                ds.Clear(Windows.UI.Colors.Black);
                ds.DrawImage(img);
            }
        }

        // how dark this frame is: 1 at the very start or end of a faded clip, 0 in between
        private double Darkness(ProcessVideoFrameContext context)
        {
            double fadeIn = Look.D(_set, "fadeIn", 0), fadeOut = Look.D(_set, "fadeOut", 0);
            if (fadeIn <= 0 && fadeOut <= 0) return 0;
            TimeSpan? rel = context.InputFrame.RelativeTime;
            if (!rel.HasValue) return 0;
            double t = rel.Value.TotalSeconds - Look.D(_set, "start", 0);
            double length = Look.D(_set, "length", 0);
            double d = 0;
            if (fadeIn > 0 && t < fadeIn) d = Math.Max(d, 1 - Math.Max(0, t) / fadeIn);
            if (fadeOut > 0 && length > 0 && t > length - fadeOut) d = Math.Max(d, 1 - Math.Max(0, length - t) / fadeOut);
            return Math.Max(0, Math.Min(1, d));
        }

        public void Close(MediaEffectClosedReason reason)
        {
            if (_device != null) { _device.Dispose(); _device = null; }
        }

        public void DiscardQueuedFrames() { }
    }
}
