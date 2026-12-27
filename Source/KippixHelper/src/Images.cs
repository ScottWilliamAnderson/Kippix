using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KippixHelper
{
    /// <summary>
    /// Small, frozen thumbnails (covers, achievement icons, store pictures) decoded off the UI thread, so lists of
    /// hundreds of items draw and re-sort instantly instead of decoding full-size images every time.
    /// Pictures from the web are also kept on disk (ImageCache, newest 1500), so the Store shows them straight away next time.
    /// </summary>
    internal static class Images
    {
        // kept by size, not by count: 3000 covers 400 pixels across are 3 GB, more than a 32-bit Playnite has (issue #87)
        private static readonly PictureStore cache = new PictureStore(320);
        private const int MaxDiskFiles = 1500;

        /// <summary>Folder for downloaded pictures (set at start-up); null = don't keep them.</summary>
        public static string DiskCacheDir;
        private static int diskWrites;

        /// <summary>Loads (and caches) a picture at the given pixel width. Safe on any thread. Null if it can't be read.</summary>
        public static ImageSource Load(string path, int width)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string key = width + "|" + path;
            ImageSource hit;
            if (cache.TryGetValue(key, out hit)) return hit;
            Flight flight;
            bool mine = false;
            lock (flights)
            {
                if (cache.TryGetValue(key, out hit)) return hit;
                if (!flights.TryGetValue(key, out flight)) { flights[key] = flight = new Flight(); mine = true; }
            }
            if (!mine) return flight.Owner == Thread.CurrentThread ? Decode(path, width) : flight.Wait();
            try
            {
                ImageSource img = flight.Picture = Decode(path, width);
                lock (flights)
                {
                    // a download that failed may work next time (busy CDN, brief drop-out): only remember it when it worked
                    if (InFlight(key, flight) && (img != null || !IsWeb(path))) cache.Put(key, img);
                }
                return img;
            }
            finally
            {
                try { lock (flights) if (InFlight(key, flight)) flights.Remove(key); }
                finally { flight.Land(); }
            }
        }

        private sealed class Flight
        {
            public readonly Thread Owner = Thread.CurrentThread;   // a waiting UI thread can be re-entered: it must never wait for itself
            public ImageSource Picture;
            private bool landed;

            public void Land() { lock (this) { landed = true; Monitor.PulseAll(this); } }
            public ImageSource Wait() { lock (this) { while (!landed) Monitor.Wait(this); return Picture; } }
        }

        // lock order: flights, then the cache's own lock
        private static readonly Dictionary<string, Flight> flights = new Dictionary<string, Flight>(StringComparer.OrdinalIgnoreCase);

        private static bool InFlight(string key, Flight flight)
        {
            Flight now;
            return flights.TryGetValue(key, out now) && now == flight;
        }

        /// <summary>The picture if it's already decoded at this width (nothing is read); null otherwise.</summary>
        public static ImageSource Peek(string path, int width)
        {
            ImageSource hit;
            return !string.IsNullOrEmpty(path) && cache.TryGetValue(width + "|" + path, out hit) ? hit : null;
        }

        /// <summary>A file that has changed under the same name: it's read again next time.</summary>
        public static void Forget(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            Func<string, bool> same = k => k.EndsWith("|" + path, StringComparison.OrdinalIgnoreCase);
            lock (flights)
            {
                foreach (string k in flights.Keys.Where(same).ToList()) flights.Remove(k);
                cache.Remove(same);
            }
        }

        /// <summary>Same, without keeping it in memory (big backgrounds, full screen pictures).</summary>
        public static ImageSource LoadUncached(string path, int width)
        {
            return string.IsNullOrEmpty(path) ? null : Decode(path, width);
        }

        public static ImageSource LoadAtMost(string path, int maxWidth, int maxHeight = 0)
        {
            int width, height;
            try
            {
                if (string.IsNullOrEmpty(path)) return null;
                using (var s = File.OpenRead(path))
                {
                    var frame = BitmapFrame.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    width = frame.PixelWidth;
                    height = frame.PixelHeight;
                }
            }
            catch (Exception) { return null; }
            int need = maxWidth;
            if (maxHeight > 0 && height > 0) need = Math.Max(need, (int)Math.Ceiling((double)width * maxHeight / height));
            return Decode(path, width > need ? need : 0);
        }

        public static BitmapSource LoadFilling(string path, int width, int height)
        {
            try
            {
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan))
                {
                    var frame = BitmapFrame.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    double scale = Math.Max((double)width / frame.PixelWidth, (double)height / frame.PixelHeight);
                    int decode = scale < 1 ? (int)Math.Ceiling(frame.PixelWidth * scale) : 0;
                    s.Position = 0;
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    bmp.DecodePixelWidth = decode;
                    bmp.StreamSource = s;
                    bmp.EndInit();
                    bmp.Freeze();
                    return Filling(bmp, width, height);
                }
            }
            catch (Exception) { return null; }
        }

        public static BitmapSource Filling(BitmapSource bmp, int width, int height)
        {
            if (bmp == null) return null;
            double scale = Math.Max((double)width / bmp.PixelWidth, (double)height / bmp.PixelHeight);
            int w = Math.Min(bmp.PixelWidth, (int)Math.Ceiling(width / scale)), h = Math.Min(bmp.PixelHeight, (int)Math.Ceiling(height / scale));
            IntPtr pixels = IntPtr.Zero;
            try
            {
                // premultiplied colours read as opaque ones: a see-through picture sits on black, not on the game before
                var flat = bmp.Format == PixelFormats.Bgr32 ? bmp : new FormatConvertedBitmap(bmp, PixelFormats.Pbgra32, null, 0);
                int stride = w * 4, size = checked(stride * h);
                pixels = Marshal.AllocHGlobal(size);
                flat.CopyPixels(new Int32Rect((bmp.PixelWidth - w) / 2, (bmp.PixelHeight - h) / 2, w, h), pixels, size, stride);
                var copy = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, size, stride);
                copy.Freeze();
                return copy;
            }
            finally { Marshal.FreeHGlobal(pixels); }
        }

        private static bool IsWeb(string path)
        {
            return path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        private static ImageSource Decode(string path, int width)
        {
            try
            {
                byte[] bytes = IsWeb(path) ? WebBytes(path) : (File.Exists(path) ? File.ReadAllBytes(path) : null);
                if (bytes == null || bytes.Length == 0) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.DecodePixelWidth = width;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();
                return bytes.Length > BigFile || bytes.Length > PixelBytes(bmp) / 10 ? PixelsOnly(bmp) : bmp;
            }
            catch (Exception)
            {
                // a broken file in the disk cache: drop it so it downloads again next time
                try { string f = DiskFile(path); if (f != null && File.Exists(f)) File.Delete(f); } catch (Exception) { }
                return null;
            }
        }

        // a BitmapImage holds on to the whole file it came from: a 5 MB background shown 640 pixels across would stay 6 MB
        private const int BigFile = 512 * 1024;

        private static long PixelBytes(BitmapSource bmp) { return (long)bmp.PixelWidth * bmp.PixelHeight * bmp.Format.BitsPerPixel / 8; }

        /// <summary>Just the decoded pixels, without the file behind them.</summary>
        private static BitmapSource PixelsOnly(BitmapSource bmp)
        {
            IntPtr pixels = IntPtr.Zero;   // not a byte[]: a large one per cover would break up a 32-bit heap
            try
            {
                int stride = (bmp.PixelWidth * bmp.Format.BitsPerPixel + 7) / 8, size = checked(stride * bmp.PixelHeight);
                pixels = Marshal.AllocHGlobal(size);
                bmp.CopyPixels(Int32Rect.Empty, pixels, size, stride);
                var copy = BitmapSource.Create(bmp.PixelWidth, bmp.PixelHeight, bmp.DpiX, bmp.DpiY, bmp.Format, bmp.Palette, pixels, size, stride);
                copy.Freeze();
                return copy;
            }
            catch (Exception) { return bmp; }
            finally { Marshal.FreeHGlobal(pixels); }
        }

        private static byte[] WebBytes(string url)
        {
            string file = DiskFile(url);
            if (file != null)
            {
                try { if (File.Exists(file)) { File.SetLastWriteTimeUtc(file, DateTime.UtcNow); return File.ReadAllBytes(file); } } catch (Exception) { }
            }
            string host = new Uri(url).Host;
            if (WebHosts.Down(host)) return null;
            byte[] bytes;
            long began = WebHosts.Now;
            using (var web = new KippixWebClient())
            {
                web.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 Kippix";
                try { bytes = web.DownloadData(url); }
                catch (WebException ex) { WebHosts.Failed(host, ex, began); throw; }
            }
            if (file != null && bytes != null && bytes.Length > 0)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllBytes(file, bytes);
                    if (Interlocked.Increment(ref diskWrites) % 200 == 1) KippixShared.SafeWork.Queue(_ => TrimDisk());
                }
                catch (Exception) { }
            }
            return bytes;
        }

        private static string DiskFile(string url)
        {
            if (string.IsNullOrEmpty(DiskCacheDir) || !IsWeb(url)) return null;
            using (var sha = SHA1.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                string name = sb.ToString();
                return Path.Combine(DiskCacheDir, name.Substring(0, 2), name + ".img");
            }
        }

        /// <summary>Keeps the newest pictures (the ones used longest ago go first).</summary>
        private static void TrimDisk()
        {
            try
            {
                if (string.IsNullOrEmpty(DiskCacheDir) || !Directory.Exists(DiskCacheDir)) return;
                var files = new DirectoryInfo(DiskCacheDir).GetFiles("*.img", SearchOption.AllDirectories);
                if (files.Length <= MaxDiskFiles) return;
                foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - MaxDiskFiles))
                    try { f.Delete(); } catch (Exception) { }
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// Decoded pictures kept by how much memory they take: past the limit the ones used longest ago go first, down to three
    /// quarters of it. One used in the last few seconds stays until a burst goes a quarter past the limit.
    /// Safe on any thread. A null (a file that couldn't be read) is remembered too.
    /// </summary>
    internal sealed class PictureStore
    {
        private sealed class Kept { public string Key; public ImageSource Picture; public long Bytes; public int At; }
        private readonly Dictionary<string, LinkedListNode<Kept>> kept = new Dictionary<string, LinkedListNode<Kept>>(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<Kept> order = new LinkedList<Kept>();
        private readonly long max, hardMax;
        private long bytes;
        private const int KeepMs = 15000;

        public PictureStore(int megabytes) { max = megabytes * 1024L * 1024; hardMax = max + max / 4; }

        public int Count { get { lock (kept) return kept.Count; } }

        public bool TryGetValue(string key, out ImageSource picture)
        {
            lock (kept)
            {
                LinkedListNode<Kept> node;
                if (!kept.TryGetValue(key, out node)) { picture = null; return false; }
                Touch(node);
                picture = node.Value.Picture;
                return true;
            }
        }

        public void Put(string key, ImageSource picture)
        {
            long size = SizeOf(picture);
            lock (kept)
            {
                LinkedListNode<Kept> node;
                if (!kept.TryGetValue(key, out node)) kept[key] = node = order.AddLast(new Kept { Key = key });
                bytes += size - node.Value.Bytes;
                node.Value.Picture = picture;
                node.Value.Bytes = size;
                Touch(node);
                if (bytes > max) Trim();
            }
        }

        public void Remove(Func<string, bool> which)
        {
            lock (kept)
                foreach (string k in kept.Keys.Where(which).ToList()) Drop(kept[k]);
        }

        public void Clear() { lock (kept) { kept.Clear(); order.Clear(); bytes = 0; } }

        // Touch, Drop and Trim: the caller holds the lock
        private void Touch(LinkedListNode<Kept> node)
        {
            node.Value.At = Environment.TickCount;
            if (node == order.Last) return;
            order.Remove(node);
            order.AddLast(node);
        }

        private void Drop(LinkedListNode<Kept> node)
        {
            bytes -= node.Value.Bytes;
            kept.Remove(node.Value.Key);
            order.Remove(node);
        }

        private void Trim()
        {
            long target = max / 4 * 3;
            int now = Environment.TickCount;
            bool burst = bytes > hardMax;
            while (bytes > target && kept.Count > 1)
            {
                bool recent = unchecked(now - order.First.Value.At) < KeepMs;
                if (recent && !(burst && bytes > max)) break;
                Drop(order.First);
            }
        }

        /// <summary>A picture's decoded pixels, plus its file (a BitmapImage keeps its stream).</summary>
        private static long SizeOf(ImageSource picture)
        {
            try
            {
                var bmp = picture as BitmapSource;
                if (bmp == null) return 64;
                long size = (long)bmp.PixelWidth * bmp.PixelHeight * 4;
                var bi = bmp as BitmapImage;
                if (bi != null && bi.StreamSource != null) size += bi.StreamSource.Length;
                return size;
            }
            catch (Exception) { return 1024 * 1024; }
        }
    }
}
