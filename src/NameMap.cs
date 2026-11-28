using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace BigTool
{
    /// <summary>Maps hashed stored names (MD5 of the internal path) back to readable paths.</summary>
    public class NameMap
    {
        public Dictionary<string, string> ByHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string Normalize(string path)
        {
            string p = path.Trim().ToLowerInvariant().Replace('\\', '/');
            while (p.StartsWith("./")) p = p.Substring(2);
            p = p.TrimStart('/');
            int slash = p.LastIndexOf('/');
            int dot = p.LastIndexOf('.');
            if (dot > slash + 1) p = p.Substring(0, dot);
            return p;
        }

        public static string Hash(string path)
        {
            using (var md5 = MD5.Create())
            {
                var h = md5.ComputeHash(Encoding.ASCII.GetBytes(Normalize(path)));
                var sb = new StringBuilder(32);
                foreach (var b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>Stored name without its extension (e.g. "44b8...98.o" → "44b8...98").</summary>
        public static string StemOf(string storedName)
        {
            string n = storedName.Replace('\\', '/');
            int slash = n.LastIndexOf('/');
            int dot = n.LastIndexOf('.');
            return dot > slash + 1 ? n.Substring(0, dot) : n;
        }

        public void Add(string hash, string path)
        {
            ByHash[hash.ToLowerInvariant()] = path;
        }

        public string PathFor(string storedName)
        {
            string p;
            return ByHash.TryGetValue(StemOf(storedName), out p) ? p : null;
        }

        public static NameMap Load(string file)
        {
            var m = new NameMap();
            if (!File.Exists(file)) return m;
            foreach (var line in File.ReadAllLines(file))
            {
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                m.Add(line.Substring(0, tab), line.Substring(tab + 1));
            }
            return m;
        }

        // ---------- recovery ----------

        static bool PathChar(int c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') ||
                   c == '_' || c == '-' || c == '.' || c == '/' || c == '\\';
        }

        /// <summary>Path-like ASCII runs found in a stream (at least 4 characters, containing '/', '\' or '.').</summary>
        public static IEnumerable<string> Runs(Stream s)
        {
            return AllRuns(s).Where(r => r.IndexOfAny(new[] { '/', '\\', '.' }) >= 0);
        }

        /// <summary>Every run of at least 4 path characters.</summary>
        static IEnumerable<string> AllRuns(Stream s)
        {
            var buf = new byte[1 << 16];
            var sb = new StringBuilder();
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                for (int i = 0; i < n; i++)
                {
                    int c = buf[i];
                    if (PathChar(c)) { if (sb.Length < 260) sb.Append((char)c); continue; }
                    if (sb.Length >= 4) yield return sb.ToString();
                    sb.Length = 0;
                }
            }
            if (sb.Length >= 4) yield return sb.ToString();
        }

        public static IEnumerable<string> Candidates(byte[] fileBytes)
        {
            return Candidates(new[] { (Func<Stream>)(() => new MemoryStream(fileBytes)) });
        }

        /// <summary>
        /// Each run, the run with leading folders dropped, and every folder seen joined with every bare file name seen.
        /// </summary>
        public static IEnumerable<string> Candidates(IEnumerable<Func<Stream>> sources)
        {
            return Candidates(sources, null);
        }

        /// <summary>As above; also collects every plausible bare word (folder names and file stems) into <paramref name="words"/>.</summary>
        public static IEnumerable<string> Candidates(IEnumerable<Func<Stream>> sources, HashSet<string> words)
        {
            var folders = new HashSet<string>(StringComparer.Ordinal);
            var bareNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var open in sources)
            {
                using (var s = open())
                    foreach (var run in AllRuns(s))
                    {
                        if (run.IndexOfAny(new[] { '/', '\\', '.' }) < 0)
                        {
                            // A bare word: only useful for the proven-folder pass.
                            if (words != null && run.Length <= 40)
                            {
                                string w = run.ToLowerInvariant();
                                if (GoodSegment(w)) words.Add(w);
                            }
                            continue;
                        }
                        string r = run.Replace('\\', '/').Trim('.', '/');
                        if (r.Length < 3) continue;
                        yield return r;
                        string lower = r.ToLowerInvariant();
                        var segs = lower.Split('/');
                        bool fileLike = GoodFile(segs[segs.Length - 1]);
                        if (fileLike) bareNames.Add(segs[segs.Length - 1]);
                        if (words != null)
                            foreach (var seg in segs)
                            {
                                if (GoodSegment(seg)) words.Add(seg);
                                else if (GoodFile(seg)) words.Add(seg.Substring(0, seg.LastIndexOf('.')));
                            }
                        bool folderLike = fileLike && segs.Length > 1 && segs.Take(segs.Length - 1).All(GoodSegment);
                        for (int i = r.IndexOf('/'); i >= 0; i = r.IndexOf('/', i + 1))
                        {
                            yield return r.Substring(i + 1);
                            if (folderLike) folders.Add(lower.Substring(0, i));
                        }
                    }
            }
            foreach (var f in folders)
                foreach (var b in bareNames)
                    yield return f + "/" + b;
        }

        /// <summary>A folder name worth combining: 2+ chars of [a-z0-9_-] with at least one letter.</summary>
        static bool GoodSegment(string s)
        {
            if (s.Length < 2) return false;
            bool letter = false;
            foreach (char c in s)
            {
                if (c >= 'a' && c <= 'z') letter = true;
                else if (!((c >= '0' && c <= '9') || c == '_' || c == '-')) return false;
            }
            return letter;
        }

        /// <summary>A file name worth combining: a good stem plus an extension of 1-4 chars starting with a letter.</summary>
        static bool GoodFile(string s)
        {
            int dot = s.LastIndexOf('.');
            if (dot <= 0 || dot == s.Length - 1) return false;
            string ext = s.Substring(dot + 1);
            if (ext.Length > 4 || !(ext[0] >= 'a' && ext[0] <= 'z')) return false;
            foreach (char c in ext) if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) return false;
            return GoodSegment(s.Substring(0, dot));
        }

        static bool LooksHashed(string stem)
        {
            if (stem.Length != 32) return false;
            foreach (char c in stem)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
            return true;
        }

        public static int Build(string archivePath, IList<string> sourceFiles, string outFile, TextWriter o)
        {
            List<string> stems;
            using (var a = BigArchive.Open(archivePath))
                stems = a.Entries.Select(e => StemOf(e.Name).ToLowerInvariant()).ToList();
            var targets = new HashSet<string>(stems.Where(LooksHashed), StringComparer.OrdinalIgnoreCase);
            foreach (var f in sourceFiles)
                if (!File.Exists(f)) throw new FileNotFoundException("file not found: " + f);

            var map = Load(outFile);
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int added = 0;
            var sources = sourceFiles.Select(f => (Func<Stream>)(() => new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)));
            var words = new HashSet<string>(StringComparer.Ordinal);
            using (var md5 = MD5.Create())
            {
                Action<string> tryPath = c =>
                {
                    string norm = Normalize(c);
                    if (norm.Length == 0) return;
                    var h = md5.ComputeHash(Encoding.ASCII.GetBytes(norm));
                    var sb = new StringBuilder(32);
                    foreach (var b in h) sb.Append(b.ToString("x2"));
                    string hash = sb.ToString();
                    if (!targets.Contains(hash) || found.Contains(hash)) return;
                    found.Add(hash);
                    if (!map.ByHash.ContainsKey(hash)) added++;
                    map.Add(hash, norm);
                };
                foreach (var c in Candidates(sources, words)) tryPath(c);

                // Second pass: bare words inside folders that already hold a recovered name.
                var proven = new HashSet<string>(map.ByHash.Values
                    .Where(p => p.Contains('/')).Select(p => p.Substring(0, p.LastIndexOf('/'))), StringComparer.Ordinal);
                foreach (var folder in proven)
                    foreach (var w in words)
                        tryPath(folder + "/" + w);
            }
            map.Save(outFile);
            int named = stems.Count(s => map.ByHash.ContainsKey(s));
            o.WriteLine(found.Count + " names recovered (" + added + " new) from " + sourceFiles.Count + " files; " + named + " of " + stems.Count + " entries now named");
            return 0;
        }

        public void Save(string file)
        {
            var lines = ByHash.OrderBy(kv => kv.Value, StringComparer.Ordinal).Select(kv => kv.Key + "\t" + kv.Value);
            File.WriteAllLines(file, lines.ToArray());
        }
    }
}
