using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using GameReaderCommon;
using SimHub.Plugins;

namespace RaceRig.SimHub
{
    internal sealed class LiveTelemetry
    {
        private sealed class Snapshot
        {
            internal readonly string Frame;
            internal readonly long ReceivedAt;
            internal Snapshot(string frame, long receivedAt) { Frame = frame; ReceivedAt = receivedAt; }
        }

        private volatile Snapshot latest;
        private long captureAt;

        internal void Capture(PluginManager manager, ref GameData data)
        {
            if (!data.GameRunning || data.NewData == null)
            {
                latest = null;
                return;
            }
            long now = Stopwatch.GetTimestamp();
            if (now < captureAt) return;
            captureAt = now + Stopwatch.Frequency / 10;

            try
            {
                var source = data.NewData;
                string shift = Rpm(Property(manager, "DataCorePlugin.GameRawData.SessionData.DriverInfo.DriverCarSLShiftRPM"), true);
                if (shift.Length == 0) shift = Rpm(source.MaxRpm, true);
                string[] fields = {
                    Session(Property(manager, "DataCorePlugin.GameData.NewData.SessionTypeName")),
                    Text(Property(manager, "DataCorePlugin.GameRawData.Telemetry.SessionNum")),
                    Positive(Property(manager, "DataCorePlugin.GameData.NewData.Position")),
                    Positive(Property(manager, "DataCorePlugin.GameData.NewData.CurrentLap")),
                    LapTime(Property(manager, "DataCorePlugin.GameData.NewData.SessionTimeLeft")),
                    Fuel(Property(manager, "DataCorePlugin.GameData.NewData.Fuel")), "", "", "",
                    LapTime(Property(manager, "DataCorePlugin.GameData.NewData.CurrentLapTime")),
                    LapTime(Property(manager, "DataCorePlugin.GameData.NewData.BestLapTime")),
                    LapTime(Property(manager, "DataCorePlugin.GameData.NewData.LastLapTime")),
                    "", "", "", "", "", FormatGear(source.Gear), Rpm(source.Rpms, false), shift
                };
                latest = new Snapshot("RR2|" + string.Join("|", fields), now);
            }
            catch (Exception)
            {
                // A game can replace its telemetry between updates; let the display expire.
                latest = null;
            }
        }

        internal string Read()
        {
            Snapshot sample = latest;
            return sample != null && Stopwatch.GetTimestamp() - sample.ReceivedAt < Stopwatch.Frequency / 2
                ? sample.Frame : null;
        }

        private static object Property(PluginManager manager, string name)
        {
            try { return manager.GetPropertyValue(name); }
            catch (Exception) { return null; }
        }

        private static string Text(object value)
        {
            string input = Convert.ToString(value, CultureInfo.InvariantCulture);
            var clean = new StringBuilder(16);
            foreach (char ch in input)
            {
                if (clean.Length == 16) break;
                clean.Append(ch >= ' ' && ch <= '~' && ch != '|' ? ch : ' ');
            }
            return clean.ToString().Trim();
        }

        private static string Session(object value)
        {
            string name = Text(value).ToLowerInvariant();
            if (name.Contains("qual")) return "qualifying";
            if (name.Contains("pract") || name.Contains("warm")) return "practice";
            return name.Contains("race") ? "race" : "";
        }

        private static string FormatGear(object value)
        {
            string gear = Text(value).ToUpperInvariant();
            if (gear == "R" || gear == "-1") return "R";
            if (gear == "N" || gear == "0") return "N";
            int number;
            return int.TryParse(gear, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0 && number <= 99
                ? number.ToString(CultureInfo.InvariantCulture) : "";
        }

        private static bool TryNumber(object value, out double result)
        {
            return double.TryParse(Text(value), NumberStyles.Float, CultureInfo.InvariantCulture, out result) &&
                !double.IsNaN(result) && !double.IsInfinity(result);
        }

        private static string Rpm(object value, bool positive)
        {
            double number;
            return TryNumber(value, out number) && number >= (positive ? 1 : 0) && number <= 100000
                ? number.ToString("0", CultureInfo.InvariantCulture) : "";
        }

        private static string Positive(object value)
        {
            double number;
            return TryNumber(value, out number) && number >= 1 ? Text(number.ToString("0", CultureInfo.InvariantCulture)) : "";
        }

        private static string Fuel(object value)
        {
            double number;
            return TryNumber(value, out number) && number >= 0 ? Text(number.ToString("0.0", CultureInfo.InvariantCulture) + " L") : "";
        }

        private static string LapTime(object value)
        {
            if (!(value is TimeSpan)) return "";
            var time = (TimeSpan)value;
            if (time <= TimeSpan.Zero) return "";
            return Text(string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}.{2:000}",
                (int)time.TotalMinutes, time.Seconds, time.Milliseconds));
        }
    }
}
