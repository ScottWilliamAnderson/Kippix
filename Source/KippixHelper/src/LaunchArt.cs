using System;
using System.IO;
using System.Windows.Media;

namespace KippixHelper
{
    internal sealed class LaunchArt
    {
        private readonly Action<Action> onUi;
        private string key;
        private int gen;

        public LaunchArt(Action<Action> onUi) { this.onUi = onUi; }

        public ImageSource Picture { get; private set; }
        public string From { get; private set; }
        public bool Coming { get; private set; }

        public void Want(string who, string file, Func<string> other, int maxWidth, int maxHeight, Action arrived)
        {
            string k = who + "|" + maxWidth + "x" + maxHeight + "|" + file + "|" + Stamp(file);
            if (k == key) return;
            Drop();
            key = k;
            Coming = true;
            int mine = gen;
            KippixShared.SafeWork.Queue(_ =>
            {
                ImageSource pic = null;
                string from = null;
                try { pic = Read(file, other, maxWidth, maxHeight, out from); } catch (Exception) { }
                onUi(() =>
                {
                    if (mine != gen) return;
                    Picture = pic;
                    From = from;
                    Coming = false;
                    arrived();
                });
            });
        }

        public void Drop()
        {
            gen++;
            key = null;
            Picture = null;
            From = null;
            Coming = false;
        }

        public static ImageSource Read(string file, Func<string> other, int maxWidth, int maxHeight, out string from)
        {
            from = "background file";
            var pic = Images.LoadAtMost(file, maxWidth, maxHeight);
            if (pic != null || other == null) return pic;
            from = "wide art";
            return Images.LoadAtMost(other(), maxWidth, maxHeight);
        }

        private static string Stamp(string file)
        {
            try { var f = new FileInfo(file); return f.LastWriteTimeUtc.Ticks + "|" + f.Length; } catch (Exception) { return ""; }
        }
    }
}
