using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace KippixHelper
{
    public partial class ThemeApi
    {
        private const double FilterPanelLeft = 40, FilterPanelTop = 104, FilterCoversLeft = 878, FilterEdge = 72, FilterRightEdge = 60, FilterFoot = 72;
        private const int FilterSlideMs = 160, FilterAheadQuietMs = 4000;

        private FilterMenu filterMenu;
        private Grid filterLayer;
        private Panel filterStage;
        private FilterPanel filterPanel;
        private FilterTopLine filterTop;
        private FilterHints filterHints;
        private TextBlock filterNone;
        private FrameworkElement filterNoGames;
        private TranslateTransform filterSlide;
        private FilterTextCache filterText;
        private FilterLook filterLook;
        private double filterWide, filterTall, filterDip, filterLineLeft = FilterEdge, filterLineRight;
        private object filterLineEntry;
        private string filterLineName = "", filterLineAbout = "", filterLabelSaid;
        private bool filterPanelUp, filterShadeWas, filterRaising;
        private DispatcherOperation filterRising, filterHand;
        private int filterAheadStep;

        private bool FilterMenuOpen { get { return filterMenu != null && filterMenu.Open; } }
        private bool FilterHasPresses { get { return filterMenu != null && filterMenu.HasPresses; } }
        private bool FilterBusy { get { return filterMenu != null && (filterMenu.Open || filterMenu.Line); } }
        private bool FilterLineShown { get { return filterEngine != null && filterMenu != null && LibraryOpen && FilterMine; } }
        private bool FilterShadeOn { get { return !detailsOpen && (FilterMenuOpen || (FilterLineShown && filterMenu.Labels.Count > 0)); } }
        public bool KbBoxShown { get { return !(kbOpen && filterMenu != null && filterMenu.Typing); } }
        private bool FilterLabelOn { get { return filterEngine != null && filterMenu != null && FilterMine; } }

        private string FilterLabelText
        {
            get
            {
                var labels = filterMenu.Labels;
                var s = new StringBuilder(filterMenu.CountText);
                for (int i = 0; i < labels.Count; i++)
                {
                    s.Append(i == 0 ? " \u00B7 " : ", ");
                    if (s.Length > 70) { s.AppendFormat(FilterSay("LOC_KX_FltMore", "{0} more"), labels.Count - i); break; }
                    s.Append(labels[i].Text);
                }
                return s.ToString();
            }
        }

        private void InitFilter()
        {
            filterMenu = new FilterMenu(FilterSay);
            EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyUpEvent, new KeyEventHandler(FilterKeyUp), true);
            if (JustifiedPanel.Perf) filterTimes = new FilterTiming[256];
            InitFilterData();
        }

        private void FilterDo(FilterDid d, int place = -1)
        {
            if (d == FilterDid.Nothing) return;
            string sound = filterMenu.Sound;
            int rows = filterMenu.ScrollRows;
            if (sound != null && sound != "move") lastActionSound = DateTime.Now;   // or the highlight's own move sounds as well
            try
            {
                if (filterRising != null && (d & (FilterDid.ToGames | FilterDid.Filter | FilterDid.Scroll | FilterDid.Search)) != 0) FilterRaise();
                if ((d & FilterDid.SearchEnd) != 0 && kbOpen) CloseKeyboard(filterMenu.HasPresses);
                if ((d & FilterDid.Opened) != 0 || (filterMenu.Open && !filterPanelUp)) FilterOpen();
                if ((d & FilterDid.Closed) != 0) FilterAway();
                if ((d & FilterDid.Filter) != 0) FilterShowCovers((d & FilterDid.Top) != 0);
                if ((d & FilterDid.Scroll) != 0 && FilterHasPresses && justPanel != null)
                    for (int i = Math.Abs(rows); i > 0; i--) if (rows < 0) justPanel.LineUp(); else justPanel.LineDown();
                FilterDraw();
                if ((d & FilterDid.Search) != 0) FilterAsk();
                if ((d & FilterDid.ToGames) != 0) FilterHandOver(place);
                if ((d & FilterDid.ToTopBar) != 0) FilterToTopBar();
                if ((d & FilterDid.Filter) != 0)
                {
                    FilterLineGame(filterLineEntry);
                    if (!FilterHasPresses) FilterLabelSay();
                    FilterShade();
                    if (FilterBusy) BgDriveTick();
                }
                if (FilterHasPresses && FilterMay) FilterFocus();
            }
            catch (Exception ex)
            {
                FilterFailed("a press", ex);
                FilterClose();
            }
            if (sound != null) PlaySound(sound);
        }

        private void FilterOpen()
        {
            FilterHandDrop();
            if (libraryMoving) LibraryMoved();
            if (!FilterLayerReady()) throw new InvalidOperationException("the screen has no place for the menu");
            FilterLookNow();
            FilterFileLook();
            bool first = filterMenu.Open && !filterPanelUp;
            if (!LibraryOpen || justPanel == null || justList == null)
            {
                var list = GamesListNow();
                filterGame = list != null ? list.SelectedItem : null;
                FilterLayerShow();
                FilterFocus();
                if (filterRising == null) filterRising = ui.BeginInvoke(new Action(FilterRaiseSoon), DispatcherPriority.Background);
                return;
            }
            if (!justPanel.IsDrawn) filterGame = justPending ?? justList.SelectedItem;
            FilterCovers(first);
            FilterLayerShow();
            FilterFocus();
            if (first && !ReduceMotionNow)
            {
                var slide = new DoubleAnimation(-24, 0, new Duration(TimeSpan.FromMilliseconds(FilterSlideMs))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
                var moved = filterSlide;
                slide.Completed += (s, e) => moved.BeginAnimation(TranslateTransform.XProperty, null);
                moved.BeginAnimation(TranslateTransform.XProperty, slide);
            }
        }

        private void FilterCovers(bool narrower)
        {
            if (justRestTimer != null) justRestTimer.Stop();
            justPending = null;
            justPanel.HoldAhead = true;
            object corner = filterLayer.TryFindResource("KX_CardCorner");
            if (corner is CornerRadius) JustifiedPanel.PictureCorner = ((CornerRadius)corner).TopLeft;
            if (narrower) ApplyJustified(justList);
            FilterShowCovers(false);
        }

        private void FilterRaiseSoon()
        {
            try { FilterRaise(); }
            catch (Exception ex) { FilterFailed("opening the library behind it", ex); FilterClose(); }
        }

        private void FilterRaise()
        {
            if (filterRising != null) { filterRising.Abort(); filterRising = null; }
            if (!FilterBusy) return;
            filterRaising = true;
            try
            {
                FilterTakeOver();
                if (filterEntries == null || filterShown == null) FilterMap();
                if (!LibraryOpen && !OpenLibraryView()) { FilterClose(); return; }
                LibraryMoved();
                if (justPanel == null || !ReferenceEquals(justList, GamesListNow())) ApplyCardLayout();
                if (justPanel == null || justList == null) { FilterClose(); return; }
                FilterCovers(false);
            }
            finally { filterRaising = false; }
            FilterLayerShow();
            if (FilterHasPresses && FilterMay) FilterFocus();
        }

        private void FilterSetupPanel(JustifiedPanel p)
        {
            if (filterShown == null || !(filterRaising || FilterHasPresses) || !CoverStoreActive || settings.CardShape < CardShapes.Tall || settings.CardShape > CardShapes.Wide) return;
            p.Draw(filterShown, Math.Max(0, filterShown.IndexOf(filterGame)));
        }

        private void FilterAway()
        {
            if (!LibraryOpen || justPanel == null || justList == null)
            {
                FilterRiseDrop();
                filterMenu.Close();
                if (filterListRev >= 0 || !FilterAsAtStart) FilterHandOver(-1);
                FocusSelectedCard();
                FilterLayerShow();
                return;
            }
            FilterKeepGame();
            FilterLayerShow();
            FilterWiden();
            FilterLineGame(filterGame);
            if (!filterMenu.HasPresses) filterHand = ui.BeginInvoke(new Action(FilterHandNow), DispatcherPriority.Background);
        }

        private void FilterWiden()
        {
            ApplyJustified(justList);
            if (FilterCanDraw && filterShown != null) justPanel.Draw(filterShown, Math.Max(0, filterShown.IndexOf(filterGame)));
        }

        private void FilterKeepGame()
        {
            if (justPanel.IsDrawn) { filterGame = FilterFirstGame() ?? filterGame; return; }
            filterGame = justPending ?? justList.SelectedItem;
            if (justRestTimer != null) justRestTimer.Stop();
            justPending = null;
        }

        private void FilterHandDrop() { if (filterHand != null) { filterHand.Abort(); filterHand = null; } }
        private void FilterRiseDrop() { if (filterRising != null) { filterRising.Abort(); filterRising = null; } }

        private void FilterHandNow()
        {
            bool due = filterHand != null;
            FilterHandDrop();
            if (FilterHasPresses) return;
            try
            {
                if (due) FilterHandOver(-1);
                if (filterLayer != null && filterLayer.IsKeyboardFocused) FocusSelectedCard();
            }
            catch (Exception ex) { FilterFailed("back to the covers", ex); }
            FilterTimesSay();
        }

        private bool FilterStranded { get { return !FilterHasPresses && (filterHand != null || (filterLayer != null && filterLayer.IsKeyboardFocused)); } }

        private void FilterGiveWay()
        {
            if (FilterBusy) FilterClose();
            else if (FilterStranded) FilterHandNow();
        }

        private void FilterClose()
        {
            if (filterMenu == null) return;
            try
            {
                bool cards = LibraryOpen && justPanel != null && justList != null, typing = filterMenu.Typing;
                FilterHeldStop();
                FilterRiseDrop();
                FilterHandDrop();
                if (cards) FilterKeepGame();
                filterMenu.Close();
                if (typing && kbOpen) CloseKeyboard(false);
                if (cards) FilterWiden();
                if (cards || filterListRev >= 0 || !FilterAsAtStart) FilterHandOver(-1);
                if (filterLayer != null && filterLayer.IsKeyboardFocusWithin) FocusSelectedCard();
                FilterLayerShow();
                FilterTimesSay();
            }
            catch (Exception ex)
            {
                logger.Warn("Kippix: library filter: closing: " + ex.Message);
                if (justPanel != null) justPanel.CardsBack();
            }
        }

        private void FilterAsk()
        {
            OpenKeyboard(FilterSay("LOC_KX_FltSearchTags", "Search tags"), filterMenu.Text, t => FilterTyped(null), t => FilterTyped(t), () => FilterTyped(null));
            kbLiveNow = true;
        }

        private void FilterTyped(string text)
        {
            long t0 = filterTimes != null ? Stopwatch.GetTimestamp() : 0;
            var did = text == null ? filterMenu.SearchClosed() : filterMenu.Typed(text);
            FilterDo(did);
            if (t0 != 0 && text != null) FilterTimed("letter", t0);
        }

        private void FilterToTopBar()
        {
            FilterHandOver(-1);
            var win = Application.Current.MainWindow;
            var bar = UiTools.FindByName(win, "KX_TopBar");
            var on = Keyboard.FocusedElement as FrameworkElement;
            var from = on != null ? BoundsIn(on, win) : Rect.Empty;
            if (bar != null) UpToBar(win, bar, from.IsEmpty ? 0 : from.Left + from.Width / 2);
        }

        private void FilterFocus()
        {
            if (filterLayer != null && filterLayer.Visibility == Visibility.Visible && !filterLayer.IsKeyboardFocused) Keyboard.Focus(filterLayer);
        }

        private bool FilterKeepsFocus()
        {
            if (FilterHasPresses) { FilterFocus(); return true; }
            return FilterMenuOpen && justPending != null && justList != null && justList.IsKeyboardFocusWithin;
        }

        private void FilterFocusLeft(object sender, KeyboardFocusChangedEventArgs e)
        {
            try
            {
                var card = e.NewFocus as ListBoxItem;
                if (card == null || !FilterHasPresses || !FilterMay || justList == null || !justList.IsAncestorOf(card)) return;
                if (justPanel != null && justPanel.IsDrawn)
                {
                    ui.BeginInvoke(new Action(() => { if (FilterHasPresses && FilterMay) FilterFocus(); }), DispatcherPriority.Input);
                    return;
                }
                filterMenu.InGames();
                if (justPanel != null) justPanel.HoldAhead = false;
                FilterDraw();
            }
            catch (Exception ex) { logger.Warn("Kippix: library filter: highlight: " + ex.Message); }
        }

        private bool FilterLayerReady()
        {
            if (filterLayer != null && PresentationSource.FromVisual(filterLayer) != null) return true;
            var win = Application.Current != null ? Application.Current.MainWindow : null;
            var stage = win != null ? UiTools.FindByName(win, "KX_Stage") as Panel : null;
            if (stage == null) return false;
            FilterLayerGone();
            if (filterText == null)
            {
                filterText = new FilterTextCache();
                Application.Current.Deactivated += (s, e) => FilterHeldStop();
                win.PreviewMouseLeftButtonDown += (s, e) => { if (e.StylusDevice == null && FilterTap(e.GetPosition(win))) e.Handled = true; };
            }
            filterPanel = new FilterPanel(filterText)
            {
                Margin = new Thickness(FilterPanelLeft, FilterPanelTop, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
                RenderTransform = filterSlide = new TranslateTransform(), Ask = FilterSay("LOC_KX_FltSearchTags", "Search tags"), NoTags = FilterSay("LOC_KX_FltNoTags", "No tags found")
            };
            filterPanel.MouseWheel += (s, e) =>
            {
                e.Handled = true;
                try { FilterDo(filterMenu.ScrollTo(filterMenu.Top - Math.Sign(e.Delta) * 3)); }
                catch (Exception ex) { FilterFailed("the mouse wheel", ex); }
            };
            filterTop = new FilterTopLine(filterText) { Margin = new Thickness(0, 24, 0, 0), VerticalAlignment = VerticalAlignment.Top, ClearAll = FilterSay("LOC_KX_FltClearAll", "Clear all"), More = FilterSay("LOC_KX_FltMore", "{0} more") };
            filterHints = new FilterHints(filterText) { Margin = new Thickness(FilterEdge, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
            filterNone = new TextBlock { Text = FilterSay("LOC_KX_FltNoGames", "No games match these filters"), FontSize = 40, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            filterLayer = new Grid { Focusable = true, FocusVisualStyle = null, Visibility = Visibility.Collapsed };
            KeyboardNavigation.SetIsTabStop(filterLayer, false);
            filterLayer.LostKeyboardFocus += FilterFocusLeft;
            foreach (UIElement part in new UIElement[] { filterNone, filterPanel, filterTop, filterHints }) filterLayer.Children.Add(part);
            filterStage = stage;
            filterStage.SizeChanged += FilterStageSized;
            int at = stage.Children.IndexOf(UiTools.FindByName(win, "PART_ElemGameDetails"));
            stage.Children.Insert(at < 0 ? Math.Min(1, stage.Children.Count) : at, filterLayer);
            return true;
        }

        private void FilterLayerGone()
        {
            if (filterStage != null) { filterStage.SizeChanged -= FilterStageSized; filterStage.Children.Remove(filterLayer); }
            filterStage = null;
            filterLayer = null;
            filterLook = null;
        }

        private void FilterStageSized(object sender, SizeChangedEventArgs e) { FilterLookAgain(); }

        private bool FilterLookNow()
        {
            double w = filterStage.ActualWidth, h = filterStage.ActualHeight, dip = VisualTreeHelper.GetDpi(filterLayer).PixelsPerDip;
            if (w < 1 || h < 1) { w = DesignWidth; h = DesignHeight; }
            var look = FilterLook.Read(filterLayer);
            if (look.SameAs(filterLook) && w == filterWide && h == filterTall && dip == filterDip) return false;
            filterLook = look; filterWide = w; filterTall = h; filterDip = dip;
            filterText.SetFonts(look.Font, look.BoldFont, dip);
            filterPanel.SetLook(look, h - FilterPanelTop - FilterFoot);
            filterTop.SetLook(look);
            filterHints.SetLook(look);
            filterHints.Width = w - FilterEdge - FilterRightEdge;
            filterNone.FontFamily = look.BoldFont;
            filterNone.Foreground = look.Ink;
            filterMenu.FullRows = filterPanel.RowsOnScreen;
            return true;
        }

        private void FilterLookAgain()
        {
            try { if (filterLayer != null && filterLayer.Visibility == Visibility.Visible && FilterLookNow()) FilterDraw(); }
            catch (Exception ex) { logger.Warn("Kippix: library filter: its look: " + ex.Message); }
        }

        private void FilterLayerShow()
        {
            try
            {
                bool line = FilterLineShown;
                filterPanelUp = FilterMenuOpen;
                FilterHeaderShow(!line);
                FilterLabelSay();
                FilterShade();
                if (!FilterOn) { FilterLayerGone(); return; }
                if (detailsOpen || filterPanelOver || !(line || FilterMenuOpen))
                {
                    if (filterLayer != null) filterLayer.Visibility = Visibility.Collapsed;
                    return;
                }
                if (!FilterLayerReady()) return;
                bool was = filterLayer.Visibility == Visibility.Visible;
                filterPanel.Opacity = filterTop.Opacity = filterHints.Opacity = 1;
                filterPanel.Visibility = filterMenu.Open ? Visibility.Visible : Visibility.Collapsed;
                filterTop.Visibility = filterHints.Visibility = line ? Visibility.Visible : Visibility.Collapsed;
                filterLayer.Visibility = Visibility.Visible;
                if (!was || filterLook == null) FilterLookNow();
                if (line) LibraryHeaderFit();
                FilterDraw();
            }
            catch (Exception ex) { logger.Warn("Kippix: library filter: its place on the screen: " + ex.Message); }
        }

        private void FilterHeaderShow(bool on)
        {
            var header = libraryHeaderEl;
            if (header == null && LibraryOpen && Application.Current != null) header = UiTools.FindByName(Application.Current.MainWindow, "KX_LibraryHeader");
            if (header != null && header.Opacity != (on ? 1 : 0)) header.Opacity = on ? 1 : 0;
            if ((filterNoGames == null || !filterNoGames.IsLoaded) && LibraryOpen && Application.Current != null) filterNoGames = UiTools.FindByName(Application.Current.MainWindow, "KX_NoGames");
            if (filterNoGames != null && filterNoGames.Opacity != (on ? 1 : 0)) filterNoGames.Opacity = on ? 1 : 0;
        }

        private void FilterShade()
        {
            if (FilterShadeOn == filterShadeWas) return;
            filterShadeWas = FilterShadeOn;
            ui.BeginInvoke(new Action(UpdateTopBarFade), DispatcherPriority.Background);
        }

        private void FilterLabelSay()
        {
            string text = FilterLabelOn ? FilterLabelText : null;
            if (text == filterLabelSaid) return;
            filterLabelSaid = text;
            Notify("HomeLabelOwn");
            Notify("HomeLabelText");
        }

        private void FilterDraw()
        {
            if (filterLayer == null || filterLook == null || filterLayer.Visibility != Visibility.Visible) return;
            if (filterMenu.Open) filterPanel.Show(filterMenu);
            FilterDrawLine();
            if (FilterLineShown) filterHints.Show(filterMenu);
            var none = FilterLineShown && filterMenu.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (none == Visibility.Visible) filterNone.Margin = new Thickness(filterMenu.Open ? FilterCoversLeft : FilterEdge, Math.Round(filterTall * 480 / 1080), FilterRightEdge, 0);
            if (filterNone.Visibility != none) filterNone.Visibility = none;
        }

        private void FilterDrawLine()
        {
            if (filterLayer == null || filterLook == null || filterLayer.Visibility != Visibility.Visible || !FilterLineShown) return;
            bool game = !filterMenu.HasPresses && filterMenu.Count > 0 && filterLineName.Length > 0;
            filterTop.Show(filterMenu, game ? filterLineName : null, game ? filterLineAbout : null, filterLineLeft, filterLineRight > filterLineLeft ? filterLineRight : filterWide - 200);
        }

        private void FilterLineGame(object entry)
        {
            filterLineEntry = entry;
            string name = "", about = "";
            int at = -1;
            if (entry != null && filterEngine != null)
            {
                if (filterEntries != null) at = Array.IndexOf(filterEntries, entry);
                else { Guid id = EntryId(entry); at = Array.FindIndex(filterEngine.Games, x => x.Id == id); }
            }
            if (at >= 0) { var g = filterEngine.Games[at]; name = g.Name; about = g.Platform + "\n" + filterEngine.About(filterMenu.Q, g); }
            else
            {
                var game = EntryGame(entry);
                if (game != null) name = game.Name ?? "";
            }
            if (name == filterLineName && about == filterLineAbout) return;
            filterLineName = name;
            filterLineAbout = about;
            FilterDrawLine();
        }

        private void FilterLineFit(double left, double end)
        {
            var bar = filterStage != null && libraryHeaderEl != null ? VisualTreeHelper.GetParent(libraryHeaderEl) as UIElement : null;
            if (bar == null || !FilterLineShown) return;
            double off = bar.TranslatePoint(new Point(0, 0), filterStage).X, from = Math.Max(FilterEdge, off + left), to = off + end - 24;
            if (Math.Abs(from - filterLineLeft) < 0.5 && Math.Abs(to - filterLineRight) < 0.5) return;
            filterLineLeft = Math.Round(from);
            filterLineRight = Math.Round(to);
            FilterDrawLine();
        }

        private void FilterAhead()
        {
            if (filterAheadStep > 4 || openPanel != null || detailsOpen || ambientOn || introOn || confirmOpen || kbOpen || libraryMoving || (anyRunning && !playniteActive)) return;
            if ((DateTime.Now - lastNavKeyAt).TotalMilliseconds < FilterAheadQuietMs) return;
            if (!FilterLayerReady()) return;
            FilterLookNow();
            switch (filterAheadStep++)
            {
                case 1:
                    for (int i = 0; i < filterMenu.GroupCount; i++) filterText.Get(filterMenu.GroupRow(i).Name, filterLook.NameSize, false, 0);
                    break;
                case 2:
                    for (int i = 0; i < Math.Min(filterMenu.RowCount, filterPanel.RowsOnScreen); i++)
                    {
                        var r = filterMenu.RowAt(i);
                        filterText.Get(r.Name, r.Small ? filterLook.SmallSize : filterLook.NameSize, false, 0);
                        if (!string.IsNullOrEmpty(r.Count)) filterText.Number(r.Count, filterLook.CountSize);
                    }
                    break;
                case 3:
                    filterPanel.Show(filterMenu);
                    FilterGlance(filterPanel);
                    break;
                case 4:
                    if (FilterLineShown) break;
                    filterTop.Show(filterMenu, null, null, FilterEdge, filterWide - 200);
                    filterHints.Show(filterMenu);
                    FilterGlance(filterTop, filterHints);
                    break;
            }
        }

        private void FilterGlance(params FrameworkElement[] parts)
        {
            foreach (var part in new FrameworkElement[] { filterPanel, filterTop, filterHints }) if (filterLayer.Visibility != Visibility.Visible) part.Visibility = Visibility.Collapsed;
            foreach (var part in parts) { part.Opacity = 0.01; part.Visibility = Visibility.Visible; }
            filterLayer.Visibility = Visibility.Visible;
            var seen = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(60) };
            seen.Tick += (s, e) => { seen.Stop(); FilterLayerShow(); };
            seen.Start();
        }

        private struct FilterTiming { public string Kind; public double Press, Drawn; }
        private FilterTiming[] filterTimes;
        private int filterTimed;

        private static string FilterKind(FilterKey k, FilterDid did)
        {
            if ((did & FilterDid.Closed) != 0) return "close";
            if ((did & FilterDid.Filter) != 0) return "tick";
            if ((did & FilterDid.Opened) != 0) return "open";
            if ((did & FilterDid.ToGames) != 0) return "into the covers";
            if ((did & FilterDid.Search) != 0) return "search";
            return k <= FilterKey.Down ? "move" : k == FilterKey.LB || k == FilterKey.RB ? "group" : "other";
        }

        private void FilterTimed(string kind, long t0)
        {
            int at = filterTimed++ % filterTimes.Length;
            filterTimes[at] = new FilterTiming { Kind = kind, Press = PerfMs(t0), Drawn = -1 };
            ui.BeginInvoke(new Action(() => { if (filterTimes[at].Kind == kind) filterTimes[at].Drawn = PerfMs(t0); }), DispatcherPriority.Loaded);
        }

        private void FilterTimesSay()
        {
            if (filterTimes == null || filterTimed == 0) return;
            foreach (var kind in filterTimes.Take(Math.Min(filterTimed, filterTimes.Length)).GroupBy(t => t.Kind))
                logger.Info("Kippix: mosaic: perf (library filter): " + kind.Key + ", " + kind.Count() + " times: the press " + FilterMiddle(kind.Select(t => t.Press)) + "; with its layout and drawing " + FilterMiddle(kind.Where(t => t.Drawn >= 0).Select(t => t.Drawn)));
            filterTimed = 0;
        }

        private static string FilterMiddle(IEnumerable<double> ms)
        {
            var v = ms.OrderBy(x => x).ToList();
            return v.Count == 0 ? "not known" : string.Format(CultureInfo.InvariantCulture, "median {0:0.00} / worst {1:0.00} ms", v[v.Count / 2], v[v.Count - 1]);
        }
    }
}
