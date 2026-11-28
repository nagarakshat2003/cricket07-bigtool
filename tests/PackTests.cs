using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BigTool.Tests
{
    public static class PackTests
    {
        static string SyntheticWithGap(string dir)
        {
            return TestData.WriteBig(Path.Combine(dir, "src.big"), TestData.Entries("a.txt", "hello", "b.cfg", "world!", "c.bin", "zz"),
                new[] { "b.cfg", "a.txt", "c.bin" }, TestData.Hex("4C32333400000001"), 8, new Dictionary<string, int> { { "a.txt", 10 } });
        }

        public static void TestRoundTripByteIdentical()
        {
            string dir = TestData.TempDir("pack-rt");
            string src = SyntheticWithGap(dir);
            string outp = Path.Combine(dir, "out.big");
            using (var a = BigArchive.Open(src))
                BigWriter.Write(outp, PackLayout.FromArchive(a), n => a.ReadEntry(a.Find(n)));
            Assert.Bytes(File.ReadAllBytes(src), File.ReadAllBytes(outp), "round trip");
        }

        public static void TestRoundTripBigEndianSizeAndTrailer()
        {
            // Like the game's stock config archive: size field big-endian holding the data end, plus one trailing byte.
            string dir = TestData.TempDir("pack-be");
            var bytes = TestData.MakeBig(TestData.Entries("a.cfg", "hello", "b.cfg", "world"), null, null, 0, null);
            uint dataEnd = (uint)bytes.Length;
            bytes[4] = (byte)(dataEnd >> 24); bytes[5] = (byte)(dataEnd >> 16); bytes[6] = (byte)(dataEnd >> 8); bytes[7] = (byte)dataEnd;
            var withTrailer = bytes.Concat(new byte[] { 0xEA }).ToArray();
            string src = Path.Combine(dir, "be.big");
            File.WriteAllBytes(src, withTrailer);
            string outp = Path.Combine(dir, "out.big");
            PackLayout l;
            using (var a = BigArchive.Open(src))
            {
                l = PackLayout.FromArchive(a);
                BigWriter.Write(outp, l, n => a.ReadEntry(a.Find(n)));
            }
            Assert.Bytes(withTrailer, File.ReadAllBytes(outp), "byte-identical");
            Manifest.Write(dir, l);
            var r = Manifest.Read(dir);
            Assert.Equal("be", r.SizeEndian, "big-endian kept");
            Assert.Equal(1L, r.SizeDelta, "file length minus field kept");
            Assert.Bytes(new byte[] { 0xEA }, r.Trailer, "trailer kept");
        }

        public static void TestRoundTripOddSizeField()
        {
            // 35 archives inside data.gob store a big-endian size a few bytes below the file length, with no trailer.
            string dir = TestData.TempDir("pack-oddsize");
            var bytes = TestData.MakeBig(TestData.Entries("a.cfg", "hello", "b.cfg", "world"), null, null, 0, null);
            uint v = (uint)bytes.Length - 33;
            bytes[4] = (byte)(v >> 24); bytes[5] = (byte)(v >> 16); bytes[6] = (byte)(v >> 8); bytes[7] = (byte)v;
            string src = Path.Combine(dir, "odd.big");
            File.WriteAllBytes(src, bytes);
            string outp = Path.Combine(dir, "out.big");
            using (var a = BigArchive.Open(src))
                BigWriter.Write(outp, PackLayout.FromArchive(a), n => a.ReadEntry(a.Find(n)));
            Assert.Bytes(bytes, File.ReadAllBytes(outp), "byte-identical");
        }

        public static void TestRoundTripNonZeroGapBytes()
        {
            // The game's stock config archive fills the 1-byte gaps between entries with 0xEA.
            string dir = TestData.TempDir("pack-gapfill");
            var bytes = TestData.MakeBig(TestData.Entries("a.cfg", "hello", "b.cfg", "world"), null, null, 0,
                new Dictionary<string, int> { { "b.cfg", 1 } });
            int gapAt = bytes.Length - 5 - 1;
            bytes[gapAt] = 0xEA;
            string src = Path.Combine(dir, "g.big");
            File.WriteAllBytes(src, bytes);
            string work = Path.Combine(dir, "work");
            Assert.Equal(0, CommandTests.Run(dir, "extract", src, work).Code, "extract");
            string outp = Path.Combine(dir, "out.big");
            Assert.Equal(0, CommandTests.Run(dir, "pack", work, outp).Code, "pack");
            Assert.Bytes(bytes, File.ReadAllBytes(outp), "byte-identical including gap filler");
        }

        public static void TestManifestRoundTrip()
        {
            string dir = TestData.TempDir("pack-manifest");
            PackLayout l;
            using (var a = BigArchive.Open(SyntheticWithGap(dir))) l = PackLayout.FromArchive(a);
            Manifest.Write(dir, l);
            var r = Manifest.Read(dir);
            Assert.Equal(l.Alignment, r.Alignment, "alignment");
            Assert.Equal(l.HeaderDelta, r.HeaderDelta, "delta");
            Assert.Bytes(l.PreData, r.PreData, "predata");
            Assert.Equal(string.Join(",", l.TableOrder), string.Join(",", r.TableOrder), "table order");
            Assert.Equal(string.Join(",", l.DataOrder), string.Join(",", r.DataOrder), "data order");
            Assert.Equal(10L, r.GapBefore["a.txt"], "gap");
            Assert.True(Manifest.Read(TestData.TempDir("pack-nomanifest")) == null, "no manifest");
        }

        public static void TestMalformedManifestThrows()
        {
            string dir = TestData.TempDir("pack-badmanifest");
            File.WriteAllText(Path.Combine(dir, Manifest.FileName), "alignment=banana\n");
            Assert.Throws<InvalidDataException>(() => Manifest.Read(dir), "malformed");
        }

        public static void TestEditedEntryGrows()
        {
            string dir = TestData.TempDir("pack-grow");
            string outp = Path.Combine(dir, "out.big");
            // source aligned to 256
            int tableEnd = 16 + (8 + 2) + (8 + 2);
            string src = TestData.WriteBig(Path.Combine(dir, "al.big"), TestData.Entries("a", new string('x', 200), "b", "y"), null,
                new byte[256 - tableEnd], 0, new Dictionary<string, int> { { "b", 56 } });
            var big = new byte[5000];
            for (int i = 0; i < big.Length; i++) big[i] = (byte)(i % 251);
            using (var a = BigArchive.Open(src))
                BigWriter.Write(outp, PackLayout.FromArchive(a), n => n == "a" ? big : a.ReadEntry(a.Find(n)));
            using (var r = BigArchive.Open(outp))
            {
                Assert.Bytes(big, r.ReadEntry(r.Find("a")), "grown content");
                Assert.Bytes(TestData.Ascii("y"), r.ReadEntry(r.Find("b")), "other content");
                Assert.True(r.Entries.All(e => e.Offset % 256 == 0), "aligned");
                Assert.Equal((uint)new FileInfo(outp).Length, r.TotalSizeField, "total size");
            }
        }

        public static void TestExtraFileAppended()
        {
            string dir = TestData.TempDir("pack-extra");
            var l = PackLayout.Default(new[] { "a.txt" });
            Manifest.Write(dir, l);
            File.WriteAllText(Path.Combine(dir, "a.txt"), "a");
            File.WriteAllText(Path.Combine(dir, "c.txt"), "c");
            var got = Packer.LayoutFor(dir);
            Assert.Equal("a.txt,c.txt", string.Join(",", got.TableOrder), "table");
            Assert.Equal("a.txt,c.txt", string.Join(",", got.DataOrder), "data");
        }

        public static void TestMissingFileFails()
        {
            string dir = TestData.TempDir("pack-missing");
            Manifest.Write(dir, PackLayout.Default(new[] { "a.txt", "b.cfg" }));
            File.WriteAllText(Path.Combine(dir, "a.txt"), "a");
            var e = Assert.Throws<FileNotFoundException>(() => Packer.LayoutFor(dir), "missing");
            Assert.Contains("b.cfg", e.Message, "names file");
        }

        public static void TestDuplicateNamesInManifestFail()
        {
            string dir = TestData.TempDir("pack-dupnames");
            var l = PackLayout.Default(new[] { "d.xml" });
            l.TableOrder.Add("d.xml");
            l.DataOrder.Add("d.xml");
            Manifest.Write(dir, l);
            File.WriteAllText(Path.Combine(dir, "d.xml"), "d");
            var e = Assert.Throws<InvalidDataException>(() => Packer.LayoutFor(dir), "duplicate names");
            Assert.Contains("duplicate entry names", e.Message, "message");
        }

        public static void TestDefaultLayout()
        {
            var l = PackLayout.Default(new[] { "b", "A" });
            Assert.Equal("A,b", string.Join(",", l.TableOrder), "order");
            Assert.Equal(256, l.Alignment, "alignment");
            Assert.Equal(8L, l.HeaderDelta, "delta");
            Assert.Bytes(TestData.Hex("4C32333400000000"), l.PreData, "tag");
        }

        public static void TestNoManifestUsesDefault()
        {
            string dir = TestData.TempDir("pack-default");
            File.WriteAllText(Path.Combine(dir, "z.txt"), "z");
            File.WriteAllText(Path.Combine(dir, "a.txt"), "a");
            var got = Packer.LayoutFor(dir);
            Assert.Equal("a.txt,z.txt", string.Join(",", got.TableOrder), "default order");
        }
    }
}
