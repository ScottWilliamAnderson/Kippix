using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace KippixHelper
{
    public partial class ThemeApi
    {
        private const bool FilterRestOn = true;
        private const int FilterRestMs = 180, FilterQuietMs = 10000;
        private const double FilterRestSliceMs = 4;

        private FilterEngine filterEngine;
        private object[] filterEntries;
        private List<object> filterShown;
        private FilterPlaces filterPlaces;
        private bool filterMine = true, filterAsked, filterSettling, filterOnWas, filterPanelOver;
        private volatile bool filterStale, filterBuilding;
        private volatile FilterEngine filterBuilt;
        private int filterRev, filterListRev = -1;   // -1: the menu hasn't been used yet; until then Playnite's list keeps its own order
        private object filterGame;
        private string filterUnder;
        private int filterFails, filterRestRun;
        private FilterData filterData;
        private DateTime filterFileAt;
        private bool filterGamesHooked;
        private PlayerProfile filterProfile;
        private INotifyPropertyChanged filterModel;
        private DispatcherTimer filterRestTimer;
        private DispatcherOperation filterSettleOp;
        private readonly ConcurrentDictionary<string, string> filterSaid = new ConcurrentDictionary<string, string>();
        private readonly PerfSeries pfFilterDrop = new PerfSeries(), pfFilterList = new PerfSeries();

        private sealed class FilterPlaces : IComparer
        {
            public Dictionary<object, int> At = new Dictionary<object, int>();

            public bool Has(object o) { return o != null && At.ContainsKey(o); }

            // called by WPF inside Playnite's own list updates: must never throw
            public int Compare(object a, object b)
            {
                int x = 0, y = 0;
                bool hasA = a != null && At.TryGetValue(a, out x), hasB = b != null && At.TryGetValue(b, out y);
                return hasA && hasB ? x.CompareTo(y) : hasA ? -1 : hasB ? 1 : 0;
            }
        }

        private bool FilterOn { get { return settings.LibraryFilter && filterFails < 3 && settings.HomeLayoutMode >= 0 && settings.HomeLayoutMode <= 2 && IsFullscreen; } }
        private bool FilterMine { get { return filterMine && FilterOn; } }
        private bool FilterTable { get { return filterPlaces != null && folderFilter == null && FilterMine; } }
        private bool FilterCanDraw { get { return justPanel != null && CoverStoreActive && settings.CardShape >= CardShapes.Tall && settings.CardShape <= CardShapes.Wide; } }

        private void FilterFailed(string what, Exception ex)
        {
            Interlocked.Increment(ref filterFails);
            logger.Warn(ex, "Kippix: library filter: " + what);
        }

        private string FilterFile { get { return Path.Combine(plugin.GetPluginUserDataPath(), "library-filter.json"); } }

        private void InitFilterData()
        {
            if (!IsFullscreen) return;
            JustifiedPanel.PictureOf = FilterPicture;
            FilterBuildSoon();
        }

        private bool FilterCanRead { get { return api.Database.IsOpen && (earlyInit || timer != null); } }

        private void FilterBuildSoon()
        {
            if (filterBuilding) return;
            filterBuilding = true;
            KippixShared.SafeWork.Queue(_ =>
            {
                try
                {
                    for (int i = 0; i < 1200 && !FilterCanRead; i++) Thread.Sleep(50);
                    if (filterEngine == null) Thread.Sleep(1500);   // Playnite's own start goes first
                    if (!FilterCanRead || !FilterOn) return;
                    FilterHookGames();
                    filterStale = false;
                    filterBuilt = FilterBuild();
                }
                catch (Exception ex) { FilterFailed("its games", ex); }
                finally { filterBuilding = false; }
                OnUi(FilterArrived);
            });
        }

        private void FilterHookGames()
        {
            if (filterGamesHooked) return;
            filterGamesHooked = true;
            api.Database.Games.ItemUpdated += (s, e) => filterStale = true;
            api.Database.Games.ItemCollectionChanged += (s, e) => filterStale = true;
        }

        private FilterEngine FilterBuild()
        {
            string file = FilterFile;
            var at = File.GetLastWriteTimeUtc(file);
            if (filterData == null || at != filterFileAt)
            {
                try { filterData = FilterData.Read(file); }
                catch (Exception ex)
                {
                    logger.Warn("Kippix: library filter: its file can't be read, so it goes by Playnite's own tags: " + ex.Message);
                    filterData = FilterData.Read(null);
                }
                filterFileAt = at;
            }
            filterProfile = profileNow;
            Guid apps = AppsRowWanted ? AppsCategoryId() : Guid.Empty;
            var games = new List<FilterGame>();
            foreach (var g in api.Database.Games.ToList())
                if (g != null && !g.Hidden && ProfileAllowsGame(g) && (apps == Guid.Empty || g.CategoryIds == null || !g.CategoryIds.Contains(apps))) games.Add(FilterGameOf(g, filterData));
            var copies = CopyGroupsNow().Values.Distinct().Select(c => (IList<Guid>)c.Ids).ToList();
            var engine = new FilterEngine(games, filterData.Places, FilterSay, copies);
            if (filterEngine == null) FilterWarm(engine);
            return engine;
        }

        private static FilterGame FilterGameOf(Game g, FilterData data)
        {
            var f = new FilterGame
            {
                Id = g.Id, Name = g.Name ?? "", Installed = g.IsInstalled, Seconds = (long)g.Playtime,
                LastPlayed = g.LastActivity.HasValue ? g.LastActivity.Value.Ticks : 0, Added = g.Added.HasValue ? g.Added.Value.Ticks : 0, Size = (long)(g.InstallSize ?? 0),
                Year = g.ReleaseYear ?? 0, User = g.CommunityScore ?? 0, Critic = g.CriticScore ?? 0
            };
            data.Fill(f, FilterNamesOf(g.Tags), FilterNamesOf(g.Genres), new HashSet<string>(FilterNamesOf(g.Features)), FilterNamesOf(g.Platforms).FirstOrDefault());
            return f;
        }

        private static List<string> FilterNamesOf(IEnumerable<DatabaseObject> all)
        {
            return all == null ? new List<string>() : all.Where(o => o != null && !string.IsNullOrEmpty(o.Name)).Select(o => o.Name).ToList();
        }

        private string FilterSay(string key, string english) { return filterSaid.GetOrAdd(key, k => Loc(k, english)); }

        private void FilterWarm(FilterEngine engine)
        {
            try
            {
                var m = new FilterMenu(FilterSay) { StartInstalled = true };
                m.Swap(engine);
                m.OpenAt(false);
                foreach (var k in new[] { FilterKey.A, FilterKey.Down, FilterKey.X, FilterKey.RT, FilterKey.RB, FilterKey.Left, FilterKey.Down, FilterKey.View, FilterKey.Left, FilterKey.A, FilterKey.Y })
                {
                    m.Press(k, false);
                    for (int i = 0; i < m.GroupCount; i++) m.GroupRow(i);
                    for (int i = 0; i < m.RowCount; i++) m.RowAt(i);
                    m.Hints();
                }
                m.Typed("ro");
                m.SearchClosed();
                if (engine.Games.Length > 0) engine.About(m.Q, engine.Games[0]);
            }
            catch (Exception ex) { logger.Warn("Kippix: library filter: getting ready: " + ex.Message); }
        }

        private void FilterFileLook()
        {
            KippixShared.SafeWork.Queue(_ => { if (filterData != null && File.GetLastWriteTimeUtc(FilterFile) != filterFileAt) filterStale = true; });
        }

        private void FilterArrived()
        {
            var next = filterBuilt;
            if (next == null || filterMenu == null || !FilterOn) return;
            if (!ReferenceEquals(filterProfile, profileNow)) { filterBuilt = null; FilterBuildSoon(); return; }
            if (filterEngine != null && FilterBusy && (DateTime.Now - lastNavKeyAt).TotalMilliseconds < FilterQuietMs) return;
            filterBuilt = null;
            bool first = filterEngine == null;
            if (first) filterMenu.StartInstalled = settings.InstalledOnly;
            filterEngine = next;
            filterEntries = null;
            FilterDo(filterMenu.Swap(next));
            if (first) FilterMineChanged();
        }

        private void FilterTick()
        {
            try
            {
                if (FilterOn != filterOnWas)
                {
                    filterOnWas = !filterOnWas;
                    if (filterOnWas)
                    {
                        if (filterModel != null) ApplyListFilter(true);
                        if (filterEngine != null) FilterMineChanged();
                    }
                    else
                    {
                        if (FilterBusy) FilterClose();
                        if (filterMine) FilterLetGo();
                    }
                }
                if (!filterOnWas || gameRunningNow) return;
                FilterHookModel();
                if (!filterBuilding && !ReferenceEquals(filterProfile, profileNow)) filterStale = true;
                if (filterBuilt != null) FilterArrived();
                else if (filterStale || filterEngine == null) FilterBuildSoon();
                if (FilterHasPresses || filterEngine == null) return;
                bool lost = FilterTable && listFilterView != null && !ReferenceEquals(listFilterView.CustomSort, filterPlaces);
                if (lost && filterAsked && FilterUnderNow() != filterUnder) FilterStepAside();
                else if (lost || filterEntries == null || filterShown == null || filterListRev != filterRev) FilterFollow();
                if (!FilterBusy) FilterAhead();
            }
            catch (Exception ex) { FilterFailed("upkeep", ex); }
        }

        private void FilterSwitched()
        {
            try
            {
                FilterHookModel();
                if (settings.LibraryFilter) { filterMine = true; filterAsked = false; }
                else FilterStepAside();
            }
            catch (Exception ex) { FilterFailed("switching it", ex); }
            FilterTick();
        }

        private object[] FilterEntries()
        {
            if (filterEntries != null) return filterEntries;
            var view = listFilterView;
            if (view == null || filterEngine == null) return null;
            var byId = new Dictionary<Guid, object>();
            for (int tries = 1; ; tries++)
            {
                try
                {
                    foreach (var o in view.SourceCollection) byId[EntryId(o)] = o;
                    break;
                }
                catch (InvalidOperationException) { if (tries == 3) throw; }
            }
            var all = new object[filterEngine.Games.Length];
            for (int i = 0; i < all.Length; i++) byId.TryGetValue(filterEngine.Games[i].Id, out all[i]);
            filterEntries = all;
            return all;
        }

        private bool FilterMap()
        {
            var entries = FilterEntries();
            if (entries == null || filterMenu == null) return false;
            var list = new List<object>(filterMenu.Count);
            for (int i = 0; i < filterMenu.Count; i++)
            {
                var o = entries[filterMenu.Order[i]];
                if (o != null) list.Add(o);
            }
            bool same = filterShown != null && filterShown.Count == list.Count;
            for (int i = 0; i < list.Count && same; i++) same = ReferenceEquals(filterShown[i], list[i]);
            if (!same) filterRev++;
            filterShown = list;
            return true;
        }

        private void FilterMapAgain()
        {
            int was = filterRev, place = justPanel != null ? justPanel.FirstInView : 0;
            object game = FilterFirstGame();
            if (!FilterMap() || filterRev == was || !FilterCanDraw || !justPanel.IsDrawn) return;
            int at = filterShown.IndexOf(game);
            justPanel.Draw(filterShown, at >= 0 ? at : place);
        }

        private void FilterShowCovers(bool top)
        {
            if (FilterBusy) FilterTakeOver();
            if (!FilterMap()) return;
            if (!FilterHasPresses && (justPanel == null || !justPanel.IsDrawn)) { FilterFollow(); return; }
            int at = top ? 0 : Math.Max(0, filterShown.IndexOf(filterGame));
            filterGame = at < filterShown.Count ? filterShown[at] : null;
            if (FilterCanDraw) { justPanel.Draw(filterShown, at); FilterRestSoon(); }
            else if (justPanel != null) FilterSettleSoon();
        }

        private bool FilterSettled
        {
            get
            {
                if (listFilterView.Count != filterShown.Count) return false;
                for (int i = 0; i < filterShown.Count; i++) if (!ReferenceEquals(listFilterView.GetItemAt(i), filterShown[i])) return false;
                return filterPlaces != null || FilterAsAtStart;
            }
        }

        private bool FilterAsAtStart
        {
            get
            {
                var q = filterMenu.Q;
                if (q.Sort != FilterMenu.StartSort || q.Count != (settings.InstalledOnly ? 1 : 0)) return false;
                int installed = filterMenu.Engine.Find("installed:Installed");
                return q.Count == 0 || (installed >= 0 && q.State(installed) > 0);
            }
        }

        private void FilterSettle()
        {
            if (filterSettleOp != null) { filterSettleOp.Abort(); filterSettleOp = null; }
            if (!FilterMine || listFilterView == null || filterShown == null) return;
            if (filterEntries == null) FilterMapAgain();
            filterListRev = filterRev;
            if (FilterSettled) return;
            FilterPutOn();
            if (listFilterView.Count == filterShown.Count) return;
            filterEntries = null;
            FilterMapAgain();
            FilterPutOn();
            filterListRev = filterRev;
            if (listFilterView.Count == filterShown.Count) return;
            if (ProfileFilterActive) filterStale = true;
            if (filterStale || filterBuilding || filterBuilt != null) return;
            logger.Warn("Kippix: library filter: Playnite's list shows " + listFilterView.Count + " games, not " + filterShown.Count);
            FilterStepAside();
        }

        private void FilterPutOn()
        {
            if (listWrapFilter == null || !ReferenceEquals(listFilterView.Filter, listWrapFilter)) ApplyListFilter(false);
            var at = new Dictionary<object, int>(filterShown.Count);
            for (int i = 0; i < filterShown.Count; i++) at[filterShown[i]] = i;
            if (filterPlaces == null) filterPlaces = new FilterPlaces();
            filterPlaces.At = at;
            if (appsInGames) { appsInGames = false; RebuildExtraRowsSoon(); }
            KeepRowGameHook();
            long t0 = JustifiedPanel.Perf ? Stopwatch.GetTimestamp() : 0;
            filterSettling = true;
            try
            {
                if (ReferenceEquals(listFilterView.CustomSort, filterPlaces)) listFilterView.Refresh();
                else listFilterView.CustomSort = filterPlaces;
            }
            finally { filterSettling = false; }
            if (t0 != 0) pfFilterList.Add(PerfMs(t0));
            if (listFilterView.Count > 0 || filterShown.Count > 0) return;
            var list = GamesListNow();
            var selected = list != null ? list.GetBindingExpression(Selector.SelectedItemProperty) : null;
            if (selected != null) selected.UpdateSource();
        }

        private void FilterSettleSoon()
        {
            if (filterSettleOp != null) filterSettleOp.Abort();
            filterSettleOp = ui.BeginInvoke(new Action(() =>
            {
                filterSettleOp = null;
                try
                {
                    FilterSettle();
                    if (FilterBusy && justPanel != null && justList != null) justPanel.HighlightIndex = justList.Items.IndexOf(filterGame);
                }
                catch (Exception ex) { FilterFailed("Playnite's list", ex); }
            }), DispatcherPriority.Background);
        }

        private void FilterHandOver(int place)
        {
            FilterRestStop();
            var panel = justPanel;
            object game = filterGame;
            if (panel != null && panel.IsDrawn && filterShown != null)
            {
                if (place < 0) place = panel.FirstInView;
                if (place >= 0 && place < filterShown.Count) game = filterShown[place];
            }
            FilterSettle();
            if (panel != null) panel.CardsBack();
            if (justList != null && justList.Items.Count > 0) JustGoTo(justList, Math.Max(0, justList.Items.IndexOf(game)));
            if (panel != null) panel.HoldAhead = false;
            FilterPerfSay();
        }

        private void FilterFollow()
        {
            if (FilterHasPresses || !FilterMine || listFilterView == null || detailsOpen || gameRunningNow || libraryMoving || !FilterInFront || (justPanel != null && justPanel.IsDrawn)) return;
            if ((filterEntries == null || filterShown == null) && !FilterMap()) return;
            if (filterListRev < 0) return;
            if (FilterSettled) { filterListRev = filterRev; return; }
            var list = GamesListNow();
            if (list == null) return;
            bool had = list.IsKeyboardFocusWithin;
            if (LibraryOpen && had && ReferenceEquals(list, justList))
            {
                filterGame = justPending ?? list.SelectedItem;
                int at = filterShown.IndexOf(filterGame);
                if (at < 0) at = Math.Min(list.Items.IndexOf(filterGame), filterShown.Count - 1);
                if (FilterCanDraw) justPanel.Draw(filterShown, Math.Max(0, at));
                FilterHandOver(-1);
                if (list.Items.Count == 0 && filterMenu.Labels.Count > 0) FilterDo(filterMenu.OpenAt(true));
                return;
            }
            int was = list.SelectedIndex;
            FilterSettle();
            if (extraRowAt == 0 && list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = Math.Min(Math.Max(was, 0), list.Items.Count - 1);
            if (had) ui.BeginInvoke(new Action(() => { if (!list.IsKeyboardFocusWithin && openPanel == null && !detailsOpen && !kbOpen) FocusSelectedCard(); }), DispatcherPriority.Loaded);
        }

        private void FilterRestSoon()
        {
            FilterRestStop();
            if (!FilterRestOn || !FilterBusy || !FilterCanDraw || filterListRev == filterRev) return;
            if (filterRestTimer == null)
            {
                filterRestTimer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(FilterRestMs) };
                filterRestTimer.Tick += (s, e) => FilterRest();
            }
            filterRestTimer.Interval = TimeSpan.FromMilliseconds(FilterRestMs);
            filterRestTimer.Start();
        }

        private void FilterRestStop()
        {
            filterRestRun++;
            if (filterRestTimer != null) filterRestTimer.Stop();
        }

        private void FilterRest()
        {
            filterRestTimer.Stop();
            try
            {
                if (!FilterBusy || !FilterCanDraw || !justPanel.IsDrawn || detailsOpen || gameRunningNow || filterListRev == filterRev) return;
                double quiet = (DateTime.Now - lastNavKeyAt).TotalMilliseconds;
                filterRestTimer.Interval = TimeSpan.FromMilliseconds(kbOpen || quiet < 0 || quiet >= FilterRestMs ? FilterRestMs : FilterRestMs - quiet + 5);
                if (kbOpen || quiet < FilterRestMs) { filterRestTimer.Start(); return; }
                if (FilterMine && listFilterView != null && FilterSettled) { filterListRev = filterRev; return; }
                FilterRestStep(++filterRestRun, DateTime.Now, false);
            }
            catch (Exception ex) { FilterFailed("rest work", ex); }
        }

        private void FilterRestStep(int run, DateTime began, bool dropped)
        {
            ui.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (run != filterRestRun || !FilterBusy || !FilterCanDraw || !justPanel.IsDrawn) return;
                    if (lastNavKeyAt >= began || kbOpen) { FilterRestSoon(); return; }
                    if (dropped) { FilterSettle(); return; }
                    long t0 = JustifiedPanel.Perf ? Stopwatch.GetTimestamp() : 0;
                    bool none = justPanel.DropCards(FilterRestSliceMs);
                    if (t0 != 0) pfFilterDrop.Add(PerfMs(t0));
                    FilterRestStep(run, began, none);
                }
                catch (Exception ex) { FilterFailed("rest work", ex); }
            }), DispatcherPriority.Background);
        }

        private void FilterPerfSay()
        {
            if (!JustifiedPanel.Perf || pfFilterDrop.Count + pfFilterList.Count == 0) return;
            logger.Info("Kippix: mosaic: perf (library filter): cards taken off at rest " + pfFilterDrop.Count + " times: " + pfFilterDrop + "; Playnite's list set " + pfFilterList.Count + " times: " + pfFilterList);
            pfFilterDrop.Clear();
            pfFilterList.Clear();
        }

        private string FilterUnderNow()
        {
            return api.MainView.GetActiveFilterPreset() + "|" + PlayniteSortNow();
        }

        private void FilterHookModel()
        {
            var win = Application.Current != null ? Application.Current.MainWindow : null;
            var model = win != null ? win.DataContext as INotifyPropertyChanged : null;
            if (model == null || ReferenceEquals(model, filterModel)) return;
            if (filterModel != null) filterModel.PropertyChanged -= FilterModelSaid;
            filterModel = model;
            filterUnder = FilterUnderNow();
            model.PropertyChanged += FilterModelSaid;
            FilterPanelLook();
        }

        private void FilterPanelLook()
        {
            bool over = true.Equals(Prop(filterModel, "FilterPanelVisible")) || true.Equals(Prop(filterModel, "FilterAdditionalPanelVisible")) || true.Equals(Prop(filterModel, "SubFilterVisible"));
            if (over == filterPanelOver) return;
            filterPanelOver = over;
            FilterLayerShow();
        }

        // Playnite says so before it refreshes its list: ours has to be off by the end of this
        private void FilterModelSaid(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "FilterPanelVisible" || e.PropertyName == "FilterAdditionalPanelVisible" || e.PropertyName == "SubFilterVisible") { OnUi(FilterPanelLook); return; }
            if (e.PropertyName != "IsExtraFilterActive" && e.PropertyName != "ActiveFilterPreset") return;
            OnUi(() =>
            {
                string under = FilterUnderNow();
                bool own = e.PropertyName == "IsExtraFilterActive" && api.MainView.GetActiveFilterPreset() == Guid.Empty;
                bool chosen = filterAsked && FilterMine && (own || under != filterUnder);
                filterUnder = under;
                if (chosen) FilterStepAside();
            });
        }

        private void FilterTakeOver()
        {
            filterAsked = false;
            if (filterMine) return;
            filterMine = true;
            filterUnder = FilterUnderNow();
            FilterMineChanged();
        }

        private void FilterStepAside()
        {
            if (!filterMine) return;
            filterMine = filterAsked = false;
            if (!FilterOn && !filterOnWas) return;
            try
            {
                if (FilterBusy) FilterClose();
                FilterLetGo();
            }
            catch (Exception ex) { FilterFailed("stepping aside", ex); }
        }

        private void FilterLetGo()
        {
            FilterRestStop();
            if (filterSettleOp != null) { filterSettleOp.Abort(); filterSettleOp = null; }
            bool sorted = filterPlaces != null;
            filterPlaces = null;
            if (filterListRev >= 0) filterRev++;
            if (listFilterView != null)
            {
                var win = Application.Current != null ? Application.Current.MainWindow : null;
                object games = win != null && win.DataContext != null ? Prop(win.DataContext, "GamesView") : null;
                var refresh = games != null ? games.GetType().GetMethod("RefreshView", Type.EmptyTypes) : null;
                bool playniteWill = games != null && true.Equals(Prop(games, "IgnoreViewConfigChanges"));
                if (!sorted) { if (!playniteWill) listFilterView.Refresh(); }
                else if (refresh != null) refresh.Invoke(games, null);
                else listFilterView.CustomSort = null;
                ui.BeginInvoke(new Action(() => { SortShuffleTick(); ApplySlotPins(false); }), DispatcherPriority.Background);
            }
            FilterMineChanged();
        }

        private void FilterMineChanged()
        {
            foreach (string n in new[] { "InstalledOnlyOn", "PlayniteFilterMarksShown", "HomeLabelOwn", "HomeLabelText", "HomeSearchShown", "FilterAbove" }) Notify(n);
            FilterLayerShow();
            if (LibraryOpen && justList != null) LibraryHeaderFor(justPending ?? justList.SelectedItem);
        }

        private bool FilterInstalled(bool on)
        {
            if (filterMenu == null) return false;
            try
            {
                var did = filterMenu.Installed(on);
                if (!FilterOn) { filterEntries = null; return false; }
                if (did != FilterDid.Nothing) FilterDo(did);
                return filterMine && filterListRev >= 0;
            }
            catch (Exception ex) { FilterFailed("Installed only", ex); return false; }
        }

        private object FilterFirstGame()
        {
            var panel = justPanel;
            if (panel == null || !panel.IsDrawn || filterShown == null) return null;
            int i = panel.FirstInView;
            return i >= 0 && i < filterShown.Count ? filterShown[i] : null;
        }

        private ImageSource FilterPicture(object entry, double width)
        {
            Guid id = EntryId(entry);
            BitmapSource picture;
            string file;
            if (coverStore == null) return null;
            if (!coverStore.TryGet(id, out picture, out file)) { coverStore.Want(id); return null; }
            int pixels = picture != null && justPanel != null ? ShuffleCoverPixels(justPanel, width) : 0;
            return (pixels > CoverStore.PixelWidth ? Images.Peek(file, pixels) : null) ?? picture;
        }
    }
}
