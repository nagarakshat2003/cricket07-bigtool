using System.IO;

namespace BigTool
{
    /// <summary>EA RefPack (0x10FB) decompression.</summary>
    public static class RefPack
    {
        public static bool LooksCompressed(byte[] head)
        {
            return head != null && head.Length >= 5 && head[1] == 0xFB && (head[0] & 0x3E) == 0x10;
        }

        /// <summary>Uncompressed size stated in the header. Needs at least the header bytes.</summary>
        public static long UnpackedSize(byte[] data)
        {
            int pos;
            return ReadHeader(data, out pos);
        }

        static long ReadHeader(byte[] data, out int pos)
        {
            if (!LooksCompressed(data)) throw new InvalidDataException("not RefPack data");
            int flags = data[0];
            int sizeBytes = (flags & 0x80) != 0 ? 4 : 3;
            pos = 2;
            if ((flags & 0x01) != 0) pos += sizeBytes;
            if (data.Length < pos + sizeBytes) throw new InvalidDataException("RefPack header truncated");
            long size = 0;
            for (int i = 0; i < sizeBytes; i++) size = (size << 8) | data[pos + i];
            pos += sizeBytes;
            return size;
        }

        public static byte[] Decode(byte[] data)
        {
            int p;
            long size = ReadHeader(data, out p);
            if (size > int.MaxValue) throw new InvalidDataException("RefPack size too large");
            var o = new byte[size];
            int q = 0;
            while (true)
            {
                if (p >= data.Length) throw new InvalidDataException("RefPack stream truncated");
                int b0 = data[p++];
                int plain, len = 0, dist = 0;
                bool stop = false;
                if (b0 < 0x80)
                {
                    int b1 = Next(data, ref p);
                    plain = b0 & 3; len = ((b0 >> 2) & 7) + 3; dist = ((b0 & 0x60) << 3) + b1 + 1;
                }
                else if (b0 < 0xC0)
                {
                    int b1 = Next(data, ref p), b2 = Next(data, ref p);
                    plain = b1 >> 6; len = (b0 & 0x3F) + 4; dist = ((b1 & 0x3F) << 8) + b2 + 1;
                }
                else if (b0 < 0xE0)
                {
                    int b1 = Next(data, ref p), b2 = Next(data, ref p), b3 = Next(data, ref p);
                    plain = b0 & 3; len = ((b0 & 0x0C) << 6) + b3 + 5; dist = ((b0 & 0x10) << 12) + (b1 << 8) + b2 + 1;
                }
                else if (b0 < 0xFC)
                {
                    plain = ((b0 & 0x1F) << 2) + 4;
                }
                else
                {
                    plain = b0 & 3; stop = true;
                }

                if (p + plain > data.Length) throw new InvalidDataException("RefPack stream truncated");
                if (q + plain + len > o.Length) throw new InvalidDataException("RefPack output longer than stated size");
                for (int i = 0; i < plain; i++) o[q++] = data[p++];
                if (len > 0)
                {
                    if (dist > q) throw new InvalidDataException("RefPack back-reference before start of output");
                    for (int i = 0; i < len; i++) { o[q] = o[q - dist]; q++; }
                }
                if (stop) break;
            }
            if (q != o.Length) throw new InvalidDataException("RefPack output shorter than stated size");
            return o;
        }

        static int Next(byte[] data, ref int p)
        {
            if (p >= data.Length) throw new InvalidDataException("RefPack stream truncated");
            return data[p++];
        }
    }
}
