using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Playnite.SDK.Events;

namespace KippixHelper
{
    public partial class ThemeApi
    {
        [DllImport("user32.dll", EntryPoint = "InSendMessage")]
        private static extern bool FilterKeyFromPlaynite();

        private const int FilterFirstMs = 380, FilterComboMs = 280;

        private readonly HashSet<ControllerInput> filterTaken = new HashSet<ControllerInput>();
        private readonly Dictionary<Key, long> filterKeysDown = new Dictionary<Key, long>();
        private ControllerInput filterCombo = ControllerInput.None, filterStick = ControllerInput.None;
        private long filterComboAt, filterStickAt;
        private Key filterSkip = Key.None;
        private bool filterHolding;
        private FilterKey filterHeld;
        private object filterHeldBy;
        private int filterHeldWait;
        private long filterHeldFrom, filterHeldAt, filterHeldSeen;
        private DateTime filterDragFrom;
        private int filterDragTop;

        private static double FilterMs(long since) { return (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency; }

        private bool FilterClear
        {
            get
            {
                return filterMenu != null && FilterOn && openPanel == null && !detailsOpen && !confirmOpen && !guideBarOpen && !ambientOn && !introOn && !IsMasterMoving && !boardEditing && !descReaderOpen
                    && !bgMoveOn && !splashEditOn && !lpOpen && !galleryEditOpen && !colourOpen && mediaTileMoving == null && padCapture == null && !filterPanelOver && !StatusScreenUp();
            }
        }

        private static bool FilterInFront { get { var win = Application.Current != null ? Application.Current.MainWindow : null; return win == null || win.IsActive; } }
        private bool FilterMay { get { return !kbOpen && FilterClear; } }

        private bool FilterWants(ControllerInput b)
        {
            return FilterMay && FilterTakes(remapRaised == null ? RemapPhysical(b) : b);
        }

        private bool FilterTakes(ControllerInput b)
        {
            if (b == ControllerInput.None || b == ControllerInput.Guide) return false;
            if (filterMenu.HasPresses || b == ControllerInput.LeftShoulder || b == ControllerInput.RightShoulder) return true;
            if (b == ControllerInput.Back) return comboFirst != ControllerInput.Start && (filterMenu.Open || (FilterLineShown && filterMenu.Labels.Count > 0));
            return filterMenu.Open && (b == ControllerInput.B || b == ControllerInput.X || b == ControllerInput.Y);
        }

        private bool FilterPad(KeyEventArgs e, ControllerInput b, bool pressed)
        {
            try
            {
                if (!pressed) return false;
                filterTaken.Remove(b);
                if (!FilterMay) return false;
                bool combos = settings.GuideGoesHome && settings.HomeButton == 1 && !gameRunningNow;
                if (combos && filterCombo != ControllerInput.None && FilterMs(filterComboAt) < FilterComboMs && b == (filterCombo == ControllerInput.Back ? ControllerInput.Start : ControllerInput.Back))
                {
                    filterCombo = ControllerInput.None;
                    filterTaken.Add(b);
                    HoldBackHome();
                    return true;
                }
                if (!FilterTakes(b))
                {
                    if (b == ControllerInput.LeftStick || b == ControllerInput.RightStick) filterAsked = true;
                    if (b == ControllerInput.RightStick && filterMenu.Open) FilterClose();
                    if (!FilterStranded) return false;
                    FilterHandNow();
                    JustCommitUnlessMove(e);
                    if (b != ControllerInput.A && b != ControllerInput.X) return false;
                    ReplayButton(e.GetType(), b, null);   // this press went to the menu, not to the card that has the highlight now
                    filterTaken.Add(b);
                    return true;
                }
                filterTaken.Add(b);
                lastNavKeyAt = DateTime.Now;
                if (filterEngine == null) { PlaySound("back"); return true; }
                long now = Stopwatch.GetTimestamp();
                FilterKey k;
                switch (b)
                {
                    case ControllerInput.A: k = FilterKey.A; break;
                    case ControllerInput.B: k = FilterKey.B; break;
                    case ControllerInput.X: k = FilterKey.X; break;
                    case ControllerInput.Y: k = FilterKey.Y; break;
                    case ControllerInput.LeftShoulder: k = FilterKey.LB; break;
                    case ControllerInput.RightShoulder: k = FilterKey.RB; break;
                    case ControllerInput.RightStickUp: k = FilterKey.StickUp; break;
                    case ControllerInput.RightStickDown: k = FilterKey.StickDown; break;
                    case ControllerInput.Start: filterCombo = b; filterComboAt = now; return true;
                    case ControllerInput.Back: filterCombo = b; filterComboAt = now; k = FilterKey.View; break;
                    default: FilterStickWay(b, now); return true;
                }
                if (filterHolding && b.Equals(filterHeldBy) && k >= FilterKey.StickUp && FilterMs(filterHeldSeen) < 1000) { filterHeldSeen = now; return true; }
                FilterPress(k, b);
                return true;
            }
            catch (Exception ex) { FilterFailed("a button", ex); return false; }
        }

        private void FilterStickWay(ControllerInput b, long now)
        {
            var key = PadNavKey(b);
            if (IsLeftStickWay(b) && filterStick != ControllerInput.None && filterStick != b && FilterMs(filterStickAt) < 1000) { filterSkip = key; return; }
            if (IsLeftStickWay(b)) { filterStick = b; filterStickAt = now; }
            if (filterSkip == key) filterSkip = Key.None;
        }

        private bool FilterPadUp(ControllerInput b)
        {
            var key = PadNavKey(b);
            if (filterStick == b)
            {
                filterStick = ControllerInput.None;
                if (filterSkip != Key.None) { filterKeysDown.Remove(filterSkip); filterSkip = Key.None; }
            }
            if (key != Key.None && filterSkip == key) filterSkip = Key.None;
            if (filterHolding && (b.Equals(filterHeldBy) || (key != Key.None && key.Equals(filterHeldBy)))) FilterHeldStop();
            FilterReleased();
            return filterTaken.Remove(b);
        }

        private void FilterReleased()
        {
            try { if (!filterHolding && FilterBusy) FilterRestSoon(); }
            catch (Exception ex) { logger.Warn("Kippix: library filter: a button let go: " + ex.Message); }
        }

        private bool FilterKeyDown(KeyEventArgs e)
        {
            try
            {
                var key = e.Key;
                long now = Stopwatch.GetTimestamp(), was;
                bool again = filterKeysDown.TryGetValue(key, out was) && FilterMs(was) < 1200;
                filterKeysDown[key] = now;
                if (!FilterMay) return false;
                FilterKey k;
                if (filterMenu.HasPresses)
                {
                    if (!FilterKeyOf(key, out k)) return false;
                    if (again)
                    {
                        if (filterHolding && key.Equals(filterHeldBy)) filterHeldSeen = now;
                        return true;
                    }
                    if (key != filterSkip) FilterPress(k, key);
                    return true;
                }
                if (FilterStranded) { FilterHandNow(); JustCommitUnlessMove(e); }
                if (key == Key.R || key == Key.F || (key == Key.Y && !filterMenu.Open))
                {
                    filterAsked = true;
                    if (key == Key.F && filterMenu.Open) FilterClose();
                    return false;
                }
                if (key == Key.F2 || key == Key.F3)
                {
                    if (!again && filterEngine != null) FilterPress(key == Key.F2 ? FilterKey.LB : FilterKey.RB, key);
                    return true;
                }
                if (filterEngine == null) return false;
                bool open = filterMenu.Open;
                if (key == Key.Tab ? open || (FilterLineShown && filterMenu.Labels.Count > 0) : open && (key == Key.Escape || key == Key.Back || key == Key.Y || key == Key.X || key == Key.Delete))
                {
                    if (!again && FilterKeyOf(key, out k)) FilterPress(k, key);
                    return true;
                }
                if (!FilterLineShown || (key != Key.Up && !(open && key == Key.Left))) return false;
                int at = FilterCoverAt();
                if (at < 0) return false;
                if (key == Key.Up)
                {
                    if (justPanel.RowOf(at) > 0) return false;
                    if (filterMenu.Labels.Count == 0) return open;
                    if (!again) FilterPress(FilterKey.Up, key);
                    return true;
                }
                if (at > 0 && justPanel.RowOf(at) == justPanel.RowOf(at - 1)) return false;
                if (!again) { FilterPress(FilterKey.Left, key); return true; }
                return at == 0;
            }
            catch (Exception ex) { FilterFailed("a key", ex); return false; }
        }

        private static bool FilterKeyOf(Key key, out FilterKey k)
        {
            k = FilterKey.A;
            switch (key)
            {
                case Key.Up: k = FilterKey.Up; return true;
                case Key.Down: k = FilterKey.Down; return true;
                case Key.Left: k = FilterKey.Left; return true;
                case Key.Right: k = FilterKey.Right; return true;
                case Key.Enter: case Key.Space: return true;
                case Key.Escape: case Key.Back: k = FilterKey.B; return true;
                case Key.X: case Key.Delete: k = FilterKey.X; return true;
                case Key.Y: k = FilterKey.Y; return true;
                case Key.F2: k = FilterKey.LB; return true;
                case Key.F3: k = FilterKey.RB; return true;
                case Key.Tab: k = FilterKey.View; return true;
                case Key.PageUp: k = FilterKeyFromPlaynite() ? FilterKey.LT : FilterKey.LB; return true;
                case Key.PageDown: k = FilterKeyFromPlaynite() ? FilterKey.RT : FilterKey.RB; return true;
            }
            return false;
        }

        private int FilterCoverAt()
        {
            var list = justList;
            if (list == null || justPanel == null || !list.IsKeyboardFocusWithin) return -1;
            if (list.Items.Count == 0) return 0;
            var on = Keyboard.FocusedElement as Visual;
            var card = on as ListBoxItem ?? (on != null ? FindAncestor<ListBoxItem>(on, list) : null);
            int i = card != null ? list.ItemContainerGenerator.IndexFromContainer(card) : -1;
            return i >= 0 ? i : Math.Max(0, list.SelectedIndex);
        }

        private void FilterKeyUp(object sender, KeyEventArgs e)
        {
            filterKeysDown.Remove(e.Key);
            if (filterHolding && e.Key.Equals(filterHeldBy)) FilterHeldStop();
            FilterReleased();
        }

        private void FilterPress(FilterKey k, object by)
        {
            FilterRestStop();
            if (filterMenu.Typing)
            {
                FilterTyped(null);
                if (k == FilterKey.B) return;
            }
            FilterStep(k, false);
            int every = FilterEvery(k);
            if (every == 0) FilterHeldStop();
            if (every == 0 || !FilterHasPresses || !FilterMay) return;
            filterHeld = k;
            filterHeldBy = by;
            filterHeldFrom = filterHeldAt = filterHeldSeen = Stopwatch.GetTimestamp();
            filterHeldWait = FilterFirstMs;
            if (filterHolding) return;
            filterHolding = true;
            CompositionTarget.Rendering += FilterHeldFrame;
        }

        private void FilterStep(FilterKey k, bool again)
        {
            long t0 = filterTimes != null ? Stopwatch.GetTimestamp() : 0;
            var did = filterMenu.Press(k, again);
            if (!again || did != FilterDid.Nothing) lastNavKeyAt = DateTime.Now;
            FilterDo(did);
            if (t0 != 0 && did != FilterDid.Nothing) FilterTimed(FilterKind(k, did), t0);
        }

        private static int FilterEvery(FilterKey k)
        {
            switch (k)
            {
                case FilterKey.Up: case FilterKey.Down: case FilterKey.Left: case FilterKey.Right: return 95;
                case FilterKey.LB: case FilterKey.RB: return 200;
                case FilterKey.LT: case FilterKey.RT: return 260;
                case FilterKey.StickUp: case FilterKey.StickDown: return 150;
            }
            return 0;
        }

        private void FilterHeldFrame(object sender, EventArgs e)
        {
            try
            {
                bool told = filterHeld != FilterKey.LB && filterHeld != FilterKey.RB;   // Playnite repeats all but these two: silence means a let-go got lost
                if (!FilterHasPresses || !FilterMay || !FilterInFront || FilterMs(filterHeldFrom) > (told ? 1300 : 5000) && (!told || FilterMs(filterHeldSeen) > 300)) { FilterHeldStop(); return; }
                if (FilterMs(filterHeldAt) < filterHeldWait) return;
                filterHeldAt = Stopwatch.GetTimestamp();
                filterHeldWait = FilterEvery(filterHeld);
                FilterStep(filterHeld, true);
            }
            catch (Exception ex) { FilterFailed("a held button", ex); FilterHeldStop(); }
        }

        private void FilterHeldStop()
        {
            if (!filterHolding) return;
            filterHolding = false;
            CompositionTarget.Rendering -= FilterHeldFrame;
        }

        private bool FilterTap(Point at) { return FilterTouch(at, false); }
        private bool FilterLongPress(Point at) { return FilterTouch(at, true); }
        private void FilterTouchOther(UIElement el) { if (FilterBusy && FilterMay && !(el is ListBoxItem)) FilterClose(); }

        private bool FilterTouch(Point at, bool held)
        {
            try
            {
                var win = FilterTouched(at);
                if (win == null) return false;
                if (filterHand != null) FilterHandNow();
                var p = win.TranslatePoint(at, filterPanel);
                bool inPanel = filterMenu.Open && p.X >= 0 && p.X < FilterPanel.PanelWidth && p.Y >= 0 && p.Y < filterPanel.ActualHeight;
                var hit = inPanel ? filterPanel.HitAt(p) : FilterLineShown ? filterTop.HitAt(win.TranslatePoint(at, filterTop)) : new FilterHit(FilterTapKind.None, -1);
                if (!inPanel && hit.Kind == FilterTapKind.None && FilterLineShown && !kbOpen) hit = filterHints.HitAt(win.TranslatePoint(at, filterHints));
                int cover = -1;
                if (hit.Kind == FilterTapKind.None && !inPanel && justPanel != null && justPanel.IsDrawn && FilterHasPresses)
                {
                    cover = justPanel.IndexAt(win.TranslatePoint(at, justPanel));
                    if (cover >= 0) hit = new FilterHit(FilterTapKind.Cover, cover);
                }
                if (hit.Kind == FilterTapKind.None) return inPanel;
                lastNavKeyAt = DateTime.Now;
                if (filterListRev < 0 && (hit.Kind == FilterTapKind.Label || hit.Kind == FilterTapKind.ClearAll)) filterListRev = 0;
                FilterDo(filterMenu.Tap(hit.Kind, hit.Index, held), cover);
                return true;
            }
            catch (Exception ex) { FilterFailed("a tap", ex); return false; }
        }

        private Window FilterTouched(Point at)
        {
            if (filterLayer == null || !filterLayer.IsVisible || filterEngine == null || !FilterClear || !(FilterMenuOpen || FilterLineShown) || (kbOpen && !filterMenu.Typing)) return null;
            var win = Application.Current.MainWindow;
            if (!kbOpen) return win;
            var keys = UiTools.FindByName(win, "KX_KbLayer");
            var under = win.InputHitTest(at) as Visual;
            return keys != null && under != null && keys.IsAncestorOf(under) ? null : win;
        }

        private bool FilterDrag(Point start, double dy)
        {
            try
            {
                var win = FilterMenuOpen ? FilterTouched(start) : null;
                if (win == null) return false;
                var p = win.TranslatePoint(start, filterPanel);
                if (p.X < 0 || p.X >= FilterPanel.PanelWidth || p.Y < 0 || p.Y >= filterPanel.ActualHeight) return false;
                touchPanning = true;
                if (filterDragFrom != touchStartAt) { filterDragFrom = touchStartAt; filterDragTop = filterMenu.Top; }
                if (p.X < FilterPanel.ValuesLeft) return true;
                lastNavKeyAt = DateTime.Now;
                FilterDo(filterMenu.ScrollTo(filterDragTop - (int)Math.Round(dy / (FilterList.Step * TouchScale(win)))));
                return true;
            }
            catch (Exception ex) { FilterFailed("a finger's scroll", ex); return false; }
        }
    }
}
