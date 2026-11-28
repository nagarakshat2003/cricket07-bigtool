using System.IO;

namespace BigTool.Tests
{
    public static class NameMapTests
    {
        public static void TestHashKnownPaths()
        {
            Assert.Equal("44b859645e27003c6c8d622903fbcd98", NameMap.Hash("misc/models/ballmarker"), "ballmarker");
            Assert.Equal("a6da3cf7dc3df064d630a9a9c5fd6b28", NameMap.Hash("misc/models/bowlmarker"), "bowlmarker");
            Assert.Equal("705425a575c4c47c3d82b4a90d460711", NameMap.Hash("misc/models/playermarker"), "playermarker");
        }

        public static void TestHashNormalizes()
        {
            Assert.Equal("44b859645e27003c6c8d622903fbcd98", NameMap.Hash(@"MISC\Models\ballmarker.o"), "normalized");
            Assert.Equal("misc/models/ballmarker", NameMap.Normalize(@"./MISC\Models\ballmarker.o"), "normalize");
            Assert.Equal("data.dir/file", NameMap.Normalize("data.dir/file"), "dot in folder kept");
        }

        public static void TestPathForStoredName()
        {
            var m = new NameMap();
            m.Add("44b859645e27003c6c8d622903fbcd98", "misc/models/ballmarker");
            Assert.Equal("misc/models/ballmarker", m.PathFor("44b859645e27003c6c8d622903fbcd98.o"), "known");
            Assert.True(m.PathFor("ffff.o") == null, "unknown");
        }

        public static void TestCandidatesFromBytes()
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes("..\0misc/models/bowlmarker.o\0xx\0");
            var c = new System.Collections.Generic.HashSet<string>(NameMap.Candidates(bytes));
            Assert.True(c.Contains("misc/models/bowlmarker.o"), "full path");
            Assert.True(c.Contains("bowlmarker.o"), "basename");
            Assert.True(c.Contains("models/bowlmarker.o"), "suffix");
        }

        public static void TestCandidatesCombineFolders()
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes("\0misc/models/one.o\0\0two.o\0");
            var c = new System.Collections.Generic.HashSet<string>(NameMap.Candidates(bytes));
            Assert.True(c.Contains("misc/models/two.o"), "folder + bare name");
        }

        public static void TestCandidatesSkipJunkCombinations()
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes("\0misc/models/one.o\0\0two.o\0\0zz.7\0\0q1/r2/three\0\0s////x.o\0");
            var c = new System.Collections.Generic.HashSet<string>(NameMap.Candidates(bytes));
            Assert.True(c.Contains("misc/models/two.o"), "good folder + good name");
            Assert.True(!c.Contains("misc/models/zz.7"), "numeric extension not combined");
            Assert.True(!c.Contains("q1/r2/two.o"), "folder from a path without a file name not combined");
            Assert.True(!c.Contains("s/two.o"), "junk folder not combined");
            Assert.True(c.Contains("zz.7"), "the run itself is still a candidate");
        }

        public static void TestBuildMatchesArchive()
        {
            string dir = TestData.TempDir("names-build");
            string arc = TestData.WriteBig(Path.Combine(dir, "g.big"),
                TestData.Entries("44b859645e27003c6c8d622903fbcd98.o", "m", "ffffffffffffffffffffffffffffffff.o", "u"), null, null, 0, null);
            string src = Path.Combine(dir, "exe.bin");
            File.WriteAllBytes(src, System.Text.Encoding.ASCII.GetBytes("\0\0misc/models/ballmarker.o\0junk\0"));
            string names = Path.Combine(dir, "names.txt");
            var o = new StringWriter();
            NameMap.Build(arc, new[] { src }, names, o);
            Assert.Equal("misc/models/ballmarker", NameMap.Load(names).PathFor("44b859645e27003c6c8d622903fbcd98.o"), "mapped");
            Assert.Contains("1 names recovered (1 new) from 1 files; 1 of 2 entries now named", o.ToString(), "summary");
        }

        public static void TestBuildUsesProvenFolders()
        {
            string dir = TestData.TempDir("names-proven");
            string arc = TestData.WriteBig(Path.Combine(dir, "g.big"),
                TestData.Entries(NameMap.Hash("misc/models/one") + ".o", "1", NameMap.Hash("misc/models/ballmarker") + ".o", "m"), null, null, 0, null);
            string src = Path.Combine(dir, "src.bin");
            File.WriteAllBytes(src, System.Text.Encoding.ASCII.GetBytes("\0misc/models/one.o\0\0ballmarker\0"));
            string names = Path.Combine(dir, "names.txt");
            var o = new StringWriter();
            NameMap.Build(arc, new[] { src }, names, o);
            Assert.Equal("misc/models/ballmarker", NameMap.Load(names).PathFor(NameMap.Hash("misc/models/ballmarker") + ".o"), "bare word in proven folder");
            Assert.Contains("2 names recovered", o.ToString(), "summary");
        }

        public static void TestFindCommand()
        {
            string dir = TestData.TempDir("names-find");
            var m = new NameMap();
            m.Add("44b859645e27003c6c8d622903fbcd98", "misc/models/ballmarker");
            m.Save(Path.Combine(dir, "names.txt"));
            string game = Path.Combine(dir, "game");
            Directory.CreateDirectory(Path.Combine(game, "Data"));
            TestData.WriteBig(Path.Combine(game, "Data", "data.gob"), TestData.Entries("44b859645e27003c6c8d622903fbcd98.o", "m"), null, null, 0, null);
            var r = CommandTests.Run(dir, "find", "ballmarker", "--game", game);
            Assert.Equal(0, r.Code, "exit: " + r.Err);
            Assert.Contains("misc/models/ballmarker\t44b859645e27003c6c8d622903fbcd98.o\t", r.Out, "line");
            Assert.Contains("1 matches", r.Out, "count");
            var none = CommandTests.Run(dir, "find", "nothinglikethis", "--game", game);
            Assert.Equal(1, none.Code, "no match exit");
            Assert.Contains("0 matches", none.Out, "zero");
        }

        public static void TestSaveLoadRoundTrip()
        {
            string file = Path.Combine(TestData.TempDir("names"), "names.txt");
            var m = new NameMap();
            m.Add("44b859645e27003c6c8d622903fbcd98", "misc/models/ballmarker");
            m.Add("a6da3cf7dc3df064d630a9a9c5fd6b28", "misc/models/bowlmarker");
            m.Save(file);
            var l = NameMap.Load(file);
            Assert.Equal(2, l.ByHash.Count, "count");
            Assert.Equal("misc/models/bowlmarker", l.ByHash["a6da3cf7dc3df064d630a9a9c5fd6b28"], "bowl");
            Assert.Equal(0, NameMap.Load(Path.Combine(TestData.TempDir("names-missing"), "none.txt")).ByHash.Count, "missing file");
        }
    }
}
