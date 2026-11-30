using System;
using System.Collections.Generic;
using System.IO;

namespace BigTool.Tests
{
    public class RunResult
    {
        public int Code;
        public string Out;
        public string Err;
    }

    public static class CommandTests
    {
        public static RunResult Run(string home, params string[] args)
        {
            Environment.SetEnvironmentVariable("BIGTOOL_HOME", home);
            var o = new StringWriter();
            var e = new StringWriter();
            var r = new RunResult();
            r.Code = Commands.Run(args, o, e);
            r.Out = o.ToString();
            r.Err = e.ToString();
            return r;
        }

        static string MakeArchive(string dir)
        {
            var list = new List<KeyValuePair<string, byte[]>>
            {
                new KeyValuePair<string, byte[]>("a.txt", TestData.Ascii("hello")),
                new KeyValuePair<string, byte[]>("b.cfg", TestData.Hex("10FB000004E041424344FC"))
            };
            return TestData.WriteBig(Path.Combine(dir, "t.big"), list, new[] { "b.cfg", "a.txt" }, TestData.Hex("4C32333400000000"), 8,
                new Dictionary<string, int> { { "a.txt", 3 } });
        }

        public static void TestHashCommand()
        {
            var r = Run(TestData.TempDir("cmd-hash"), "hash", "misc/models/ballmarker");
            Assert.Equal(0, r.Code, "exit");
            Assert.Contains("misc/models/ballmarker -> 44b859645e27003c6c8d622903fbcd98", r.Out, "output");
        }

        public static void TestListCommand()
        {
            string dir = TestData.TempDir("cmd-list");
            var r = Run(dir, "list", MakeArchive(dir));
            Assert.Equal(0, r.Code, "exit");
            Assert.Contains("index\tname\tsize\tstorage\tunpacked\tpath", r.Out, "header");
            Assert.Contains("1\tb.cfg\t11\trefpack\t4\t-", r.Out, "refpack line");
            Assert.Contains("0\ta.txt\t5\tplain\t5\t-", r.Out, "plain line");
            Assert.Contains("2 of 2 entries", r.Out, "count");
        }

        public static void TestListShowsRecoveredPath()
        {
            string dir = TestData.TempDir("cmd-listpath");
            var m = new NameMap();
            m.Add(NameMap.Hash("x/y/a"), "x/y/a");
            m.Save(Path.Combine(dir, "names.txt"));
            string arc = TestData.WriteBig(Path.Combine(dir, "n.big"), TestData.Entries(NameMap.Hash("x/y/a") + ".txt", "hi"), null, null, 0, null);
            var r = Run(dir, "list", arc, "--filter", "x/y");
            Assert.Equal(0, r.Code, "exit");
            Assert.Contains("\tx/y/a", r.Out, "path column");
            Assert.Contains("1 of 1 entries", r.Out, "filter matched path");
        }

        public static void TestListFilter()
        {
            string dir = TestData.TempDir("cmd-listf");
            var r = Run(dir, "list", MakeArchive(dir), "--filter", "b.");
            Assert.Contains("1 of 2 entries", r.Out, "filtered");
        }

        public static void TestExtractDecompressesAndWritesManifest()
        {
            string dir = TestData.TempDir("cmd-extract");
            string outDir = Path.Combine(dir, "out");
            var r = Run(dir, "extract", MakeArchive(dir), outDir);
            Assert.Equal(0, r.Code, "exit: " + r.Err);
            Assert.Equal("ABCD", File.ReadAllText(Path.Combine(outDir, "b.cfg")), "decoded");
            Assert.Equal("hello", File.ReadAllText(Path.Combine(outDir, "a.txt")), "plain");
            Assert.True(File.Exists(Path.Combine(outDir, "_manifest.txt")), "manifest");
            Assert.Contains("extracted b.cfg 4 bytes refpack", r.Out, "line");
            Assert.Contains("2 files extracted to ", r.Out, "summary");
        }

