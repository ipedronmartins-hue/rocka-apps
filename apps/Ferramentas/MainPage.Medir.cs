using System;
using Windows.Devices.Sensors;
using Windows.UI.Core;

namespace Ferramentas
{
    public sealed partial class MainPage
    {
        private Compass _compass; private Accelerometer _level; private double _heading = -1, _sx, _sy, _sz; private bool _first;

        // only while they are seen: the sensors cost battery
        private void StartSensors()
        {
            StopSensors(); _first = true; _heading = -1;
#if DEBUG
            if (Demo) { Point(48, MagnetometerAccuracy.High); Tilt(-.02, .01, -1); return; }
#endif
            try { _compass = Compass.GetDefault(); } catch (Exception) { }
            if (_compass == null) { CompassText.Text = "—"; CompassNote.Text = T("Este telemóvel não mostra a bússola às apps.", "This phone does not show its compass to apps."); }
            else { CompassNote.Text = T("à espera da bússola…", "waiting for the compass…"); _compass.ReportInterval = Math.Max(100, _compass.MinimumReportInterval); _compass.ReadingChanged += Compass_Reading; }
            try { _level = Accelerometer.GetDefault(); } catch (Exception) { }
            if (_level == null) { LevelText.Text = "—"; LevelNote.Text = T("Este telemóvel não mostra a inclinação às apps.", "This phone does not show its tilt to apps."); }
            else { _level.ReportInterval = Math.Max(50, _level.MinimumReportInterval); _level.ReadingChanged += Level_Reading; }
        }

        private void StopSensors()
        {
            if (_compass != null) { _compass.ReadingChanged -= Compass_Reading; try { _compass.ReportInterval = 0; } catch (Exception) { } _compass = null; }
            if (_level != null) { _level.ReadingChanged -= Level_Reading; try { _level.ReportInterval = 0; } catch (Exception) { } _level = null; }
        }

        private async void Compass_Reading(Compass s, CompassReadingChangedEventArgs e) { double h = e.Reading.HeadingTrueNorth ?? e.Reading.HeadingMagneticNorth; MagnetometerAccuracy how = e.Reading.HeadingAccuracy; try { await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => { if (_compass != null) Point(h, how); }); } catch (Exception) { } }
        private async void Level_Reading(Accelerometer s, AccelerometerReadingChangedEventArgs e) { AccelerometerReading r = e.Reading; try { await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => { if (_level != null) Tilt(r.AccelerationX, r.AccelerationY, r.AccelerationZ); }); } catch (Exception) { } }

        private void Point(double heading, MagnetometerAccuracy how)
        {
            // a little at a time, and by the short way round
            if (_heading < 0) _heading = heading; else { double d = ((heading - _heading) % 360 + 540) % 360 - 180; _heading = (_heading + d * .35 + 360) % 360; }
            Rose.Angle = -_heading; string[] names = T("norte,nordeste,leste,sudeste,sul,sudoeste,oeste,noroeste", "north,north-east,east,south-east,south,south-west,west,north-west").Split(',');
            CompassText.Text = (int)Math.Round(_heading) % 360 + "° " + names[Contas.Rumo(_heading)];
            CompassNote.Text = how == MagnetometerAccuracy.Unreliable || how == MagnetometerAccuracy.Approximate ? T("Pouco certa: faz um oito no ar com o telemóvel, longe de metais.", "Not very sure: draw an eight in the air with the phone, away from metal.") : T("para onde aponta o topo do telemóvel", "where the top of the phone points");
        }

        private void Tilt(double x, double y, double z)
        {
            double k = _first ? 1 : .2; _first = false; _sx += (x - _sx) * k; _sy += (y - _sy) * k; _sz += (z - _sz) * k; double bx, by, a = Contas.Inclinacao(_sx, _sy, _sz, out bx, out by);
            Bubble.X = bx * 62; Bubble.Y = by * 62; bool lying = a < 45 || a > 135; if (a > 135) a = 180 - a;
            LevelText.Text = (lying ? a : Math.Abs(Contas.Aresta(_sx, _sy))).ToString("0.0", Cult) + "°"; LevelNote.Text = lying ? T("deitado: quanto falta para ficar plano", "lying: how far from flat") : T("de pé: quanto o lado está torto", "standing: how far its side is off");
        }
    }
}
