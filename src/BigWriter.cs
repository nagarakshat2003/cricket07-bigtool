using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BigTool
{
    /// <summary>Writes a BIGF archive from a layout. Unchanged content reproduces the original bytes exactly.</summary>
    public static class BigWriter
    {
        public static long Write(string outPath, PackLayout layout, Func<string, byte[]> contentOf)
        {
            var contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in layout.TableOrder) contents[n] = contentOf(n);

            long tableEnd = 16;
            foreach (var n in layout.TableOrder) tableEnd += 8 + Encoding.ASCII.GetByteCount(n) + 1;

            int align = Math.Max(1, layout.Alignment);
            var offsets = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            long pos = tableEnd + layout.PreData.Length;
            bool first = true;
            foreach (var n in layout.DataOrder)
            {
                long gap = 0;
                if (!first) layout.GapBefore.TryGetValue(n, out gap);
                pos = Align(pos + gap, align);
                offsets[n] = pos;
                pos += contents[n].Length;
                first = false;
            }
            long dataEnd = pos;
            byte[] trailer = layout.Trailer ?? new byte[0];
            long total = dataEnd + trailer.Length;
            if (total > uint.MaxValue) throw new InvalidDataException("archive would be larger than 4 GB");
            bool bigEndian = layout.SizeEndian == "be";
            uint sizeValue = (uint)Math.Max(0, total - layout.SizeDelta);

            string tmp = outPath + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                {
                    fs.Write(Encoding.ASCII.GetBytes("BIGF"), 0, 4);
                    if (bigEndian) WriteBE(fs, sizeValue);
                    else fs.Write(BitConverter.GetBytes(sizeValue), 0, 4);
                    WriteBE(fs, (uint)layout.TableOrder.Count);
                    WriteBE(fs, (uint)(tableEnd + layout.HeaderDelta));
                    foreach (var n in layout.TableOrder)
                    {
                        WriteBE(fs, (uint)offsets[n]);
                        WriteBE(fs, (uint)contents[n].Length);
                        var nb = Encoding.ASCII.GetBytes(n);
                        fs.Write(nb, 0, nb.Length);
                        fs.WriteByte(0);
                    }
                    fs.Write(layout.PreData, 0, layout.PreData.Length);
                    foreach (var n in layout.DataOrder)
                    {
                        byte[] fill;
                        if (layout.GapBytes != null && layout.GapBytes.TryGetValue(n, out fill))
                            fs.Write(fill, 0, (int)Math.Min(fill.Length, Math.Max(0, offsets[n] - fs.Position)));
                        Pad(fs, offsets[n]);
                        fs.Write(contents[n], 0, contents[n].Length);
                    }
                    Pad(fs, dataEnd);
                    fs.Write(trailer, 0, trailer.Length);
                }
                if (File.Exists(outPath)) File.Delete(outPath);
                File.Move(tmp, outPath);
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
            return total;
        }

        static long Align(long v, int a)
        {
            return a <= 1 ? v : (v + a - 1) / a * a;
        }

        static void Pad(Stream s, long to)
        {
            if (s.Position > to) throw new InvalidOperationException("layout error: entries overlap");
            var zeros = new byte[4096];
            while (s.Position < to)
            {
                int n = (int)Math.Min(zeros.Length, to - s.Position);
                s.Write(zeros, 0, n);
            }
        }

        static void WriteBE(Stream s, uint v)
        {
            s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
        }
    }
}