        public static void TestExtractRaw()
        {
            string dir = TestData.TempDir("cmd-raw");
            string outDir = Path.Combine(dir, "out");
            var r = Run(dir, "extract", MakeArchive(dir), outDir, "--raw");
            Assert.Equal(0, r.Code, "exit");
            Assert.Bytes(TestData.Hex("10FB000004E041424344FC"), File.ReadAllBytes(Path.Combine(outDir, "b.cfg")), "raw bytes");
        }

        public static void TestExtractNamesFile()
        {
            string dir = TestData.TempDir("cmd-namesfile");
            string list = Path.Combine(dir, "want.txt");
            File.WriteAllLines(list, new[] { "A.TXT" });
            var r = Run(dir, "extract", MakeArchive(dir), Path.Combine(dir, "out"), "--names-file", list);
            Assert.Equal(0, r.Code, "exit: " + r.Err);
            Assert.Contains("1 files extracted", r.Out, "one file");
            File.WriteAllLines(list, new[] { "a.txt", "nope.xml" });
            var r2 = Run(dir, "extract", MakeArchive(dir), Path.Combine(dir, "out2"), "--names-file", list);
            Assert.Equal(1, r2.Code, "missing name fails");
            Assert.Contains("nope.xml", r2.Err, "names missing entry");
            Assert.True(!Directory.Exists(Path.Combine(dir, "out2")), "nothing written");
        }

        public static void TestExtractNoMatchFails()
        {
            string dir = TestData.TempDir("cmd-nomatch");
            var r = Run(dir, "extract", MakeArchive(dir), Path.Combine(dir, "out"), "--filter", "zzz");
            Assert.Equal(1, r.Code, "exit");
            Assert.True(r.Err.StartsWith("ERROR:"), "error prefix: " + r.Err);
        }

        public static void TestMissingArchiveFails()
        {
            string dir = TestData.TempDir("cmd-missing");
            var r = Run(dir, "list", Path.Combine(dir, "nope.big"));
            Assert.Equal(1, r.Code, "exit");
            Assert.Contains("ERROR: file not found", r.Err, "message");
        }

        public static void TestFakeRefPackFallsBack()
        {
            string dir = TestData.TempDir("cmd-fake");
            var list = new List<KeyValuePair<string, byte[]>> { new KeyValuePair<string, byte[]>("f.bin", TestData.Hex("10FB0000FF41")) };
            string arc = TestData.WriteBig(Path.Combine(dir, "f.big"), list, null, null, 0, null);
            string outDir = Path.Combine(dir, "out");
            var r = Run(dir, "extract", arc, outDir);
            Assert.Equal(0, r.Code, "exit");
            Assert.Contains("WARNING: f.bin looked compressed but did not decode; written raw", r.Out, "warning");
            Assert.Bytes(TestData.Hex("10FB0000FF41"), File.ReadAllBytes(Path.Combine(outDir, "f.bin")), "raw written");
        }

        public static void TestDuplicateNamesExtractedOnce()
        {
            string dir = TestData.TempDir("cmd-dup");
            var list = new List<KeyValuePair<string, byte[]>>
            {
                new KeyValuePair<string, byte[]>("d.xml", TestData.Ascii("same")),
                new KeyValuePair<string, byte[]>("d.xml", TestData.Ascii("same")),
                new KeyValuePair<string, byte[]>("e.xml", TestData.Ascii("one")),
                new KeyValuePair<string, byte[]>("e.xml", TestData.Ascii("two"))
            };
            string arc = Path.Combine(dir, "dup.big");
            File.WriteAllBytes(arc, MakeDuplicateBig(list));
            string outDir = Path.Combine(dir, "out");
            var r = Run(dir, "extract", arc, outDir);
            Assert.Equal(0, r.Code, "exit: " + r.Err);
            Assert.Contains("skipped duplicate d.xml (entry 1, identical to entry 0)", r.Out, "identical dup");
            Assert.Contains("WARNING: duplicate e.xml (entry 3) differs from entry 2; written as e~3.xml", r.Out, "different dup");
            Assert.Equal("two", File.ReadAllText(Path.Combine(outDir, "e~3.xml")), "second copy");
        }

