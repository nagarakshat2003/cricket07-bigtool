using System;
using System.IO;
using System.Linq;

namespace BigTool.Tests
{
    public static class InstallTests
    {
        class Env
        {
            public string Root, Game, Home, Src;
        }

        static Env Setup(string name)
        {
            var e = new Env();
            e.Root = TestData.TempDir(name);
            e.Game = Path.Combine(e.Root, "game (TM)");
            e.Home = Path.Combine(e.Root, "home");
            e.Src = Path.Combine(e.Root, "src");
            Directory.CreateDirectory(Path.Combine(e.Game, "Data"));
            Directory.CreateDirectory(e.Home);
            Directory.CreateDirectory(e.Src);
            TestData.WriteBig(Path.Combine(e.Game, "Data", "data.gob"), TestData.Entries("a.xml", "orig", "b.xml", "orig"), null, null, 0, null);
            return e;
        }

        static string Src(Env e, string name, string text)
        {
            string p = Path.Combine(e.Src, name);
            File.WriteAllText(p, text);
            return p;
        }

        static string LogText(Env e)
        {
            string p = Path.Combine(e.Home, "install-log.txt");
            return File.Exists(p) ? File.ReadAllText(p) : "";
        }

        public static void TestInstallNewThenUninstall()
        {
            var e = Setup("inst-new");
            var o = new StringWriter();
            InstallLog.Install(new[] { Src(e, "a.xml", "new") }, e.Game, e.Home, o);
            Assert.Equal("new", File.ReadAllText(Path.Combine(e.Game, "a.xml")), "installed");
            Assert.Contains("installed a.xml (new)", o.ToString(), "output");
            Assert.Contains("1 files installed (install ", o.ToString(), "summary");
            Assert.Equal(1, LogText(e).Split('\n').Count(l => l.Contains("\tnew\ta.xml\t")), "log line");
            var u = new StringWriter();
            InstallLog.Uninstall(false, e.Game, e.Home, u);
            Assert.True(!File.Exists(Path.Combine(e.Game, "a.xml")), "removed");
            Assert.Contains("removed a.xml", u.ToString(), "uninstall output");
            Assert.Equal("", LogText(e).Trim(), "log emptied");
        }

        public static void TestInstallReplaceBacksUp()
        {
            var e = Setup("inst-replace");
            File.WriteAllText(Path.Combine(e.Game, "a.xml"), "old");
            var o = new StringWriter();
            InstallLog.Install(new[] { Src(e, "a.xml", "new") }, e.Game, e.Home, o);
            Assert.Contains("installed a.xml (replaced, backup ", o.ToString(), "output");
            var backups = Directory.GetFiles(Path.Combine(e.Home, "backups"), "a.xml", SearchOption.AllDirectories);
            Assert.Equal(1, backups.Length, "one backup");
            Assert.Equal("old", File.ReadAllText(backups[0]), "backup content");
            var u = new StringWriter();
            InstallLog.Uninstall(false, e.Game, e.Home, u);
            Assert.Equal("old", File.ReadAllText(Path.Combine(e.Game, "a.xml")), "restored");
            Assert.Contains("restored a.xml", u.ToString(), "output");
        }

        public static void TestUninstallAllOrder()
        {
            var e = Setup("inst-all");
            InstallLog.Install(new[] { Src(e, "a.xml", "v1") }, e.Game, e.Home, new StringWriter());
            System.Threading.Thread.Sleep(5);
            InstallLog.Install(new[] { Src(e, "a.xml", "v2") }, e.Game, e.Home, new StringWriter());
            Assert.Equal("v2", File.ReadAllText(Path.Combine(e.Game, "a.xml")), "v2 installed");
            InstallLog.Uninstall(true, e.Game, e.Home, new StringWriter());
            Assert.True(!File.Exists(Path.Combine(e.Game, "a.xml")), "back to no a.xml");
            Assert.Equal("", LogText(e).Trim(), "log emptied");
        }

        public static void TestUnknownNameWarns()
        {
            var e = Setup("inst-unknown");
            var o = new StringWriter();
            InstallLog.Install(new[] { Src(e, "zzz.xml", "z") }, e.Game, e.Home, o);
            Assert.Contains("WARNING: zzz.xml is not an entry in data.gob; the game will probably ignore it", o.ToString(), "warning");
            Assert.True(File.Exists(Path.Combine(e.Game, "zzz.xml")), "still installed");
        }

        public static void TestNoDataGobWarns()
        {
            var e = Setup("inst-nogob");
            File.Delete(Path.Combine(e.Game, "Data", "data.gob"));
            var o = new StringWriter();
            InstallLog.Install(new[] { Src(e, "a.xml", "a") }, e.Game, e.Home, o);
            Assert.Contains("WARNING: data.gob not found; names not checked", o.ToString(), "warning");
        }

        public static void TestMissingSourceFails()
        {
            var e = Setup("inst-missing");
            string good = Src(e, "a.xml", "a");
            Assert.Throws<FileNotFoundException>(() =>
                InstallLog.Install(new[] { good, Path.Combine(e.Src, "nope.xml") }, e.Game, e.Home, new StringWriter()), "missing source");
            Assert.True(!File.Exists(Path.Combine(e.Game, "a.xml")), "nothing copied");
            Assert.Equal("", LogText(e), "nothing logged");
        }

