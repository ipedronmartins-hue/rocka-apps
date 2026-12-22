using System.Collections.Generic;

namespace Insta10.ProtocolProbe.Feed
{
    public sealed class InstagramCommentsPage
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public string NextMaxId { get; set; }
        public string NextMinId { get; set; }
        public IList<InstagramComment> Comments { get; set; } = new List<InstagramComment>();
        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }
        public bool HasNextPage
        {
            get { return !string.IsNullOrWhiteSpace(NextMaxId) || !string.IsNullOrWhiteSpace(NextMinId); }
        }
    }
}