        // MakeBig keys contents by name, so duplicates need their own builder.
        static byte[] MakeDuplicateBig(List<KeyValuePair<string, byte[]>> entries)
        {
            var ms = new MemoryStream();
            long tableEnd = 16;
            foreach (var kv in entries) tableEnd += 8 + kv.Key.Length + 1;
            long pos = tableEnd;
            var offsets = new List<long>();
            foreach (var kv in entries) { offsets.Add(pos); pos += kv.Value.Length; }
            ms.Write(TestData.Ascii("BIGF"), 0, 4);
            ms.Write(BitConverter.GetBytes((uint)pos), 0, 4);
            BE(ms, (uint)entries.Count); BE(ms, (uint)tableEnd);
            for (int i = 0; i < entries.Count; i++)
            {
                BE(ms, (uint)offsets[i]); BE(ms, (uint)entries[i].Value.Length);
                var n = TestData.Ascii(entries[i].Key); ms.Write(n, 0, n.Length); ms.WriteByte(0);
            }
            foreach (var kv in entries) ms.Write(kv.Value, 0, kv.Value.Length);
            return ms.ToArray();
        }

        static void BE(Stream s, uint v)
        {
            s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
        }

        public static void TestUnsafeNameRejected()
        {
            string dir = TestData.TempDir("cmd-unsafe");
            string arc = TestData.WriteBig(Path.Combine(dir, "u.big"), TestData.Entries("..\\evil.txt", "x"), null, null, 0, null);
            var r = Run(dir, "extract", arc, Path.Combine(dir, "out"));
            Assert.Equal(1, r.Code, "exit");
            Assert.Contains("unsafe entry name", r.Err, "message");
            Assert.True(!File.Exists(Path.Combine(dir, "evil.txt")), "not written outside");
        }

        public static void TestRefusesGameFolder()
        {
            string dir = TestData.TempDir("cmd-refuse");
            string game = Path.Combine(dir, "game");
            Directory.CreateDirectory(game);
            var r = Run(dir, "extract", MakeArchive(dir), Path.Combine(game, "sub"), "--game", game);
            Assert.Equal(1, r.Code, "exit");
            Assert.Contains("refusing to write inside the game folder; use install", r.Err, "message");
            Assert.True(!Directory.Exists(Path.Combine(game, "sub")), "not created");
            var r2 = Run(dir, "pack", dir, Path.Combine(game, "x.big"), "--game", game);
            Assert.Equal(1, r2.Code, "pack refused");
        }

        public static void TestRefusesProtectedFolders()
        {
            string dir = TestData.TempDir("cmd-protected");
            string guarded = Path.Combine(dir, "guarded");
            Directory.CreateDirectory(guarded);
            Assert.Equal(0, Run(dir, "config", "protect", guarded).Code, "protect");
            var x = Run(dir, "extract", MakeArchive(dir), Path.Combine(guarded, "out"));
            Assert.Equal(1, x.Code, "extract refused");
            Assert.Contains("refusing to write inside a protected folder", x.Err, "extract message");
            Assert.True(!Directory.Exists(Path.Combine(guarded, "out")), "not created");
            string work = Path.Combine(dir, "work");
            Run(dir, "extract", MakeArchive(dir), work);
            Assert.Equal(1, Run(dir, "pack", work, Path.Combine(guarded, "x.big")).Code, "pack refused");
            File.WriteAllText(Path.Combine(dir, "a.xml"), "a");
            var i = Run(dir, "install", Path.Combine(dir, "a.xml"), "--game", guarded);
            Assert.Equal(1, i.Code, "install refused");
            Assert.True(!File.Exists(Path.Combine(guarded, "a.xml")), "not installed");
            Assert.Equal(1, Run(dir, "uninstall", "--all", "--game", guarded).Code, "uninstall refused");
        }

