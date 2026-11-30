using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BigTool
{
    /// <summary>The only code that writes into the game folder: installs with backups, logged so they can be undone.</summary>
    public static class InstallLog
    {
        public const string LogName = "install-log.txt";

        class Line
        {
            public string Id, Action, Name, Backup, Game;
            public string Text { get { return Id + "\t" + Action + "\t" + Name + "\t" + (Backup ?? "-") + "\t" + Game; } }

            public static Line Parse(string s)
            {
                var p = s.Split('\t');
                if (p.Length < 5) return null;
                var l = new Line();
                l.Id = p[0]; l.Action = p[1]; l.Name = p[2]; l.Backup = p[3] == "-" ? null : p[3]; l.Game = p[4];
                return l;
            }
        }

        static string LogPath(string home) { return Path.Combine(home, LogName); }

        static List<Line> ReadLog(string home)
        {
            string p = LogPath(home);
            if (!File.Exists(p)) return new List<Line>();
            return File.ReadAllLines(p).Where(s => s.Trim().Length > 0).Select(Line.Parse).Where(l => l != null).ToList();
        }

        static void WriteLog(string home, IEnumerable<Line> lines)
        {
            Directory.CreateDirectory(home);
            File.WriteAllLines(LogPath(home), lines.Select(l => l.Text).ToArray());
        }

        static HashSet<string> GameNames(string gameDir, TextWriter o)
        {
            string gob = Path.Combine(gameDir, "Data", "data.gob");
            if (!File.Exists(gob))
            {
                o.WriteLine("WARNING: data.gob not found; names not checked");
                return null;
            }
            using (var a = BigArchive.Open(gob))
                return new HashSet<string>(a.Entries.Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>One file changed in the game folder; Backup is null when the file was new.</summary>
        public class Change
        {
            public string Name, Backup, Game;
            public Change(string name, string backup, string game) { Name = name; Backup = backup; Game = game; }
        }

        static readonly string[] RefusedExtensions = { ".exe", ".dll" };

        public static int Install(IList<string> files, string gameDir, string home, TextWriter o)
        {
            return Install(files, gameDir, home, o, false);
        }

        public static int Install(IList<string> files, string gameDir, string home, TextWriter o, bool force)
        {
            if (files.Count == 0) throw new ArgumentException("usage: BigTool install <file>... [--game <dir>]");
            if (!Directory.Exists(gameDir)) throw new DirectoryNotFoundException("game folder not found: " + gameDir);
            foreach (var f in files)
                if (!File.Exists(f)) throw new FileNotFoundException("file not found: " + f);
            var dupe = files.GroupBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dupe != null) throw new ArgumentException("two files have the same name: " + dupe.Key);
            if (!force)
                foreach (var f in files)
                {
                    string name = Path.GetFileName(f);
                    if (RefusedExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                        throw new InvalidOperationException("refusing to install " + name + ": program files are not game data (use --force if you really mean it)");
                    if (new FileInfo(f).Length == 0)
                        throw new InvalidOperationException("refusing to install " + name + ": the file is empty (use --force if you really mean it)");
                }

            var known = GameNames(gameDir, o);
            var log = ReadLog(home);
            string id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            while (log.Any(l => l.Id == id)) id += "x";
            string backupDir = Path.Combine(home, "backups", id);

            var done = new List<Line>();
            var outputs = new List<string>();
            foreach (var src in files)
            {
                string name = Path.GetFileName(src);
                string target = Path.Combine(gameDir, name);
                var line = new Line { Id = id, Name = name, Game = gameDir };
                try
                {
                    if (File.Exists(target))
                    {
                        Directory.CreateDirectory(backupDir);
                        line.Backup = Path.Combine(backupDir, name);
                        File.Copy(target, line.Backup, true);
                        File.SetAttributes(line.Backup, FileAttributes.Normal);
                        line.Action = "replaced";
                    }
                    else line.Action = "new";
                    File.Copy(src, target, true);
                    done.Add(line);
                }
                catch (Exception ex)
                {
                    // The failed copy may have damaged or created the target: undo it too, unless it is untouched.
                    if (line.Action != null && TargetChanged(target, line.Backup)) done.Add(line);
                    throw Failed("could not install " + name + " (" + ex.Message.TrimEnd('.') + ")", done, backupDir, ex);
                }
                if (known != null && !known.Contains(name))
                    outputs.Add("WARNING: " + name + " is not an entry in data.gob; the game will probably ignore it");
                outputs.Add(line.Action == "new" ? "installed " + name + " (new)" : "installed " + name + " (replaced, backup " + line.Backup + ")");
            }
            try
            {
                log.AddRange(done);
                WriteLog(home, log);
            }
            catch (Exception ex)
            {
                throw Failed("could not write the install log (" + ex.Message.TrimEnd('.') + ")", done, backupDir, ex);
            }
            foreach (var s in outputs) o.WriteLine(s);
            o.WriteLine(done.Count + " files installed (install " + id + ")");
            return 0;
        }

        /// <summary>
        /// A name relative to the game folder, with '/' as '\'. Refuses rooted paths, ".." and anything that
        /// resolves outside the game folder.
        /// </summary>
        static string RelativeGameName(string name, string gameDir)
        {
            string rel = (name ?? "").Trim().Replace('/', '\\');
            while (rel.StartsWith(".\\")) rel = rel.Substring(2);
            if (rel.Length == 0) throw new InvalidOperationException("refusing to delete an empty name");
            if (Path.IsPathRooted(rel)) throw new InvalidOperationException("refusing to delete " + name + ": give a name relative to the game folder");
            if (rel.Split('\\').Any(s => s == "..")) throw new InvalidOperationException("refusing to delete " + name + ": it points outside the game folder");
            string game = Path.GetFullPath(gameDir).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(Path.Combine(gameDir, rel));
            if (!full.StartsWith(game, StringComparison.OrdinalIgnoreCase) || full.Length == game.Length)
                throw new InvalidOperationException("refusing to delete " + name + ": it points outside the game folder");
            // Rebuild from the full path: Windows drops trailing dots and spaces and collapses ".\", so every
            // check below must see the name of the file that would really be deleted ("x.exe." is x.exe).
            return full.Substring(game.Length);
        }

        static bool IsInside(string path, string dir)
        {
            string p = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            string d = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            return p.StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Deletes patched files from the game folder, backing each up and logging it so uninstall puts it back.</summary>
        public static int Delete(IList<string> names, string gameDir, string home, TextWriter o, bool force)
        {
            return Delete(names, gameDir, home, o, force, new string[0]);
        }

        /// <summary>As Delete, also refusing any file inside one of the protected folders, even with force.</summary>
        public static int Delete(IList<string> names, string gameDir, string home, TextWriter o, bool force, IList<string> protect)
        {
            if (names.Count == 0) throw new ArgumentException("usage: BigTool delete <name>... [--game <dir>] [--force]");
            if (!Directory.Exists(gameDir)) throw new DirectoryNotFoundException("game folder not found: " + gameDir);
            var rels = names.Select(n => RelativeGameName(n, gameDir)).ToList();
            foreach (var rel in rels)
            {
                string file = Path.GetFileName(rel);
                if (string.Equals(file, "data.gob", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("refusing to delete " + rel + ": it is the game's main archive");
                if (RefusedExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    throw new InvalidOperationException("refusing to delete " + rel + ": program files are never deleted");
                foreach (var d in protect)
                    if (IsInside(Path.Combine(gameDir, rel), d))
                        throw new InvalidOperationException("refusing to delete " + rel + ": it is inside a protected folder: " + d);
            }
            var dupe = rels.GroupBy(r => r, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dupe != null) throw new ArgumentException("the same file is named twice: " + dupe.Key);
            foreach (var rel in rels)
                if (!File.Exists(Path.Combine(gameDir, rel))) throw new FileNotFoundException("not in the game folder: " + rel);
            if (!force)
            {
                var known = GameNames(gameDir, TextWriter.Null);
                if (known == null) throw new InvalidOperationException("data.gob not found, so patched files can't be told apart (use --force if you really mean it)");
                foreach (var rel in rels)
                    if (!known.Contains(Path.GetFileName(rel)))
                        throw new InvalidOperationException("refusing to delete " + rel + ": it is not an entry in data.gob, so the game has no copy to fall back on (use --force if you really mean it)");
            }

            var log = ReadLog(home);
            string id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            while (log.Any(l => l.Id == id)) id += "x";
            string backupDir = Path.Combine(home, "backups", id);
            var done = new List<Line>();
            var outputs = new List<string>();
            foreach (var rel in rels)
            {
                string target = Path.Combine(gameDir, rel);
                var line = new Line { Id = id, Action = "deleted", Name = rel, Game = gameDir, Backup = Path.Combine(backupDir, rel) };
                FileAttributes attrs = FileAttributes.Normal;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(line.Backup));
                    File.Copy(target, line.Backup, true);
                    File.SetAttributes(line.Backup, FileAttributes.Normal);
                    attrs = File.GetAttributes(target);
                    if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(target, attrs & ~FileAttributes.ReadOnly);
                    File.Delete(target);
                    done.Add(line);
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(target)) File.SetAttributes(target, attrs); } catch { }
                    throw Failed("could not delete " + rel + " (" + ex.Message.TrimEnd('.') + ")", done, backupDir, ex);
                }
                outputs.Add("deleted " + rel + " (backup " + line.Backup + ")");
            }
            try
            {
                log.AddRange(done);
                WriteLog(home, log);
            }
            catch (Exception ex)
            {
                throw Failed("could not write the install log (" + ex.Message.TrimEnd('.') + ")", done, backupDir, ex);
            }
            foreach (var s in outputs) o.WriteLine(s);
            o.WriteLine(done.Count + " files deleted (install " + id + ")");
            return 0;
        }

        /// <summary>Lists loose files in the game folder (subfolders too) whose name is an entry in data.gob.</summary>
        public static int Patched(string gameDir, NameMap names, TextWriter o)
        {
            return Patched(gameDir, names, o, new string[0]);
        }

        /// <summary>As Patched, skipping files inside any of the given folders (protected folders, BigTool's home).</summary>
        public static int Patched(string gameDir, NameMap names, TextWriter o, IList<string> skip)
        {
            string gob = Path.Combine(gameDir, "Data", "data.gob");
            if (!File.Exists(gob)) throw new FileNotFoundException("data.gob not found: " + gob);
            var known = GameNames(gameDir, o);
            string root = Path.GetFullPath(gameDir).TrimEnd('\\') + "\\";
            var hits = Directory.GetFiles(gameDir, "*", SearchOption.AllDirectories)
                .Where(f => !skip.Any(d => IsInside(f, d)))
                .Select(f => Path.GetFullPath(f).Substring(root.Length))
                .Where(rel => !string.Equals(rel, @"Data\data.gob", StringComparison.OrdinalIgnoreCase) && known.Contains(Path.GetFileName(rel)))
                .OrderBy(rel => rel, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var rel in hits)
            {
                string file = Path.GetFileName(rel);
                o.WriteLine(rel + "\t" + file + "\t" + (names.PathFor(file) ?? "-"));
            }
            o.WriteLine(hits.Count + " patched files");
            return 0;
        }

        static bool TargetChanged(string target, string backup)
        {
            try
            {
                if (backup == null) return File.Exists(target);
                if (!File.Exists(target)) return true;
                return !File.ReadAllBytes(target).SequenceEqual(File.ReadAllBytes(backup));
            }
            catch { return true; }
        }

        static IOException Failed(string what, List<Line> done, string backupDir, Exception cause)
        {
            string report = UndoPartial(done.Select(l => new Change(l.Name, l.Backup, l.Game)).ToList(), backupDir);
            return new IOException(what + "; " + (report.Length == 0 ? "nothing was changed" : report), cause);
        }

        /// <summary>
        /// Undoes changes newest first. Returns "" when everything was restored (the backup folder is then removed),
        /// otherwise a report naming each file not restored and keeping its backup.
        /// </summary>
        public static string UndoPartial(IList<Change> done, string backupDir)
        {
            var failures = new List<string>();
            for (int i = done.Count - 1; i >= 0; i--)
            {
                var c = done[i];
                string target = Path.Combine(c.Game, c.Name);
                try
                {
                    if (c.Backup != null) File.Copy(c.Backup, target, true);
                    else if (File.Exists(target)) File.Delete(target);
                }
                catch (Exception ex)
                {
                    failures.Add(c.Name + " not restored (" + ex.Message.TrimEnd('.') + ")" +
                                 (c.Backup != null ? "; backup kept at " + c.Backup : "; it was a new file, delete it by hand"));
                }
            }
            if (failures.Count > 0) return "ROLLBACK INCOMPLETE: " + string.Join("; ", failures);
            try
            {
                if (Directory.Exists(backupDir))
                {
                    foreach (var f in Directory.GetFiles(backupDir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                    Directory.Delete(backupDir, true);
                }
            }
            catch { /* everything was restored; a leftover backup folder is harmless */ }
            return "";
        }

        public static int Uninstall(bool all, string gameDir, string home, TextWriter o)
        {
            var log = ReadLog(home);
            var mine = log.Where(l => string.Equals(l.Game.TrimEnd('\\'), gameDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Count == 0)
            {
                o.WriteLine("nothing to uninstall");
                return 0;
            }
            var ids = mine.Select(l => l.Id).Distinct().ToList();
            ids.Reverse();
            if (!all) ids = ids.Take(1).ToList();
            int files = 0;
            foreach (var id in ids)
            {
                var lines = mine.Where(l => l.Id == id).Reverse().ToList();
                foreach (var l in lines)
                {
                    string target = Path.Combine(l.Game, l.Name);
                    if (l.Action == "replaced" || l.Action == "deleted")
                    {
                        if (l.Backup == null || !File.Exists(l.Backup)) throw new FileNotFoundException("backup missing for " + l.Name + ": " + l.Backup);
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        File.Copy(l.Backup, target, true);
                        o.WriteLine("restored " + l.Name);
                    }
                    else
                    {
                        if (File.Exists(target)) File.Delete(target);
                        o.WriteLine("removed " + l.Name);
                    }
                    files++;
                }
                log.RemoveAll(l => l.Id == id);
                WriteLog(home, log);
            }
            o.WriteLine(files + " files undone (" + ids.Count + " installs)");
            return 0;
        }
    }
}
