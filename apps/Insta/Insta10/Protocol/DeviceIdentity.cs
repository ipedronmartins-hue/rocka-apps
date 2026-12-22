namespace Insta10.ProtocolProbe.Protocol
{
    public sealed class DeviceIdentity
    {
        public string DeviceGuid { get; set; }
        public string PhoneId { get; set; }
        public string FamilyDeviceId { get; set; }
        public string AdvertisingId { get; set; }
        public string AndroidId { get; set; }

        public string ToDisplayString()
        {
            return "Device GUID: " + DeviceGuid + "\n" +
                   "Phone ID: " + PhoneId + "\n" +
                   "Family ID: " + FamilyDeviceId + "\n" +
                   "Android ID: " + AndroidId + "\n" +
                   "Ad ID: " + AdvertisingId;
        }
    }
}