        static string FakeGame(string dir)
        {
            string game = Path.Combine(dir, "game (TM)");
            Directory.CreateDirectory(Path.Combine(game, "Data"));
            TestData.WriteBig(Path.Combine(game, "Data", "data.gob"), TestData.Entries("a.xml", "a"), null, null, 0, null);
            return game;
        }

        public static void TestDeleteCommandRoundTrip()
        {
            string dir = TestData.TempDir("cmd-delete");
            string game = FakeGame(dir);
            string a = Path.Combine(game, "a.xml");
            File.WriteAllText(a, "patch");
            var d = Run(dir, "delete", "a.xml", "--game", game);
            Assert.Equal(0, d.Code, "delete exit: " + d.Err);
            Assert.Contains("1 files deleted", d.Out, "summary");
            Assert.True(!File.Exists(a), "deleted");
            var u = Run(dir, "uninstall", "--last", "--game", game);
            Assert.Equal(0, u.Code, "uninstall exit: " + u.Err);
            Assert.Equal("patch", File.ReadAllText(a), "restored");
        }

        public static void TestDeleteCommandRefusesProtectedGame()
        {
            string dir = TestData.TempDir("cmd-delete-protected");
            string game = FakeGame(dir);
            string a = Path.Combine(game, "a.xml");
            File.WriteAllText(a, "patch");
            Assert.Equal(0, Run(dir, "config", "protect", game).Code, "protect");
            var d = Run(dir, "delete", "a.xml", "--game", game);
            Assert.Equal(1, d.Code, "refused");
            Assert.True(d.Err.StartsWith("ERROR: refusing to write inside a protected folder"), "message: " + d.Err);
            Assert.True(File.Exists(a), "kept");
        }

        public static void TestDeleteCommandRefusesProtectedSubfolder()
        {
            string dir = TestData.TempDir("cmd-delete-protsub");
            string game = FakeGame(dir);
            string guarded = Path.Combine(game, "My Backups");
            Directory.CreateDirectory(guarded);
            string a = Path.Combine(guarded, "a.xml");
            File.WriteAllText(a, "stock");
            Assert.Equal(0, Run(dir, "config", "protect", guarded).Code, "protect");
            var d = Run(dir, "delete", @"My Backups\a.xml", "--game", game, "--force");
            Assert.Equal(1, d.Code, "refused");
            Assert.True(File.Exists(a), "kept");
            var p = Run(dir, "patched", "--game", game);
            Assert.True(!p.Out.Contains("My Backups"), "not listed: " + p.Out);
        }

        public static void TestPatchedCommand()
        {
            string dir = TestData.TempDir("cmd-patched");
            string game = FakeGame(dir);
            File.WriteAllText(Path.Combine(game, "a.xml"), "patch");
            var r = Run(dir, "patched", "--game", game);
            Assert.Equal(0, r.Code, "exit: " + r.Err);
            Assert.Contains("1 patched files", r.Out, "count");
        }

        public static void TestHelpListsDelete()
        {
            var r = Run(TestData.TempDir("cmd-help-delete"), "help");
            Assert.Contains("BigTool delete <name>...", r.Out, "delete");
            Assert.Contains("BigTool patched", r.Out, "patched");
        }

        public static void TestGameFlagDoesNotUnprotectConfiguredGame()
        {
            string dir = TestData.TempDir("cmd-gameflag");
            string game = FakeGame(dir);
            Assert.Equal(0, Run(dir, "config", "game", game).Code, "configure game");
            string other = Path.Combine(dir, "other");
            Directory.CreateDirectory(other);
            var r = Run(dir, "extract", MakeArchive(dir), Path.Combine(game, "x"), "--game", other);
            Assert.Equal(1, r.Code, "still refused");
            Assert.Contains("refusing to write inside the game folder", r.Err, "message");
            Assert.True(!Directory.Exists(Path.Combine(game, "x")), "nothing written");
        }

