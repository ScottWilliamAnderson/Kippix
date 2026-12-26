using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace KippixHelper
{
    /// <summary>
    /// The screensaver holds still (same picture, no drift) while another app is in front, the screen is off or the PC sleeps,
    /// then carries on. AmbientTick looks every 2 s, so quick focus changes pass by; Windows reports the screen and sleep.
    /// </summary>
    public partial class ThemeApi
    {
        private bool ambientPaused, ambientScreenOff, ambientSuspended, ambientDriftHeld;
        private TimeSpan? ambientDriftAt;
        private HwndSource ambientSource;
        private IntPtr ambientPowerNote;
        private static Guid sessionDisplayStatus = new Guid("2B84C20E-AD23-4DDF-93DB-05FFBD7EFCA5");

        [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr window, ref Guid setting, int flags);
        [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(IntPtr note);

        /// <summary>A window of Playnite's process is in front (IsActive can stay true behind another app).</summary>
        private static bool PlayniteOwnsForeground()
        {
            uint pid = 0;
            IntPtr fg = RunForegroundWindow();
            if (fg != IntPtr.Zero) RunWindowProcess(fg, out pid);
            return pid == runOwnPid;
        }

        private void AmbientPauseCheck()
        {
            if (!ambientOn) return;
            var w = Application.Current != null ? Application.Current.MainWindow : null;
            bool pause = ambientScreenOff || ambientSuspended || w == null || w.WindowState == WindowState.Minimized || !PlayniteOwnsForeground();
            if (pause) HoldAmbientDrift(w, true);   // (every look: WPF drops a hold sent as the drift begins)
            else if (ambientDriftHeld || ambientPaused) HoldAmbientDrift(w, false);
            if (pause == ambientPaused) return;
            ambientPaused = pause;
            if (ambientTimer != null && pause) ambientTimer.Stop();
            else if (ambientTimer != null && ambientFiles != null) ambientTimer.Start();
            Dbg("screensaver: " + (pause ? "held still" : "carries on"));
        }

        private void HoldAmbientDrift(Window w, bool hold)
        {
            try
            {
                var art = w != null ? UiTools.FindByName(w, "KX_AmbientArt") : null;
                if (art == null || art.Style == null) return;
                var st = art.RenderTransform as ScaleTransform;
                foreach (var begin in art.Style.Triggers.SelectMany(t => t.EnterActions).OfType<BeginStoryboard>().Where(b => b.Name == "KX_AmbientDrift"))
                {
                    if (hold)
                    {
                        double sx = st != null ? st.ScaleX : 1, sy = st != null ? st.ScaleY : 1;
                        TimeSpan? cur = null;
                        try { cur = begin.Storyboard.GetCurrentTime(art); } catch (Exception) { }
                        if (cur.HasValue) ambientDriftAt = cur.Value;
                        begin.Storyboard.Remove(art);   // Pause leaves WPF's TimeManager ticking; Remove stops it
                        if (st != null && !st.IsFrozen) { st.ScaleX = sx; st.ScaleY = sy; }
                        ambientDriftHeld = true;
                    }
                    else
                    {
                        ambientDriftHeld = false;
                        if (!settings.ReduceMotion)
                        {
                            begin.Storyboard.Begin(art, true);
                            if (ambientDriftAt.HasValue) begin.Storyboard.Seek(art, ambientDriftAt.Value, TimeSeekOrigin.BeginTime);
                            ambientDriftAt = null;
                        }
                    }
                }
            }
            catch (Exception) { }
        }

        private void AmbientPowerHook()
        {
            AmbientPowerUnhook();
            try
            {
                var w = Application.Current != null ? Application.Current.MainWindow : null;
                ambientSource = w != null ? PresentationSource.FromVisual(w) as HwndSource : null;
                if (ambientSource == null) return;
                ambientSource.AddHook(AmbientPowerMessage);
                ambientPowerNote = RegisterPowerSettingNotification(ambientSource.Handle, ref sessionDisplayStatus, 0);
            }
            catch (Exception) { }
        }

        private void AmbientPowerUnhook()
        {
            ambientPaused = ambientScreenOff = ambientSuspended = ambientDriftHeld = false;
            ambientDriftAt = null;
            try
            {
                if (ambientPowerNote != IntPtr.Zero) UnregisterPowerSettingNotification(ambientPowerNote);
                if (ambientSource != null) ambientSource.RemoveHook(AmbientPowerMessage);
            }
            catch (Exception) { }
            ambientPowerNote = IntPtr.Zero;
            ambientSource = null;
        }

        private IntPtr AmbientPowerMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != 0x218) return IntPtr.Zero;   // WM_POWERBROADCAST
            try
            {
                int what = wParam.ToInt32();
                if (what == 4) ambientSuspended = true;                             // PBT_APMSUSPEND
                else if (what == 7 || what == 0x12) ambientSuspended = false;       // PBT_APMRESUMESUSPEND / RESUMEAUTOMATIC
                else if (what == 0x8013 && lParam != IntPtr.Zero && (Guid)Marshal.PtrToStructure(lParam, typeof(Guid)) == sessionDisplayStatus)
                {
                    ambientScreenOff = Marshal.ReadInt32(lParam, 20) == 0;          // POWERBROADCAST_SETTING.Data: 0 off, 1 on, 2 dimmed
                    if (!ambientScreenOff) ambientSuspended = false;
                }
                else return IntPtr.Zero;
                AmbientPauseCheck();
            }
            catch (Exception) { }
            return IntPtr.Zero;
        }
    }
}
