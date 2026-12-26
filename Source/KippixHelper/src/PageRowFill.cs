using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace KippixHelper
{
    /// <summary>
    /// A page's rows. This is the whole list (count, search and index it as usual); the screen gets its start, then a few more
    /// at a time, so a long page doesn't freeze. WPF binds to GetList() of an IListSource: the rows on screen so far.
    /// </summary>
    internal sealed class PageRowFill : ObservableCollection<PageRow>, IListSource
    {
        internal const int First = 16, Slice = 4;   // (First: a bit more than a screen shows)
        private const int Ahead = 8;
        private readonly ObservableCollection<PageRow> shown = new ObservableCollection<PageRow>();   // always this[0..shown.Count)
        private readonly Action<List<PageRow>> later;   // rows that came on screen after the first ones
        private DispatcherTimer timer;   // (made on first use: Kippix has no dispatcher yet when the lists are made)
        private volatile int version;

        internal PageRowFill(Action<List<PageRow>> addedLater) { later = addedLater; }

        internal IList<PageRow> Shown { get { return shown; } }

        /// <summary>Another number once the rows were cleared or their page was left (read on any thread).</summary>
        internal int Version { get { return version; } }

        internal bool Filling { get { return timer != null && timer.IsEnabled; } }

        bool IListSource.ContainsListCollection { get { return false; } }
        IList IListSource.GetList() { return shown; }

        /// <summary>The page is gone: nothing more is added.</summary>
        internal void Stop()
        {
            if (timer != null) timer.Stop();
            version++;
        }

        /// <summary>Puts everything up to this row, and a few after it, on screen now. True when it had to.</summary>
        internal bool Through(PageRow row)
        {
            if (row == null || shown.Count >= Count) return false;
            int index = IndexOf(row), through = Math.Min(Count, index + 1 + Ahead);
            if (index < 0 || through <= shown.Count) return false;
            Fill(through);
            return true;
        }

        private void Fill(int through)
        {
            var added = new List<PageRow>();
            while (shown.Count < Math.Min(through, Count))
            {
                added.Add(this[shown.Count]);
                shown.Add(this[shown.Count]);
            }
            KeepFilling();
            later(added);
        }

        private void KeepFilling()
        {
            if (shown.Count >= Count) { if (timer != null) timer.Stop(); return; }
            if (timer == null)
            {
                // ApplicationIdle: after the calls that place the highlight (ContextIdle), never before them
                timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(10) };
                timer.Tick += (s, e) => Fill(shown.Count + Slice);
            }
            if (!timer.IsEnabled) timer.Start();
        }

        protected override void InsertItem(int index, PageRow item)
        {
            base.InsertItem(index, item);
            if (index < shown.Count || (index == shown.Count && index < First)) shown.Insert(index, item);
            KeepFilling();
        }

        protected override void RemoveItem(int index)
        {
            base.RemoveItem(index);
            if (index < shown.Count) shown.RemoveAt(index);
            KeepFilling();
        }

        protected override void SetItem(int index, PageRow item)
        {
            base.SetItem(index, item);
            if (index < shown.Count) shown[index] = item;
        }

        protected override void MoveItem(int from, int to)
        {
            base.MoveItem(from, to);
            bool was = from < shown.Count, stays = to < shown.Count;
            if (was && stays) shown.Move(from, to);
            else if (was) shown.RemoveAt(from);
            else if (stays) shown.Insert(to, this[to]);
            KeepFilling();
        }

        protected override void ClearItems()
        {
            Stop();
            base.ClearItems();
            shown.Clear();
        }
    }

    public partial class ThemeApi
    {
        private PageRowFill pageRows;   // (PageRows, with what's on screen of it)
        private Task rowThumbs;
        private int rowThumbsFor = -1;

        /// <summary>The rows below this one are on the page before the highlight moves on from it.</summary>
        private void FillRowsThrough(PageRow row)
        {
            if (openPanel != "page" || !pageRows.Through(row)) return;
            var list = UiTools.FindByName(System.Windows.Application.Current.MainWindow, "KX_PageRowList");
            if (list != null) list.UpdateLayout();
        }

        /// <summary>These rows' pictures, one batch at a time; dropped once the rows are cleared or the page is left.</summary>
        private void LoadRowThumbs(List<PageRow> rows)
        {
            var need = rows.Where(r => !string.IsNullOrEmpty(r.ImagePath) && r.Thumb == null).ToList();
            if (need.Count == 0) return;
            int list = pageRows.Version;
            if (rowThumbsFor != list) rowThumbs = Task.FromResult(true);   // (a slow one from the page before holds nothing up)
            rowThumbsFor = list;
            rowThumbs = rowThumbs.ContinueWith(_ =>
            {
                foreach (var r in need)
                {
                    if (list != pageRows.Version) return;
                    if (r.Thumb != null) continue;
                    var img = Images.Load(r.ImagePath, r.Wide ? 300 : 96);
                    if (img != null) { var rr = r; OnUi(() => rr.Thumb = img); }
                }
            }, TaskScheduler.Default);
        }
    }
}