        public static void TestManifestHasNoLocalPath()
        {
            string dir = TestData.TempDir("cmd-manifest-src");
            string outDir = Path.Combine(dir, "out");
            Run(dir, "extract", MakeArchive(dir), outDir);
            string text = File.ReadAllText(Path.Combine(outDir, Manifest.FileName));
            Assert.Contains("source=t.big", text, "file name only");
            Assert.True(text.IndexOf(dir, StringComparison.OrdinalIgnoreCase) < 0, "no local folder in manifest");
        }

        public static void TestConfigShowsNotSet()
        {
            string dir = TestData.TempDir("cmd-config-empty");
            var r = Run(dir, "config");
            Assert.Equal(0, r.Code, "exit: " + r.Err);
            Assert.Contains("settings file: " + Path.Combine(dir, Settings.FileName), r.Out, "file");
            Assert.Contains("game: not set", r.Out, "game");
            Assert.Contains("protect: (none)", r.Out, "protect");
        }

        public static void TestConfigGameRequiresDataGob()
        {
            string dir = TestData.TempDir("cmd-config-game");
            string notGame = Path.Combine(dir, "empty");
            Directory.CreateDirectory(notGame);
            var bad = Run(dir, "config", "game", notGame);
            Assert.Equal(1, bad.Code, "refused");
            Assert.Contains("not a Cricket 07 folder", bad.Err, "message");
            Assert.Equal(0, Run(dir, "config", "game", notGame, "--force").Code, "forced");
            string game = FakeGame(dir);
            var ok = Run(dir, "config", "game", game + "\\");
            Assert.Equal(0, ok.Code, "set: " + ok.Err);
            Assert.Contains("game set to " + game, ok.Out, "set message");
            Assert.Contains("game: " + game + " (from settings)", Run(dir, "config").Out, "shown");
        }

        public static void TestConfigProtectNormalizes()
        {
            string dir = TestData.TempDir("cmd-config-protect");
            string g = Path.Combine(dir, "Guarded");
            Directory.CreateDirectory(g);
            Assert.Equal(0, Run(dir, "config", "protect", "\"" + g + "\\\"").Code, "add quoted");
            Assert.Equal(0, Run(dir, "config", "protect", g.ToUpperInvariant()).Code, "add upper");
            Assert.Equal(1, Settings.Load(dir).Protect.Count, "one entry");
            Assert.Equal(1, Run(dir, "extract", MakeArchive(dir), Path.Combine(g, "out")).Code, "refused");
            var u = Run(dir, "config", "unprotect", g);
            Assert.Equal(0, u.Code, "unprotect");
            Assert.Contains("no longer protecting " + g, u.Out, "message");
            var again = Run(dir, "config", "unprotect", g);
            Assert.Equal(1, again.Code, "not listed");
            Assert.Contains("not protected", again.Err, "message 2");
        }

