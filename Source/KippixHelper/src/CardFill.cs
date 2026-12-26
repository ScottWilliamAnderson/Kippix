using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Threading;

namespace KippixHelper
{
    /// <summary>
    /// Fills a long card list a few cards at a time, so opening it doesn't freeze the screen. On screen: the start of All, then
    /// any cards kept from the list before it. Count, search and step through All, never the bound collection.
    /// </summary>
    internal sealed class CardFill<T> where T : class
    {
        internal const int First = 16, Slice = 8;   // (8: also the longest row, so Through always has the row below)
        private readonly ObservableCollection<T> shown;
        private readonly Func<Dispatcher> getUi;
        private readonly Func<bool?> showing;   // true: its page is up, false: another page is over it (wait), null: gone (stop)
        // ApplicationIdle: after the calls that place the highlight and Playnite's covers (both ContextIdle), never before them
        private DispatcherTimer timer;   // made on first use: ThemeApi's constructor runs before Start() sets ui
        private List<T> all = new List<T>();
        private int next;   // All[0..next) is on screen; after it only kept cards, in All's order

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

        /// <summary>Makes this the list, reusing the cards already on screen. first: new cards to add straight away.</summary>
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
            shown.Remove(all[index]);   // (also a kept card the fill hasn't reached)
            all.RemoveAt(index);
            if (index < next) next--;
        }

        /// <summary>Puts everything up to this card and the row below it on screen now. True when it had to.</summary>
        internal bool Through(T item)
        {
            int index = all.IndexOf(item);
            int through = Math.Min(all.Count, index + 1 + Slice);
            if (index < 0 || through <= next) return false;
            Fill(0, through);
            return true;
        }

        /// <summary>Adds up to budget new cards, and in any case the first `through` of the list.</summary>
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
