using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;

namespace KippixHelper
{
    internal sealed class CoverStore
    {
        public const int PixelWidth = 300;
        private const int IdleMs = 5000;
        private const long MaxDropped = 64L * 1024 * 1024;

        private sealed class Kept { public Guid Id; public string File; public BitmapSource Picture; public long Bytes; }
        private enum Kind { Wanted, Ahead, Fill, Web, Changed }

        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly Func<Guid, string> fileNow, ownFile;
        private readonly Action news;
        private readonly long max;
        private readonly int maxWorkers = Math.Max(4, Math.Min(6, Environment.ProcessorCount - 2));

        private readonly object gate = new object();
        private readonly Dictionary<Guid, LinkedListNode<Kept>> kept = new Dictionary<Guid, LinkedListNode<Kept>>();
        private readonly LinkedList<Kept> order = new LinkedList<Kept>();
        private readonly LinkedList<Guid> wanted = new LinkedList<Guid>();
        private Queue<Guid> ahead = new Queue<Guid>(), fill = new Queue<Guid>(), changed = new Queue<Guid>();
        private readonly Queue<Guid> web = new Queue<Guid>();
        private readonly HashSet<Guid> busy = new HashSet<Guid>(), again = new HashSet<Guid>();
        private HashSet<Guid> arrived = new HashSet<Guid>();
        private long bytes, dropped;
        private int workers, idle, webBusy;
        private bool changedBusy, filled;
        private Stopwatch filling;

        public CoverStore(Func<Guid, string> fileNow, Func<Guid, string> ownFile, Action news, int megabytes = 256)
        {
            this.fileNow = fileNow;
            this.ownFile = ownFile;
            this.news = news;
            max = megabytes * 1024L * 1024;
        }

        public bool HasAll { get { lock (gate) return filled && fill.Count == 0; } }

        public bool TryGet(Guid id, out BitmapSource picture, out string file)
        {
            lock (gate)
            {
                LinkedListNode<Kept> node;
                bool known = kept.TryGetValue(id, out node);
                picture = known ? node.Value.Picture : null;
                file = known ? node.Value.File : null;
                if (known && node != order.Last) { order.Remove(node); order.AddLast(node); }
                return known;
            }
        }

        public void Want(Guid id)
        {
            if (id == Guid.Empty) return;
            lock (gate)
            {
                if (web.Contains(id)) return;
                wanted.Remove(id);
                wanted.AddFirst(id);
                Wake();
            }
        }

        public void Ahead(IEnumerable<Guid> ids)
        {
            lock (gate)
            {
                ahead = new Queue<Guid>(ids.Where(id => !kept.ContainsKey(id)));
                Wake();
            }
        }

        public void Fill(IEnumerable<Guid> ids)
        {
            lock (gate)
            {
                fill = new Queue<Guid>(ids.Where(id => !kept.ContainsKey(id)));
                filled = true;
                if (filling == null && fill.Count > 0) filling = Stopwatch.StartNew();
                Wake();
            }
        }

        public void Changed(IEnumerable<Guid> ids)
        {
            lock (gate)
            {
                changed = new Queue<Guid>(ids.Where(kept.ContainsKey));
                Wake();
            }
        }

        public void Reload(Guid id)
        {
            lock (gate)
            {
                LinkedListNode<Kept> node;
                if (kept.TryGetValue(id, out node)) node.Value.File = "";
                if (busy.Contains(id)) { again.Add(id); return; }
            }
            Want(id);
        }

        public HashSet<Guid> TakeArrived()
        {
            lock (gate)
            {
                var got = arrived;
                arrived = new HashSet<Guid>();
                return got;
            }
        }

        private void Wake()
        {
            Monitor.PulseAll(gate);
            int more = wanted.Count + ahead.Count + fill.Count + web.Count + changed.Count - idle;
            for (; more > 0 && workers < maxWorkers; more--, workers++)
            {
                new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Kippix covers" }.Start();
            }
        }

