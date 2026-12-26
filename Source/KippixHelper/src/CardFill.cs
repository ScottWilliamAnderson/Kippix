using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Threading;

namespace KippixHelper
{
    internal sealed class CardFill<T> where T : class
    {
        internal const int First = 16, Slice = 8;   // Slice: at least the longest row, so Through always has the row below
        private readonly ObservableCollection<T> shown;
        private readonly Func<Dispatcher> getUi;
        private readonly Func<bool?> showing;
        // ApplicationIdle: must run after highlight placement and Playnite's covers (both ContextIdle)
        private DispatcherTimer timer;   // made on first use: ThemeApi's constructor runs before Start() sets ui
        private List<T> all = new List<T>();
        private int next;

        internal CardFill(ObservableCollection<T> list, Func<Dispatcher> ui, Func<bool?> isShowing)
        {
            shown = list;
            getUi = ui;
            showing = isShowing;
        }

        private DispatcherTimer Timer()
        {
            if (timer != null) return timer;
            timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, getUi() ?? Dispatcher.CurrentDispatcher);
            timer.Tick += (s, e) =>
            {
                bool? up = showing();
                if (up == null) { timer.Stop(); return; }
                if (up.Value) Fill(Slice, 0); else timer.Interval = TimeSpan.FromMilliseconds(200);
            };
            return timer;
        }

        internal IList<T> All { get { return all; } }

        internal void Clear()
        {
            if (timer != null) timer.Stop();
            all = new List<T>();
            next = 0;
            shown.Clear();
        }

        internal void Show(List<T> target, int first)
        {
            var keep = new HashSet<T>(target);
            for (int i = shown.Count - 1; i >= 0; i--)
                if (!keep.Contains(shown[i])) shown.RemoveAt(i);
            var kept = new HashSet<T>(shown);
            int at = 0;
            foreach (T card in target)
            {
                if (!kept.Remove(card)) continue;
                if (!ReferenceEquals(shown[at], card)) shown.Move(shown.IndexOf(card), at);
                at++;
            }
            all = target;
            next = 0;
            Fill(first, 0);
        }

        internal void Append(List<T> more)
        {
            bool filling = next < all.Count;
            all.AddRange(more);
            if (filling) Timer().Start(); else Fill(First, 0);
        }

        internal void RemoveAt(int index)
        {
            shown.Remove(all[index]);
            all.RemoveAt(index);
            if (index < next) next--;
        }

        internal bool Through(T item)
        {
            int index = all.IndexOf(item);
            int through = Math.Min(all.Count, index + 1 + Slice);
            if (index < 0 || through <= next) return false;
            Fill(0, through);
            return true;
        }

        private void Fill(int budget, int through)
        {
            for (; next < all.Count; next++)
            {
                if (next < shown.Count && ReferenceEquals(shown[next], all[next])) continue;
                if (budget-- <= 0 && next >= through) break;
                shown.Insert(next, all[next]);
            }
            if (next >= all.Count) { if (timer != null) timer.Stop(); return; }
            var t = Timer();
            t.Interval = TimeSpan.FromMilliseconds(10);
            t.Start();
        }
    }
}
