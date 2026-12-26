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
    // WPF binds to IListSource.GetList(), so the screen only gets the rows shown so far
    internal sealed class PageRowFill : ObservableCollection<PageRow>, IListSource
    {
        internal const int First = 16, Slice = 4;
        private const int Ahead = 8;
        private readonly ObservableCollection<PageRow> shown = new ObservableCollection<PageRow>();
        private readonly Action<List<PageRow>> later;
        private DispatcherTimer timer;   // made on first use: no dispatcher yet when the lists are made
        private volatile int version;

        internal PageRowFill(Action<List<PageRow>> addedLater) { later = addedLater; }

        internal IList<PageRow> Shown { get { return shown; } }

        internal int Version { get { return version; } }

        internal bool Filling { get { return timer != null && timer.IsEnabled; } }

        bool IListSource.ContainsListCollection { get { return false; } }
        IList IListSource.GetList() { return shown; }

        internal void Stop()
        {
            if (timer != null) timer.Stop();
            version++;
        }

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
                // ApplicationIdle: must run after highlight placement (ContextIdle)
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
        private PageRowFill pageRows;
        private Task rowThumbs;
        private int rowThumbsFor = -1;

        private void FillRowsThrough(PageRow row)
        {
            if (openPanel != "page" || !pageRows.Through(row)) return;
            var list = UiTools.FindByName(System.Windows.Application.Current.MainWindow, "KX_PageRowList");
            if (list != null) list.UpdateLayout();
        }

        private void LoadRowThumbs(List<PageRow> rows)
        {
            var need = rows.Where(r => !string.IsNullOrEmpty(r.ImagePath) && r.Thumb == null).ToList();
            if (need.Count == 0) return;
            int list = pageRows.Version;
            if (rowThumbsFor != list) rowThumbs = Task.FromResult(true);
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
