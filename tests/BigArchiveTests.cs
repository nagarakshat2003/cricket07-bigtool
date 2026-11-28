using System.Collections.Generic;
using System.IO;

namespace BigTool.Tests
{
    public static class BigArchiveTests
    {
        static string Synthetic(string dirName)
        {
            string dir = TestData.TempDir(dirName);
            return TestData.WriteBig(Path.Combine(dir, "s.big"),
                TestData.Entries("a.txt", "hello", "b.cfg", "world!"),
                new[] { "b.cfg", "a.txt" }, TestData.Hex("4C32333400000000"), 8, null);
        }

        public static void TestReadsSyntheticArchive()
        {
            using (var a = BigArchive.Open(Synthetic("arch1")))
            {
                Assert.Equal(2, a.Entries.Count, "count");
                Assert.Equal("a.txt", a.Entries[0].Name, "entry 0");
                Assert.Equal("b.cfg", a.Entries[1].Name, "entry 1");
                Assert.Bytes(TestData.Ascii("hello"), a.ReadEntry(a.Entries[0]), "a content");
                Assert.Bytes(TestData.Ascii("world!"), a.ReadEntry(a.Entries[1]), "b content");
                Assert.Equal((long)a.HeaderSizeField, a.TableEnd + 8, "header field");
                Assert.Equal("b.cfg", a.DataOrder()[0].Name, "data order");
                Assert.Bytes(TestData.Hex("4C32333400000000"), a.PreData, "predata");
                Assert.Equal(0L, a.GapBefore(a.Entries[0]), "gap a");
                Assert.Equal(0L, a.GapBefore(a.Entries[1]), "gap b");
                Assert.Equal((uint)new FileInfo(a.Path).Length, a.TotalSizeField, "total size");
            }
        }

        public static void TestGapBefore()
        {
            string dir = TestData.TempDir("arch-gap");
            string p = TestData.WriteBig(Path.Combine(dir, "g.big"), TestData.Entries("a", "xx", "b", "yy"), null, null, 0,
                new Dictionary<string, int> { { "b", 10 } });
            using (var a = BigArchive.Open(p))
                Assert.Equal(10L, a.GapBefore(a.Find("b")), "gap b");
        }

        public static void TestAlignment()
        {
            string dir = TestData.TempDir("arch-align");
            // first entry at 256, second at 512
            int tableEnd = 16 + (8 + 2) + (8 + 2);
            string p = TestData.WriteBig(Path.Combine(dir, "al.big"), TestData.Entries("a", new string('x', 200), "b", "y"), null,
                new byte[256 - tableEnd], 0, new Dictionary<string, int> { { "b", 512 - 256 - 200 } });
            using (var a = BigArchive.Open(p))
            {
                Assert.Equal(256u, a.Find("a").Offset, "a offset");
                Assert.Equal(512u, a.Find("b").Offset, "b offset");
                Assert.Equal(256, a.Alignment(), "alignment 256");
            }
            string p2 = TestData.WriteBig(Path.Combine(dir, "al1.big"), TestData.Entries("a", "x", "b", "y"), null, null, 0, null);
            using (var a = BigArchive.Open(p2))
                Assert.Equal(1, a.Alignment(), "odd offsets");
        }

        public static void TestBadSignatureThrows()
        {
            string dir = TestData.TempDir("arch-bad");
            string p = Path.Combine(dir, "bad.big");
            File.WriteAllBytes(p, TestData.Ascii("BIGX0000000000000000"));
            Assert.Throws<InvalidDataException>(() => BigArchive.Open(p).Dispose(), "bad signature");
        }

        public static void TestEntryPastEndThrows()
        {
            string dir = TestData.TempDir("arch-past");
            var bytes = TestData.MakeBig(TestData.Entries("a", "hello"), null, null, 0, null);
            bytes[16 + 7] = 200; // size field of entry a, low byte
            string p = Path.Combine(dir, "past.big");
            File.WriteAllBytes(p, bytes);
            var e = Assert.Throws<InvalidDataException>(() => BigArchive.Open(p).Dispose(), "past end");
            Assert.Contains("runs past end of file", e.Message, "message");
        }

        public static void TestFindIsCaseInsensitive()
        {
            using (var a = BigArchive.Open(Synthetic("arch-find")))
            {
                Assert.Equal(0, a.Find("A.TXT").Index, "find upper");
                Assert.True(a.Find("zzz") == null, "missing");
            }
        }

        public static void TestIsCompressed()
        {
            string dir = TestData.TempDir("arch-comp");
            var list = new List<KeyValuePair<string, byte[]>>
            {
                new KeyValuePair<string, byte[]>("c", TestData.Hex("10FB000004E041424344FC")),
                new KeyValuePair<string, byte[]>("p", TestData.Ascii("plain"))
            };
            string p = TestData.WriteBig(Path.Combine(dir, "c.big"), list, null, null, 0, null);
            using (var a = BigArchive.Open(p))
            {
                Assert.True(a.IsCompressed(a.Find("c")), "c compressed");
                Assert.True(!a.IsCompressed(a.Find("p")), "p plain");
            }
        }
    }
}