        private bool Take(out Guid id, out Kind kind)
        {
            for (var node = wanted.First; node != null; node = node.Next)
            {
                id = node.Value;
                if (!Start(id)) continue;
                wanted.Remove(node);
                kind = Kind.Wanted;
                return true;
            }
            while (ahead.Count > 0) { id = ahead.Dequeue(); if (!kept.ContainsKey(id) && Start(id)) { kind = Kind.Ahead; return true; } }
            while (fill.Count > 0) { id = fill.Dequeue(); if (!kept.ContainsKey(id) && Start(id)) { kind = Kind.Fill; return true; } }
            while (web.Count > 0 && webBusy < 2) { id = web.Dequeue(); if (Start(id)) { webBusy++; kind = Kind.Web; return true; } }
            while (changed.Count > 0 && !changedBusy) { id = changed.Dequeue(); if (Start(id)) { changedBusy = true; kind = Kind.Changed; return true; } }
            id = Guid.Empty;
            kind = Kind.Fill;
            return false;
        }

        private bool Start(Guid id) { return busy.Add(id); }

        private void Work()
        {
            try
            {
                while (true)
                {
                    Guid id;
                    Kind kind;
                    lock (gate)
                    {
                        while (!Take(out id, out kind))
                        {
                            idle++;
                            bool woken = Monitor.Wait(gate, IdleMs);
                            idle--;
                            if (!woken && wanted.Count + ahead.Count + fill.Count == 0) { workers--; return; }
                        }
                    }
                    var priority = kind == Kind.Changed ? ThreadPriority.Lowest : ThreadPriority.BelowNormal;
                    if (Thread.CurrentThread.Priority != priority) Thread.CurrentThread.Priority = priority;
                    bool told = false, collect;
                    try { told = Read(id, kind); }
                    catch (Exception ex) { logger.Warn("Kippix: cover: " + ex.Message); }
                    lock (gate)
                    {
                        busy.Remove(id);
                        if (kind == Kind.Web) webBusy--;
                        if (kind == Kind.Changed) changedBusy = false;
                        if (again.Remove(id)) wanted.AddFirst(id);
                        collect = dropped > MaxDropped;
                        if (collect) dropped = 0;
                        if (filling != null && fill.Count == 0 && busy.Count == 0)
                        {
                            logger.Info("Kippix: covers: " + kept.Count + " kept (" + (bytes >> 20) + " MB) after " + filling.ElapsedMilliseconds + " ms" + (filled ? "" : ": as many as fit, the rest are read as they come up"));
                            filling = null;
                        }
                    }
                    if (told) news();
                    // the pixels aren't on .NET's heap, so it sees no reason to free replaced covers before a 32-bit Playnite is full
                    if (collect) GC.Collect(2, GCCollectionMode.Forced, false);
                }
            }
            finally
            {
                var mine = Dispatcher.FromThread(Thread.CurrentThread);
                if (mine != null) mine.InvokeShutdown();
            }
        }

        private bool Read(Guid id, Kind kind)
        {
            string file = fileNow(id);
            lock (gate)
            {
                LinkedListNode<Kept> node;
                if (kept.TryGetValue(id, out node) && node.Value.File == file) return false;
                if (Images.IsWeb(file) && kind != Kind.Web)
                {
                    if (kind != Kind.Fill && !web.Contains(id)) web.Enqueue(id);
                    return false;
                }
            }
            var picture = Images.LoadUncached(file, PixelWidth) as BitmapSource;
            if (picture == null)
            {
                string own = ownFile(id);
                if (own != file) picture = Images.LoadUncached(own, PixelWidth) as BitmapSource;
                if (picture == null && own != null && (kind != Kind.Wanted || Images.IsWeb(own))) return false;
            }
            lock (gate) return Put(id, file, picture, kind);
        }

        private bool Put(Guid id, string file, BitmapSource picture, Kind kind)
        {
            long size = picture == null ? 0 : (long)((picture.PixelWidth * picture.Format.BitsPerPixel + 7) / 8) * picture.PixelHeight;
            if (kind == Kind.Fill && bytes + size > max)
            {
                fill.Clear();
                filled = false;
                return false;
            }
            LinkedListNode<Kept> node;
            if (!kept.TryGetValue(id, out node)) kept[id] = node = new LinkedListNode<Kept>(new Kept { Id = id });
            else order.Remove(node);
            order.AddLast(node);
            bytes += size - node.Value.Bytes;
            dropped += node.Value.Bytes;
            node.Value.File = again.Contains(id) ? "" : file;
            node.Value.Picture = picture;
            node.Value.Bytes = size;
            while (bytes > max && order.First != node)
            {
                var old = order.First;
                order.RemoveFirst();
                kept.Remove(old.Value.Id);
                bytes -= old.Value.Bytes;
                dropped += old.Value.Bytes;
                filled = false;
            }
            arrived.Add(id);
            return true;
        }
    }
}
