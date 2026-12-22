namespace Insta10.ProtocolProbe.Feed
{
    public sealed class InstagramActionResult
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public InstagramComment Comment { get; set; }
        public bool IsSuccess
        {
            get
            {
                return StatusCode >= 200 && StatusCode < 300 &&
                       (string.IsNullOrWhiteSpace(Status) || Status == "ok");
            }
        }

        public string ToSafeLog(string action)
        {
            var text = action + ": HTTP " + StatusCode + " | " + (IsSuccess ? "OK" : "falhou");
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            return text;
        }
    }
}
