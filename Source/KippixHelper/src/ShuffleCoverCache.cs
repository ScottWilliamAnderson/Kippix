using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Playnite.SDK;

namespace KippixHelper
{
    /// <summary>
    /// The cover names in BackgroundChanger's records (ThemeApi.ShuffleCovers.cs), kept between starts in shuffle-covers.json
    /// in the add-on's data folder: { "(game id)": [ "(date):(length)", "(folder)\(name)", .. ] }. A record is read again
    /// only when its date or length changed. Which pictures are on disk is never kept: that is looked up at each scan.
    /// </summary>
    internal sealed class ShuffleCoverCache
    {
        private const string FormatKey = "format", Format = "1";   // (another number: every record is read again)
        private static readonly string[] ImageTypes = { ".jpg", ".jpeg", ".png", ".bmp" };
        private static readonly ILogger logger = LogManager.GetLogger();

        private readonly string path;
        private Dictionary<string, string[]> kept = new Dictionary<string, string[]>();
        private bool dirty;

        /// <summary>How many records the last scan had to open.</summary>
        public int RecordsRead { get; private set; }

        public ShuffleCoverCache(string file) { path = file; }

        /// <summary>Every record's covers that are on disk (null: none), by game. On a worker.</summary>
        public Dictionary<Guid, string[]> Scan(string recordsDir, string imagesDir)
        {
            var sets = new Dictionary<Guid, string[]>();
            var dir = new DirectoryInfo(recordsDir);
            if (!dir.Exists) return sets;
            var old = Load();
            var onDisk = ListPictures(imagesDir);
            kept = new Dictionary<string, string[]>();
            bool news = false;
            foreach (var file in dir.GetFiles("*.json"))
            {
                Guid id;
                if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file.Name), out id)) continue;
                string stamp = file.LastWriteTimeUtc.Ticks + ":" + file.Length;   // (both came with the listing)
                string[] entry;
                if (!old.TryGetValue(id.ToString(), out entry) || entry[0] != stamp)
                {
                    RecordsRead++;
                    var names = ReadNames(file.FullName);
                    if (names == null) { sets[id] = null; continue; }   // (in use or broken: not kept, so the next start tries again)
                    names.Insert(0, stamp);
                    entry = names.ToArray();
                    news = true;
                }
                kept[id.ToString()] = entry;
                sets[id] = OnDisk(entry.Skip(1), imagesDir, onDisk);
            }
            dirty = news || kept.Count != old.Count;   // (fewer: records that are gone)
            return sets;
        }

        /// <summary>One record's covers that are on disk, straight from the record; null when there are none.</summary>
        public static string[] ReadSet(string recordFile, string imagesDir)
        {
            if (!File.Exists(recordFile)) return null;
            var names = ReadNames(recordFile);
            return names != null ? OnDisk(names, imagesDir, null) : null;
        }

        /// <summary>A record's cover pictures as folder\name (videos and animated ones left out); null when it can't be read.</summary>
        private static List<string> ReadNames(string recordFile)
        {
            try
            {
                var names = new List<string>();
                string text = File.ReadAllText(recordFile);
                if (text.IndexOf("\"IsCover\":true", StringComparison.Ordinal) < 0 && text.IndexOf("\"IsCover\": true", StringComparison.Ordinal) < 0) return names;
                var root = MiniJson.Parse(text) as Dictionary<string, object>;
                object raw;
                var items = root != null && root.TryGetValue("Items", out raw) ? raw as object[] : null;
                if (items == null) return names;
                foreach (object o in items)
                {
                    var item = o as Dictionary<string, object>;
                    if (item == null) continue;
                    object cover, name, folder;
                    if (!item.TryGetValue("IsCover", out cover) || !(cover is bool) || !(bool)cover) continue;
                    item.TryGetValue("Name", out name);
                    item.TryGetValue("FolderName", out folder);
                    string n = name as string, f = folder as string;
                    if (string.IsNullOrEmpty(n) || string.IsNullOrEmpty(f)) continue;
                    if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || f.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                    if (Array.IndexOf(ImageTypes, Path.GetExtension(n).ToLowerInvariant()) < 0) continue;
                    string both = Path.Combine(f, n);
                    if (!names.Contains(both)) names.Add(both);
                }
                return names;
            }
            catch (Exception) { return null; }
        }

        /// <summary>The names that are files, as full paths in name order; null when there are none.</summary>
        private static string[] OnDisk(IEnumerable<string> names, string imagesDir, HashSet<string> listed)
        {
            // (not in the listing: asked once more, for one added since)
            var files = names.Select(n => Path.Combine(imagesDir, n)).Where(p => (listed != null && listed.Contains(p)) || File.Exists(p)).ToList();
            if (files.Count == 0) return null;
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files.ToArray();
        }

        /// <summary>Everything under Images, listed once; null when it can't be (each picture is then asked for by itself).</summary>
        private static HashSet<string> ListPictures(string imagesDir)
        {
            try { return new HashSet<string>(Directory.EnumerateFiles(imagesDir, "*", SearchOption.AllDirectories), StringComparer.OrdinalIgnoreCase); }
            catch (Exception) { return null; }
        }

        private Dictionary<string, string[]> Load()
        {
            var good = new Dictionary<string, string[]>();
            try
            {
                if (path == null || !File.Exists(path)) return good;
                var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path));
                string[] format;
                if (d == null || !d.TryGetValue(FormatKey, out format) || format == null || format.Length != 1 || format[0] != Format) return good;
                d.Remove(FormatKey);
                foreach (var kv in d)
                    if (kv.Value != null && kv.Value.Length > 0 && kv.Value.All(v => !string.IsNullOrEmpty(v) && v.IndexOfAny(Path.GetInvalidPathChars()) < 0)) good[kv.Key] = kv.Value;
            }
            catch (Exception ex) { logger.Warn("Kippix: shuffle covers: couldn't read shuffle-covers.json (it's made again): " + ex.Message); good.Clear(); }
            return good;
        }

        /// <summary>Written when the scan found something new: beside it first, then put in its place.</summary>
        public void Save()
        {
            if (!dirty || path == null) return;
            dirty = false;
            try
            {
                kept[FormatKey] = new[] { Format };
                string tmp = path + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(tmp, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(kept));
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
            catch (Exception ex) { logger.Warn("Kippix: shuffle covers: couldn't save shuffle-covers.json: " + ex.Message); }
        }
    }
}
