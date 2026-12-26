using System;
using System.IO;
using System.Windows.Media;

namespace KippixHelper
{
    /// <summary>
    /// The starting game's background, decoded once per launch on a worker, no bigger than the screen (it was decoded whole on
    /// the UI thread up to three times a launch). UI thread only, apart from the decode itself.
    /// </summary>
    internal sealed class LaunchArt
    {
        private readonly Action<Action> onUi;
        private string key;
        private int gen;   // a decode that comes back to a newer number is dropped

        public LaunchArt(Action<Action> onUi) { this.onUi = onUi; }

        public ImageSource Picture { get; private set; }
        public string From { get; private set; }
        /// <summary>Still being decoded.</summary>
        public bool Coming { get; private set; }

        /// <summary>
        /// Starts decoding the file (else what other() finds, asked on the worker), unless that's what it has or is doing.
        /// arrived runs on the UI thread once it's done, with or without a picture.
        /// </summary>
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

        /// <summary>Lets go of the picture, and of one still on its way.</summary>
        public void Drop()
        {
            gen++;
            key = null;
            Picture = null;
            From = null;
            Coming = false;
        }

        /// <summary>(Any thread.)</summary>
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
