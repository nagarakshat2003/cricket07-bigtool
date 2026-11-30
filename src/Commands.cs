using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BigTool
{
    public class Options
    {
        public string Command;
        public List<string> Positional = new List<string>();
        public string Filter;
        public string NamesFile;
        public bool Raw;
        public bool Force;
        public string Game;
        public List<string> From = new List<string>();
        public bool Last;
        public bool All;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.StartsWith("--"))
                {
                    switch (a.ToLowerInvariant())
                    {
                        case "--filter": o.Filter = Value(args, ref i, a); break;
                        case "--names-file": o.NamesFile = Value(args, ref i, a); break;
                        case "--game": o.Game = Value(args, ref i, a); break;
                        case "--from": o.From.Add(Value(args, ref i, a)); break;
                        case "--raw": o.Raw = true; break;
                        case "--force": o.Force = true; break;
                        case "--last": o.Last = true; break;
                        case "--all": o.All = true; break;
                        default: throw new ArgumentException("unknown option " + a + " (see: BigTool help)");
                    }
                }
                else if (o.Command == null) o.Command = a.ToLowerInvariant();
                else o.Positional.Add(a);
            }
            return o;
        }

        static string Value(string[] args, ref int i, string name)
        {
            if (i + 1 >= args.Length) throw new ArgumentException("option " + name + " needs a value");
            return args[++i];
        }
    }

    public static class Commands
    {
        public const string Version = "1.0.0";
        const string GameNotSet = "game folder not set; run: BigTool config game \"<folder>\"";

        public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
        {
            try
            {
                var o = Options.Parse(args);
                switch (o.Command)
                {
                    case null:
                    case "help": return Help(o, stdout);
                    case "hash": return Hash(o, stdout);
                    case "list": return List(o, stdout);
                    case "extract": return Extract(o, stdout);
                    case "pack": return Pack(o, stdout);
                    case "verify": return Verify(o, stdout);
                    case "names": return NamesCommand(o, stdout);
                    case "find": return Find(o, stdout);
                    case "config": return Config(o, stdout);
                    case "install":
                        RefuseProtected(GameDir(o));
                        return InstallLog.Install(o.Positional, GameDir(o), Home(), stdout, o.Force);
                    case "uninstall":
                        if (o.Last == o.All) throw new ArgumentException("usage: BigTool uninstall --last | --all [--game <dir>]");
                        RefuseProtected(GameDir(o));
                        return InstallLog.Uninstall(o.All, GameDir(o), Home(), stdout);
                    case "delete":
                        RefuseProtected(GameDir(o));
                        return InstallLog.Delete(o.Positional, GameDir(o), Home(), stdout, o.Force, Settings.Load(Home()).Protect);
                    case "patched":
                        Need(o, 0, "patched [--game <dir>]");
                        // Skip only folders inside the game folder: protected ones, and BigTool's own home (backups).
                        var skip = new List<string>(Settings.Load(Home()).Protect) { Home() }
                            .Where(d => IsInside(d, GameDir(o)) && !IsInside(GameDir(o), d)).ToList();
                        return InstallLog.Patched(GameDir(o), Names(), stdout, skip);
                    default: throw new ArgumentException("unknown command " + o.Command + " (see: BigTool help)");
                }
            }
            catch (Exception e)
            {
                stderr.WriteLine("ERROR: " + e.Message);
                return 1;
            }
        }

        public static string Home()
        {
            string h = Environment.GetEnvironmentVariable("BIGTOOL_HOME");
            if (!string.IsNullOrEmpty(h)) return Path.GetFullPath(h);
            return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        }

        /// <summary>--game if given, else the settings file, else the registry (only if it holds Data\data.gob).</summary>
        public static string GameDirOrNull(Options o)
        {
            if (!string.IsNullOrEmpty(o.Game)) return Settings.Clean(o.Game);
            string source;
            return GameLocator.Find(Settings.Load(Home()), out source);
        }

        public static string GameDir(Options o)
        {
            string g = GameDirOrNull(o);
            if (g == null) throw new InvalidOperationException(GameNotSet);
            return g;
        }

        public static NameMap Names()
        {
            return NameMap.Load(Path.Combine(Home(), "names.txt"));
        }

        static void Need(Options o, int count, string usage)
        {
            if (o.Positional.Count != count) throw new ArgumentException("usage: BigTool " + usage);
        }

        static bool IsInside(string path, string dir)
        {
            string p = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            string d = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            return p.StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Refuses writes inside any folder listed as protect= in the settings file.</summary>
        static void RefuseProtected(string path)
        {
            foreach (var d in Settings.Load(Home()).Protect)
                if (IsInside(path, d)) throw new InvalidOperationException("refusing to write inside a protected folder: " + d);
        }

        static void RefuseGameFolder(Options o, string path)
        {
            RefuseProtected(path);
            // Both the --game folder and the configured one: --game must never switch protection off.
            string source;
            var games = new List<string> { GameLocator.Find(Settings.Load(Home()), out source) };
            if (!string.IsNullOrEmpty(o.Game)) games.Add(Settings.Clean(o.Game));
            foreach (var game in games)
                if (game != null && IsInside(path, game))
                    throw new InvalidOperationException("refusing to write inside the game folder; use install");
        }

        // ---------- config ----------

        static int Config(Options o, TextWriter w)
        {
            var s = Settings.Load(Home());
            string sub = o.Positional.Count > 0 ? o.Positional[0].ToLowerInvariant() : null;
            if (sub == null)
            {
                string source;
                string game = GameLocator.Find(s, out source);
                w.WriteLine("settings file: " + s.FilePath);
                w.WriteLine(game == null ? "game: not set" : "game: " + game + " (from " + source + ")");
                if (s.Protect.Count == 0) w.WriteLine("protect: (none)");
                foreach (var p in s.Protect) w.WriteLine("protect: " + p);
                return 0;
            }
            if (o.Positional.Count != 2) throw new ArgumentException("usage: BigTool config [game <dir> | protect <dir> | unprotect <dir>]");
            string dir = Settings.Clean(o.Positional[1]);
            switch (sub)
            {
                case "game":
                    if (!GameLocator.IsGameFolder(dir) && !o.Force)
                        throw new InvalidOperationException("no Data\\data.gob in " + dir + "; not a Cricket 07 folder (use --force to set it anyway)");
                    s.Game = dir;
                    s.Save();
                    w.WriteLine("game set to " + dir);
                    return 0;
                case "protect":
                    if (!s.Protect.Any(p => string.Equals(p, dir, StringComparison.OrdinalIgnoreCase))) s.Protect.Add(dir);
                    s.Save();
                    w.WriteLine("protecting " + dir);
                    return 0;
                case "unprotect":
                    int removed = s.Protect.RemoveAll(p => string.Equals(p, dir, StringComparison.OrdinalIgnoreCase));
                    if (removed == 0) throw new InvalidOperationException("not protected: " + dir);
                    s.Save();
                    w.WriteLine("no longer protecting " + dir);
                    return 0;
                default:
                    throw new ArgumentException("usage: BigTool config [game <dir> | protect <dir> | unprotect <dir>]");
            }
        }

        // ---------- help ----------

        static readonly string[][] Usage =
        {
            new[] { "list <archive> [--filter <text>]", "List entries: index, name, size, storage (refpack/plain), unpacked size, recovered path." },
            new[] { "extract <archive> <outdir> [--filter <text>] [--names-file <file>] [--raw]", "Extract entries (decompressed unless --raw) and write _manifest.txt for rebuilding." },
            new[] { "pack <dir> <out.big> [--force]", "Build a .big from a folder, keeping the layout in its _manifest.txt if present." },
            new[] { "verify <a.big> <b.big>", "Compare two archives entry by entry on decompressed contents." },
            new[] { "install <file>... [--game <dir>] [--force]", "Copy files into the game folder, backing up anything replaced, and log it. Refuses .exe/.dll and empty files unless --force." },
            new[] { "uninstall --last | --all [--game <dir>]", "Undo installs (and deletes) from the log." },
            new[] { "delete <name>... [--game <dir>] [--force]", "Delete patched files from the game folder (names relative to it), backing each up and logging it; undo with uninstall. Only data.gob entries unless --force; never data.gob, .exe or .dll." },
            new[] { "patched [--game <dir>]", "List loose files in the game folder that override data.gob entries." },
            new[] { "hash <internal path>...", "Print the hashed file name for each internal path." },
            new[] { "names build [--from <file>]...", "Recover real names for hashed entries in data.gob; writes names.txt." },
            new[] { "find <text>", "Search recovered names and hashes." },
            new[] { "config [game <dir> | protect <dir> | unprotect <dir>]", "Show or change settings: the game folder and folders BigTool must never write into." },
            new[] { "help [command]", "Show usage." },
        };

        static int Help(Options o, TextWriter w)
        {
            string which = o.Positional.Count > 0 ? o.Positional[0].ToLowerInvariant() : null;
            if (which == null)
            {
                w.WriteLine("BigTool " + Version + ": EA BIGF archive tool for EA SPORTS Cricket 07");
                foreach (var u in Usage) w.WriteLine("  BigTool " + u[0]);
                return 0;
            }
            var hit = Usage.FirstOrDefault(u => u[0].Split(' ')[0] == which);
            if (hit == null) throw new ArgumentException("unknown command " + which);
            w.WriteLine("BigTool " + hit[0]);
            w.WriteLine("  " + hit[1]);
            return 0;
        }

        // ---------- hash ----------

        static int Hash(Options o, TextWriter w)
        {
            if (o.Positional.Count == 0) throw new ArgumentException("usage: BigTool hash <internal path>...");
            foreach (var p in o.Positional) w.WriteLine(NameMap.Normalize(p) + " -> " + NameMap.Hash(p));
            return 0;
        }

        // ---------- list ----------

        static bool Matches(BigEntry e, string path, string filter)
        {
            if (filter == null) return true;
            return e.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (path != null && path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static int List(Options o, TextWriter w)
        {
            Need(o, 1, "list <archive> [--filter <text>]");
            var names = Names();
            using (var a = BigArchive.Open(o.Positional[0]))
            {
                w.WriteLine("index\tname\tsize\tstorage\tunpacked\tpath");
                int shown = 0;
                foreach (var e in a.Entries)
                {
                    string path = names.PathFor(e.Name);
                    if (!Matches(e, path, o.Filter)) continue;
                    var head = a.ReadHead(e, 10);
                    string storage = "plain";
                    long unpacked = e.Size;
                    if (RefPack.LooksCompressed(head))
                    {
                        try { unpacked = RefPack.UnpackedSize(head); storage = "refpack"; }
                        catch (InvalidDataException) { }
                    }
                    w.WriteLine(e.Index + "\t" + e.Name + "\t" + e.Size + "\t" + storage + "\t" + unpacked + "\t" + (path ?? "-"));
                    shown++;
                }
                w.WriteLine(shown + " of " + a.Entries.Count + " entries");
                if (shown == 0 && o.Filter != null) throw new InvalidOperationException("no entries match --filter " + o.Filter);
            }
            return 0;
        }

        // ---------- extract ----------

        static bool UnsafeName(string name)
        {
            string n = name.Replace('/', '\\');
            return n.Length == 0 || n.Contains(":") || n.StartsWith("\\") || n.Split('\\').Any(s => s == ".." || s == ".");
        }

        static int Extract(Options o, TextWriter w)
        {
            Need(o, 2, "extract <archive> <outdir> [--filter <text>] [--names-file <file>] [--raw]");
            string outDir = Path.GetFullPath(o.Positional[1]);
            RefuseGameFolder(o, outDir);
            var names = Names();
            using (var a = BigArchive.Open(o.Positional[0]))
            {
                IEnumerable<BigEntry> selected = a.Entries;
                if (o.NamesFile != null)
                {
                    if (!File.Exists(o.NamesFile)) throw new FileNotFoundException("file not found: " + o.NamesFile);
                    var wanted = File.ReadAllLines(o.NamesFile).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                    var have = new HashSet<string>(a.Entries.Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
                    var missing = wanted.Where(n => !have.Contains(n)).ToList();
                    if (missing.Count > 0)
                        throw new InvalidOperationException(missing.Count + " names not in archive: " + string.Join(", ", missing.Take(20)) + (missing.Count > 20 ? ", ..." : ""));
                    var set = new HashSet<string>(wanted, StringComparer.OrdinalIgnoreCase);
                    selected = selected.Where(e => set.Contains(e.Name));
                }
                if (o.Filter != null) selected = selected.Where(e => Matches(e, names.PathFor(e.Name), o.Filter));
                var list = selected.ToList();
                if (list.Count == 0) throw new InvalidOperationException("no entries match" + (o.Filter != null ? " --filter " + o.Filter : ""));
                var bad = list.FirstOrDefault(e => UnsafeName(e.Name));
                if (bad != null) throw new InvalidDataException("unsafe entry name, refusing to extract: " + bad.Name);

                Directory.CreateDirectory(outDir);
                var firstByName = new Dictionary<string, BigEntry>(StringComparer.OrdinalIgnoreCase);
                var firstBytes = new Dictionary<int, byte[]>();
                int count = 0;
                foreach (var e in list)
                {
                    byte[] raw = a.ReadEntry(e);
                    string fileName = e.Name;
                    BigEntry earlier;
                    if (firstByName.TryGetValue(e.Name, out earlier))
                    {
                        if (raw.SequenceEqual(firstBytes[earlier.Index]))
                        {
                            w.WriteLine("skipped duplicate " + e.Name + " (entry " + e.Index + ", identical to entry " + earlier.Index + ")");
                            continue;
                        }
                        string stem = NameMap.StemOf(e.Name);
                        fileName = stem + "~" + e.Index + e.Name.Substring(stem.Length);
                        w.WriteLine("WARNING: duplicate " + e.Name + " (entry " + e.Index + ") differs from entry " + earlier.Index + "; written as " + fileName);
                    }
                    else
                    {
                        firstByName[e.Name] = e;
                        firstBytes[e.Index] = raw;
                    }

                    byte[] data = raw;
                    string storage = "plain";
                    if (RefPack.LooksCompressed(raw))
                    {
                        storage = "refpack";
                        if (!o.Raw)
                        {
                            try { data = RefPack.Decode(raw); }
                            catch (InvalidDataException)
                            {
                                w.WriteLine("WARNING: " + e.Name + " looked compressed but did not decode; written raw");
                                storage = "plain";
                            }
                        }
                    }
                    string target = Packer.FileFor(outDir, fileName);
                    string parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    File.WriteAllBytes(target, data);
                    w.WriteLine("extracted " + fileName + " " + data.Length + " bytes " + storage);
                    count++;
                }
                Manifest.Write(outDir, PackLayout.FromArchive(a));
                w.WriteLine(count + " files extracted to " + outDir);
            }
            return 0;
        }

        // ---------- pack ----------

        static int Pack(Options o, TextWriter w)
        {
            Need(o, 2, "pack <dir> <out.big> [--force]");
            string dir = Path.GetFullPath(o.Positional[0]);
            string outPath = Path.GetFullPath(o.Positional[1]);
            RefuseGameFolder(o, outPath);
            if (File.Exists(outPath) && !o.Force) throw new IOException("output exists (use --force to overwrite): " + outPath);
            var layout = Packer.LayoutFor(dir, outPath);
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            long size = BigWriter.Write(outPath, layout, n => File.ReadAllBytes(Packer.FileFor(dir, n)));
            w.WriteLine("packed " + layout.TableOrder.Count + " entries into " + outPath + " (" + size + " bytes)");
            return 0;
        }

        // ---------- names / find ----------

        static string GobPath(Options o)
        {
            return Path.Combine(GameDir(o), "Data", "data.gob");
        }

        static int NamesCommand(Options o, TextWriter w)
        {
            if (o.Positional.Count != 1 || o.Positional[0].ToLowerInvariant() != "build")
                throw new ArgumentException("usage: BigTool names build [--from <file>]...");
            var from = o.From.Count > 0 ? o.From : new List<string> { Path.Combine(GameDir(o), "Cricket07.exe"), GobPath(o) };
            return NameMap.Build(GobPath(o), from, Path.Combine(Home(), "names.txt"), w);
        }

        static int Find(Options o, TextWriter w)
        {
            Need(o, 1, "find <text>");
            string text = o.Positional[0];
            var names = Names();
            var stored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string gob = GobPath(o);
            if (File.Exists(gob))
                using (var a = BigArchive.Open(gob))
                    foreach (var e in a.Entries)
                    {
                        string stem = NameMap.StemOf(e.Name);
                        if (!stored.ContainsKey(stem)) stored[stem] = e.Name;
                    }
            int count = 0;
            foreach (var kv in names.ByHash.OrderBy(kv => kv.Value, StringComparer.Ordinal))
            {
                if (kv.Value.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0 &&
                    kv.Key.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string s;
                bool inGob = stored.TryGetValue(kv.Key, out s);
                w.WriteLine(kv.Value + "\t" + (inGob ? s : kv.Key) + "\t" + (inGob ? gob : "-"));
                count++;
            }
            w.WriteLine(count + " matches");
            return count > 0 ? 0 : 1;
        }

        // ---------- verify ----------

        static byte[] Decoded(byte[] raw)
        {
            if (!RefPack.LooksCompressed(raw)) return raw;
            try { return RefPack.Decode(raw); }
            catch (InvalidDataException) { return raw; }
        }

        static int Verify(Options o, TextWriter w)
        {
            Need(o, 2, "verify <a.big> <b.big>");
            int diffs = 0;
            using (var a = BigArchive.Open(o.Positional[0]))
            using (var b = BigArchive.Open(o.Positional[1]))
            {
                foreach (var e in a.Entries)
                {
                    var f = b.Find(e.Name);
                    if (f == null) { w.WriteLine("MISSING " + e.Name); diffs++; continue; }
                    if (!Decoded(a.ReadEntry(e)).SequenceEqual(Decoded(b.ReadEntry(f)))) { w.WriteLine("DIFFERENT " + e.Name); diffs++; }
                }
                foreach (var f in b.Entries)
                    if (a.Find(f.Name) == null) { w.WriteLine("EXTRA " + f.Name); diffs++; }
            }
            if (diffs > 0)
            {
                w.WriteLine("RESULT: " + diffs + " differences");
                return 1;
            }
            w.WriteLine(FilesEqual(o.Positional[0], o.Positional[1])
                ? "RESULT: same contents, byte-identical"
                : "RESULT: same contents, not byte-identical");
            return 0;
        }

        static bool FilesEqual(string p1, string p2)
        {
            var i1 = new FileInfo(p1);
            var i2 = new FileInfo(p2);
            if (i1.Length != i2.Length) return false;
            using (var s1 = i1.OpenRead())
            using (var s2 = i2.OpenRead())
            {
                var b1 = new byte[1 << 16];
                var b2 = new byte[1 << 16];
                while (true)
                {
                    int n1 = s1.Read(b1, 0, b1.Length);
                    int n2 = s2.Read(b2, 0, b2.Length);
                    if (n1 != n2) return false;
                    if (n1 == 0) return true;
                    for (int i = 0; i < n1; i++) if (b1[i] != b2[i]) return false;
                }
            }
        }
    }
}
