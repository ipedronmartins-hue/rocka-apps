using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Power;
using Windows.Networking.Connectivity;
using Windows.Storage;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Ferramentas
{
    /// <summary>One thing about the phone. Touched, it opens the place in the settings where it is changed.</summary>
    public sealed class Facto
    {
        internal string Onde;
        public string Nome { get; internal set; } public string Valor { get; internal set; } public string Nota { get; internal set; } public double Parte { get; internal set; } = -1;
        public Visibility NotaVe { get { return string.IsNullOrEmpty(Nota) ? Visibility.Collapsed : Visibility.Visible; } } public Visibility ParteVe { get { return Parte < 0 ? Visibility.Collapsed : Visibility.Visible; } }
        public override string ToString() { return Nome + ", " + Valor + ", " + Nota; }
    }

    public sealed partial class MainPage
    {
        private int _factsTurn;

        private async void LoadFacts()
        {
            int turn = ++_factsTurn; Func<Task<Facto>>[] all = { BatteryAsync, DiskAsync, CardAsync, NetworkAsync, () => UsedAsync(false), () => UsedAsync(true), SystemAsync };
#if DEBUG
            if (Demo) { Facts.ItemsSource = Provas(); return; }
#endif
            List<Facto> got = new List<Facto>();
            foreach (Func<Task<Facto>> f in all)
            {
                Facto x = null; try { x = await f(); } catch (Exception ex) { Rocka.Falhas.Write("factos", ex, "one"); }   // what the phone does not tell is left out
                if (turn != _factsTurn) return; if (x != null) got.Add(x);
                if (Facts.ItemsSource == null || f == all[all.Length - 1]) Facts.ItemsSource = got.ToList();
            }
        }

        private async void Fact_Click(object sender, ItemClickEventArgs e) { Facto f = (Facto)e.ClickedItem; if (f.Onde != null) try { await Launcher.LaunchUriAsync(new Uri(f.Onde)); } catch (Exception) { } }

        private static Task<Facto> BatteryAsync()
        {
            BatteryReport b = Battery.AggregateBattery.GetReport(); int? full = b.FullChargeCapacityInMilliwattHours, left = b.RemainingCapacityInMilliwattHours, design = b.DesignCapacityInMilliwattHours, rate = b.ChargeRateInMilliwatts;
            int pc = Windows.System.Power.PowerManager.RemainingChargePercent; List<string> note = new List<string>();
            note.Add(b.Status == Windows.System.Power.BatteryStatus.Charging ? T("a carregar", "charging") : Windows.System.Power.PowerManager.PowerSupplyStatus != Windows.System.Power.PowerSupplyStatus.NotPresent ? T("ligado à corrente", "plugged in") : T("a gastar", "in use"));
            if (b.Status == Windows.System.Power.BatteryStatus.Discharging) { TimeSpan t = Windows.System.Power.PowerManager.RemainingDischargeTime; if (t.TotalMinutes > 1 && t.TotalDays < 10) note.Add(T("dá para cerca de ", "around ") + (t.TotalHours >= 1 ? (int)t.TotalHours + " h" : (int)t.TotalMinutes + " min") + T("", " left")); }
            if (rate.HasValue && rate.Value != 0 && Math.Abs(rate.Value) < 60000) note.Add((Math.Abs(rate.Value) / 1000.0).ToString("0.0", Cult) + " W");
            // many phones answer the same number for both: then nothing is known about its wear
            if (full > 0 && design > 0 && full != design && full.Value < design.Value * 1.3) note.Add(T("guarda ", "holds ") + Math.Min(100, full.Value * 100 / design.Value) + T(" % do que guardava em nova", "% of what it held when new"));
            return Task.FromResult(new Facto { Nome = T("bateria", "battery"), Valor = pc + " %", Parte = pc, Nota = string.Join(" · ", note), Onde = "ms-settings:batterysaver" });
        }

        private static async Task<Facto> SpaceAsync(StorageFolder f, string name)
        {
            IDictionary<string, object> p = await f.Properties.RetrievePropertiesAsync(new[] { "System.FreeSpace", "System.Capacity" }); object a, b; if (!p.TryGetValue("System.FreeSpace", out a) || !p.TryGetValue("System.Capacity", out b) || !(a is ulong) || !(b is ulong) || (ulong)b == 0) return null;
            double free = (ulong)a, all = (ulong)b; return new Facto { Nome = name, Valor = Contas.Tamanho(free, Cult) + T(" livres", " free"), Parte = Math.Max(0, Math.Min(100, 100 - free * 100 / all)), Nota = T("de ", "of ") + Contas.Tamanho(all, Cult), Onde = "ms-settings:storagesense" };
        }
        private static Task<Facto> DiskAsync() { return SpaceAsync(ApplicationData.Current.LocalFolder, T("espaço no telemóvel", "space on the phone")); }
        private static async Task<Facto> CardAsync() { StorageFolder c = (await KnownFolders.RemovableDevices.GetFoldersAsync()).FirstOrDefault(); return c == null ? null : await SpaceAsync(c, T("cartão de memória", "memory card")); }

        private static Task<Facto> NetworkAsync()
        {
            ConnectionProfile p = NetworkInformation.GetInternetConnectionProfile(); if (p == null) return Task.FromResult(new Facto { Nome = T("rede", "network"), Valor = T("sem internet", "no internet"), Onde = "ms-settings:network-wifi" });
            bool cell = p.IsWwanConnectionProfile; string ip = NetworkInformation.GetHostNames().Where(h => h.Type == Windows.Networking.HostNameType.Ipv4 && h.IPInformation != null && p.NetworkAdapter != null && h.IPInformation.NetworkAdapter.NetworkAdapterId == p.NetworkAdapter.NetworkAdapterId).Select(h => h.CanonicalName).FirstOrDefault();
            List<string> note = new List<string>(); note.Add(cell ? T("dados móveis", "mobile data") : "Wi-Fi"); byte? bars = p.GetSignalBars(); if (bars.HasValue) note.Add(T("sinal ", "signal ") + bars.Value + T(" de 5", " of 5")); if (ip != null) note.Add(ip);
            return Task.FromResult(new Facto { Nome = T("rede", "network"), Valor = p.ProfileName, Nota = string.Join(" · ", note), Onde = cell ? "ms-settings:network-cellular" : "ms-settings:network-wifi" });
        }

        private static async Task<Facto> UsedAsync(bool cell)
        {
            DateTimeOffset now = DateTimeOffset.Now, from = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, now.Offset); double down = 0, up = 0; bool any = false;
            foreach (ConnectionProfile p in NetworkInformation.GetConnectionProfiles().Where(p => cell ? p.IsWwanConnectionProfile : p.IsWlanConnectionProfile))
                try { foreach (NetworkUsage u in await p.GetNetworkUsageAsync(from, now, DataUsageGranularity.Total, new NetworkUsageStates { Roaming = TriStates.DoNotCare, Shared = TriStates.DoNotCare })) { down += u.BytesReceived; up += u.BytesSent; any = true; } } catch (Exception) { }
            return any ? new Facto { Nome = cell ? T("dados móveis este mês", "mobile data this month") : T("Wi-Fi este mês", "Wi-Fi this month"), Valor = Contas.Tamanho(down + up, Cult), Nota = T("recebidos ", "received ") + Contas.Tamanho(down, Cult) + T(" · enviados ", " · sent ") + Contas.Tamanho(up, Cult), Onde = "ms-settings:datausage" } : null;
        }

        private static Task<Facto> SystemAsync()
        {
            var d = new Windows.Security.ExchangeActiveSyncProvisioning.EasClientDeviceInformation(); ulong v; ulong.TryParse(Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamilyVersion, out v); TimeSpan on = TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount));   // goes round after 49 days
            return Task.FromResult(new Facto { Nome = T("telemóvel", "phone"), Valor = (d.SystemManufacturer + " " + d.SystemProductName).Trim(), Nota = "Windows " + (v >> 48) + "." + (v >> 32 & 0xFFFF) + "." + (v >> 16 & 0xFFFF) + "." + (v & 0xFFFF) + T(" · ligado há ", " · on for ") + (on.TotalDays >= 1 ? (int)on.TotalDays + " d " : string.Empty) + on.Hours + " h", Onde = "ms-settings:about" });
        }

#if DEBUG
        private static List<Facto> Provas()
        {
            return new List<Facto> { new Facto { Nome = T("bateria", "battery"), Valor = "72 %", Parte = 72, Nota = T("a gastar · dá para cerca de 9 h · 1,2 W", "in use · about 9 h left · 1.2 W") }, new Facto { Nome = T("espaço no telemóvel", "space on the phone"), Valor = T("5,4 GB livres", "5.4 GB free"), Parte = 58, Nota = T("de 12,9 GB", "of 12.9 GB") }, new Facto { Nome = T("rede", "network"), Valor = "Casa", Nota = "Wi-Fi · " + T("sinal 4 de 5", "signal 4 of 5") + " · 192.168.1.20" }, new Facto { Nome = T("Wi-Fi este mês", "Wi-Fi this month"), Valor = "3,1 GB", Nota = T("recebidos 2,8 GB · enviados 312 MB", "received 2.8 GB · sent 312 MB") }, new Facto { Nome = T("telemóvel", "phone"), Valor = "MicrosoftMDG RM-1104", Nota = "Windows 10.0.15254.603" + T(" · ligado há 3 d 4 h", " · on for 3 d 4 h") } };
        }
#endif
    }
}
