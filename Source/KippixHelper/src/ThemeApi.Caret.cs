using System;
using System.Windows;
using System.Windows.Threading;

namespace KippixHelper
{
    /// <summary>
    /// The typing caret on the Search page and the on-screen keyboard: on and off every 550 ms from a timer (an animation drew 30
    /// frames a second for as long as the page was open), and solid with nothing running after about 10 s without typing.
    /// </summary>
    public partial class ThemeApi
    {
        private const int CaretBlinks = 18;   // × 550 ms

        private DispatcherTimer caretTimer;
        private int caretBlinks;
        public bool CaretOff { get; private set; }

        private bool CaretShown { get { return kbOpen || openPanel == "search"; } }

        /// <summary>Something was typed, or the page opened: solid now, then blinking again.</summary>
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
