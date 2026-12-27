using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Playnite.SDK;

namespace KippixHelper
{
    internal sealed class BcBackgrounds
    {
        public string[] Files;
        public string Favourite;
    }

    internal sealed class ShuffleCoverCache
    {
        private const string FormatKey = "format", Format = "2", Background = "?", FavouriteBackground = "*";
        private static readonly string[] ImageTypes = { ".jpg", ".jpeg", ".png", ".bmp" };
        private static readonly ILogger logger = LogManager.GetLogger();

        private readonly string path;
        private Dictionary<string, string[]> kept = new Dictionary<string, string[]>();
        private bool dirty;

        public int RecordsRead { get; private set; }
        public readonly Dictionary<Guid, BcBackgrounds> Backgrounds = new Dictionary<Guid, BcBackgrounds>();

        public ShuffleCoverCache(string file) { path = file; }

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
                string stamp = file.LastWriteTimeUtc.Ticks + ":" + file.Length;
                string[] entry;
                if (!old.TryGetValue(id.ToString(), out entry) || entry[0] != stamp)
                {
                    RecordsRead++;
                    var names = ReadNames(file.FullName);
                    if (names == null) { sets[id] = null; continue; }   // locked or corrupt: not kept, so the next start retries
                    names.Insert(0, stamp);
                    entry = names.ToArray();
                    news = true;
                }
                kept[id.ToString()] = entry;
                sets[id] = Covers(entry.Skip(1), imagesDir, onDisk);
                Backgrounds[id] = BackgroundsIn(entry.Skip(1), imagesDir, onDisk);
            }
            dirty = news || kept.Count != old.Count;
            return sets;
        }

        public static string[] ReadSet(string recordFile, string imagesDir, out BcBackgrounds backgrounds)
        {
            backgrounds = null;
            if (!File.Exists(recordFile)) return null;
            var names = ReadNames(recordFile);
            if (names == null) return null;
            backgrounds = BackgroundsIn(names, imagesDir, null);
            return Covers(names, imagesDir, null);
        }

        private static bool IsBackground(string name) { return name.StartsWith(Background, StringComparison.Ordinal) || name.StartsWith(FavouriteBackground, StringComparison.Ordinal); }

        private static List<string> ReadNames(string recordFile)
        {
            try
            {
                var names = new List<string>();
                var root = MiniJson.Parse(File.ReadAllText(recordFile)) as Dictionary<string, object>;
                object raw;
                var items = root != null && root.TryGetValue("Items", out raw) ? raw as object[] : null;
                if (items == null) return names;
                foreach (object o in items)
                {
                    var item = o as Dictionary<string, object>;
                    if (item == null) continue;
                    object name, folder;
                    bool cover = IsOn(item, "IsCover");
                    if (!cover && IsOn(item, "IsIcon")) continue;
                    item.TryGetValue("Name", out name);
                    item.TryGetValue("FolderName", out folder);
                    string n = name as string, f = folder as string;
                    if (string.IsNullOrEmpty(n) || string.IsNullOrEmpty(f)) continue;
                    if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || f.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                    if (cover && Array.IndexOf(ImageTypes, Path.GetExtension(n).ToLowerInvariant()) < 0) continue;
                    string both = (cover ? "" : IsOn(item, "IsFavorite") ? FavouriteBackground : Background) + Path.Combine(f, n);
                    if (!names.Contains(both)) names.Add(both);
                }
                return names;
            }
            catch (Exception) { return null; }
        }

        private static bool IsOn(Dictionary<string, object> item, string name)
        {
            object v;
            return item.TryGetValue(name, out v) && v is bool && (bool)v;
        }

        private static List<string> OnDisk(IEnumerable<string> names, string imagesDir, HashSet<string> listed)
        {
            return names.Select(n => Path.Combine(imagesDir, n)).Where(p => (listed != null && listed.Contains(p)) || File.Exists(p)).ToList();
        }

        private static string[] Covers(IEnumerable<string> names, string imagesDir, HashSet<string> listed)
        {
            var files = OnDisk(names.Where(n => !IsBackground(n)), imagesDir, listed);
            if (files.Count == 0) return null;
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files.ToArray();
        }

        private static BcBackgrounds BackgroundsIn(IEnumerable<string> names, string imagesDir, HashSet<string> listed)
        {
            var mine = names.Where(IsBackground).ToList();
            var files = OnDisk(mine.Select(n => n.Substring(1)), imagesDir, listed);
            if (files.Count == 0) return null;
            string favourite = mine.FirstOrDefault(n => n.StartsWith(FavouriteBackground, StringComparison.Ordinal));
            if (favourite != null) favourite = Path.Combine(imagesDir, favourite.Substring(1));
            return new BcBackgrounds { Files = files.ToArray(), Favourite = files.Contains(favourite) ? favourite : null };
        }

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
