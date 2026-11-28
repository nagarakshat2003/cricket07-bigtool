using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace BigTool
{
    /// <summary>The user's settings: bigtool-settings.txt in the tool home, one key=value per line.</summary>
    public class Settings
    {
        public const string FileName = "bigtool-settings.txt";
        public string FilePath;
        public string Game;
        public List<string> Protect = new List<string>();

        public static Settings Load(string home)
        {
            var s = new Settings();
            s.FilePath = Path.Combine(home, FileName);
            if (!File.Exists(s.FilePath)) return s;
            int n = 0;
            foreach (var raw in File.ReadAllLines(s.FilePath))
            {
                n++;
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                string key = eq < 0 ? line : line.Substring(0, eq).Trim();
                string val = eq < 0 ? "" : line.Substring(eq + 1).Trim();
                string k = key.ToLowerInvariant();
                if (k != "game" && k != "protect") throw new InvalidDataException("unknown setting '" + key + "' in " + s.FilePath + " line " + n);
                if (val.Length == 0) continue;
                CheckFullPath(val, s.FilePath, n);
                if (k == "game") s.Game = Clean(val);
                else s.Protect.Add(Clean(val));
            }
            return s;
        }

        /// <summary>
        /// A setting that is not a full path, or was saved in the wrong encoding, would silently protect nothing,
        /// so it is an error rather than a guess.
        /// </summary>
        static void CheckFullPath(string raw, string file, int line)
        {
            string fix = "; set it again with BigTool config (" + file + " line " + line + ")";
            if (raw.IndexOf('\uFFFD') >= 0)
                throw new InvalidDataException("setting has unreadable characters (the file was probably saved in the wrong encoding)" + fix);
            string v = raw.Trim().Trim('"').Trim();
            bool unc = v.StartsWith("\\\\") || v.StartsWith("//");
            bool drive = v.Length >= 3 && char.IsLetter(v[0]) && v[1] == ':' && (v[2] == '\\' || v[2] == '/');
            if (!(unc || drive) || v.Contains("%"))
                throw new InvalidDataException("setting '" + raw + "' is not a full path like C:\\Games\\EA SPORTS(TM) Cricket 07" + fix);
        }

        public void Save()
        {
            var lines = new List<string> { "# BigTool settings: game folder and folders BigTool must never write into" };
            if (!string.IsNullOrEmpty(Game)) lines.Add("game=" + Game);
            foreach (var p in Protect) lines.Add("protect=" + p);
            File.WriteAllLines(FilePath, lines.ToArray());
        }

        /// <summary>Trims spaces and quotes, drops a trailing backslash (except on a drive root), makes the path absolute.</summary>
        public static string Clean(string path)
        {
            string p = path.Trim().Trim('"').Trim();
            p = Path.GetFullPath(p);
            string root = Path.GetPathRoot(p);
            while (p.Length > root.Length && (p.EndsWith("\\") || p.EndsWith("/"))) p = p.Substring(0, p.Length - 1);
            return p;
        }
    }

    /// <summary>Finds the game folder: the settings file first, then the game's registry entry.</summary>
    public static class GameLocator
    {
        const string KeyName = @"EA SPORTS\EA SPORTS(TM) Cricket 07";
        const string ValueName = "Install Dir";

        public static Func<string[]> RegistryInstallDirs = ReadRegistry;

        /// <summary>Reads only the "Install Dir" value. The same key holds the CD key, which is never read.</summary>
        public static string[] ReadRegistry()
        {
            var result = new List<string>();
            foreach (var path in new[] { @"SOFTWARE\WOW6432Node\" + KeyName, @"SOFTWARE\" + KeyName })
            {
                try
                {
                    using (var key = Registry.LocalMachine.OpenSubKey(path))
                    {
                        if (key == null) continue;
                        var v = key.GetValue(ValueName) as string;
                        if (!string.IsNullOrEmpty(v)) result.Add(v);
                    }
                }
                catch (Exception) { }
            }
            return result.ToArray();
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetLongPathName(string shortPath, StringBuilder longPath, uint size);

        public static string LongPath(string path)
        {
            try
            {
                var sb = new StringBuilder(1024);
                uint n = GetLongPathName(path, sb, (uint)sb.Capacity);
                return n > 0 && n < sb.Capacity ? sb.ToString() : path;
            }
            catch (Exception) { return path; }
        }

        public static bool IsGameFolder(string dir)
        {
            return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "Data", "data.gob"));
        }

        public static string Find(Settings s, out string source)
        {
            if (!string.IsNullOrEmpty(s.Game))
            {
                source = "settings";
                return Settings.Clean(s.Game);
            }
            foreach (var raw in RegistryInstallDirs())
            {
                string dir;
                try { dir = Settings.Clean(LongPath(Settings.Clean(raw))); }
                catch (Exception) { continue; }
                if (IsGameFolder(dir))
                {
                    source = "registry";
                    return dir;
                }
            }
            source = "not set";
            return null;
        }
    }
}
