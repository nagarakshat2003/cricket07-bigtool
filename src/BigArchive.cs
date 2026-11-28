using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BigTool
{
    public class BigEntry
    {
        public int Index;
        public string Name;
        public uint Offset;
        public uint Size;
        public long End { get { return (long)Offset + Size; } }
    }

    /// <summary>Reads an EA BIGF archive. Only the header is read up front; entry data is read on demand.</summary>
    public class BigArchive : IDisposable
    {
        public string Path;
        public List<BigEntry> Entries = new List<BigEntry>();
        public uint TotalSizeField;
        public uint HeaderSizeField;
        public long TableEnd;
        public byte[] PreData;
        public long FileLength;
        FileStream stream;

        public static BigArchive Open(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("file not found: " + path);
            var a = new BigArchive();
            a.Path = System.IO.Path.GetFullPath(path);
            a.stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                a.ReadHeader();
            }
            catch
            {
                a.Dispose();
                throw;
            }
            return a;
        }

        void ReadHeader()
        {
            FileLength = stream.Length;
            var head = ReadAt(0, 16, false);
            if (head.Length < 16 || Encoding.ASCII.GetString(head, 0, 4) != "BIGF")
                throw new InvalidDataException("not a BIGF archive: " + Path);
            TotalSizeField = BitConverter.ToUInt32(head, 4);
            uint count = BE(head, 8);
            HeaderSizeField = BE(head, 12);
            if (count > 1000000) throw new InvalidDataException("not a BIGF archive (entry count " + count + "): " + Path);

            var br = new BinaryReader(new BufferedStream(stream, 1 << 16));
            stream.Position = 16;
            long pos = 16;
            for (int i = 0; i < count; i++)
            {
                var e = new BigEntry();
                e.Index = i;
                var b = br.ReadBytes(8);
                if (b.Length < 8) throw new InvalidDataException("entry table truncated: " + Path);
                e.Offset = BE(b, 0);
                e.Size = BE(b, 4);
                pos += 8;
                var name = new List<byte>();
                while (true)
                {
                    int c = br.BaseStream.ReadByte();
                    if (c < 0) throw new InvalidDataException("entry table truncated: " + Path);
                    pos++;
                    if (c == 0) break;
                    name.Add((byte)c);
                }
                e.Name = Encoding.ASCII.GetString(name.ToArray());
                if (e.End > FileLength) throw new InvalidDataException("entry " + e.Name + " runs past end of file");
                Entries.Add(e);
            }
            TableEnd = pos;
            long first = Entries.Count == 0 ? FileLength : Entries.Min(x => (long)x.Offset);
            if (first < TableEnd) throw new InvalidDataException("entry data overlaps the entry table: " + Path);
            PreData = ReadAt(TableEnd, (int)(first - TableEnd), true);

            DataEnd = Entries.Count == 0 ? first : Entries.Max(x => x.End);
            Trailer = ReadAt(DataEnd, (int)Math.Min(1 << 20, FileLength - DataEnd), true);
            // Use whichever byte order lands closer to the file length, and remember the difference.
            uint be = BE(head, 4);
            long dle = FileLength - TotalSizeField, dbe = FileLength - be;
            if (Math.Abs(dbe) < Math.Abs(dle)) { SizeEndian = "be"; SizeDelta = dbe; }
            else { SizeEndian = "le"; SizeDelta = dle; }
        }

        /// <summary>End of the last entry's data.</summary>
        public long DataEnd;
        /// <summary>Bytes after the last entry (usually none).</summary>
        public byte[] Trailer;
        /// <summary>Byte order of the size field ("le" or "be") and file length minus its value; see PackLayout.</summary>
        public string SizeEndian;
        public long SizeDelta;

        static uint BE(byte[] b, int i)
        {
            return ((uint)b[i] << 24) | ((uint)b[i + 1] << 16) | ((uint)b[i + 2] << 8) | b[i + 3];
        }

        byte[] ReadAt(long offset, int count, bool exact)
        {
            var buf = new byte[count];
            stream.Position = offset;
            int got = 0;
            while (got < count)
            {
                int n = stream.Read(buf, got, count - got);
                if (n <= 0) break;
                got += n;
            }
            if (got < count)
            {
                if (exact) throw new InvalidDataException("unexpected end of file: " + Path);
                Array.Resize(ref buf, got);
            }
            return buf;
        }

        public List<BigEntry> DataOrder()
        {
            return Entries.OrderBy(e => e.Offset).ThenBy(e => e.Index).ToList();
        }

        public int Alignment()
        {
            for (int a = 4096; a > 1; a /= 2)
                if (Entries.All(e => e.Offset % a == 0)) return a;
            return 1;
        }

        public long GapBefore(BigEntry e)
        {
            var order = DataOrder();
            int i = order.FindIndex(x => x.Index == e.Index);
            if (i <= 0) return 0;
            return Math.Max(0, (long)e.Offset - order[i - 1].End);
        }

        /// <summary>Gap before every entry, by name, computed in one pass.</summary>
        public Dictionary<string, long> AllGaps()
        {
            var gaps = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var order = DataOrder();
            for (int i = 0; i < order.Count; i++)
                gaps[order[i].Name] = i == 0 ? 0 : Math.Max(0, (long)order[i].Offset - order[i - 1].End);
            return gaps;
        }

        /// <summary>Gap contents by entry name, only for gaps that hold non-zero bytes.</summary>
        public Dictionary<string, byte[]> NonZeroGaps()
        {
            var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var order = DataOrder();
            for (int i = 1; i < order.Count; i++)
            {
                long start = order[i - 1].End, len = (long)order[i].Offset - start;
                if (len <= 0 || len > 65536) continue;
                var b = ReadAt(start, (int)len, true);
                if (b.Any(x => x != 0)) result[order[i].Name] = b;
            }
            return result;
        }

        public byte[] ReadEntry(BigEntry e)
        {
            return ReadAt(e.Offset, (int)e.Size, true);
        }

        public byte[] ReadHead(BigEntry e, int count)
        {
            return ReadAt(e.Offset, (int)Math.Min(count, e.Size), true);
        }

        public bool IsCompressed(BigEntry e)
        {
            return RefPack.LooksCompressed(ReadHead(e, 8));
        }

        public BigEntry Find(string name)
        {
            return Entries.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public void Dispose()
        {
            if (stream != null) { stream.Dispose(); stream = null; }
        }
    }
}
