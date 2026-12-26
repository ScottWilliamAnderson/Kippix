using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace KippixHelper
{
    /// <summary>A folder's size, added up with Win32 (.NET's own listing makes an object per file and stops at a folder it can't read).</summary>
    internal static class FolderWalk
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr FindFirstFileExW(string name, int infoLevel, IntPtr data, int searchOp, IntPtr filter, int flags);
        [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool FindNextFileW(IntPtr find, IntPtr data);
        [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool FindClose(IntPtr find);
        [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool SetThreadErrorMode(uint mode, out uint was);

        private const int FindExInfoBasic = 1, FindExSearchNameMatch = 0, LargeFetch = 2;
        private const uint FailCriticalErrors = 1;   // (no "insert a disk" box for an empty card reader)
        // WIN32_FIND_DATAW: its size, and where its fields are (the same in 32 and 64 bit)
        private const int DataSize = 592, SizeHighAt = 28, SizeLowAt = 32, NameAt = 44;
        private static readonly IntPtr Invalid = new IntPtr(-1);

        /// <summary>Every file under the folder; links to other folders and folders it can't read are skipped. 0 when it isn't there.</summary>
        public static long Bytes(string root, int maxFiles = int.MaxValue)
        {
            if (string.IsNullOrWhiteSpace(root)) return 0;
            long total = 0;
            int files = 0;
            var todo = new Stack<string>();
            todo.Push(Extended(root));
            uint mode, ignored;
            bool modeSet = SetThreadErrorMode(FailCriticalErrors, out mode);
            IntPtr data = Marshal.AllocHGlobal(DataSize);
            try
            {
                while (todo.Count > 0 && files < maxFiles)
                {
                    string dir = todo.Pop();
                    IntPtr find = FindFirstFileExW(dir + "\\*", FindExInfoBasic, data, FindExSearchNameMatch, IntPtr.Zero, LargeFetch);
                    if (find == Invalid) continue;
                    try
                    {
                        do
                        {
                            var attributes = (FileAttributes)Marshal.ReadInt32(data);
                            if ((attributes & FileAttributes.Directory) == 0)
                            {
                                total += FileSize(Marshal.ReadInt32(data, SizeHighAt), Marshal.ReadInt32(data, SizeLowAt));
                                files++;
                            }
                            else if ((attributes & FileAttributes.ReparsePoint) == 0)
                            {
                                string name = Marshal.PtrToStringUni(IntPtr.Add(data, NameAt));
                                if (name != "." && name != "..") todo.Push(dir + "\\" + name);
                            }
                        } while (FindNextFileW(find, data));
                    }
                    finally { FindClose(find); }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(data);
                if (modeSet) SetThreadErrorMode(mode, out ignored);
            }
            return total;
        }

        private static long FileSize(int high, int low) { return (long)((ulong)(uint)high << 32 | (uint)low); }

        /// <summary>The \\?\ form (paths over 260 characters work), with no backslash at the end.</summary>
        private static string Extended(string path)
        {
            if (!path.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                path = path.Replace('/', '\\');
                try { path = Path.GetFullPath(path); } catch (Exception) { }   // (too long for .NET: used as it is)
                if (path.StartsWith(@"\\", StringComparison.Ordinal)) path = @"\\?\UNC\" + path.Substring(2);
                else path = @"\\?\" + path;
            }
            return path.TrimEnd('\\');
        }
    }
}
