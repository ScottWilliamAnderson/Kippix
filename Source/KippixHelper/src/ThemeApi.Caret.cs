using System;
using System.Windows;
using System.Windows.Threading;

namespace KippixHelper
{
    public partial class ThemeApi
    {
        private const int CaretBlinks = 18;

        private DispatcherTimer caretTimer;
        private int caretBlinks;
        public bool CaretOff { get; private set; }

        private bool CaretShown { get { return kbOpen || openPanel == "search"; } }

        private void CaretWake()
        {
            CaretSet(false);
            caretBlinks = 0;
            if (caretTimer != null) caretTimer.Stop();
            if (!CaretShown || ui == null) return;
            if (caretTimer == null)
            {
                caretTimer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(550) };
                caretTimer.Tick += (s, e) => CaretTick();
            }
            caretTimer.Start();
        }

        private void CaretTick()
        {
            var win = Application.Current != null ? Application.Current.MainWindow : null;
            bool blink = CaretShown && win != null && win.IsActive && ++caretBlinks < CaretBlinks;
            if (!blink) caretTimer.Stop();
            CaretSet(blink && !CaretOff);
        }

        private void CaretSet(bool off)
        {
            if (CaretOff == off) return;
            CaretOff = off;
            Notify("CaretOff");
        }
    }
}
