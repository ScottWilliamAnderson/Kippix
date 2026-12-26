using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace KippixHelper
{
    public partial class ThemeApi
    {
        private readonly object accentFileGate = new object();
        private Dictionary<string, string> accentKept;
        private bool accentDirty, accentLibraryStarted;
        private volatile bool accentLibraryDone;
        private int accentReads;

        private string AccentColoursFile { get { return Path.Combine(plugin.GetPluginUserDataPath(), "accent-colours.json"); } }

        private Color? AccentColourOf(string path)
        {
            Color? c;
            if (AccentCached(path, out c)) return c;
            long stamp = LogoStampOf(path);
            if (stamp == 0) return null;
            string kept;
            lock (accentFileGate)
            {
                if (accentKept == null) accentKept = AccentLoad();
                accentKept.TryGetValue(path, out kept);
            }
            long keptStamp;
            if (!AccentParse(kept, out keptStamp, out c) || keptStamp != stamp)
            {
                bool readable = false;
                try { c = DominantColour(path, out readable); } catch (Exception) { c = null; readable = false; }
                lock (accentFileGate)
                {
                    accentReads++;
                    if (readable) { accentKept[path] = stamp.ToString(CultureInfo.InvariantCulture) + " " + (c.HasValue ? ToHex(c.Value) : "none"); accentDirty = true; }
                    else if (accentKept.Remove(path)) accentDirty = true;
                }
            }
            lock (accentColours) accentColours[path] = c;
            return c;
        }

        private static bool AccentParse(string kept, out long stamp, out Color? c)
        {
            stamp = 0;
            c = null;
            string[] p = (kept ?? "").Split(' ');
            if (p.Length != 2 || !long.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out stamp)) return false;
            if (p[1] == "none") return true;
            if (p[1].Length != 7) return false;
            c = ParseHex(p[1]);
            return c.HasValue;
        }

        private Dictionary<string, string> AccentLoad()
        {
            var kept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = AccentColoursFile;
                if (!File.Exists(path)) return kept;
                var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
                if (d == null) return kept;
                long stamp;
                Color? c;
                foreach (var kv in d) if (AccentParse(kv.Value, out stamp, out c)) kept[kv.Key] = kv.Value;
            }
            catch (Exception ex) { logger.Warn("Kippix: accent colours: couldn't read accent-colours.json (it's made again): " + ex.GetType().Name); }
            return kept;
        }

        private void AccentSave()
        {
            lock (accentFileGate)
            {
                if (!accentDirty) return;
                try
                {
                    string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(accentKept);
                    string path = AccentColoursFile, tmp = path + ".tmp";
                    File.WriteAllText(tmp, json);
                    try { if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path); }
                    catch (Exception) { File.WriteAllText(path, json); try { File.Delete(tmp); } catch (Exception) { } }
                    accentDirty = false;
                }
                catch (Exception ex) { logger.Warn("Kippix: accent colours: couldn't save accent-colours.json: " + ex.Message); }
            }
        }

        private void AccentLibrarySoon()
        {
            if (accentLibraryStarted || ui == null || !IsFullscreen) return;
            accentLibraryStarted = true;
            var t = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(8) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                try
                {
                    var games = api.Database.Games.ToList();
                    new Thread(() => AccentLibraryWarm(games)) { IsBackground = true, Name = "Kippix accent colours", Priority = ThreadPriority.BelowNormal }.Start();
                }
                catch (Exception ex) { logger.Warn("Kippix: accent colours: " + ex.Message); }
            };
            t.Start();
        }

        private void AccentLibraryWarm(List<Game> games)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                int first = accentReads, saved = first, dropped = 0;
                var keep = new HashSet<string>(games.Select(AccentPathOf).Where(p => p != null), StringComparer.OrdinalIgnoreCase);
                foreach (string p in keep)
                {
                    int before = accentReads;
                    AccentColourOf(p);
                    if (accentReads == before) continue;
                    if (accentReads - saved >= 200) { AccentSave(); saved = accentReads; }
                    Thread.Sleep(20);
                }
                lock (accentFileGate)
                {
                    if (accentKept != null && keep.Count > 0)
                        foreach (string k in accentKept.Keys.Where(k => !keep.Contains(k)).ToList()) { accentKept.Remove(k); dropped++; accentDirty = true; }
                }
                AccentSave();
                accentLibraryDone = true;
                logger.Info("Kippix: accent colours: " + keep.Count + " pictures, " + (accentReads - first) + " measured, " + dropped + " forgotten, " + sw.ElapsedMilliseconds + " ms");
            }
            catch (Exception ex) { logger.Warn("Kippix: accent colours: " + ex.Message); }
        }
    }
}