        public static void TestMissingGameFolder()
        {
            string dir = TestData.TempDir("cmd-nogame");
            string src = Path.Combine(dir, "src");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "a.xml"), "a");
            int before = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length;
            string msg = "game folder not set; run: BigTool config game \"<folder>\"";
            foreach (var args in new[]
            {
                new[] { "install", Path.Combine(src, "a.xml") }, new[] { "uninstall", "--last" },
                new[] { "names", "build" }, new[] { "find", "x" }
            })
            {
                var r = Run(dir, args);
                Assert.Equal(1, r.Code, args[0] + " exit");
                Assert.Contains(msg, r.Err, args[0] + " message");
            }
            Assert.Equal(before, Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length, "nothing written");
            var x = Run(dir, "extract", MakeArchive(dir), Path.Combine(dir, "out"));
            Assert.Equal(0, x.Code, "extract still works: " + x.Err);
        }

        public static void TestHelpShowsVersion()
        {
            var r = Run(TestData.TempDir("cmd-version"), "help");
            Assert.True(r.Out.StartsWith("BigTool 1.0.0: EA BIGF archive tool for EA SPORTS Cricket 07"), "first line: " + r.Out);
            Assert.Contains("config", r.Out, "lists config");
            Assert.Contains("install <file>... [--game <dir>] [--force]", Run(TestData.TempDir("cmd-version2"), "help", "install").Out, "install usage shows --force");
        }

        public static void TestPackRoundTrip()
        {
            string dir = TestData.TempDir("cmd-pack");
            string arc = MakeArchive(dir);
            string outDir = Path.Combine(dir, "out");
            Run(dir, "extract", arc, outDir, "--raw");
            string rebuilt = Path.Combine(dir, "rebuilt.big");
            var p = Run(dir, "pack", outDir, rebuilt);
            Assert.Equal(0, p.Code, "pack exit: " + p.Err);
            Assert.Contains("packed 2 entries into ", p.Out, "pack line");
            var v = Run(dir, "verify", arc, rebuilt);
            Assert.Equal(0, v.Code, "verify exit");
            Assert.Contains("RESULT: same contents, byte-identical", v.Out, "identical");
        }

        public static void TestVerifyDecodedContentsMatch()
        {
            string dir = TestData.TempDir("cmd-verifydec");
            string arc = MakeArchive(dir);
            string outDir = Path.Combine(dir, "out");
            Run(dir, "extract", arc, outDir);
            string rebuilt = Path.Combine(dir, "rebuilt.big");
            Run(dir, "pack", outDir, rebuilt);
            var v = Run(dir, "verify", arc, rebuilt);
            Assert.Equal(0, v.Code, "verify exit");
            Assert.Contains("RESULT: same contents, not byte-identical", v.Out, "decoded same");
        }

        public static void TestPackRefusesOverwrite()
        {
            string dir = TestData.TempDir("cmd-overwrite");
            string outDir = Path.Combine(dir, "out");
            Run(dir, "extract", MakeArchive(dir), outDir);
            string rebuilt = Path.Combine(dir, "r.big");
            Assert.Equal(0, Run(dir, "pack", outDir, rebuilt).Code, "first pack");
            var r = Run(dir, "pack", outDir, rebuilt);
            Assert.Equal(1, r.Code, "second pack refused");
            Assert.Equal(0, Run(dir, "pack", outDir, rebuilt, "--force").Code, "force");
        }

        public static void TestPackCreatesMissingOutputFolder()
        {
            string dir = TestData.TempDir("cmd-packdir");
            string outDir = Path.Combine(dir, "out");
            Run(dir, "extract", MakeArchive(dir), outDir);
            string rebuilt = Path.Combine(dir, "new", "deeper", "r.big");
            var r = Run(dir, "pack", outDir, rebuilt);
            Assert.Equal(0, r.Code, "pack exit: " + r.Err);
            Assert.True(File.Exists(rebuilt), "archive written");
            Assert.Equal(0, Run(dir, "verify", Path.Combine(dir, "t.big"), rebuilt).Code, "same contents");
        }

        public static void TestVerifyReportsDifference()
        {
            string dir = TestData.TempDir("cmd-diff");
            string arc = MakeArchive(dir);
            string outDir = Path.Combine(dir, "out");
            Run(dir, "extract", arc, outDir);
            File.WriteAllText(Path.Combine(outDir, "a.txt"), "changed");
            string rebuilt = Path.Combine(dir, "r.big");
            Run(dir, "pack", outDir, rebuilt);
            var v = Run(dir, "verify", arc, rebuilt);
            Assert.Equal(1, v.Code, "exit");
            Assert.Contains("DIFFERENT a.txt", v.Out, "different line");
            Assert.Contains("RESULT: 1 differences", v.Out, "result");
        }

        public static void TestUnknownOption()
        {
            string dir = TestData.TempDir("cmd-unknown");
            var r = Run(dir, "list", MakeArchive(dir), "--bogus");
            Assert.Equal(1, r.Code, "exit");
            Assert.Contains("ERROR: unknown option --bogus", r.Err, "message");
            Assert.Equal(1, Run(dir, "frobnicate").Code, "unknown command");
        }

        public static void TestHelp()
        {
            var r = Run(TestData.TempDir("cmd-help"), "help");
            Assert.Equal(0, r.Code, "exit");
            Assert.Contains("extract <archive> <outdir>", r.Out, "usage");
        }
    }
}
