using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BigTool
{
    /// <summary>Everything needed to rebuild an archive with its original layout.</summary>
    public class PackLayout
    {
        public string Source = "";
        public int Alignment = 1;
        public long HeaderDelta;
        public byte[] PreData = new byte[0];
        /// <summary>Byte order of the size field at offset 4: "le" (the usual) or "be".</summary>
        public string SizeEndian = "le";
        /// <summary>File length minus the size field's value (0 for most archives; the game does not appear to use the field).</summary>
        public long SizeDelta;
        /// <summary>Bytes after the last entry's data.</summary>
        public byte[] Trailer = new byte[0];
        public List<string> TableOrder = new List<string>();
        public List<string> DataOrder = new List<string>();
        public Dictionary<string, long> GapBefore = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Original gap bytes, only where they were not all zero.</summary>
        public Dictionary<string, byte[]> GapBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        public static PackLayout FromArchive(BigArchive a)
        {
            var l = new PackLayout();
            l.Source = Path.GetFileName(a.Path); // file name only: extracted folders get shared, and full paths reveal user names
            l.Alignment = a.Alignment();
            l.HeaderDelta = (long)a.HeaderSizeField - a.TableEnd;
            l.PreData = a.PreData;
            l.SizeEndian = a.SizeEndian;
            l.SizeDelta = a.SizeDelta;
            l.Trailer = a.Trailer;
            l.TableOrder = a.Entries.Select(e => e.Name).ToList();
            l.DataOrder = a.DataOrder().Select(e => e.Name).ToList();
            l.GapBefore = a.AllGaps();
            l.GapBytes = a.NonZeroGaps();
            return l;
        }

        /// <summary>Layout of the game's own model archives: name order, 256-byte alignment, "L234" tag.</summary>
        public static PackLayout Default(IEnumerable<string> names)
        {
            var l = new PackLayout();
            l.Alignment = 256;
            l.HeaderDelta = 8;
            l.PreData = new byte[] { 0x4C, 0x32, 0x33, 0x34, 0, 0, 0, 0 };
            l.TableOrder = names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            l.DataOrder = new List<string>(l.TableOrder);
            foreach (var n in l.TableOrder) l.GapBefore[n] = 0;
            return l;
        }
    }

    public static class Manifest
    {
        public const string FileName = "_manifest.txt";

        public static void Write(string dir, PackLayout l)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# BigTool manifest. Edit files freely; keep this file to rebuild with the original layout.");
            sb.AppendLine("source=" + l.Source);
            sb.AppendLine("alignment=" + l.Alignment.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("headerDelta=" + l.HeaderDelta.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("predata=" + ToHex(l.PreData));
            sb.AppendLine("sizeendian=" + l.SizeEndian);
            sb.AppendLine("sizedelta=" + l.SizeDelta.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("trailer=" + ToHex(l.Trailer));
            sb.AppendLine("[table]");
            foreach (var n in l.TableOrder) sb.AppendLine(n);
            sb.AppendLine("[data]");
            foreach (var n in l.DataOrder)
            {
                long g;
                l.GapBefore.TryGetValue(n, out g);
                byte[] gb;
                string fill = l.GapBytes.TryGetValue(n, out gb) ? "\t" + ToHex(gb) : "";
                sb.AppendLine(n + "\t" + g.ToString(CultureInfo.InvariantCulture) + fill);
            }
            File.WriteAllText(Path.Combine(dir, FileName), sb.ToString(), new UTF8Encoding(false));
        }

        public static PackLayout Read(string dir)
        {
            string file = Path.Combine(dir, FileName);
            if (!File.Exists(file)) return null;
            var l = new PackLayout();
            string section = null;
            bool sawAlignment = false;
            int lineNo = 0;
            foreach (var raw in File.ReadAllLines(file))
            {
                lineNo++;
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line == "[table]" || line == "[data]") { section = line; continue; }
                if (section == null)
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) throw Bad(lineNo, line);
                    string key = line.Substring(0, eq), val = line.Substring(eq + 1);
                    if (key == "source") l.Source = val;
                    else if (key == "alignment") { l.Alignment = ParseInt(val, lineNo, line); sawAlignment = true; }
                    else if (key == "headerDelta") l.HeaderDelta = ParseInt(val, lineNo, line);
                    else if (key == "predata") l.PreData = FromHex(val, lineNo, line);
                    else if (key == "sizeendian")
                    {
                        if (val != "le" && val != "be") throw Bad(lineNo, line);
                        l.SizeEndian = val;
                    }
                    else if (key == "sizedelta") l.SizeDelta = ParseInt(val, lineNo, line);
                    else if (key == "trailer") l.Trailer = FromHex(val, lineNo, line);
                    else throw Bad(lineNo, line);
                }
                else if (section == "[table]") l.TableOrder.Add(line);
                else
                {
                    var parts = line.Split('\t');
                    if (parts.Length < 2 || parts.Length > 3 || parts[0].Length == 0) throw Bad(lineNo, line);
                    string name = parts[0];
                    l.DataOrder.Add(name);
                    l.GapBefore[name] = ParseInt(parts[1], lineNo, line);
                    if (parts.Length == 3) l.GapBytes[name] = FromHex(parts[2], lineNo, line);
                }
            }
            if (!sawAlignment || l.Alignment < 1) throw new InvalidDataException("malformed manifest: missing or bad alignment in " + file);
            var table = new HashSet<string>(l.TableOrder, StringComparer.OrdinalIgnoreCase);
            if (l.DataOrder.Count != l.TableOrder.Count || !l.DataOrder.All(table.Contains))
                throw new InvalidDataException("malformed manifest: [table] and [data] list different names in " + file);
            return l;
        }

        static int ParseInt(string s, int lineNo, string line)
        {
            int v;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) throw Bad(lineNo, line);
            return v;
        }

        static InvalidDataException Bad(int lineNo, string line)
        {
            return new InvalidDataException("malformed manifest line " + lineNo + ": " + line);
        }

        public static string ToHex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        static byte[] FromHex(string h, int lineNo, string line)
        {
            if (h.Length % 2 != 0) throw Bad(lineNo, line);
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++)
            {
                if (!byte.TryParse(h.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b[i])) throw Bad(lineNo, line);
            }
            return b;
        }
    }

    public static class Packer
    {
        public static PackLayout LayoutFor(string dir)
        {
            return LayoutFor(dir, null);
        }

        /// <summary>Layout for packing a folder: its manifest plus any extra files, or the default layout.</summary>
        public static PackLayout LayoutFor(string dir, string excludeFullPath)
        {
            if (!Directory.Exists(dir)) throw new DirectoryNotFoundException("folder not found: " + dir);
            var files = FilesIn(dir, excludeFullPath);
            var l = Manifest.Read(dir);
            if (l == null)
            {
                if (files.Count == 0) throw new FileNotFoundException("no files to pack in " + dir);
                return PackLayout.Default(files);
            }
            var dup = l.TableOrder.GroupBy(Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dup != null)
                throw new InvalidDataException("the manifest lists duplicate entry names (" + dup.Key + "); packing archives with duplicate names is not supported");
            var present = new HashSet<string>(files.Select(Key), StringComparer.OrdinalIgnoreCase);
            foreach (var n in l.TableOrder)
                if (!present.Contains(Key(n))) throw new FileNotFoundException("missing file " + n + " (listed in " + Manifest.FileName + ")");
            var listed = new HashSet<string>(l.TableOrder.Select(Key), StringComparer.OrdinalIgnoreCase);
            foreach (var f in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (listed.Contains(Key(f))) continue;
                l.TableOrder.Add(f);
                l.DataOrder.Add(f);
                l.GapBefore[f] = 0;
            }
            return l;
        }

        public static string FileFor(string dir, string name)
        {
            return Path.Combine(dir, name.Replace('/', '\\'));
        }

        static string Key(string name)
        {
            return name.Replace('\\', '/');
        }

        static List<string> FilesIn(string dir, string excludeFullPath)
        {
            string root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            string exclude = excludeFullPath == null ? null : Path.GetFullPath(excludeFullPath);
            var result = new List<string>();
            foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(f);
                if (exclude != null && string.Equals(full, exclude, StringComparison.OrdinalIgnoreCase)) continue;
                if (full.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && exclude != null &&
                    string.Equals(full, exclude + ".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                string rel = full.Substring(root.Length);
                if (string.Equals(rel, Manifest.FileName, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(rel);
            }
            return result;
        }
    }
}
