using System.IO;

namespace BigTool.Tests
{
    public static class RefPackTests
    {
        static byte[] Ascii(string s) { return TestData.Ascii(s); }

        public static void TestLiteralBlock() { Assert.Bytes(Ascii("ABCD"), RefPack.Decode(TestData.Hex("10FB000004 E041424344 FC")), "literal"); }
        public static void TestShortCopy() { Assert.Bytes(Ascii("ABCABCABC"), RefPack.Decode(TestData.Hex("10FB000009 0F02414243 FC")), "short"); }
        public static void TestMediumCopy() { Assert.Bytes(Ascii("ABCDABCDABCD"), RefPack.Decode(TestData.Hex("10FB00000C E041424344 840003 FC")), "medium"); }
        public static void TestLongCopy() { Assert.Bytes(Ascii("ABCDABCDABCDAB"), RefPack.Decode(TestData.Hex("10FB00000E E041424344 C0000305 FC")), "long"); }
        public static void TestEndWithLiterals() { Assert.Bytes(Ascii("AB"), RefPack.Decode(TestData.Hex("10FB000002 FE4142")), "end"); }
        public static void TestCompressedSizeFlag() { Assert.Bytes(Ascii("ABCD"), RefPack.Decode(TestData.Hex("11FB 00000B 000004 E041424344 FC")), "0x01 flag"); }
        public static void TestFourByteSizes() { Assert.Bytes(Ascii("ABCD"), RefPack.Decode(TestData.Hex("90FB 00000004 E041424344 FC")), "0x80 flag"); }
        public static void TestUnpackedSize() { Assert.Equal(12L, RefPack.UnpackedSize(TestData.Hex("10FB00000C")), "size"); }

        public static void TestLooksCompressed()
        {
            Assert.True(RefPack.LooksCompressed(TestData.Hex("10FB000004")), "10FB");
            Assert.True(!RefPack.LooksCompressed(Ascii("<Shot")), "xml");
            Assert.True(!RefPack.LooksCompressed(new byte[1]), "short input");
        }

        public static void TestTruncatedThrows() { Assert.Throws<InvalidDataException>(() => RefPack.Decode(TestData.Hex("10FB000009 0F0241")), "truncated"); }
        public static void TestBadBackRefThrows() { Assert.Throws<InvalidDataException>(() => RefPack.Decode(TestData.Hex("10FB000006 0C05 FC")), "backref before start"); }
        public static void TestFakeHeaderThrows() { Assert.Throws<InvalidDataException>(() => RefPack.Decode(TestData.Hex("10FB0000FF 41")), "plain data that looks compressed"); }
    }
}
