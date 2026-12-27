using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK.Controls;

namespace KippixHelper
{
    public partial class ThemeApi
    {
        private const int BgAheadMs = 100, BgKeepCount = 5, BgKeepAlways = 4;
        private const long BgKeepBytes = 36L * 1024 * 1024;

        private sealed class BgPick
        {
            public string Key, Own;
            public object Raw;
            public bool Bc;
        }

        private sealed class BgKept
        {
            public string Key;
            public BitmapSource Picture;
            public long Bytes { get { return Picture == null ? 0 : (long)Picture.PixelWidth * Picture.PixelHeight * 4; } }
        }

        private Panel bgPics;
        private int bgGen;
        private BgPick bgPending;
        private string bgShownKey, bgAheadKey;
        private bool bgShownBc;
        private readonly List<BgKept> bgKept = new List<BgKept>();
        private int bgPixelsW = 1920, bgPixelsH = 1080;
        private DispatcherTimer bgAheadTimer, bgTurnTimer;
        private readonly Queue<object> bgAheadLeft = new Queue<object>();

        private int BgFadeMs
        {
            get { return settings.ReduceMotion ? 0 : FocusSpeedMs[settings.Look != null ? LookClamp(settings.Look.FocusSpeed, 0, 3) : 1]; }
        }

        private void BgPut(ImageSource picture)
        {
            var layers = bgPics.Children;
            FrameworkElement layer;
            if (picture != null) layer = new Image { Source = picture, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            else layer = new Border { Background = Brushes.Black };
            int ms = BgFadeMs;
            if (ms <= 0)
            {
                layers.Clear();
                layers.Add(layer);
                return;
            }
            layer.Opacity = 0;
            layers.Add(layer);
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            fade.Completed += (s, e) =>
            {
                int at = layers.IndexOf(layer);
                if (at < 0) return;
                layer.Opacity = 1;
                layer.BeginAnimation(UIElement.OpacityProperty, null);
                if (at > 0) layers.RemoveRange(0, at);
            };
            layer.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void BgBlur()
        {
            var ty = bgPlaynite.GetType();
            object on = ty.GetProperty("IsBlurEnabled").GetValue(bgPlaynite, null), amount = ty.GetProperty("BlurAmount").GetValue(bgPlaynite, null),
                   fine = ty.GetProperty("HighQualityBlur").GetValue(bgPlaynite, null);
            var now = bgPics.Effect as BlurEffect;
            if (!Equals(on, true) || !(amount is int) || (int)amount <= 0)
            {
                if (now == null) return;
                bgPics.Effect = null;
                bgMine.CacheMode = null;
                return;
            }
            var bias = Equals(fine, true) ? RenderingBias.Quality : RenderingBias.Performance;
            if (now != null && now.Radius == (int)amount && now.RenderingBias == bias) return;
            bgPics.Effect = new BlurEffect { KernelType = KernelType.Gaussian, Radius = (int)amount, RenderingBias = bias };
            if (bgMine.CacheMode == null) bgMine.CacheMode = new BitmapCache();
        }

        private BgPick BgPickOf(object entry)
        {
            object raw = bgObjProp.GetValue(entry, null);
            string own = raw as string ?? PropOf(raw, "Source") as string;
            var order = BcOrderOf(EntryId(entry));
            bool bc = order != null && order.Files.Length > 0;
            return new BgPick { Key = bc ? order.Files[order.At] : own ?? "", Own = own, Raw = raw, Bc = bc };
        }

        private void BgAsk(Guid id, object entry)
        {
            bgAskedId = id;
            var pick = BgPickOf(entry);
            bgPending = null;
            var kept = BgKeptOf(pick.Key);
            if (pick.Key == "" || kept != null) { BgShow(id, pick, kept != null ? kept.Picture : null); return; }
            bgPending = pick;
            if (pick.Key != bgAheadKey) BgLoad(pick, false);
        }

        private void BgAskAgain(bool redo = false)
        {
            if (bgShownId == Guid.Empty || bgShownId != bgWantId) return;
            var entry = BgSelectedEntry();
            if (entry == null || EntryId(entry) != bgShownId) return;
            if (redo || BgPickOf(entry).Key != bgShownKey) BgAsk(bgShownId, entry);
        }

        private void BgShow(Guid id, BgPick pick, ImageSource picture)
        {
            if (bgShownId != id) BcOrderDone(bgShownId);
            bool first = bgShownId == Guid.Empty;
            bgShownId = id;
            bgShownAt = DateTime.Now;
            bgShownKey = pick.Key;
            if (bgShownBc != pick.Bc) { bgShownBc = pick.Bc; NotifyWideBg(); }
            BgPut(picture);
            BgStartupHide();
            BgChangerTick();
            BgTurnSoon();
            BgAheadSoon();
            if (!bgDriveLogged && !first) { bgDriveLogged = true; logger.Info("Kippix: background change speed: the first change went " + (int)(DateTime.Now - bgWantSince).TotalMilliseconds + " ms after the game was selected (set to " + settings.BgChangeDelay + " ms)"); }
        }

        private void BgLoad(BgPick pick, bool ahead)
        {
            int gen = bgGen, w = bgPixelsW, h = bgPixelsH;
            if (ahead) bgAheadKey = pick.Key;
            KippixShared.SafeWork.Queue(_ =>
            {
                bool passed = Volatile.Read(ref bgGen) != gen;
                BitmapSource picture = null;
                try
                {
                    if (!passed) picture = BgDecode(pick.Key, pick.Bc ? null : pick.Raw, w, h) ?? (pick.Bc && pick.Own != null ? BgDecode(pick.Own, pick.Raw, w, h) : null);
                }
                finally { OnUi(() => BgLanded(pick, ahead, gen, passed || w != bgPixelsW || h != bgPixelsH, picture)); }
            });
        }

        private void BgLanded(BgPick pick, bool ahead, int gen, bool passed, BitmapSource picture)
        {
            if (ahead) bgAheadKey = null;
            if (!passed) BgKeep(pick.Key, picture);
            if (bgPending != null && bgPending.Key == pick.Key)
            {
                if (passed) { if (ahead || gen == bgGen) BgLoad(bgPending, false); return; }
                var pending = bgPending;
                bgPending = null;
                BgShow(bgWantId, pending, picture);
            }
            else if (ahead && (bgAheadTimer == null || !bgAheadTimer.IsEnabled)) BgAheadNext();
        }

        private BitmapSource BgDecode(string source, object raw, int w, int h)
        {
            bool file = !source.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !source.StartsWith("resources:", StringComparison.Ordinal) && !source.StartsWith("pack:", StringComparison.Ordinal);
            string path = !file ? null : File.Exists(source) ? source : SafeFullPath(source);
            var picture = path != null ? Images.LoadFilling(path, w, h) : null;
            if (picture != null || bgEntryType == null) return picture;
            var manager = bgEntryType.Assembly.GetType("Playnite.ImageSourceManager");
            var load = manager != null ? manager.GetMethod("GetImage", BindingFlags.Public | BindingFlags.Static) : null;
            return load != null ? Images.Filling(load.Invoke(null, new[] { source, false, raw is string ? null : raw }) as BitmapSource, w, h) : null;
        }

        private BgKept BgKeptOf(string key)
        {
            int at = bgKept.FindIndex(k => k.Key == key);
            if (at < 0) return null;
            var hit = bgKept[at];
            bgKept.RemoveAt(at);
            bgKept.Add(hit);
            return hit;
        }

        private void BgKeep(string key, BitmapSource picture)
        {
            bgKept.RemoveAll(k => k.Key == key);
            bgKept.Add(new BgKept { Key = key, Picture = picture });
            while (bgKept.Count > BgKeepCount || (bgKept.Count > BgKeepAlways && bgKept.Sum(k => k.Bytes) > BgKeepBytes)) bgKept.RemoveAt(0);
        }

        private void BgMeasure()
        {
            var win = Application.Current != null ? Application.Current.MainWindow : null;
            var src = PresentationSource.FromVisual(bgMine);
            if (win == null || win.WindowState == WindowState.Minimized || src == null || src.CompositionTarget == null || bgMine.ActualWidth < 1 || bgMine.ActualHeight < 1) return;
            double scale = src.CompositionTarget.TransformToDevice.M11 * Math.Max(win.ActualWidth / bgMine.ActualWidth, win.ActualHeight / bgMine.ActualHeight);
            int w = (int)Math.Ceiling(bgMine.ActualWidth * scale - 0.01), h = (int)Math.Ceiling(bgMine.ActualHeight * scale - 0.01);
            if (w < 320 || h < 180 || (Math.Abs(w - bgPixelsW) < 2 && Math.Abs(h - bgPixelsH) < 2)) return;
            bgPixelsW = w;
            bgPixelsH = h;
            bgKept.Clear();
            BgAskAgain(true);
        }

        private void BgAheadSoon()
        {
            if (bgAheadTimer == null)
            {
                bgAheadTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(BgAheadMs) };
                bgAheadTimer.Tick += (s, e) => { bgAheadTimer.Stop(); BgAheadAround(); BgAheadNext(); };
            }
            bgAheadTimer.Stop();
            bgAheadTimer.Start();
        }

        private void BgAheadAround()
        {
            bgAheadLeft.Clear();
            try
            {
                var win = Application.Current != null ? Application.Current.MainWindow : null;
                var list = win != null ? PreviewList(win) : null;
                var view = HomeListView();
                if (list == null || view == null) return;
                if (InExtraRow)
                {
                    var row = ExtraRowsList[extraRowAt - 1];
                    int on = row.Tiles.IndexOf(extraFocused), col = VisibleColumn(row, on);
                    if (on >= 0 && on + 1 < row.Tiles.Count) BgAheadAdd(view, row.Tiles[on + 1].GameId);
                    if (on > 0) BgAheadAdd(view, row.Tiles[on - 1].GameId);
                    BgAheadAdd(view, extraRowAt > 1 ? BgAheadTile(extraRowAt - 1, col) : extraReturnGame);
                    if (extraRowAt < ExtraRowsList.Count) BgAheadAdd(view, BgAheadTile(extraRowAt + 1, col));
                }
                else
                {
                    int at = list.Items.IndexOf(BgSelectedEntry());
                    if (at < 0) return;
                    if (at + 1 < list.Items.Count) bgAheadLeft.Enqueue(list.Items[at + 1]);
                    if (at > 0) bgAheadLeft.Enqueue(list.Items[at - 1]);
                    if (ShowExtraRows) BgAheadAdd(view, BgAheadTile(1, 0));
                }
                foreach (var entry in bgAheadLeft) if (entry != null && entry.GetType() == bgEntryType) BgKeptOf(BgPickOf(entry).Key);
            }
            catch (Exception) { }
        }

        private Guid BgAheadTile(int rowAt, int col)
        {
            var row = ExtraRowsList[rowAt - 1];
            return row.Tiles.Count > 0 ? row.Tiles[RowColumn(row, col)].GameId : Guid.Empty;
        }

        private void BgAheadAdd(System.Windows.Data.ListCollectionView view, Guid id)
        {
            var entry = id != Guid.Empty ? view.SourceCollection.Cast<object>().FirstOrDefault(e => EntryId(e) == id) : null;
            if (entry != null) bgAheadLeft.Enqueue(entry);
        }

        private void BgAheadNext()
        {
            try
            {
                if (bgAheadKey != null || bgPending != null || bgWantId != bgShownId || gameRunningNow || !bgMine.IsVisible) return;
                while (bgAheadLeft.Count > 0)
                {
                    var entry = bgAheadLeft.Dequeue();
                    if (entry == null || entry.GetType() != bgEntryType) continue;
                    var pick = BgPickOf(entry);
                    if (pick.Key == "" || BgKeptOf(pick.Key) != null) continue;
                    BgLoad(pick, true);
                    return;
                }
            }
            catch (Exception) { }
        }

        private sealed class BcOrder
        {
            public string[] Files;
            public int At;
            public bool Turns, Stays, Video;
        }

        private readonly Dictionary<Guid, BcOrder> bcOrders = new Dictionary<Guid, BcOrder>();
        private readonly Random bcRandom = new Random();
        private string bcOrdersFor;

        private BcOrder BcOrderOf(Guid id)
        {
            BcOrder order;
            if (!BcTakesBg) return null;
            if (!bcOrders.TryGetValue(id, out order)) bcOrders[id] = order = BcOrderFrom(BcBackgroundsOf(id));
            return order;
        }

        private BcOrder BcOrderFrom(BcBackgrounds set)
        {
            if (set == null) return null;
            bool timer = BcBool("EnableBackgroundImageAutoChanger"), random = BcBool("EnableBackgroundImageRandomSelect"), onStart = BcBool("EnableBackgroundImageRandomOnStart");
            var files = set.Files.ToList();
            string first = set.Favourite;
            if (!timer)
            {
                if (!random && first == null) return null;
                if (!random) files = new List<string> { first };
                else if (onStart && files.Any(f => !BcVideo(f))) files.RemoveAll(BcVideo);
                if (random) first = null;
            }
            var order = new BcOrder { Stays = random && (timer ? first == null : onStart), Video = files.Any(BcVideo) };
            if (order.Video) files.RemoveAll(BcVideo);
            if (random) files = files.OrderBy(f => f == first ? -1 : bcRandom.Next()).ToList();
            order.At = Math.Max(0, files.IndexOf(first));
            order.Turns = timer && !order.Video && files.Count > 1;
            order.Files = files.ToArray();
            return order;
        }

        private static bool BcVideo(string file) { return file.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase); }

