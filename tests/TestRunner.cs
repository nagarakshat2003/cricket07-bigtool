using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace BigTool.Tests
{
    public static class TestRunner
    {
        public static int Main(string[] args)
        {
            // The developer's own registry must never leak into tests.
            GameLocator.RegistryInstallDirs = () => new string[0];
            int passed = 0, failed = 0;
            string only = args.Length > 0 ? args[0] : null;
            var classes = typeof(TestRunner).Assembly.GetTypes()
                .Where(t => t.Name.EndsWith("Tests") && t.Namespace == "BigTool.Tests")
                .OrderBy(t => t.Name);
            foreach (var type in classes)
            {
                var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(m => m.Name.StartsWith("Test") && m.GetParameters().Length == 0 && m.ReturnType == typeof(void))
                    .OrderBy(m => m.MetadataToken);
                foreach (var m in methods)
                {
                    string name = type.Name + "." + m.Name;
                    if (only != null && name.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try
                    {
                        m.Invoke(null, null);
                        Console.WriteLine("PASS " + name);
                        passed++;
                    }
                    catch (TargetInvocationException e)
                    {
                        Console.WriteLine("FAIL " + name + ": " + e.InnerException.GetType().Name + ": " + e.InnerException.Message);
                        failed++;
                    }
                }
            }
            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }

    public class AssertException : Exception
    {
        public AssertException(string message) : base(message) { }
    }

    public static class Assert
    {
        public static void Equal<T>(T expected, T actual, string what)
        {
            if (!object.Equals(expected, actual))
                throw new AssertException(what + ": expected <" + expected + "> but got <" + actual + ">");
        }

        public static void True(bool condition, string what)
        {
            if (!condition) throw new AssertException(what + ": expected true");
        }

        public static void Bytes(byte[] expected, byte[] actual, string what)
        {
            if (actual == null) throw new AssertException(what + ": got null");
            if (expected.Length != actual.Length)
                throw new AssertException(what + ": expected " + expected.Length + " bytes but got " + actual.Length);
            for (int i = 0; i < expected.Length; i++)
                if (expected[i] != actual[i])
                    throw new AssertException(what + ": first difference at byte " + i);
        }

        public static void Contains(string needle, string haystack, string what)
        {
            if (haystack == null || haystack.IndexOf(needle, StringComparison.Ordinal) < 0)
                throw new AssertException(what + ": expected to contain <" + needle + "> in <" + haystack + ">");
        }

        public static TEx Throws<TEx>(Action action, string what) where TEx : Exception
        {
            try { action(); }
            catch (TEx e) { return e; }
            catch (Exception e)
            {
                throw new AssertException(what + ": expected " + typeof(TEx).Name + " but got " + e.GetType().Name + ": " + e.Message);
            }
            throw new AssertException(what + ": expected " + typeof(TEx).Name + " but nothing was thrown");
        }
    }

    public static class TestData
    {
        public static byte[] Hex(string hex)
        {
            string h = hex.Replace(" ", "");
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(i * 2, 2), 16);
            return b;
        }

        public static byte[] Ascii(string s)
        {
            return Encoding.ASCII.GetBytes(s);
        }

        /// <summary>Builds a BIGF archive by hand (independent of BigWriter), with no alignment.</summary>
        public static byte[] MakeBig(IList<KeyValuePair<string, byte[]>> tableOrder, IList<string> dataOrder,
            byte[] preData, int headerDelta, IDictionary<string, int> gapBefore)
        {
            if (preData == null) preData = new byte[0];
            var content = new Dictionary<string, byte[]>();
            foreach (var kv in tableOrder) content[kv.Key] = kv.Value;
            if (dataOrder == null) dataOrder = tableOrder.Select(kv => kv.Key).ToList();

            long tableEnd = 16;
            foreach (var kv in tableOrder) tableEnd += 8 + kv.Key.Length + 1;
            var offsets = new Dictionary<string, long>();
            long pos = tableEnd + preData.Length;
            foreach (var name in dataOrder)
            {
                int gap;
                if (gapBefore != null && gapBefore.TryGetValue(name, out gap)) pos += gap;
                offsets[name] = pos;
                pos += content[name].Length;
            }

            var ms = new MemoryStream();
            ms.Write(Ascii("BIGF"), 0, 4);
            ms.Write(BitConverter.GetBytes((uint)pos), 0, 4);
            WriteBE(ms, (uint)tableOrder.Count);
            WriteBE(ms, (uint)(tableEnd + headerDelta));
            foreach (var kv in tableOrder)
            {
                WriteBE(ms, (uint)offsets[kv.Key]);
                WriteBE(ms, (uint)kv.Value.Length);
                var n = Ascii(kv.Key);
                ms.Write(n, 0, n.Length);
                ms.WriteByte(0);
            }
            ms.Write(preData, 0, preData.Length);
            foreach (var name in dataOrder)
            {
                while (ms.Length < offsets[name]) ms.WriteByte(0);
                ms.Write(content[name], 0, content[name].Length);
            }
            return ms.ToArray();
        }

        public static string WriteBig(string path, IList<KeyValuePair<string, byte[]>> tableOrder, IList<string> dataOrder,
            byte[] preData, int headerDelta, IDictionary<string, int> gapBefore)
        {
            File.WriteAllBytes(path, MakeBig(tableOrder, dataOrder, preData, headerDelta, gapBefore));
            return path;
        }

        /// <summary>Shorthand: entries as name, text, name, text ...</summary>
        public static List<KeyValuePair<string, byte[]>> Entries(params string[] nameThenText)
        {
            var list = new List<KeyValuePair<string, byte[]>>();
            for (int i = 0; i < nameThenText.Length; i += 2)
                list.Add(new KeyValuePair<string, byte[]>(nameThenText[i], Ascii(nameThenText[i + 1])));
            return list;
        }

        static void WriteBE(Stream s, uint v)
        {
            s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
        }

        public static string TempDir(string name)
        {
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tmp");
            string dir = Path.Combine(root, name);
            if (Directory.Exists(dir))
            {
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(dir, true);
            }
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
