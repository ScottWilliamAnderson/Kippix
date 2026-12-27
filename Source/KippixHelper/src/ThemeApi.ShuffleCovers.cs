using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace KippixHelper
{
    /// <summary>
    /// Shuffle covers (Settings › Home settings › Background › BackgroundChanger): a game with covers of its own in
    /// BackgroundChanger shows a different cover each time Playnite starts, or each day, on the home screen's tiles and on its
    /// game page: its own cover (Playnite's, which isn't one of BackgroundChanger's items) and those take turns. Display only: BackgroundChanger's data and Playnite's library are read, never written.
    ///
    /// BackgroundChanger keeps one record per game, ExtensionsData\(its id)\BackgroundChanger\(game id).json:
    /// { "Items": [ { "Name": "x.jpg", "FolderName": "(game id)", "IsCover": true, "IsDefault": .., "IsIcon": .. } ], "Id": .. },
    /// the pictures in ExtensionsData\(its id)\Images\(FolderName)\(Name). A game's record is read the first time one of its
    /// tiles asks; all of them are also read once on a worker (which fills the same table and writes the log line).
    ///
    /// The pick needs no memory of its own: the periods are numbered (the day, or Playnite's starts) and each game goes through
    /// its covers (its own one first in the count) in a shuffled order, a new order each time round, so every tile of a game agrees and no cover comes twice running.
    ///
    /// Playnite's own cards (PART_ListGameItems) get the pick in KX_ShuffleCover, an Image over PART_ImageCover in
    /// ListGameItemTemplate.xaml (empty: Playnite's cover shows through); the tiles the helper makes get its file from
    /// ShuffledCover; the game page binds ShuffleCoverPage.
    /// </summary>
    public partial class ThemeApi
    {
        private readonly object shuffleGate = new object();
        private readonly Dictionary<Guid, string[]> shuffleSets = new Dictionary<Guid, string[]>();   // a game's covers in BackgroundChanger (one or more), or null
        private readonly Dictionary<Guid, string> shufflePicks = new Dictionary<Guid, string>();      // this period's pick (null: its own cover)
        private readonly Dictionary<Guid, BcBackgrounds> bcBackgrounds = new Dictionary<Guid, BcBackgrounds>();
        private long shufflePicksPeriod = -1;
        private bool shuffleStarted, shuffleScanned, bcScanStarted;

        /// <summary>The picks changed (switched on or off, a new day): whatever sized or drew itself from them does it again. On the UI thread.</summary>
        internal event Action ShuffleCoversChanged;

        private bool ShuffleOn { get { return settings.ShuffleCovers && BcInstalled; } }

        private string BcDataDir { get { return Path.Combine(api.Paths.ExtensionsDataPath, BcId.ToString()); } }

        /// <summary>
        /// The cover picked for this game for now (a full path), or null when it shows its own cover: Shuffle covers is off,
        /// BackgroundChanger isn't there, the game has no cover pictures in it, or it's its own cover's turn. Safe on any thread.
        /// </summary>
        internal string ShuffleCoverFile(Guid gameId)
        {
            if (gameId == Guid.Empty || !ShuffleOn) return null;
            long period = ShufflePeriodNow();
            lock (shuffleGate)
            {
                if (period != shufflePicksPeriod) { shufflePicks.Clear(); shufflePicksPeriod = period; }
                string hit;
                if (shufflePicks.TryGetValue(gameId, out hit)) return hit;
            }
            string[] set = ShuffleSetOf(gameId);
            // (the game's own cover is the first of them: its turn is "no pick")
            int turn = set == null ? 0 : ShuffleIndex(gameId, set.Length + 1, period);
            string pick = turn == 0 ? null : set[turn - 1];
            lock (shuffleGate) { if (period == shufflePicksPeriod) shufflePicks[gameId] = pick; }
            return pick;
        }

        /// <summary>The cover a tile shows: the pick when the game has one, otherwise its own (what the tile used before).</summary>
        private string ShuffledCover(Game g, string own)
        {
            string pick = g != null ? ShuffleCoverFile(g.Id) : null;
            return pick ?? own;
        }

        /// <summary>Which period it is: the number of the day, the hour or the ten minutes, or how many times Playnite has started with this on.</summary>
        private long ShufflePeriodNow()
        {
            ShuffleStart();
            switch (settings.ShuffleCoversEvery)
            {
                case 1: return DateTime.Today.Ticks / TimeSpan.TicksPerDay;
                case 2: return DateTime.Now.Ticks / TimeSpan.TicksPerHour;
                case 3: return DateTime.Now.Ticks / (TimeSpan.TicksPerMinute * 10);
                default: return settings.ShuffleCoversRun;
            }
        }

        /// <summary>Once a session, the first time it's used: this start is counted, and every record is read on a worker.</summary>
        private void ShuffleStart()
        {
            bool counts = settings.ShuffleCoversEvery == 0;
            lock (shuffleGate)
            {
                if (shuffleStarted) return;
                shuffleStarted = true;
                if (counts) settings.ShuffleCoversRun = settings.ShuffleCoversRun >= int.MaxValue - 1 ? 0 : settings.ShuffleCoversRun + 1;
            }
            if (counts) backgroundDirty = true;   // (saved at the next tick)
            BcScanStart();
        }

        private void BcScanStart()
        {
            lock (shuffleGate)
            {
                if (bcScanStarted) return;
                bcScanStarted = true;
            }
            KippixShared.SafeWork.Queue(_ => ShuffleScan());
        }

        private void ShuffleScan()
        {
            var found = new Dictionary<Guid, string[]>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string dataDir = null;
            try { dataDir = plugin.GetPluginUserDataPath(); } catch (Exception) { }
            var cache = new ShuffleCoverCache(string.IsNullOrEmpty(dataDir) ? null : Path.Combine(dataDir, "shuffle-covers.json"));
            try { found = cache.Scan(Path.Combine(BcDataDir, "BackgroundChanger"), Path.Combine(BcDataDir, "Images")); }
            catch (Exception ex) { logger.Warn("Kippix: shuffle covers: reading BackgroundChanger's records: " + ex.Message); }
            lock (shuffleGate)
            {
                foreach (var kv in found) shuffleSets[kv.Key] = kv.Value;
                foreach (var kv in cache.Backgrounds) bcBackgrounds[kv.Key] = kv.Value;
                shuffleScanned = true;
            }
            logger.Info("Kippix: shuffle covers: " + found.Values.Count(set => set != null) + " games have more than one cover (their own and at least one in BackgroundChanger; " + found.Count + " BackgroundChanger records, " + cache.RecordsRead + " of them read, " + watch.ElapsedMilliseconds + " ms)");
            cache.Save();
        }

        private string[] ShuffleSetOf(Guid gameId)
        {
            lock (shuffleGate)
            {
                string[] known;
                if (shuffleSets.TryGetValue(gameId, out known)) return known;
                if (shuffleScanned) return null;   // (no record: nothing from BackgroundChanger for this game)
            }
            // asked for before the worker got to it: this game's record alone (a small file)
            return BcReadRecord(gameId);
        }

        private string[] BcReadRecord(Guid gameId)
        {
            BcBackgrounds backgrounds;
            string[] set = ShuffleCoverCache.ReadSet(Path.Combine(BcDataDir, "BackgroundChanger", gameId + ".json"), Path.Combine(BcDataDir, "Images"), out backgrounds);
            lock (shuffleGate)
            {
                shuffleSets[gameId] = set;
                bcBackgrounds[gameId] = backgrounds;
            }
            return set;
        }

        private BcBackgrounds BcBackgroundsOf(Guid gameId)
        {
            BcScanStart();
            BcBackgrounds known;
            lock (shuffleGate) if (bcBackgrounds.TryGetValue(gameId, out known) || shuffleScanned) return known;
            BcReadRecord(gameId);
            lock (shuffleGate) return bcBackgrounds[gameId];
        }

        /// <summary>
        /// Which of a game's n covers shows in this period. Two: they take turns. Three or more: n periods go through all of
        /// them in an order shuffled for that round (the game and the round are the seed), and a round never starts with the
        /// cover the round before ended on.
        /// </summary>
        private static int ShuffleIndex(Guid gameId, int n, long period)
        {
            uint h = 2166136261;
            foreach (byte b in gameId.ToByteArray()) h = unchecked((h ^ b) * 16777619u);
            if (period < 0) period = 0;
            if (n == 2) return (int)((h + (ulong)period) % 2);
            long round = period / n;
            int[] order = ShuffleOrder(h, round, n);
            if (round > 0 && order[0] == ShuffleOrder(h, round - 1, n)[n - 1]) { int t = order[0]; order[0] = order[1]; order[1] = t; }
            return order[(int)(period % n)];
        }

        private static int[] ShuffleOrder(uint seed, long round, int n)
        {
            // (the game and the round, well mixed: rounds next to each other must not come out alike)
            uint x = unchecked(seed + (uint)round * 2654435761u);
            x = unchecked((x ^ (x >> 16)) * 0x85EBCA6Bu);
            x = unchecked((x ^ (x >> 13)) * 0xC2B2AE35u);
            var rnd = new Random(unchecked((int)(x ^ (x >> 16))));
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            for (int i = n - 1; i > 0; i--)
            {
                int j = rnd.Next(i + 1);
                int t = order[i]; order[i] = order[j]; order[j] = t;
            }
            return order;
        }

        // ---------------- Playnite's cards ----------------

        private static readonly DependencyProperty ShuffleHookedProperty = DependencyProperty.RegisterAttached("KXShuffleHooked", typeof(bool), typeof(ThemeApi), new PropertyMetadata(false));
        private bool shuffleCardsRegistered;

        /// <summary>Once, at start-up: every card of Playnite's list gets its pick as it goes on screen, before it's first drawn.</summary>
        private void HookShuffleCards()
        {
            if (shuffleCardsRegistered) return;
            shuffleCardsRegistered = true;
            JustifiedPanel.CardPrepared = (item, width) => ShuffleHookCard(item, false, width);
            EventManager.RegisterClassHandler(typeof(ListBoxItem), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
            {
                var item = s as ListBoxItem;
                if (item != null) ShuffleHookCard(item, true);
            }));
        }

        private void ShuffleHookCard(ListBoxItem item, bool again = false, double slotWidth = 0)
        {
            try
            {
                var owner = ItemsControl.ItemsControlFromItemContainer(item);
                if (owner == null && again)
                {
                    // (a panel that puts a card on screen before the list calls it its own: asked once more, after this pass)
                    if (ui != null) ui.BeginInvoke(new Action(() => ShuffleHookCard(item, false, slotWidth)), DispatcherPriority.Loaded);
                    return;
                }
                if (owner == null || owner.Name != "PART_ListGameItems") return;
                ShuffleCard(item, slotWidth);
                if ((bool)item.GetValue(ShuffleHookedProperty)) return;
                item.SetValue(ShuffleHookedProperty, true);
                // reused for another game: its pick (or none) straight away, never the last game's (JustifiedPanel runs CardPrepared right after)
                item.DataContextChanged += (s, a) => { try { if (!(VisualTreeHelper.GetParent(item) is JustifiedPanel)) ShuffleCard(item); } catch (Exception) { } };
            }
            catch (Exception ex) { logger.Warn("Kippix: shuffle covers (card): " + ex.Message); }
        }

        private sealed class CardCover : DependencyObject
        {
            public static readonly DependencyProperty NativeSourceProperty = DependencyProperty.Register("NativeSource", typeof(ImageSource), typeof(CardCover), new PropertyMetadata((d, e) => ((CardCover)d).NativeChanged()));
            public Action NativeChanged;
            public Image Shown, Native;
            public object Entry;
            public Guid Game;
            public string File;
            public bool Own;
            public int Pixels, Ask;
        }

        private readonly ConditionalWeakTable<Image, CardCover> cardCovers = new ConditionalWeakTable<Image, CardCover>();
        private readonly HashSet<CardCover> coversWaiting = new HashSet<CardCover>();
        private readonly Dictionary<Guid, KeyValuePair<string, WeakReference>> ownCoversSeen = new Dictionary<Guid, KeyValuePair<string, WeakReference>>();
        private readonly ConcurrentDictionary<string, Lazy<ImageSource>> ownCoversEarly = new ConcurrentDictionary<string, Lazy<ImageSource>>();
        private double shuffleCardWidth = 280;
        private int coversAheadGen;
        private bool coversFillArmed;

        private CardCover CardCoverOf(FrameworkElement card)
        {
            var img = UiTools.FindByName(card, "KX_ShuffleCover") as Image;
            if (img == null) return null;
            CardCover c;
            if (cardCovers.TryGetValue(img, out c)) return c;
            c = new CardCover { Shown = img, Native = UiTools.FindByName(card, "PART_ImageCover") as Image };
            cardCovers.Add(img, c);
            var made = c;
            c.NativeChanged = () => { try { NativeCoverIn(made); } catch (Exception) { } };
            if (c.Native != null) BindingOperations.SetBinding(c, CardCover.NativeSourceProperty, new Binding("Source") { Source = c.Native });
            return c;
        }

        private void ShuffleCard(FrameworkElement card, double slotWidth = 0)
        {
            var c = CardCoverOf(card);
            if (c == null) return;
            object entry = card.DataContext;
            Guid id = EntryId(entry);
            string pick = ShuffleCoverFile(id), file = pick ?? OwnCoverFile(id);
            bool sameGame = c.Game == id;
            if (sameGame && ReferenceEquals(c.Entry, entry) && c.File == file && c.Own == (pick == null) && (c.Own || c.Pixels >= ShuffleCoverPixels(card, slotWidth))) return;
            int mine = Interlocked.Increment(ref c.Ask), px = ShuffleCoverPixels(card, slotWidth);
            c.Entry = entry;
            c.Game = id;
            c.File = file;
            c.Own = pick == null;
            c.Pixels = px;
            coversWaiting.Remove(c);
            if (NativeCoverIn(c) && c.Own) return;
            ImageSource pic = file != null ? CoverReady(c) : null;
            if (pic != null || c.Own || !sameGame) c.Shown.Source = pic;
            if (pic != null || file == null) return;
            coversWaiting.Add(c);
            FillCoversAfterLayout();
            if (c.Own) return;
            KippixShared.SafeWork.Queue(_ =>
            {
                if (Volatile.Read(ref c.Ask) != mine) return;
                var loaded = Images.Load(pick, px);
                OnUi(() =>
                {
                    if (c.Ask != mine) return;
                    coversWaiting.Remove(c);
                    c.Shown.Source = loaded;
                });
            });
        }

        private string OwnCoverFile(Guid id)
        {
            string file = TileArtOn ? null : CoverOf(id);
            return file == null || file.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? null : file;
        }

        private bool NativeCoverIn(CardCover c)
        {
            if (c.Native == null || c.Native.Source == null || !ReferenceEquals(c.Native.DataContext, c.Entry)) return false;
            // while the async cover loads, the second binding shows Playnite's default cover
            var both = BindingOperations.GetPriorityBindingExpression(c.Native, Image.SourceProperty);
            if (both != null && !ReferenceEquals(both.ActiveBindingExpression, both.BindingExpressions[0])) return false;
            string file = OwnCoverFile(c.Game);
            if (file != null) ownCoversSeen[c.Game] = new KeyValuePair<string, WeakReference>(file, new WeakReference(c.Native.Source));
            if (!c.Own) return true;
            coversWaiting.Remove(c);
            c.Shown.Source = null;
            Lazy<ImageSource> early;
            if (file != null) ownCoversEarly.TryRemove(file, out early);
            return true;
        }

        private ImageSource CoverReady(CardCover c) { return c.Own ? OwnCoverReady(c.Game, c.File) : Images.Peek(c.File, c.Pixels); }

        private ImageSource OwnCoverReady(Guid id, string file)
        {
            KeyValuePair<string, WeakReference> seen;
            var pic = ownCoversSeen.TryGetValue(id, out seen) && seen.Key == file ? seen.Value.Target as ImageSource : null;
            Lazy<ImageSource> early;
            return pic ?? (ownCoversEarly.TryGetValue(file, out early) && early.IsValueCreated ? early.Value : null);
        }

        private void FillCovers()
        {
            foreach (var c in coversWaiting.ToList())
            {
                var pic = CoverReady(c);
                if (pic == null) continue;
                coversWaiting.Remove(c);
                c.Shown.Source = pic;
            }
        }

        private void FillCoversAfterLayout()
        {
            var list = shuffleList;
            if (coversFillArmed || list == null) return;
            coversFillArmed = true;
            EventHandler once = null;
            once = (s, e) =>
            {
                list.LayoutUpdated -= once;
                coversFillArmed = false;
                try { FillCovers(); } catch (Exception ex) { logger.Warn("Kippix: covers after layout: " + ex.Message); }
            };
            list.LayoutUpdated += once;
        }

        private void LoadCoversAhead(ListBox list)
        {
            int gen = Interlocked.Increment(ref coversAheadGen);
            coversWaiting.Clear();
            ownCoversEarly.Clear();
            if (TileArtOn || !list.IsVisible) return;
            foreach (var tile in ComingTiles(list))
            {
                Guid id = EntryId(tile.Key);
                string own = OwnCoverFile(id);
                bool ownReady = own == null || OwnCoverReady(id, own) != null;
                int px = ShuffleCoverPixels(list, tile.Value);
                KippixShared.SafeWork.Queue(_ =>
                {
                    if (Volatile.Read(ref coversAheadGen) != gen) return;
                    string pick = ShuffleCoverFile(id);
                    if (pick != null) { Images.Load(pick, px); return; }
                    // not Playnite's own getter: racing its binding there makes Playnite's cache count the picture twice for good
                    if (!ownReady && ownCoversEarly.GetOrAdd(own, f => new Lazy<ImageSource>(() => Images.LoadUncached(f, px))).Value != null) OnUi(FillCovers);
                });
            }
        }

        private IEnumerable<KeyValuePair<object, double>> ComingTiles(ListBox list)
        {
            var panel = UiTools.FindChild<VirtualizingPanel>(list);
            var mosaic = panel as JustifiedPanel;
            if (mosaic != null) return mosaic.ComingTiles();
            var scroll = panel as IScrollInfo;
            bool down = SideMode && sideItemH > 0;
            int across = down ? Math.Max(1, sideCols) : 1;
            double room = down ? list.ActualHeight : list.ActualWidth, step = down ? sideItemH : shuffleCardWidth, at = scroll == null ? 0 : down ? scroll.VerticalOffset : scroll.HorizontalOffset;
            int from = (int)(at / step) * across, count = Math.Min(48, ((int)(room / step) + 1) * across);
            if (from >= list.Items.Count) from = 0;
            return list.Items.Cast<object>().Skip(from).Take(count).Select(o => new KeyValuePair<object, double>(o, shuffleCardWidth)).ToList();
        }

        private void OnCoversEdited(object sender, ItemUpdatedEventArgs<Game> e)
        {
            try
            {
                var edited = e.UpdatedItems.Where(u => u.OldData != null && u.NewData != null && u.OldData.CoverImage != u.NewData.CoverImage).ToList();
                if (edited.Count == 0) return;
                foreach (var u in edited)
                    if (!string.IsNullOrEmpty(u.OldData.CoverImage)) Images.Forget(api.Database.GetFullFilePath(u.OldData.CoverImage));
                OnUi(ShuffleCardsSoon);
            }
            catch (Exception ex) { logger.Warn("Kippix: covers edited: " + ex.Message); }
        }

        private int ShuffleCoverPixels(FrameworkElement card, double slotWidth = 0)
        {
            double w = slotWidth > 0 ? slotWidth : card.ActualWidth > 0 ? card.ActualWidth : shuffleCardWidth;
            if (slotWidth <= 0 && LayoutNow != 6) shuffleCardWidth = w;
            double scale = tileCacheScale;
            double dpi = 1;
            try
            {
                var win = Application.Current != null ? Application.Current.MainWindow : null;
                var src = PresentationSource.FromVisual(card) ?? (win != null ? PresentationSource.FromVisual(win) : null);
                if (src != null && src.CompositionTarget != null) dpi = src.CompositionTarget.TransformToDevice.M11;
                if (win != null && win.ActualWidth > 100 && DesignWidth > 100) scale = win.ActualWidth / DesignWidth;
            }
            catch (Exception) { }
            double phys = w * scale * dpi;
            return (int)Math.Max(300, Math.Min(600, Math.Ceiling(phys / 100.0) * 100));
        }

        private ListBox shuffleList;
        private bool shuffleSoon;

        /// <summary>
        /// From the tick: Playnite's list (a new one when it makes its screen again) tells us when it has made cards or
        /// scrolled, and the cards on screen are given their picks then. The Loaded handler above isn't enough by itself: WPF
        /// only raises Loaded on a card when something in it asked for it, so cards came up with the game's own cover (all of
        /// them when Playnite starts, and the library view's).
        /// </summary>
        private void ShuffleWatchList()
        {
            var win = Application.Current != null ? Application.Current.MainWindow : null;
            var list = win != null ? MasterFind(win, "PART_ListGameItems") as ListBox : null;
            if (list == null || ReferenceEquals(list, shuffleList)) return;
            if (shuffleList == null) try { api.Database.Games.ItemUpdated += OnCoversEdited; } catch (Exception ex) { logger.Warn("Kippix: covers edited: " + ex.Message); }
            shuffleList = list;
            list.ItemContainerGenerator.StatusChanged += (s, e) =>
            {
                if (list.ItemContainerGenerator.Status == GeneratorStatus.ContainersGenerated) ShuffleRowCards(list);
                ShuffleCardsSoon();
            };
            ((INotifyCollectionChanged)list.Items).CollectionChanged += (s, e) =>
            {
                if (e.Action != NotifyCollectionChangedAction.Reset || !ReferenceEquals(list, shuffleList)) return;
                try { LoadCoversAhead(list); } catch (Exception ex) { logger.Warn("Kippix: covers ahead: " + ex.Message); }
            };
            list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => ShuffleCardsSoon()));
            ShuffleCardsAgain();
        }

        private void ShuffleCardsSoon()
        {
            if (shuffleSoon || ui == null) return;
            shuffleSoon = true;
            ui.BeginInvoke(new Action(() =>
            {
                shuffleSoon = false;
                try { ShuffleCardsAgain(); } catch (Exception ex) { logger.Warn("Kippix: shuffle covers (cards): " + ex.Message); }
            }), DispatcherPriority.Render);
        }

        private void ShuffleRowCards(ListBox list)
        {
            var panel = UiTools.FindChild<VirtualizingPanel>(list);
            if (panel == null || panel is JustifiedPanel) return;
            foreach (var c in panel.Children.OfType<ListBoxItem>())
                if (!(bool)c.GetValue(ShuffleHookedProperty)) ShuffleHookCard(c);
        }

        /// <summary>The cards on screen now, again.</summary>
        private void ShuffleCardsAgain()
        {
            var win = Application.Current != null ? Application.Current.MainWindow : null;
            var list = win != null ? UiTools.FindByName(win, "PART_ListGameItems") as ListBox : null;
            if (list == null) return;
            var panel = VisualTreeHelper.GetChildrenCount(list) > 0 ? UiTools.FindChild<VirtualizingPanel>(list) : null;
            if (panel != null)
            {
                foreach (UIElement child in panel.Children)
                {
                    var c = child as ListBoxItem;
                    if (c != null) ShuffleHookCard(c);
                }
            }
            else
                for (int i = 0; i < list.Items.Count; i++)
                {
                    var c = list.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem;
                    if (c != null) ShuffleHookCard(c);
                }
        }

        // ---------------- the game page ----------------

        private ImageSource shuffleCoverPage;
        private string shufflePageFile;

        /// <summary>The game page's cover when the game has a pick (GameDetails.xaml: shown in place of PART_ImageCover).</summary>
        public ImageSource ShuffleCoverPage { get { return shuffleCoverPage; } }
        public bool HasShuffleCoverPage { get { return shuffleCoverPage != null; } }

        /// <summary>From the game page opening, and from another game being picked while it's open.</summary>
        private void ShufflePageCover(Game game)
        {
            string file = game != null && detailsOpen ? ShuffleCoverFile(game.Id) : null;
            if (file == shufflePageFile) return;
            shufflePageFile = file;
            // (one picture, read here: the page is still unseen, so it never shows the game's own cover first)
            shuffleCoverPage = file != null ? Images.Load(file, 900) : null;
            Notify("ShuffleCoverPage");
            Notify("HasShuffleCoverPage");
        }

        // ---------------- changes ----------------

        private bool shuffleTickSeen, shuffleTickOn;
        private long shuffleTickPeriod = -1;
        private bool shufflePending;

        private bool ShuffleUnseen { get { return ambientOn || playSleeping || !PlayniteActiveNow(); } }

        /// <summary>From the tick: switched on or off, a new day, hour or ten minutes, or another "how often": what's on screen picks again.</summary>
        private void ShuffleTick()
        {
            if (shuffleTickSeen && shuffleList != null && ShuffleUnseen) { shufflePending = true; return; }
            shufflePending = false;
            bool on = ShuffleOn;
            if (IsFullscreen) ShuffleWatchList();
            long period = on ? ShufflePeriodNow() : -1;
            bool first = !shuffleTickSeen;
            if (!first && on == shuffleTickOn && period == shuffleTickPeriod) return;
            shuffleTickSeen = true;
            shuffleTickOn = on;
            shuffleTickPeriod = period;
            if (first) return;   // (start-up: the cards and tiles ask as they're made)
            lock (shuffleGate) { shufflePicks.Clear(); shufflePicksPeriod = period; }
            ShuffleCardsAgain();
            ShufflePageCover(SelectedGameNow());
            ui.BeginInvoke(new Action(RefreshExtraRowCovers), DispatcherPriority.Background);
            if (IsBoardMode) BoardRefillSoon();
            var changed = ShuffleCoversChanged;
            if (changed != null) changed();
        }

        private void ShuffleCatchUp()
        {
            if (!shufflePending || ui == null) return;
            ui.BeginInvoke(new Action(() => { try { ShuffleTick(); } catch (Exception ex) { logger.Warn("Kippix: shuffle covers: " + ex.Message); } }), DispatcherPriority.Background);
        }

        // ---------------- Settings › Home settings › Background › BackgroundChanger › Covers ----------------

        // (in the order they are offered: each start, each day, each hour, every ten minutes; left running for days, a handheld only gets new covers from the timed ones)
        private static readonly int[] ShuffleEveryOrder = { 0, 1, 2, 3 };

        private string ShuffleEveryName(int every)
        {
            switch (every)
            {
                case 1: return Loc("LOC_KX_BcShuffleDay", "Each day");
                case 2: return Loc("LOC_KX_BcShuffleHour", "Each hour");
                case 3: return Loc("LOC_KX_BcShuffleTenMin", "Every ten minutes");
                default: return Loc("LOC_KX_BcShuffleStart", "Each time Playnite starts");
            }
        }

        private static int ShuffleEveryNext(int every)
        {
            int at = Array.IndexOf(ShuffleEveryOrder, every);
            return ShuffleEveryOrder[(at + 1) % ShuffleEveryOrder.Length];
        }

        private void ShuffleRows(ObservableCollection<PickRow> rows)
        {
            bool on = settings.ShuffleCovers;
            rows.Add(BoardSwitch("refresh", "bcshuffle", Loc("LOC_KX_BcShuffle", "Shuffle covers on the home screen"), on,
                Loc("LOC_KX_BcShuffleOn", "A game with covers in it shows a different one each time (its own cover takes its turn too), on its tile and its game page"), Loc("LOC_KX_BcShuffleOff", "Off: each game's own cover"),
                () => { settings.ShuffleCovers = !on; SaveSettings(); PlaySound("move"); BcRowsAgain("bcshuffle"); }));
            if (!on) return;
            rows.Add(new PickRow
            {
                Key = "bcshuffleevery", Icon = "clock", Indent = 42, Text = Loc("LOC_KX_BcShuffleEvery", "A new cover"),
                Sub = ShuffleEveryName(settings.ShuffleCoversEvery),
                Command = new RelayCommand(_ => { settings.ShuffleCoversEvery = ShuffleEveryNext(settings.ShuffleCoversEvery); SaveSettings(); PlaySound("move"); BcRowsAgain("bcshuffleevery"); })
            });
        }
    }
}
