using System;
using System.Collections.Generic;
using System.Text;

namespace Insta10.ProtocolProbe.Protocol
{
    public sealed class ProbeResult
    {
        public string Name { get; set; }
        public Uri Uri { get; set; }
        public uint StatusCode { get; set; }
        public string ReasonPhrase { get; set; }
        public TimeSpan Elapsed { get; set; }
        public string BodyPreview { get; set; }
        public IList<string> CookieNames { get; set; } = new List<string>();

        public string ToSafeLog()
        {
            var sb = new StringBuilder();
            sb.Append(Name).Append(": HTTP ").Append(StatusCode).Append(' ').Append(ReasonPhrase)
              .Append(" em ").Append((int)Elapsed.TotalMilliseconds).Append(" ms");
            if (CookieNames.Count > 0)
                sb.Append(" | cookies: ").Append(string.Join(", ", CookieNames));
            if (!string.IsNullOrWhiteSpace(BodyPreview))
                sb.Append("\nResposta: ").Append(BodyPreview);
            return sb.ToString();
        }
    }
}
