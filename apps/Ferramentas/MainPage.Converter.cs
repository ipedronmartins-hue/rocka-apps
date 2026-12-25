using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Ferramentas
{
    public sealed partial class MainPage
    {
        private const string Bank = "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml";
        private static readonly string[] Coins = { "EUR", "euros", "euros", "USD", "dólares dos EUA", "US dollars", "GBP", "libras", "pounds", "BRL", "reais", "Brazilian reais", "CHF", "francos suíços", "Swiss francs", "JPY", "ienes", "yen", "CAD", "dólares canadianos", "Canadian dollars", "AUD", "dólares australianos", "Australian dollars", "CNY", "yuans", "Chinese yuan", "PLN", "zlótis", "zloty", "SEK", "coroas suecas", "Swedish kronor", "NOK", "coroas norueguesas", "Norwegian kroner", "DKK", "coroas dinamarquesas", "Danish kroner", "CZK", "coroas checas", "Czech koruna", "HUF", "florins", "forints", "RON", "leus", "lei", "TRY", "liras turcas", "Turkish lira", "INR", "rupias", "rupees", "ZAR", "rands", "rand", "MXN", "pesos mexicanos", "Mexican pesos" };
        private Grandeza[] _kinds; private Grandeza _money; private bool _filling, _asking; private DateTime _day, _asked;
        private static string MoneyFile { get { return Path.Combine(ApplicationData.Current.LocalFolder.Path, "cambios.xml"); } }
        private static object Kept(string k) { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue(k, out v) ? v : null; }

        private void StartConvert()
        {
            _money = new Grandeza { Pt = "moedas", En = "money", Todas = new Unidade[0] }; _kinds = new[] { _money }.Concat(Contas.Grandezas).ToArray();
            SwapButton.Content = T("trocar as duas", "swap the two"); Amount.PlaceholderText = T("quanto", "how much"); Amount.Text = "1";
            try { if (File.Exists(MoneyFile)) TakeMoney(File.ReadAllText(MoneyFile)); } catch (Exception) { }
            _filling = true; foreach (Grandeza g in _kinds) Kinds.Items.Add(T(g.Pt, g.En)); object at = Kept("grandeza"); Kinds.SelectedIndex = at is int && (int)at >= 0 && (int)at < _kinds.Length ? (int)at : 0; _filling = false; FillUnits();
        }

        private Grandeza Kind { get { return _kinds[Math.Max(0, Kinds.SelectedIndex)]; } }

        private bool TakeMoney(string xml)
        {
            DateTime day; Dictionary<string, double> d = Contas.Cambios(xml, out day); if (d == null) return false; List<Unidade> all = new List<Unidade>();
            for (int i = 0; i < Coins.Length; i += 3) if (d.ContainsKey(Coins[i])) all.Add(new Unidade { Sinal = Coins[i], Pt = Coins[i + 1], En = Coins[i + 2], Vezes = 1 / d[Coins[i]] });
            foreach (string k in d.Keys.Where(k => all.All(u => u.Sinal != k)).OrderBy(k => k)) all.Add(new Unidade { Sinal = k, Pt = k, En = k, Vezes = 1 / d[k] });
            _money.Todas = all.ToArray(); _day = day; return true;
        }

        // once every few hours is enough: the bank writes one list a day
        private async void LoadMoney(bool asked)
        {
            if (_asking || Demo && _money.Todas.Length > 0 || !asked && (Kind != _money && _money.Todas.Length > 0 || DateTime.UtcNow - _asked < TimeSpan.FromHours(4))) return; _asking = true; Work();
            bool ok = false;
            try
            {
                using (CancellationTokenSource stop = new CancellationTokenSource(20000)) using (Windows.Web.Http.HttpClient h = new Windows.Web.Http.HttpClient())
                {
                    string xml = await h.GetStringAsync(new Uri(Bank)).AsTask(stop.Token);
                    if (ok = TakeMoney(xml)) { _asked = DateTime.UtcNow; if (Kind == _money) FillUnits(); try { File.WriteAllText(MoneyFile, xml); } catch (Exception) { } }
                }
            }
            catch (Exception ex) { Rocka.Falhas.Write("cambios", ex, "bank"); }
            finally { _asking = false; Work(); }
            if (!ok && Kind == _money) ResultNote.Text = _money.Todas.Length == 0 ? T("Não consegui buscar os câmbios. Vê se há internet e toca em ver outra vez.", "I could not fetch the rates. Check the internet and touch check again.") : ResultNote.Text + T(" Não consegui buscar outros mais novos.", " I could not fetch newer ones.");
        }

        private void Kinds_Changed(object sender, SelectionChangedEventArgs e) { if (_filling) return; ApplicationData.Current.LocalSettings.Values["grandeza"] = Kinds.SelectedIndex; FillUnits(); if (Kind == _money) LoadMoney(false); }

        private void FillUnits()
        {
            Grandeza g = Kind; _filling = true; FromUnit.Items.Clear(); ToUnit.Items.Clear();
            foreach (Unidade u in g.Todas) { string s = u.Sinal == u.Pt ? u.Sinal : T(u.Pt, u.En) + "  " + u.Sinal; FromUnit.Items.Add(s); ToUnit.Items.Add(s); }
            if (g.Todas.Length > 1)
            {
                string[] two = (Kept("u:" + g.Pt) as string ?? string.Empty).Split('|'); int a = Array.FindIndex(g.Todas, u => u.Sinal == two[0]), b = two.Length > 1 ? Array.FindIndex(g.Todas, u => u.Sinal == two[1]) : -1;
                FromUnit.SelectedIndex = a < 0 ? 0 : a; ToUnit.SelectedIndex = b < 0 ? 1 : b;
            }
            _filling = false; Work();
        }

        private void Unit_Changed(object sender, SelectionChangedEventArgs e) { if (_filling || FromUnit.SelectedIndex < 0 || ToUnit.SelectedIndex < 0) return; Grandeza g = Kind; ApplicationData.Current.LocalSettings.Values["u:" + g.Pt] = g.Todas[FromUnit.SelectedIndex].Sinal + "|" + g.Todas[ToUnit.SelectedIndex].Sinal; Work(); }
        private void Swap_Click(object sender, RoutedEventArgs e) { int a = FromUnit.SelectedIndex, b = ToUnit.SelectedIndex; if (a < 0 || b < 0) return; _filling = true; FromUnit.SelectedIndex = b; ToUnit.SelectedIndex = a; _filling = false; Unit_Changed(null, null); }
        private void Amount_Changed(object sender, TextChangedEventArgs e) { Work(); }

        private void Work()
        {
            if (_kinds == null || _filling) return; Grandeza g = Kind; double v;
            if (g == _money) ResultNote.Text = g.Todas.Length > 0 ? T("Câmbio de referência do Banco Central Europeu de ", "European Central Bank reference rate of ") + _day.ToString("d", Cult) + T(". Um banco ou uma casa de câmbio cobra sempre mais.", ". A bank or an exchange office always charges more.") : _asking ? T("a buscar os câmbios…", "fetching the rates…") : ResultNote.Text; else ResultNote.Text = string.Empty;
            if (FromUnit.SelectedIndex < 0 || ToUnit.SelectedIndex < 0 || !Contas.Ler(Amount.Text, Cult, out v)) { Result.Text = string.Empty; return; }
            Unidade to = g.Todas[ToUnit.SelectedIndex]; Result.Text = Contas.Mostrar(Contas.Converter(v, g.Todas[FromUnit.SelectedIndex], to), Cult, g == _money) + " " + to.Sinal;
        }
    }
}
