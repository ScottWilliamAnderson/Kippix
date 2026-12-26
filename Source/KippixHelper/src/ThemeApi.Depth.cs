using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace KippixHelper
{
    /// <summary>
    /// Home settings › Background › MOTION › Depth (Look and feel until r14): the home background (KX_BgLayers in Main.xaml: the art, your picture, the live background) sits
    /// a little "behind" the screen. It's zoomed to 1.04 so its edges never show, drifts very slowly by itself, and shifts a few
    /// pixels the other way when you move (D-pad, stick or arrow keys), then eases back. Strength Off / Low / Medium / High.
    /// Cheap: one TransformGroup on one element, animated by WPF (30 fps). Off with Reduce motion and while a game runs; the drift
    /// holds still while the home screen is covered or Playnite isn't in front (DriftCovered, from LiveTick).
    /// </summary>
    public partial class ThemeApi
    {
        public ICommand CycleDepthCommand { get; private set; }

        private const double DepthZoom = 1.04;
        private static readonly double[] DepthKickPx = { 0, 6, 11, 16 };    // how far a move pushes it (1080p pixels; the zoom leaves ~21 px spare each way)
        private static readonly double[] DepthDriftPx = { 0, 2, 3.5, 5 };   // the slow drift on its own

        private FrameworkElement depthTarget;
        private TranslateTransform depthKick, depthDrift;
        private AnimationClock depthClockX, depthClockY;   // the drift (none while it holds still)
        private TimeSpan depthPlayedX, depthPlayedY;
        private bool depthOn;
        private int depthDriftFor = -1;   // the strength the drift was started for (not restarted, so it doesn't jump)

        /// <summary>The Depth row shows unless Reduce motion is on (then the background stays still anyway).</summary>
        public bool DepthShown { get { return !settings.ReduceMotion; } }

        public string DepthText
        {
            get
            {
                switch (settings.DepthMode)
                {
                    case 1: return Loc("LOC_KX_Low", "Low");
                    case 2: return Loc("LOC_KX_Medium", "Medium");
                    case 3: return Loc("LOC_KX_High", "High");
                }
                return Loc("LOC_KX_Off", "Off");
            }
        }

        /// <summary>(1.2.0, issue #84) The background never moves by itself or with you: Background zoom and Depth are off (their
        /// rows hidden) while this is on. Not part of a preset or a layout, so choosing one doesn't start it moving again.</summary>
        public bool BackgroundStill
        {
            get { return settings.BackgroundStill; }
            set
            {
                if (settings.BackgroundStill == value) return;
                settings.BackgroundStill = value;
                SaveSettings();
                foreach (string n in new[] { "BackgroundStill", "DepthRowShown", "BgZoomShown", "HomeBgSummary" }) Notify(n);
                ApplyBackgroundMotion();   // (Depth with it)
            }
        }
        public bool DepthRowShown { get { return !settings.BackgroundStill; } }

        private void DepthChanged()
        {
            SaveSettings();
            PlaySound("move");
            Notify("DepthText");
            Notify("LookSummary");
            ApplyDepth();
            EnsureLiveTimer();
        }

        /// <summary>Puts the transform on the background layer (or takes it off), and starts / stops the slow drift.</summary>
        private void ApplyDepth()
        {
            if (!IsFullscreen) return;
            try { ApplyHomeBgOffset(); } catch (Exception) { }   // (r15: Move the picture sits on KX_BgShift, around these layers: the two add up)
            var win = Application.Current != null ? Application.Current.MainWindow : null;
            var target = win != null ? UiTools.FindByName(win, "KX_BgLayers") : null;
            bool on = target != null && settings.DepthMode > 0 && !settings.BackgroundStill && !settings.ReduceMotion && !gameRunningNow && !batterySaving;   // (r12 G: off while saving battery / safe mode, the setting kept)
            if (!on)
            {
                if (depthOn && depthTarget != null)
                {
                    StopDepthAnimations();
                    depthTarget.RenderTransform = Transform.Identity;
                }
                depthOn = false;
                depthDriftFor = -1;
                return;
            }
            if (!ReferenceEquals(target, depthTarget) || !depthOn || depthKick == null)
            {
                StopDepthAnimations();
                depthTarget = target;
                depthKick = new TranslateTransform();
                depthDrift = new TranslateTransform();
                depthPlayedX = TimeSpan.FromSeconds(DepthSecsX / 2);   // (the middle: where it starts from)
                depthPlayedY = TimeSpan.FromSeconds(DepthSecsY / 2);
                var g = new TransformGroup();
                g.Children.Add(new ScaleTransform(DepthZoom, DepthZoom));
                g.Children.Add(depthDrift);
                g.Children.Add(depthKick);
                target.RenderTransformOrigin = new Point(0.5, 0.5);
                target.RenderTransform = g;
                depthOn = true;
                depthDriftFor = -1;
            }
            if (depthDriftFor == settings.DepthMode) return;
            depthDriftFor = settings.DepthMode;
            DepthHold();
            DepthMove();
        }

        private const double DepthSecsX = 11, DepthSecsY = 15;   // each way: two slow sines that never quite line up

        /// <summary>The drift moves on from where it held still, or holds (home covered, Playnite not in front).</summary>
        private void DepthMove()
        {
            if (!depthOn || depthDrift == null) return;
            if (homeCovered) { DepthHold(); return; }
            if (depthClockX != null) return;
            double a = DepthDriftPx[Math.Max(0, Math.Min(3, settings.DepthMode))];
            depthClockX = DriftRun(depthDrift, -a, a, DepthSecsX, depthPlayedX, TranslateTransform.XProperty);
            depthClockY = DriftRun(depthDrift, -a * 0.6, a * 0.6, DepthSecsY, depthPlayedY, TranslateTransform.YProperty);
        }

        private void DepthHold()
        {
            DriftHold(depthDrift, ref depthClockX, ref depthPlayedX, TranslateTransform.XProperty);
            DriftHold(depthDrift, ref depthClockY, ref depthPlayedY, TranslateTransform.YProperty);
        }

        private void StopDepthAnimations()
        {
            try
            {
                DepthHold();
                if (depthKick != null) { depthKick.BeginAnimation(TranslateTransform.XProperty, null); depthKick.BeginAnimation(TranslateTransform.YProperty, null); }
            }
            catch (Exception) { }
        }

        /// <summary>A move on the home screen: the background slides a little the other way, then settles back.</summary>
        private void DepthNudge(Key key)
        {
            if (!depthOn || depthKick == null || openPanel != null || detailsOpen || gameRunningNow || settings.ReduceMotion) return;
            double s = DepthKickPx[Math.Max(0, Math.Min(3, settings.DepthMode))];
            double x = 0, y = 0;
            switch (key)
            {
                case Key.Left: x = s; break;
                case Key.Right: x = -s; break;
                case Key.Up: y = s * 0.7; break;
                case Key.Down: y = -s * 0.7; break;
                default: return;
            }
            if (x != 0) depthKick.BeginAnimation(TranslateTransform.XProperty, KickTo(x), HandoffBehavior.SnapshotAndReplace);
            if (y != 0) depthKick.BeginAnimation(TranslateTransform.YProperty, KickTo(y), HandoffBehavior.SnapshotAndReplace);
        }

        private static DoubleAnimationUsingKeyFrames KickTo(double v)
        {
            // from wherever it is now: out quickly, then home slowly
            var a = new DoubleAnimationUsingKeyFrames();
            a.KeyFrames.Add(new EasingDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1100)), new SineEase { EasingMode = EasingMode.EaseInOut }));
            Timeline.SetDesiredFrameRate(a, 60);
            return a;
        }
    }
}
