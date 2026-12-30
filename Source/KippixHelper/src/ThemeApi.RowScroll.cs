using System;
using System.Collections.Specialized;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace KippixHelper
{
    public partial class ThemeApi
    {
        private const int RowPageMs = 250, RowPressMs = 45;
        private static FieldInfo rowCardW;
        private ListBox rowList;
        private Panel rowPanel;
        private double rowTo, rowAt, rowWas = double.NaN;
        private bool rowMoving, rowPlaceSoon;
        private TimeSpan rowDrawn;
        private DateTime rowKeyAt;

        private bool RowDragged { get { return touchDev != null && touchPanning; } }

        private static double RowCardW(Panel panel)
        {
            if (panel == null || panel.GetType().Name != "FullscreenTilePanel" || !Equals(Prop(panel, "UseHorizontalLayout"), true)) return 0;
            if (rowCardW == null) rowCardW = panel.GetType().GetField("itemWidth", BindingFlags.NonPublic | BindingFlags.Instance);
            object w = rowCardW != null ? rowCardW.GetValue(panel) : null;
            return w is double ? (double)w : 0;
        }

        private static double RowEnds(Panel panel, double at)
        {
            var row = (IScrollInfo)panel;
            return Math.Max(0, Math.Min(row.ExtentWidth - row.ViewportWidth, at));
        }

        private static double RowShowing(Panel panel, int index, double at)
        {
            double w = RowCardW(panel), room = ((IScrollInfo)panel).ViewportWidth;
            int beside = room >= 3.45 * w ? 1 : 0;
            double most = (index - beside) * w, least = (index + beside + 1.5) * w - room;
            return RowEnds(panel, at > most + 1 ? most : at < least - 1 ? least : at);
        }

        private double RowGoing(Panel panel)
        {
            double at = ((IScrollInfo)panel).HorizontalOffset;
            return rowMoving && ReferenceEquals(panel, rowPanel) && Math.Abs(at - rowAt) < 0.5 ? rowTo : at;
        }

        private double RowAtCards(ListBox list)
        {
            var panel = list != null ? UiTools.FindChild<VirtualizingPanel>(list) : null;
            double w = RowCardW(panel);
            return w > 0 ? RowGoing(panel) / w : double.NaN;
        }

        private void RowSlide(Panel panel, double to)
        {
            var row = (IScrollInfo)panel;
            double at = row.HorizontalOffset, room = row.ViewportWidth;
            if (ReduceMotionNow || !panel.IsVisible) at = to;
            else if (Math.Abs(to - at) > room * 2) at = to > at ? to - room : to + room;
            // measured again: this can come from inside the row's own layout, which ignores it
            if (at != row.HorizontalOffset) { row.SetHorizontalOffset(at); ui.BeginInvoke(new Action(panel.InvalidateMeasure), DispatcherPriority.Normal); }
            rowPanel = panel;
            rowTo = to;
            rowAt = row.HorizontalOffset;
            if (rowMoving || Math.Abs(to - rowAt) < 0.5) return;
            rowMoving = true;
            rowDrawn = TimeSpan.Zero;
            CompositionTarget.Rendering += RowDraw;
        }

        private void RowDraw(object sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == rowDrawn) return;
            double ms = rowDrawn == TimeSpan.Zero ? 8 : Math.Min(100, (now - rowDrawn).TotalMilliseconds);
            rowDrawn = now;
            bool done = true;
            try
            {
                var row = (IScrollInfo)rowPanel;
                if (Math.Abs(row.HorizontalOffset - rowAt) < 0.5)
                {
                    double left = rowTo - rowAt, most = ms * row.ViewportWidth / 240;
                    rowAt = Math.Abs(left) < 1 || !rowPanel.IsVisible ? rowTo : rowAt + Math.Max(-most, Math.Min(most, left * (1 - Math.Exp(-ms / 50))));
                    row.SetHorizontalOffset(rowAt);
                    done = rowAt == rowTo || Math.Abs(row.HorizontalOffset - rowAt) > 0.01;
                }
            }
            catch (Exception ex) { logger.Warn("Kippix: the row's slide: " + ex.Message); }
            if (!done) return;
            CompositionTarget.Rendering -= RowDraw;
            rowMoving = false;
            RowFindCard();
        }

        private void RowHook(ListBox list, Panel panel)
        {
            panel.AddHandler(FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(RowBringIntoView));
            if (ReferenceEquals(list, rowList)) return;
            rowList = list;
            list.GotKeyboardFocus += (s, e) => { if (ReferenceEquals(e.NewFocus, list)) ui.BeginInvoke(new Action(RowFindCard), DispatcherPriority.Loaded); };
            ((INotifyCollectionChanged)list.Items).CollectionChanged += (s, e) =>
            {
                // the list itself has the focus: a finger dragged the row away from its highlighted card, and it stays there
                if (rowPlaceSoon || (e.Action != NotifyCollectionChangedAction.Reset && list.IsKeyboardFocused)) return;
                rowPlaceSoon = true;
                ui.BeginInvoke(new Action(() => { rowPlaceSoon = false; RowPlace(double.NaN); }), DispatcherPriority.Normal);
            };
        }

        private void RowBringIntoView(object sender, RequestBringIntoViewEventArgs e)
        {
            var panel = (Panel)sender;
            var list = ItemsControl.GetItemsOwner(panel) as ListBox;
            if (carActive || list == null || RowCardW(panel) <= 0) return;
            var card = ItemsControl.ContainerFromElement(list, e.TargetObject);
            int i = card != null ? list.ItemContainerGenerator.IndexFromContainer(card) : -1;
            if (i < 0) return;
            e.Handled = true;
            double at = RowGoing(panel), w = RowCardW(panel), x = (i + 0.25) * w;
            // a whole card stays under the finger: the second tap has to land on it
            bool pointed = touchDev != null || Mouse.LeftButton == MouseButtonState.Pressed;
            if (RowDragged || (pointed && x > at - 1 && x + w < at + ((IScrollInfo)panel).ViewportWidth + 1)) return;
            RowSlide(panel, RowShowing(panel, i, at));
        }

        private void RowFindCard()
        {
            if (rowMoving || RowDragged || carActive || extraRowAt > 0 || detailsOpen || openPanel != null || confirmOpen) return;
            var list = rowList;
            if (list != null && list.IsKeyboardFocused && RowCardW(UiTools.FindChild<VirtualizingPanel>(list)) > 0) FocusSelectedCard();
        }

        private void RowPlace(double cards)
        {
            try
            {
                var list = rowList;
                if (RowDragged || carActive || extraRowAt > 0 || JustifiedMode || list == null || list.SelectedIndex < 0) return;
                list.UpdateLayout();
                var panel = UiTools.FindChild<VirtualizingPanel>(list);
                double w = RowCardW(panel);
                if (w <= 0) return;
                double now = RowGoing(panel), to = RowShowing(panel, list.SelectedIndex, double.IsNaN(cards) ? now : cards * w);
                if (Math.Abs(to - now) > 0.5) ((IScrollInfo)panel).SetHorizontalOffset(to);
            }
            catch (Exception ex) { logger.Warn("Kippix: placing the row: " + ex.Message); }
        }

        private bool RowKey(KeyEventArgs e)
        {
            int step = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, page = e.Key == Key.PageUp ? -1 : e.Key == Key.PageDown ? 1 : 0;
            if ((step == 0 && page == 0) || carActive || confirmOpen || kbOpen || freeMove || IsMasterMoving) return false;
            var list = GamesListNow();
            if (list == null || !list.IsVisible || !list.IsKeyboardFocusWithin) return false;
            var panel = UiTools.FindChild<VirtualizingPanel>(list);
            double w = RowCardW(panel);
            if (w <= 0) return false;
            var card = Keyboard.FocusedElement as ListBoxItem;
            int cur = card != null ? list.ItemContainerGenerator.IndexFromContainer(card) : -1, last = list.Items.Count - 1;
            if (cur < 0) cur = list.SelectedIndex;
            int next = cur + step;
            if (next < 0 && step != 0) return list.IsKeyboardFocused;
            if (next > last && step != 0) return true;
            double since = (DateTime.Now - rowKeyAt).TotalMilliseconds;
            if (since >= 0 && since < (!e.IsRepeat && !ReferenceEquals(e, touchKey) ? RowPressMs : page != 0 ? RowPageMs : RowPace(list))) return true;
            double at = RowGoing(panel);
            if (page != 0)
            {
                int across = Math.Max(1, (int)(((IScrollInfo)panel).ViewportWidth / w));
                next = Math.Max(0, Math.Min(last, cur + page * across));
                at = RowEnds(panel, at + page * across * w);
            }
            if (next == cur) return true;
            rowKeyAt = DateTime.Now;
            if (page != 0) ApplyBgChangeDelay(false);
            RowGoTo(list, panel, next, RowShowing(panel, next, at));
            return true;
        }

        private static int RowPace(ListBox list)
        {
            var p = list.GetType().GetProperty("InputRepeatInterval", BindingFlags.Public | BindingFlags.Static);
            object v = p != null ? p.GetValue(null, null) : null;
            return v is int ? (int)v : 100;
        }

        private void RowGoTo(ListBox list, Panel panel, int index, double to)
        {
            bool waiting = list.IsKeyboardFocused;
            if (waiting) PlaySound("move");
            RowSlide(panel, to);
            var card = list.ItemContainerGenerator.ContainerFromIndex(index) as UIElement;
            if (card != null) { Keyboard.Focus(card); list.SelectedIndex = index; return; }
            var was = Keyboard.FocusedElement as ListBoxItem;
            if (was != null) RingKeepColour(was, true);
            list.SelectedIndex = index;
            if (waiting) return;
            Keyboard.Focus(list);
            listHandoff = list;
        }
    }
}
