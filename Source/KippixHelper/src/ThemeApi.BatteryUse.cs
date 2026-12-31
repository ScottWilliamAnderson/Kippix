using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace KippixHelper
{
    internal sealed class BatteryUse
    {
        private const double GapSeconds = 120, TimeSeconds = 300, WattSeconds = 60, LearnSeconds = 30;

        private readonly Dictionary<string, double> modeDraw = new Dictionary<string, double>(StringComparer.Ordinal);
        private DateTime last;
        private bool waiting;
        private double heldRemaining, heldDraw, timeDraw, timeAge, wattDraw, wattAge;

        public int Minutes { get; private set; }
        public int Watts { get; private set; }
        public bool HasReading { get { return last != DateTime.MinValue; } }
        public bool FastPoll { get { return last == DateTime.MinValue || waiting; } }

        public void Stop()
        {
            last = DateTime.MinValue;
            waiting = false;
            Minutes = Watts = 0;
        }

        public void Add(DateTime now, double remainingMwh, double fullMwh, double drawMw, string modeKey, double modeFallbackMw)
        {
            bool validCap = fullMwh >= 1000 && fullMwh <= 1000000 && remainingMwh >= 0 && remainingMwh <= fullMwh;
            bool validDraw = drawMw >= 1000 && drawMw <= 1000000;
            double seconds = (now - last).TotalSeconds;
            if (!(seconds > 0 && seconds <= GapSeconds))
            {
                // after sleep or a charger Windows repeats an old reading until the battery sends a new one
                waiting = true;
                last = now;
                heldRemaining = remainingMwh;
                heldDraw = drawMw;
                wattAge = 0;
                timeAge = 0;
                EstimateFromMode(remainingMwh, fullMwh, validCap, modeKey, modeFallbackMw);
                return;
            }
            if (waiting && remainingMwh == heldRemaining && drawMw == heldDraw)
            {
                EstimateFromMode(remainingMwh, fullMwh, validCap, modeKey, modeFallbackMw);
                return;
            }
            if (!validCap || !validDraw) return;
            bool firstFresh = waiting;
            waiting = false;
            last = now;
            double dt = firstFresh ? Math.Min(seconds, 8) : seconds;
            Average(ref timeDraw, ref timeAge, drawMw, dt, TimeSeconds);
            Average(ref wattDraw, ref wattAge, drawMw, dt, WattSeconds);
            if (timeAge >= LearnSeconds && !string.IsNullOrEmpty(modeKey)) modeDraw[modeKey] = timeDraw;
            // the last 2% can't be used: Windows hibernates there
            Minutes = Steady(firstFresh ? 0 : Minutes, (remainingMwh - fullMwh * 0.02) / timeDraw * 60);
            int nextW = (int)Math.Round(wattDraw / 1000);
            if (firstFresh || Watts == 0 || Math.Abs(wattDraw / 1000 - Watts) >= 1.5) Watts = nextW;
        }

        private void EstimateFromMode(double remainingMwh, double fullMwh, bool validCap, string modeKey, double fallbackMw)
        {
            double seed;
            if (string.IsNullOrEmpty(modeKey) || !modeDraw.TryGetValue(modeKey, out seed)) seed = fallbackMw;
            if (!validCap || seed < 1000) { Minutes = Watts = 0; return; }
            Minutes = Steady(0, (remainingMwh - fullMwh * 0.02) / seed * 60);
            Watts = (int)Math.Round(seed / 1000);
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
        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr active);
        [DllImport("powrprof.dll")]
        private static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);
        [DllImport("powrprof.dll", CharSet = CharSet.Unicode)]
        private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, IntPtr buf, ref uint size);
        [DllImport("kernel32.dll", EntryPoint = "LocalFree")]
        private static extern IntPtr PowerLocalFree(IntPtr h);
        private const int SystemBatteryState = 5;
        private static readonly Guid OverlayEfficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        private static readonly Guid OverlayPerformance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

        private readonly BatteryUse batteryUse = new BatteryUse();
        private volatile bool batteryUseBusy;
        private string batteryTimeText = "", batteryWattsText = "";
        private FrameworkElement batteryRoomEl, batteryRoomRightEl;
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

        internal static double EstimateModeMw(string schemeName, Guid overlay)
        {
            string n = (schemeName ?? "").ToLowerInvariant();
            if (n.IndexOf("turbo", StringComparison.Ordinal) >= 0 || n.IndexOf("ultimate", StringComparison.Ordinal) >= 0 || n.IndexOf("boost", StringComparison.Ordinal) >= 0) return 28000;
            if (n.IndexOf("silent", StringComparison.Ordinal) >= 0 || n.IndexOf("quiet", StringComparison.Ordinal) >= 0 || n.IndexOf("saver", StringComparison.Ordinal) >= 0 || n.IndexOf("eco", StringComparison.Ordinal) >= 0) return 11000;
            if (n.IndexOf("performance", StringComparison.Ordinal) >= 0 || n.IndexOf("high", StringComparison.Ordinal) >= 0) return 18000;
            if (overlay == OverlayEfficiency) return 11000;
            if (overlay == OverlayPerformance) return 18000;
            return 15000;
        }

        internal static void ReadPowerMode(out string modeKey, out double fallbackMw)
        {
            Guid scheme = Guid.Empty, overlay = Guid.Empty;
            string name = "";
            try
            {
                IntPtr p;
                if (PowerGetActiveScheme(IntPtr.Zero, out p) == 0 && p != IntPtr.Zero)
                {
                    scheme = (Guid)Marshal.PtrToStructure(p, typeof(Guid));
                    PowerLocalFree(p);
                }
                if (scheme != Guid.Empty)
                {
                    uint size = 0;
                    if (PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size) == 0 && size > 0 && size < 4096)
                    {
                        IntPtr buf = Marshal.AllocHGlobal((int)size);
                        try
                        {
                            if (PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buf, ref size) == 0)
                                name = Marshal.PtrToStringUni(buf) ?? "";
                        }
                        finally { Marshal.FreeHGlobal(buf); }
                    }
                }
            }
            catch (Exception) { }
            try { PowerGetEffectiveOverlayScheme(out overlay); } catch (Exception) { }
            modeKey = scheme.ToString("N") + ":" + overlay.ToString("N");
            fallbackMw = EstimateModeMw(name, overlay);
        }

        private void BatteryUseTick()
        {
            if (!batteryIsDevice || batteryCharging) { batteryUse.Stop(); ShowBatteryUse(); return; }
            int step = batteryUse.FastPoll ? (batteryUse.HasReading ? 2 : 1) : 8;
            if (batteryUseBusy || (step > 1 && ticks % step != 1)) return;
            batteryUseBusy = true;
            KippixShared.SafeWork.Queue(_ =>
            {
                try
                {
                    BatteryState s;
                    if (CallNtPowerInformation(SystemBatteryState, IntPtr.Zero, 0, out s, Marshal.SizeOf(typeof(BatteryState))) != 0 || s.AcOnLine != 0) return;
                    string modeKey; double fallbackMw;
                    ReadPowerMode(out modeKey, out fallbackMw);
                    OnUi(() => { batteryUse.Add(DateTime.UtcNow, s.RemainingCapacity, s.MaxCapacity, -(double)s.Rate, modeKey, fallbackMw); ShowBatteryUse(); });
                }
                finally { batteryUseBusy = false; }
            });
        }

        internal static bool HasRoomForBatteryUse(double barWidth, double leftWidth, double rightWidth, double font, bool shown, int extraMode, bool libraryOpen)
        {
            double extra = shown ? 0 : (extraMode == 2 ? 3.5 : extraMode == 1 ? 5.0 : 7.5) * font;
            double pad = libraryOpen ? 120 : 24;
            return leftWidth + rightWidth + extra + pad <= barWidth;
        }

        private bool RoomForBatteryUse()
        {
            if (!topBarOpen) return true;
            var win = Application.Current != null ? Application.Current.MainWindow : null;
            var left = win != null ? MasterFind(win, "KX_TopLeft") : null;
            var right = win != null ? MasterFind(win, "KX_TopRight") : null;
            var bar = left != null ? VisualTreeHelper.GetParent(left) as FrameworkElement : null;
            if (bar == null || bar.ActualWidth < 1) return true;
            if (!ReferenceEquals(left, batteryRoomEl))
            {
                batteryRoomEl = left;
                left.SizeChanged += (s, e) => { try { ShowBatteryUse(); } catch (Exception) { } };
            }
            if (right != null && !ReferenceEquals(right, batteryRoomRightEl))
            {
                batteryRoomRightEl = right;
                right.SizeChanged += (s, e) => { try { ShowBatteryUse(); } catch (Exception) { } };
            }
            object size = Application.Current.TryFindResource("KX_FontBar");
            double font = size is double ? (double)size : 26;
            bool shown = batteryTimeText.Length > 0 || batteryWattsText.Length > 0;
            double rightW = right != null && right.ActualWidth >= 1
                ? Math.Max(right.ActualWidth, right.DesiredSize.Width)
                : 64 * Shortcuts.Count(x => x.IsShown && !x.IsBattery && !x.IsClock) + 12 * font;
            return HasRoomForBatteryUse(bar.ActualWidth, left.ActualWidth, rightW, font, shown, BatteryExtraNow, LibraryOpen);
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