        public static void TestLockedTargetRollsBack()
        {
            var e = Setup("inst-locked");
            File.WriteAllText(Path.Combine(e.Game, "a.xml"), "old a");
            File.WriteAllText(Path.Combine(e.Game, "b.xml"), "old b");
            string a = Src(e, "a.xml", "new a");
            string b = Src(e, "b.xml", "new b");
            using (new FileStream(Path.Combine(e.Game, "b.xml"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var ex = Assert.Throws<IOException>(() => InstallLog.Install(new[] { a, b }, e.Game, e.Home, new StringWriter()), "locked");
                Assert.Contains("b.xml", ex.Message, "names file");
            }
            Assert.Equal("old a", File.ReadAllText(Path.Combine(e.Game, "a.xml")), "a rolled back");
            Assert.Equal("old b", File.ReadAllText(Path.Combine(e.Game, "b.xml")), "b untouched");
            Assert.Equal("", LogText(e), "nothing logged");
        }

        public static void TestLogWriteFailureRollsBack()
        {
            var e = Setup("inst-logfail");
            File.WriteAllText(Path.Combine(e.Game, "a.xml"), "old a");
            string log = Path.Combine(e.Home, "install-log.txt");
            File.WriteAllText(log, "");
            File.SetAttributes(log, FileAttributes.ReadOnly);
            try
            {
                Assert.Throws<IOException>(() => InstallLog.Install(new[] { Src(e, "a.xml", "new a") }, e.Game, e.Home, new StringWriter()), "log unwritable");
            }
            catch (AssertException)
            {
                File.SetAttributes(log, FileAttributes.Normal);
                throw;
            }
            File.SetAttributes(log, FileAttributes.Normal);
            Assert.Equal("old a", File.ReadAllText(Path.Combine(e.Game, "a.xml")), "game file restored");
            Assert.Equal("", File.ReadAllText(log), "log unchanged");
        }

        public static void TestReadOnlyTargetFailsCleanly()
        {
            var e = Setup("inst-readonly");
            File.WriteAllText(Path.Combine(e.Game, "a.xml"), "old a");
            string ro = Path.Combine(e.Game, "ro.xml");
            File.WriteAllText(ro, "old ro");
            File.SetAttributes(ro, FileAttributes.ReadOnly);
            var ex = Assert.Throws<IOException>(() =>
                InstallLog.Install(new[] { Src(e, "a.xml", "new a"), Src(e, "ro.xml", "new ro") }, e.Game, e.Home, new StringWriter()), "read-only target");
            File.SetAttributes(ro, FileAttributes.Normal);
            Assert.Contains("could not install ro.xml", ex.Message, "names the file");
            Assert.Contains("nothing was changed", ex.Message, "honest summary");
            Assert.Equal("old a", File.ReadAllText(Path.Combine(e.Game, "a.xml")), "a rolled back");
            Assert.Equal("old ro", File.ReadAllText(ro), "ro untouched");
            string backups = Path.Combine(e.Home, "backups");
            Assert.True(!Directory.Exists(backups) || Directory.GetFiles(backups, "*", SearchOption.AllDirectories).Length == 0, "no stale backups");
            Assert.Equal("", LogText(e), "nothing logged");
        }

        public static void TestFailedRestoreKeepsBackups()
        {
            var e = Setup("inst-restorefail");
            string target = Path.Combine(e.Game, "a.xml");
            File.WriteAllText(target, "new a");
            string backupDir = Path.Combine(e.Home, "backups", "test-id");
            Directory.CreateDirectory(backupDir);
            string backup = Path.Combine(backupDir, "a.xml");
            File.WriteAllText(backup, "old a");
            string report;
            using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
                report = InstallLog.UndoPartial(new[] { new InstallLog.Change("a.xml", backup, e.Game) }, backupDir);
            Assert.Contains("ROLLBACK INCOMPLETE", report, "reports failure");
            Assert.Contains("a.xml", report, "names file");
            Assert.Contains(backup, report, "says where the backup is");
            Assert.True(File.Exists(backup), "backup kept");
        }

        public static void TestRefusesExeAndEmptyFiles()
        {
            var e = Setup("inst-exe");
            string exe = Src(e, "cricket07.exe", "MZ");
            string empty = Src(e, "e.xml", "");
            var ex1 = Assert.Throws<InvalidOperationException>(() => InstallLog.Install(new[] { exe }, e.Game, e.Home, new StringWriter()), "exe");
            Assert.Contains("refusing to install cricket07.exe", ex1.Message, "exe message");
            var ex2 = Assert.Throws<InvalidOperationException>(() => InstallLog.Install(new[] { empty }, e.Game, e.Home, new StringWriter()), "empty");
            Assert.Contains("refusing to install e.xml: the file is empty", ex2.Message, "empty message");
            Assert.True(!File.Exists(Path.Combine(e.Game, "cricket07.exe")), "exe not copied");
            Assert.Equal(0, InstallLog.Install(new[] { exe }, e.Game, e.Home, new StringWriter(), true), "allowed with force");
        }

        public static void TestNothingToUninstall()
        {
            var e = Setup("inst-nothing");
            var o = new StringWriter();
            Assert.Equal(0, InstallLog.Uninstall(false, e.Game, e.Home, o), "exit");
            Assert.Contains("nothing to uninstall", o.ToString(), "message");
        }

        public static void TestInstallCommandWired()
        {
            var e = Setup("inst-cmd");
            var r = CommandTests.Run(e.Home, "install", Src(e, "a.xml", "x"), "--game", e.Game);
            Assert.Equal(0, r.Code, "install exit: " + r.Err);
            var u = CommandTests.Run(e.Home, "uninstall", "--last", "--game", e.Game);
            Assert.Equal(0, u.Code, "uninstall exit: " + u.Err);
            Assert.True(!File.Exists(Path.Combine(e.Game, "a.xml")), "removed");
            Assert.Equal(1, CommandTests.Run(e.Home, "uninstall", "--game", e.Game).Code, "needs --last or --all");
        }
    }
}
