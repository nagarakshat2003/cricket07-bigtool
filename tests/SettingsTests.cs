using System.IO;

namespace BigTool.Tests
{
    public static class SettingsTests
    {
        public static void TestLoadMissingFileIsEmpty()
        {
            string home = TestData.TempDir("set-missing");
            var s = Settings.Load(home);
            Assert.True(s.Game == null, "no game");
            Assert.Equal(0, s.Protect.Count, "no protect");
            Assert.Equal(Path.Combine(home, Settings.FileName), s.FilePath, "file path");
        }

        public static void TestSaveLoadRoundTrip()
        {
            string home = TestData.TempDir("set-roundtrip");
            var s = Settings.Load(home);
            s.Game = @"C:\Games\EA SPORTS(TM) Cricket 07";
            s.Protect.Add(@"D:\Backups");
            s.Protect.Add(@"D:\Mods (old)");
            s.Save();
            var l = Settings.Load(home);
            Assert.Equal(@"C:\Games\EA SPORTS(TM) Cricket 07", l.Game, "game");
            Assert.Equal(2, l.Protect.Count, "protect count");
            Assert.Equal(@"D:\Mods (old)", l.Protect[1], "protect 2");
            Assert.True(File.ReadAllLines(s.FilePath)[0].StartsWith("# BigTool settings"), "header");
        }

        public static void TestCleanNormalizes()
        {
            Assert.Equal(@"C:\Games\X", Settings.Clean("  \"C:\\Games\\X\\\"  "), "quotes, spaces, trailing slash");
            Assert.Equal(@"C:\", Settings.Clean(@"C:\"), "drive root kept");
        }

        public static void TestUnknownKeyThrows()
        {
            string home = TestData.TempDir("set-unknown");
            File.WriteAllText(Path.Combine(home, Settings.FileName), "gmae=C:\\x\n");
            var e = Assert.Throws<InvalidDataException>(() => Settings.Load(home), "unknown key");
            Assert.Contains("unknown setting 'gmae'", e.Message, "message");
        }

        static string GameFolder(string name, bool withGob)
        {
            string dir = TestData.TempDir(name);
            if (withGob)
            {
                Directory.CreateDirectory(Path.Combine(dir, "Data"));
                File.WriteAllText(Path.Combine(dir, "Data", "data.gob"), "x");
            }
            return dir;
        }

        public static void TestFindPrefersSettings()
        {
            var s = Settings.Load(TestData.TempDir("set-prefers"));
            s.Game = GameFolder("set-prefers-game", false);
            string source;
            Assert.Equal(s.Game, GameLocator.Find(s, out source), "path");
            Assert.Equal("settings", source, "source");
        }

        public static void TestFindUsesRegistryOnlyWithDataGob()
        {
            string without = GameFolder("set-reg-without", false);
            string with = GameFolder("set-reg-with", true);
            var saved = GameLocator.RegistryInstallDirs;
            try
            {
                var s = Settings.Load(TestData.TempDir("set-reg-home"));
                string source;
                GameLocator.RegistryInstallDirs = () => new[] { without + "\\", with + "\\" };
                Assert.Equal(with, GameLocator.Find(s, out source), "skips folder without data.gob");
                Assert.Equal("registry", source, "source");
                GameLocator.RegistryInstallDirs = () => new[] { without };
                Assert.True(GameLocator.Find(s, out source) == null, "stale registry not used");
                Assert.Equal("not set", source, "not set");
            }
            finally
            {
                GameLocator.RegistryInstallDirs = saved;
            }
        }

        public static void TestFindNothing()
        {
            var saved = GameLocator.RegistryInstallDirs;
            try
            {
                GameLocator.RegistryInstallDirs = () => new string[0];
                string source;
                Assert.True(GameLocator.Find(Settings.Load(TestData.TempDir("set-nothing")), out source) == null, "null");
                Assert.Equal("not set", source, "source");
            }
            finally
            {
                GameLocator.RegistryInstallDirs = saved;
            }
        }
    }
}
