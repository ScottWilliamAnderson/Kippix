using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace KippixHelper
{
    internal sealed class BatteryUse
    {
        private const double GapSeconds = 120, SettleSeconds = 60, TimeSeconds = 300, WattSeconds = 60;

        private DateTime last;
        private bool waiting;
        private double heldRemaining, heldDraw, timeDraw, timeAge, wattDraw, wattAge;

        public int Minutes { get; private set; }
        public int Watts { get; private set; }

        public void Stop()
        {
            last = DateTime.MinValue;
            Minutes = Watts = 0;
        }

        public void Add(DateTime now, double remainingMwh, double fullMwh, double drawMw)
        {
            double seconds = (now - last).TotalSeconds;
            if (!(seconds > 0 && seconds <= GapSeconds))
            {
                // after sleep or a charger Windows repeats an old reading until the battery sends a new one
                waiting = true;
                last = now;
                heldRemaining = remainingMwh;
                heldDraw = drawMw;
                wattAge = 0;
                timeAge = Math.Min(timeAge, SettleSeconds);
                Minutes = Watts = 0;
                return;
            }
            if (waiting && remainingMwh == heldRemaining && drawMw == heldDraw) return;
            if (drawMw < 1000 || drawMw > 1000000 || fullMwh > 1000000 || remainingMwh > fullMwh) return;
            waiting = false;
            last = now;
            Average(ref timeDraw, ref timeAge, drawMw, seconds, TimeSeconds);
            Average(ref wattDraw, ref wattAge, drawMw, seconds, WattSeconds);
            if (timeAge < SettleSeconds) return;
            // the last 2% can't be used: Windows hibernates there
            Minutes = Steady(Minutes, (remainingMwh - fullMwh * 0.02) / timeDraw * 60);
            if (Watts == 0 || Math.Abs(wattDraw / 1000 - Watts) >= 1.5) Watts = (int)Math.Round(wattDraw / 1000);
        }

        private static void Average(ref double mean, ref double age, double value, double seconds, double span)
        {
            age += seconds;
            mean += (value - mean) * Math.Max(seconds / age, 1 - Math.Exp(-seconds / span));
        }

        private static int Step(double minutes) { return minutes < 30 ? 5 : minutes < 120 ? 10 : minutes < 240 ? 15 : 30; }

        private static int Steady(int shown, double minutes)
        {
            int step = Step(minutes);
            int down = Math.Max(5, (int)(minutes / step) * step);
            return shown == 0 || down < shown || minutes >= shown + 1.5 * Step(shown) ? down : shown;
        }
    }

    public partial class ThemeApi
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BatteryState
        {
            public byte AcOnLine, BatteryPresent, Charging, Discharging, Spare1, Spare2, Spare3, Tag;
            public uint MaxCapacity, RemainingCapacity;
            public int Rate;
            public uint EstimatedTime, DefaultAlert1, DefaultAlert2;
        }

        [DllImport("powrprof.dll")]
        private static extern uint CallNtPowerInformation(int level, IntPtr input, int inputSize, out BatteryState output, int outputSize);
        private const int SystemBatteryState = 5;

        private readonly BatteryUse batteryUse = new BatteryUse();
        private volatile bool batteryUseBusy;
        private string batteryTimeText = "", batteryWattsText = "";
        private FrameworkElement batteryRoomEl;
        private ICommand cycleBatteryExtraCommand;

        public string BatteryTimeText { get { return batteryTimeText; } }
        public string BatteryWattsText { get { return batteryWattsText; } }

        public bool BatteryExtraShown { get { return settings.PinBattery && batteryIsDevice && !settings.ShortcutsVertical; } }

        private int BatteryExtraNow { get { return Math.Max(0, Math.Min(3, settings.BatteryExtra)); } }
        public string BatteryExtraText
        {
            get
            {
                switch (BatteryExtraNow)
                {
                    case 1: return Loc("LOC_KX_BatteryExtraTime", "Time left");
                    case 2: return Loc("LOC_KX_BatteryExtraWatts", "Watts");
                    case 3: return Loc("LOC_KX_BatteryExtraNone", "Nothing");
                }
                return Loc("LOC_KX_BatteryExtraBoth", "Both");
            }
        }
        public string BatteryExtraTextNext { get { return NextText(settings.BatteryExtra, (BatteryExtraNow + 1) % 4, v => settings.BatteryExtra = v, () => BatteryExtraText); } }

        public ICommand CycleBatteryExtraCommand
        {
            get
            {
                if (cycleBatteryExtraCommand == null) cycleBatteryExtraCommand = new RelayCommand(_ =>
                {
                    settings.BatteryExtra = (BatteryExtraNow + 1) % 4;
                    SaveSettings();
                    PlaySound("move");
                    Notify("BatteryExtraText");
                    ShowBatteryUse();
                });
                return cycleBatteryExtraCommand;
            }
        }

        private void BatteryUseTick()
        {
            if (!batteryIsDevice || batteryCharging) { batteryUse.Stop(); ShowBatteryUse(); return; }
            if (batteryUseBusy || ticks % 8 != 1) return;
            batteryUseBusy = true;
            KippixShared.SafeWork.Queue(_ =>
            {
                try
                {
                    BatteryState s;
                    if (CallNtPowerInformation(SystemBatteryState, IntPtr.Zero, 0, out s, Marshal.SizeOf(typeof(BatteryState))) != 0 || s.AcOnLine != 0) return;
                    OnUi(() => batteryUse.Add(DateTime.UtcNow, s.RemainingCapacity, s.MaxCapacity, -(double)s.Rate));
                }
                finally { batteryUseBusy = false; }
            });
        }

        private bool RoomForBatteryUse()
        {
            if (!topBarOpen) return true;
            var win = Application.Current != null ? Application.Current.MainWindow : null;
            var left = win != null ? MasterFind(win, "KX_TopLeft") : null;
            var bar = left != null ? VisualTreeHelper.GetParent(left) as FrameworkElement : null;
            if (bar == null || bar.ActualWidth < 1) return true;
            if (!ReferenceEquals(left, batteryRoomEl))
            {
                batteryRoomEl = left;
                left.SizeChanged += (s, e) => { try { ShowBatteryUse(); } catch (Exception) { } };
            }
            object size = Application.Current.TryFindResource("KX_FontBar");
            double needed = (LibraryOpen ? 40 : 20) * (size is double ? (double)size : 26);
            return bar.ActualWidth - left.ActualWidth - 64 * Shortcuts.Count(x => x.IsShown && !x.IsBattery && !x.IsClock) >= needed;
        }

        private void ShowBatteryUse()
        {
            int what = batteryIsDevice && !batteryCharging && !settings.ShortcutsVertical ? BatteryExtraNow : 3;
            // the open bar can be too full for these: they would push the clock off the screen
            if (what < 3 && !RoomForBatteryUse()) what = 3;
            int m = what <= 1 ? batteryUse.Minutes : 0, w = what == 0 || what == 2 ? batteryUse.Watts : 0;
            string time = m == 0 ? "" : m < 60 ? string.Format(Loc("LOC_KX_BarMin", "{0}m"), m) : string.Format(Loc("LOC_KX_BarHoursMin", "{0}h {1:00}m"), m / 60, m % 60);
            string watts = w == 0 ? "" : string.Format(Loc("LOC_KX_BarWatts", "{0}W"), w);
            if (time != batteryTimeText) { batteryTimeText = time; Notify("BatteryTimeText"); }
            if (watts != batteryWattsText) { batteryWattsText = watts; Notify("BatteryWattsText"); }
        }
    }
}
