using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;

namespace KippixHelper
{
    public partial class ThemeApi
    {
        public const int BgChangeMax = 10000;   // (0.99.18: up to 10 s)
        // (0.99.18) the slider's stops: fine steps while it's short, bigger ones up to 10 seconds
        private static readonly int[] BgChangeStops = { 0, 50, 100, 150, 200, 250, 300, 400, 500, 750, 1000, 1500, 2000, 3000, 5000, 7500, 10000 };
        private int BgChangeIndex
        {
            get
            {
                int best = 0;
                for (int i = 0; i < BgChangeStops.Length; i++)
                    if (Math.Abs(BgChangeStops[i] - settings.BgChangeDelay) < Math.Abs(BgChangeStops[best] - settings.BgChangeDelay)) best = i;
                return best;
            }
        }
        private const double BgChangeTrack = 480;
        private bool bgDelayLogged;
        private DateTime bgFindAt = DateTime.MinValue;
        private object cfaSettings;        // Custom Fade Animations' own settings (CustomFadeAnimSettings), while it's installed
        private bool cfaLooked, cfaLogged;

        /// <summary>
        /// (0.99.15) The "Custom Fade Animations" add-on sets its own SourceUpdateDelay on the background each time the picture
        /// changes, so ours never lasted. While Kippix runs, its in-memory value follows ours (its saved settings aren't touched:
        /// open its settings and save them and they're as they were, until Kippix puts ours back).
        /// </summary>
        private void CfaSync()
        {
            try
            {
                if (!cfaLooked)
                {
                    cfaLooked = true;
                    foreach (var plug in api.Addons.Plugins)
                    {
                        if (plug == null || plug.GetType().Name != "CustomFadeAnim") continue;
                        var f = plug.GetType().GetField("settings", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                        object vm = f != null ? f.GetValue(plug) : null;
                        var sp = vm != null ? vm.GetType().GetProperty("Settings", BindingFlags.Public | BindingFlags.Instance) : null;
                        cfaSettings = sp != null ? sp.GetValue(vm, null) : null;
                        break;
                    }
                }
                if (cfaSettings == null) return;
                var p = cfaSettings.GetType().GetProperty("SourceUpdateDelay", BindingFlags.Public | BindingFlags.Instance);
                if (p == null || !p.CanWrite) return;
                double want = Math.Max(0, Math.Min(BgChangeMax, settings.BgChangeDelay));
                double was = Convert.ToDouble(p.GetValue(cfaSettings, null));
                if (Math.Abs(was - want) < 0.5) return;
                p.SetValue(cfaSettings, Convert.ChangeType(want, p.PropertyType, System.Globalization.CultureInfo.InvariantCulture), null);
                if (!cfaLogged) { cfaLogged = true; logger.Info("Kippix: background change speed: Custom Fade Animations had " + was + " ms, now " + want + " ms (while Kippix runs)"); }
            }
            catch (Exception ex) { if (!cfaLogged) { cfaLogged = true; logger.Warn("Kippix: background change speed (Custom Fade Animations): " + ex.Message); } }
        }

        // the layouts' presets are JSON inside JSON, each with its own copy of the old 150 ms default
        internal static string BgSyncText(string json)
        {
            return json.Contains("\"BgSyncMigrated\":true") ? json : System.Text.RegularExpressions.Regex.Replace(json, "(\"BgChangeDelay\\\\*\":)150(?=[,}])", "${1}0");
        }

        public string BgChangeDelayText
        {
            get
            {
                int d = settings.BgChangeDelay;
                if (d == 0) return Loc("LOC_KX_BgChangeNow", "Straight away");
                if (d < 1000) return string.Format(Loc("LOC_KX_Ms", "{0} ms"), d);
                return string.Format(Loc("LOC_KX_SecondsDec", "{0} s"), (d / 1000.0).ToString(d % 1000 == 0 ? "0" : "0.#", System.Globalization.CultureInfo.CurrentCulture));
            }
        }

        private double BgChangeFraction { get { return (double)BgChangeIndex / (BgChangeStops.Length - 1); } }
        public double BgChangeFillWidth { get { return BgChangeFraction * BgChangeTrack; } }
        public Thickness BgChangeKnobMargin { get { return new Thickness(BgChangeFraction * BgChangeTrack - 12, 0, 0, 0); } }

        private bool NudgeBgChangeDelay(int dir)
        {
            int v = BgChangeStops[Math.Max(0, Math.Min(BgChangeStops.Length - 1, BgChangeIndex + dir))];
            if (v == settings.BgChangeDelay) return false;
            settings.BgChangeDelay = v;
            SaveSettings();
            foreach (string n in new[] { "BgChangeDelayText", "BgChangeFillWidth", "BgChangeKnobMargin" }) Notify(n);
            bgDelayLogged = false;   // (the next one put on is logged)
            ApplyBgChangeDelay();
            return true;
        }

        private FrameworkElement bgPlaynite, bgMine;
        private static readonly ConditionalWeakTable<FrameworkElement, object> fadeGcDetached = new ConditionalWeakTable<FrameworkElement, object>();
        private DependencyProperty bgSourceDp;
        private bool bgMineLogged;
        private EventHandler bgWatchHandler;

        /// <summary>Puts the background change speed on (from the tick, the slider and every move on the home screen).</summary>
        private void ApplyBgChangeDelay(bool search = true)
        {
            if (!IsFullscreen) return;
            try
            {
                CfaSync();
                if (bgPlaynite != null && bgMine != null && bgPlaynite.IsLoaded && bgMine.IsLoaded) { BgCopyLook(); return; }
                if (!search && (DateTime.Now - bgFindAt).TotalSeconds < 3) return;
                bgFindAt = DateTime.Now;
                var win = Application.Current != null ? Application.Current.MainWindow : null;
                var host = win != null ? UiTools.FindByName(win, "KX_BgDelayedHost") : null;
                var layers = win != null ? UiTools.FindByName(win, "KX_BgLayers") : null;
                if (host == null || layers == null) { if (!bgDelayLogged) { bgDelayLogged = true; logger.Info("Kippix: background change speed: the home background wasn't found"); } return; }
                var mine = UiTools.FindByName(host, "KX_BgStage");
                var pics = UiTools.FindByName(host, "KX_BgPics") as System.Windows.Controls.Panel;
                var theirs = UiTools.FindAll<FrameworkElement>(layers).FirstOrDefault(x => x.GetType().Name == "FadeImage" && !host.IsAncestorOf(x));
                if (mine == null || pics == null || theirs == null) return;
                var spf = theirs.GetType().GetField("SourceProperty", BindingFlags.Public | BindingFlags.Static);
                var sp = spf != null ? spf.GetValue(null) as DependencyProperty : null;
                if (sp == null) return;
                if (bgPlaynite != null && bgWatchHandler != null && bgSourceDp != null)
                    System.ComponentModel.DependencyPropertyDescriptor.FromProperty(bgSourceDp, bgPlaynite.GetType()).RemoveValueChanged(bgPlaynite, bgWatchHandler);
                if (bgPlaynite != null && !ReferenceEquals(theirs, bgPlaynite)) BgReleaseDecode(bgPlaynite);
                bgPlaynite = theirs;
                bgMine = mine;
                bgPics = pics;
                bgSourceDp = sp;
                var af = theirs.GetType().GetField("AnimationEnabledProperty", BindingFlags.Public | BindingFlags.Static);
                var animated = af != null ? af.GetValue(null) as DependencyProperty : null;
                if (animated != null) theirs.SetValue(animated, false);
                bgWatchHandler = (s, e) => BgPlayniteChanged();
                System.ComponentModel.DependencyPropertyDescriptor.FromProperty(sp, theirs.GetType()).AddValueChanged(theirs, bgWatchHandler);
                bgShownId = bgWantId = bgAskedId = Guid.Empty;
                BgCopyLook();
                theirs.Opacity = 0;                         // Playnite's picture keeps going, out of sight
                BgDriveStart();
                BgDriveTick();
                if (!bgMineLogged) { bgMineLogged = true; logger.Info("Kippix: background change speed: Kippix's own background picture is on (" + settings.BgChangeDelay + " ms after the game changes)"); }
            }
            catch (Exception ex) { if (!bgDelayLogged) { bgDelayLogged = true; logger.Warn("Kippix: background change speed: " + ex.Message); } }
        }

        // Playnite's FadeImage.Image1FadeOut_Completed calls GC.Collect() on the UI thread; keep the cleanup, drop the GC.
        private void BgDetachFadeGc(FrameworkElement fe)
        {
            object done;
            if (fe == null || fadeGcDetached.TryGetValue(fe, out done)) return;
            try
            {
                var ty = fe.GetType();
                var sbf = ty.GetField("Image1FadeOut", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var sb = sbf != null ? sbf.GetValue(fe) as System.Windows.Media.Animation.Storyboard : null;
                var mi = ty.GetMethod("Image1FadeOut_Completed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var img1 = fe.FindName("Image1") as System.Windows.Controls.Image;
                if (img1 == null)
                {
                    var imf = ty.GetField("Image1", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    img1 = imf != null ? imf.GetValue(fe) as System.Windows.Controls.Image : null;
                }
                if (sb == null || sb.IsFrozen || mi == null || img1 == null) return;
                var orig = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), fe, mi);
                sb.Completed -= orig;
                sb.Completed += (s, e) => { img1.Source = null; img1.UpdateLayout(); };
                fadeGcDetached.Add(fe, sb);
            }
            catch (Exception) { }
        }

        private static readonly string[] BgFades = { "Image1FadeIn", "Image2FadeIn", "Image1FadeOut", "Image2FadeOut", "BorderDarkenFadeOut" };

        private void BgDetachFadeGcUnder(string part, DependencyObject root)
        {
            var host = root != null ? UiTools.FindByName(root, part) : null;
            if (host == null) return;
            foreach (var fe in UiTools.FindAll<FrameworkElement>(host)) if (fe.GetType().Name == "FadeImage") BgDetachFadeGc(fe);
        }

        /// <summary>Playnite's blur, darkening and fade settings on Kippix's picture too (they change with Playnite's own settings).</summary>
        private void BgCopyLook()
        {
            if (bgPlaynite == null || bgMine == null) return;
            BgHoldDecode();
            BgMeasure();
            BcOrdersCheck();
            BgBlur();
        }

        // SourceUpdateDelay only holds back Playnite's own decode, not its Source; the ms must fit the int its Timer casts to
        private const double BgHiddenDelay = 24 * 60 * 60 * 1000;
        private double bgTheirDelay = 300;

        private static PropertyInfo BgDelayProp(FrameworkElement fe)
        {
            return fe.GetType().GetProperty("SourceUpdateDelay", BindingFlags.Public | BindingFlags.Instance);
        }

        private void BgHoldDecode()
        {
            try
            {
                var p = BgDelayProp(bgPlaynite);
                if (p == null || p.PropertyType != typeof(double) || !p.CanWrite) return;
                double d = (double)p.GetValue(bgPlaynite, null);
                if (d == BgHiddenDelay) return;
                bgTheirDelay = d;
                p.SetValue(bgPlaynite, BgHiddenDelay, null);
            }
            catch (Exception) { }
        }

        private void BgReleaseDecode(FrameworkElement fe)
        {
            try
            {
                var p = BgDelayProp(fe);
                if (p != null && Equals(p.GetValue(fe, null), BgHiddenDelay)) p.SetValue(fe, bgTheirDelay, null);
                const BindingFlags own = BindingFlags.NonPublic | BindingFlags.Instance;
                var tf = fe.GetType().GetField("sourceChangeTimer", own);
                var timer = tf != null ? tf.GetValue(fe) as System.Timers.Timer : null;
                if (timer == null || !timer.Enabled) return;
                timer.Stop();
                var load = fe.GetType().GetMethod("LoadNewSource", own, null, Type.EmptyTypes, null);
                if (fe.IsLoaded && load != null) load.Invoke(fe, null);
            }
            catch (Exception) { }
        }

        private System.Windows.Threading.DispatcherTimer bgDriveTimer, bgWaitTimer;
        private Guid bgWantId = Guid.Empty, bgAskedId = Guid.Empty, bgShownId = Guid.Empty;
        private DateTime bgWantSince, bgShownAt;
        private int bgMovedAt, bgDueAt;
        private Type bgVmType, bgEntryType;
        private PropertyInfo bgSelProp, bgIdProp, bgObjProp;
        private bool bgOpacityLogged, bgDriveLogged;

        private void BgDriveStart()
        {
            if (bgDriveTimer != null) return;
            bgDriveTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            bgDriveTimer.Tick += (s, e) => BgDriveTick();
            bgDriveTimer.Start();
        }

        private void BgWaitStart(double ms)
        {
            if (bgWaitTimer == null)
            {
                bgWaitTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Loaded);
                bgWaitTimer.Tick += (s, e) => { bgWaitTimer.Stop(); BgDriveTick(true); };
            }
            bgWaitTimer.Stop();
            bgWaitTimer.Interval = TimeSpan.FromMilliseconds(ms);
            bgWaitTimer.Start();
        }

        /// <summary>Playnite's selected game (its list entry) from the main view's model, or null.</summary>
        private object BgSelectedEntry()
        {
            if (libraryMoving && justPending != null && bgEntryType != null) return justPending;
            if (FilterMine && justPending != null) return null;
            var first = bgEntryType != null ? FilterFirstGame() : null;
            if (first != null) return first;
            object dc = null;
            for (DependencyObject d = bgPlaynite; d != null && dc == null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            {
                var fe = d as FrameworkElement;
                if (fe == null || fe.DataContext == null) continue;
                var ty = fe.DataContext.GetType();
                if (ty != bgVmType) { var pi = ty.GetProperty("SelectedGame"); if (pi == null) continue; bgVmType = ty; bgSelProp = pi; }
                dc = fe.DataContext;
            }
            if (dc == null || bgSelProp == null) return null;
            var e = bgSelProp.GetValue(dc, null);
            if (e == null) return null;
            if (e.GetType() != bgEntryType)
            {
                bgEntryType = e.GetType();
                bgIdProp = bgEntryType.GetProperty("Id");
                bgObjProp = bgEntryType.GetProperty("DisplayBackgroundImageObject");
            }
            return bgIdProp != null && bgObjProp != null ? e : null;
        }

        private void BgDriveTick(bool waited = false)
        {
            try
            {
                if (bgPlaynite == null || bgMine == null || !bgMine.IsLoaded || gameRunningNow) return;
                // Playnite's picture stays out of sight (if anything brought it back, it goes again)
                if (bgPlaynite.Opacity > 0.001 || bgPlaynite.HasAnimatedProperties)
                {
                    bgPlaynite.BeginAnimation(UIElement.OpacityProperty, null);
                    bgPlaynite.Opacity = 0;
                    if (!bgOpacityLogged) { bgOpacityLogged = true; logger.Info("Kippix: background change speed: Playnite's own picture had come back into sight; hidden again"); }
                }
                var entry = BgSelectedEntry();
                if (entry == null) { BgChangerTick(); return; }   // nothing selected for a moment: what's showing stays
                var id = (Guid)bgIdProp.GetValue(entry, null);
                int now = Environment.TickCount;
                if (id != bgWantId)
                {
                    bool fast = unchecked((uint)(now - bgMovedAt)) < AccentRestMs;
                    int wait = Math.Max(Math.Max(0, Math.Min(BgChangeMax, settings.BgChangeDelay)), fast ? AccentRestMs : 0);
                    bgMovedAt = now;
                    bgWantId = id;
                    bgWantSince = DateTime.Now;
                    bgAskedId = Guid.Empty;
                    bgPending = null;
                    Interlocked.Increment(ref bgGen);
                    if (bgWaitTimer != null) bgWaitTimer.Stop();
                    if (id == bgShownId) bgAskedId = id;
                    else if (wait > 0 && bgShownId != Guid.Empty)
                    {
                        bgDueAt = unchecked(now + wait);
                        BgWaitStart(wait);
                    }
                    else BgAsk(id, entry);
                }
                else if (id != bgAskedId && (waited || unchecked(now - bgDueAt) >= 0)) BgAsk(id, entry);
                BgChangerTick();
            }
            catch (Exception ex) { if (!bgDelayLogged) { bgDelayLogged = true; logger.Warn("Kippix: background change speed: " + ex.Message); } }
        }

        /// <summary>Last session's picture (shown while the library loads) goes for good once Kippix's picture has one.</summary>
        private void BgStartupHide()
        {
            try
            {
                var win = Application.Current != null ? Application.Current.MainWindow : null;
                var sb = win != null ? UiTools.FindByName(win, "KX_StartupBg") : null;
                if (sb != null && sb.Opacity > 0) sb.Opacity = 0;
            }
            catch (Exception) { }
        }

        private void BgPlayniteChanged()
        {
            try { BgAskAgain(); } catch (Exception) { }
        }

        private FrameworkElement BgSettledOn(Guid id)
        {
            return bgMine != null && bgMine.IsLoaded && bgShownId == id && (DateTime.Now - bgShownAt).TotalMilliseconds > 1500 ? bgMine : null;
        }

        /// <summary>The home background people see (Kippix's own when it's on, else Playnite's): what motion effects move.</summary>
        internal FrameworkElement HomeBgVisual()
        {
            if (bgMine != null && bgMine.IsLoaded) return bgMine;
            return bgPlaynite;
        }
    }
}