        private void BcOrderDone(Guid id)
        {
            BcOrder order;
            if (bcOrders.TryGetValue(id, out order) && order != null && !order.Stays) bcOrders.Remove(id);
        }

        private void BcOrdersCheck()
        {
            if (bgMine == null) return;
            string how = !BcTakesBg ? "" : BcBool("EnableBackgroundImageAutoChanger") + "|" + BcBool("EnableBackgroundImageRandomSelect") + "|" + BcBool("EnableBackgroundImageRandomOnStart");
            if (how == bcOrdersFor) return;
            bcOrdersFor = how;
            bcOrders.Clear();
            BgAskAgain();
            BgChangerTick();
        }

        private void BgTurnSoon()
        {
            if (bgTurnTimer != null) bgTurnTimer.Stop();
            var order = BcOrderOf(bgShownId);
            if (order == null || !order.Turns) return;
            if (bgTurnTimer == null)
            {
                bgTurnTimer = new DispatcherTimer(DispatcherPriority.Background);
                bgTurnTimer.Tick += (s, e) => BgTurn();
            }
            bgTurnTimer.Interval = TimeSpan.FromSeconds(Math.Max(1, IntOf(BcSettings, "BackgroundImageAutoChangerTimer", 10)));
            bgTurnTimer.Start();
        }

