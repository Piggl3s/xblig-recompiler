// Reader for Xbox 360 STFS packages (CON / LIVE / PIRS) as used by Xbox Live Indie Games.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace XbligPort
{
    public static class Stfs
    {
        public static bool IsPackage(string path)
        {
            try
            {
                using var f = File.OpenRead(path);
                if (f.Length < 0xA000) return false;
                var m = new byte[4]; f.Read(m, 0, 4);
                string s = Encoding.ASCII.GetString(m);
                return s == "LIVE" || s == "PIRS" || s == "CON ";
            }
            catch { return false; }
        }

        public static string DisplayName(byte[] d)
        {
            return Encoding.BigEndianUnicode.GetString(d, 0x411, 0x80).TrimEnd('\0', ' ');
        }

        class Entry { public string Name; public bool Dir, Consecutive; public int Blocks, Start, Parent, Size; }

        /// <summary>Extracts every file in the package into outDir. Returns the package display name.</summary>
        public static string Extract(string packagePath, string outDir, Action<string> log)
        {
            byte[] d = File.ReadAllBytes(packagePath);
            uint headerSize = BE32(d, 0x340);
            byte sep = d[0x37B];
            int ftCount = d[0x37C] | (d[0x37D] << 8);
            int ftBlock = d[0x37E] | (d[0x37F] << 8) | (d[0x380] << 16);
            long baseAddr = (headerSize + 0xFFF) & 0xFFFFF000;
            int shift = (((headerSize + 0xFFF) & 0xF000) == 0xB000 || (sep & 1) == 1) ? 0 : 1;

            long Backing(int b)
            {
                long r = (((long)(b + 0xAA) / 0xAA) << shift) + b;
                if (b < 0xAA) return r;
                if (b < 0x70E4) return r + (((long)(b + 0x70E4) / 0x70E4) << shift);
                return (1L << shift) + r + (((long)(b + 0x70E4) / 0x70E4) << shift);
            }
            long BlockOffset(int b) => baseAddr + Backing(b) * 0x1000;
            long L0Hash(int b)
            {
                long step = shift == 0 ? 0xAB : 0xAC;
                long r = (b / 0xAA) * step;
                if (b < 0xAA) return 0;
                r += ((b / 0x70E4) + 1) << shift;
                if (b / 0x70E4 == 0) return r;
                return r + (1 << shift);
            }
            int NextBlock(int b)
            {
                long h = baseAddr + L0Hash(b) * 0x1000 + (b % 0xAA) * 0x18;
                return (d[h + 0x15] << 16) | (d[h + 0x16] << 8) | d[h + 0x17];
            }

            // file table (stored in consecutive blocks for read-only LIVE/PIRS packages; follow hash chain otherwise)
            var ft = new MemoryStream();
            int blk = ftBlock;
            for (int i = 0; i < ftCount; i++)
            {
                ft.Write(d, (int)BlockOffset(blk), 0x1000);
                blk++;
                if (i + 1 < ftCount && !LooksLikeFileTable(d, BlockOffset(blk)))
                {
                    int nb = NextBlock(blk - 1);
                    if (nb != 0xFFFFFF && LooksLikeFileTable(d, BlockOffset(nb))) blk = nb;
                }
            }
            byte[] ftb = ft.ToArray();
            var entries = new List<Entry>();
            for (int i = 0; i + 0x40 <= ftb.Length; i += 0x40)
            {
                if (ftb[i] == 0) { entries.Add(null); continue; }
                byte fl = ftb[i + 0x28];
                entries.Add(new Entry
                {
                    Name = Encoding.ASCII.GetString(ftb, i, fl & 0x3F),
                    Dir = (fl & 0x80) != 0,
                    Consecutive = (fl & 0x40) != 0,
                    Blocks = ftb[i + 0x29] | (ftb[i + 0x2A] << 8) | (ftb[i + 0x2B] << 16),
                    Start = ftb[i + 0x2F] | (ftb[i + 0x30] << 8) | (ftb[i + 0x31] << 16),
                    Parent = (short)((ftb[i + 0x32] << 8) | ftb[i + 0x33]),
                    Size = (int)BE32(ftb, i + 0x34),
                });
            }
            string PathOf(Entry e)
            {
                var parts = new List<string> { e.Name };
                int guard = 0;
                while (e.Parent != -1 && guard++ < 64)
                {
                    if (e.Parent < 0 || e.Parent >= entries.Count || entries[e.Parent] == null) break;
                    e = entries[e.Parent]; parts.Insert(0, e.Name);
                }
                return Path.Combine(parts.ToArray());
            }
            foreach (var e in entries)
            {
                if (e == null) continue;
                string fp = Path.Combine(outDir, PathOf(e));
                if (e.Dir) { Directory.CreateDirectory(fp); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(fp));
                using var o = File.Create(fp);
                int b = e.Start, remaining = e.Size;
                for (int i = 0; i < e.Blocks && remaining > 0; i++)
                {
                    int n = Math.Min(0x1000, remaining);
                    o.Write(d, (int)BlockOffset(b), n);
                    remaining -= n;
                    b = e.Consecutive ? b + 1 : NextBlock(b);
                }
            }
            return DisplayName(d);
        }

        static bool LooksLikeFileTable(byte[] d, long off)
        {
            if (off + 0x40 > d.Length) return false;
            int len = d[off + 0x28] & 0x3F;
            if (d[off] == 0) return true; // empty slot block
            if (len == 0 || len > 0x28) return false;
            for (int k = 0; k < len; k++) if (d[off + k] < 0x20 || d[off + k] > 0x7E) return false;
            return true;
        }

        static uint BE32(byte[] d, long o) => (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);
    }
}