        private void BgTurn()
        {
            try
            {
                var win = Application.Current != null ? Application.Current.MainWindow : null;
                var entry = BgSelectedEntry();
                if (win == null || !win.IsActive || !bgMine.IsVisible || detailsOpen || ambientOn || gameRunningNow || bgPending != null) return;
                if (entry == null || EntryId(entry) != bgShownId || bgWantId != bgShownId) return;
                var order = BcOrderOf(bgShownId);
                if (order == null || !order.Turns) { bgTurnTimer.Stop(); return; }
                order.At = (order.At + 1) % order.Files.Length;
                BgAsk(bgShownId, entry);
            }
            catch (Exception) { }
        }

        // BackgroundChanger's own control is only for games with videos: with no game set it neither decodes nor shows itself
        private FrameworkElement bgChanger;
        private PluginUserControl bgChangerControl;
        private Guid bgChangerId = Guid.Empty;

        private void BgChangerTick()
        {
            try
            {
                if (bgChanger == null || !bgChanger.IsLoaded)
                {
                    FrameworkElement layers = null;
                    for (DependencyObject d = bgMine; d != null && layers == null; d = VisualTreeHelper.GetParent(d))
                    { var fe = d as FrameworkElement; if (fe != null && fe.Name == "KX_BgLayers") layers = fe; }
                    bgChanger = layers != null ? UiTools.FindByName(layers, "BackgroundChanger_PluginBackgroundImage") : null;
                }
                var host = bgChanger as ContentControl;
                var control = host != null ? host.Content as PluginUserControl : null;
                if (control == null) return;
                BcOrder order;
                bool video = bgShownId != Guid.Empty && HomeArtShown && BcTakesBg && bcOrders.TryGetValue(bgShownId, out order) && order != null && order.Video;
                if (!ReferenceEquals(control, bgChangerControl))
                {
                    bgChangerControl = control;
                    bgChangerId = Guid.Empty;
                    BgFadeLengths();
                    host.Opacity = 0;
                    if (!video) BgChangerClear(control);
                }
                if (!video && bgChangerId == Guid.Empty)
                {
                    if (control.GameContext != null) BgChangerClear(control);
                    return;
                }
                if (video && bgChangerId == bgShownId) return;
                bgChangerId = video ? bgShownId : Guid.Empty;
                if (video)
                {
                    host.BeginAnimation(UIElement.OpacityProperty, null);
                    host.Opacity = 1;
                    host.Visibility = Visibility.Visible;
                    control.GameContext = api.Database.Games.Get(bgShownId);
                    return;
                }
                host.Opacity = 0;
                var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(BgFadeMs)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
                fade.Completed += (s, e) => { if (bgChangerId == Guid.Empty) BgChangerClear(control); };
                host.BeginAnimation(UIElement.OpacityProperty, fade);
            }
            catch (Exception ex) { if (!bgDelayLogged) { bgDelayLogged = true; logger.Warn("Kippix: BackgroundChanger's background: " + ex.Message); } }
        }

        private static void BgChangerClear(PluginUserControl control)
        {
            control.GameContext = null;
            var picture = control.GetType().GetProperty("Source");
            if (picture != null) picture.SetValue(control, null, null);
        }

        private void BgFadeLengths()
        {
            if (bgChangerControl == null) return;
            var length = new Duration(TimeSpan.FromMilliseconds(Math.Max(1, BgFadeMs)));
            foreach (string name in BgFades)
            {
                try
                {
                    var f = bgChangerControl.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    var sb = f != null ? f.GetValue(bgChangerControl) as Storyboard : null;
                    if (sb == null || sb.IsFrozen) continue;
                    foreach (var a in sb.Children) if (!a.IsFrozen && a.Duration != length) a.Duration = length;
                }
                catch (Exception) { }
            }
        }
    }
}
