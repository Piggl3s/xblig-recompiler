// Converts Xbox 360 XACT wave banks (.xwb: big-endian, XMA / xWMA) into PC wave banks (little-endian PCM).
// The sound bank (.xsb) and global settings (.xgs) are left as-is: FNA's FAudio reads big-endian versions natively.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace XbligPort
{
    public static class Xact
    {
        static readonly int[] WmaAvgBytes = { 12000, 24000, 4000, 6000, 8000, 20000, 2500 };
        static readonly int[] WmaBlockAlign = { 929, 1487, 1280, 2230, 8917, 8192, 4459, 5945, 2304, 1536, 1485, 1008, 2731, 4096, 6827, 5462, 1280 };

        const uint FlagStreaming = 0x1, FlagEntryNames = 0x10000, FlagCompact = 0x20000, FlagSeekTables = 0x80000;

        static uint BE(byte[] d, int o) => (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);

        sealed class Entry
        {
            public uint Flags, Duration, Format, Offset, Length, LoopStart, LoopLength;
            public int Tag => (int)(Format & 3);
            public int Channels => (int)((Format >> 2) & 7);
            public int Rate => (int)((Format >> 5) & 0x3FFFF);
            public int Align => (int)((Format >> 23) & 0xFF);
            public int Bits => (int)((Format >> 31) & 1);
        }

        /// <summary>Returns true if the file was an Xbox wave bank and has been converted.</summary>
        public static bool ConvertWaveBank(string path, Ffmpeg ffmpeg, string tempDir, XnbReport report, Action<string> log)
        {
            byte[] d = File.ReadAllBytes(path);
            if (d.Length < 52) return false;
            if (!(d[0] == 'D' && d[1] == 'N' && d[2] == 'B' && d[3] == 'W')) return false; // big-endian "WBND" only
            uint version = BE(d, 4), headerVersion = BE(d, 8);
            int segBase = version > 3 ? 12 : 8; // dwHeaderVersion present for content version > 2.4
            var segOff = new int[5]; var segLen = new int[5];
            for (int i = 0; i < 5; i++) { segOff[i] = (int)BE(d, segBase + 8 * i); segLen[i] = (int)BE(d, segBase + 8 * i + 4); }

            int bd = segOff[0];
            uint flags = BE(d, bd), count = BE(d, bd + 4);
            byte[] bankName = new byte[64]; Buffer.BlockCopy(d, bd + 8, bankName, 0, 64);
            uint metaSize = BE(d, bd + 72), nameSize = BE(d, bd + 76), alignment = BE(d, bd + 80);
            byte[] buildTime = new byte[8]; Buffer.BlockCopy(d, bd + 88, buildTime, 0, 8); Array.Reverse(buildTime);
            string name = Encoding.ASCII.GetString(bankName).TrimEnd('\0');
            if ((flags & FlagCompact) != 0) { report.Warnings.Add($"{Path.GetFileName(path)}: compact XACT wave bank not supported yet"); return false; }
            if (alignment == 0) alignment = 4;

            var entries = new List<Entry>();
            for (int i = 0; i < count; i++)
            {
                int o = segOff[1] + i * (int)metaSize;
                uint fd = BE(d, o);
                var e = new Entry { Flags = fd & 0xF, Duration = fd >> 4, Format = BE(d, o + 4), Offset = BE(d, o + 8), Length = BE(d, o + 12) };
                if (metaSize >= 24) { e.LoopStart = BE(d, o + 16); e.LoopLength = BE(d, o + 20); }
                else e.Length = (uint)segLen[4];
                entries.Add(e);
            }
            var seeks = new Dictionary<int, uint[]>();
            if ((flags & FlagSeekTables) != 0 && segLen[2] > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int so = (int)BE(d, segOff[2] + 4 * i);
                    if (so == -1) continue;
                    int b = segOff[2] + (int)count * 4 + so;
                    int n = (int)BE(d, b);
                    var t = new uint[n];
                    for (int k = 0; k < n; k++) t[k] = BE(d, b + 4 + 4 * k);
                    seeks[i] = t;
                }
            }

            // decode every wave to 16-bit little-endian PCM
            var pcms = new List<(byte[] pcm, int ch, int rate)>();
            for (int i = 0; i < count; i++)
            {
                var e = entries[i];
                var data = new byte[e.Length];
                Buffer.BlockCopy(d, segOff[4] + (int)e.Offset, data, 0, (int)e.Length);
                seeks.TryGetValue(i, out var seek);
                try { pcms.Add(Decode(e, data, seek, ffmpeg, tempDir)); }
                catch (Exception ex)
                {
                    report.Warnings.Add($"{Path.GetFileName(path)} wave {i}: {ex.Message} (replaced with silence)");
                    int ch = Math.Max(1, e.Channels);
                    pcms.Add((new byte[ch * 2 * 64], ch, e.Rate > 0 ? e.Rate : 44100));
                }
            }

            // write a little-endian PC wave bank
            var o2 = new MemoryStream();
            var w = new BinaryWriter(o2);
            int hdr = 12 + 40;
            int bankDataOff = hdr, metaOff = bankDataOff + 96, namesOff = metaOff + (int)count * 24;
            bool names = (flags & FlagEntryNames) != 0 && segLen[3] > 0;
            int namesLen = names ? segLen[3] : 0;
            int dataOff = (int)Align(namesOff + namesLen, Math.Max(alignment, 2048));
            var offsets = new uint[count]; uint cursor = 0;
            for (int i = 0; i < count; i++) { offsets[i] = cursor; cursor = (uint)Align(cursor + pcms[i].pcm.Length, alignment); }

            w.Write(Encoding.ASCII.GetBytes("WBND")); w.Write(version); w.Write(headerVersion);
            w.Write(bankDataOff); w.Write(96);
            w.Write(metaOff); w.Write((int)count * 24);
            w.Write(0); w.Write(0);                                  // no seek tables needed for PCM
            w.Write(names ? namesOff : 0); w.Write(namesLen);
            w.Write(dataOff); w.Write((int)cursor);
            // bank data
            w.Write(flags & ~(FlagSeekTables | FlagCompact)); w.Write(count); w.Write(bankName);
            w.Write(24); w.Write(nameSize); w.Write(alignment); w.Write(0); w.Write(buildTime);
            // entries
            for (int i = 0; i < count; i++)
            {
                var (pcm, ch, rate) = pcms[i];
                uint frames = (uint)(pcm.Length / (ch * 2));
                uint fmt = 0u | ((uint)ch << 2) | ((uint)rate << 5) | ((uint)(ch * 2) << 23) | (1u << 31);
                var e = entries[i];
                w.Write((frames << 4) | e.Flags); w.Write(fmt); w.Write(offsets[i]); w.Write((uint)pcm.Length);
                uint ls = Math.Min(e.LoopStart, frames), ll = e.LoopLength;
                if (ls + ll > frames) ll = frames - ls;
                w.Write(ls); w.Write(ll);
            }
            if (names) w.Write(d, segOff[3], namesLen);
            while (o2.Position < dataOff) w.Write((byte)0);
            for (int i = 0; i < count; i++)
            {
                while (o2.Position < dataOff + offsets[i]) w.Write((byte)0);
                w.Write(pcms[i].pcm);
            }
            while (o2.Position < dataOff + cursor) w.Write((byte)0);
            w.Flush();
            File.WriteAllBytes(path, o2.ToArray());
            log($"  {Path.GetFileName(path)}: wave bank '{name}' converted ({count} sounds, {o2.Length / (1024 * 1024)} MB)");
            return true;
        }

        static long Align(long v, long a) => (v + a - 1) / a * a;

        static (byte[] pcm, int ch, int rate) Decode(Entry e, byte[] data, uint[] seek, Ffmpeg ffmpeg, string tempDir)
        {
            int ch = e.Channels, rate = e.Rate;
            if (e.Tag == 0)
            {
                var pcm = (byte[])data.Clone();
                if (e.Bits == 1) { for (int i = 0; i + 1 < pcm.Length; i += 2) { byte t = pcm[i]; pcm[i] = pcm[i + 1]; pcm[i + 1] = t; } return (pcm, ch, rate); }
                // 8-bit PCM -> 16-bit
                var p16 = new byte[pcm.Length * 2];
                for (int i = 0; i < pcm.Length; i++) { short s = (short)((pcm[i] - 128) << 8); p16[2 * i] = (byte)s; p16[2 * i + 1] = (byte)(s >> 8); }
                return (p16, ch, rate);
            }
            string inFile, outFile = Path.Combine(tempDir, "xact_out.wav");
            var riff = new MemoryStream(); var rw = new BinaryWriter(riff);
            if (e.Tag == 1) // XMA2
            {
                uint samples = seek != null && seek.Length > 0 ? seek[seek.Length - 1] : e.Duration;
                int blocks = seek != null && seek.Length > 0 ? seek.Length : 1;
                uint bpb = (uint)(Math.Ceiling((double)data.Length / blocks / 2048.0) * 2048);
                rw.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); rw.Write(52);
                rw.Write((ushort)0x166); rw.Write((ushort)ch); rw.Write(rate); rw.Write(rate * ch * 2); rw.Write((ushort)(4 * ch)); rw.Write((ushort)16); rw.Write((ushort)34);
                rw.Write((ushort)((ch + 1) / 2)); rw.Write(ch > 1 ? (0xFFFFFFFFu >> (32 - ch)) : 0u); rw.Write(samples); rw.Write(bpb);
                rw.Write(0u); rw.Write(samples); rw.Write(0u); rw.Write(samples); rw.Write((byte)0); rw.Write((byte)4); rw.Write((ushort)blocks);
                inFile = Path.Combine(tempDir, "xact_in.wav");
            }
            else if (e.Tag == 3) // xWMA
            {
                int avg = WmaAvgBytes[Math.Min(e.Align >> 5, WmaAvgBytes.Length - 1)];
                int ba = WmaBlockAlign[Math.Min(e.Align & 0x1F, WmaBlockAlign.Length - 1)];
                rw.Write(Encoding.ASCII.GetBytes("XWMAfmt ")); rw.Write(18);
                rw.Write((ushort)0x161); rw.Write((ushort)ch); rw.Write(rate); rw.Write(avg); rw.Write((ushort)ba); rw.Write((ushort)16); rw.Write((ushort)0);
                if (seek != null) { rw.Write(Encoding.ASCII.GetBytes("dpds")); rw.Write(seek.Length * 4); foreach (var s in seek) rw.Write(s); }
                inFile = Path.Combine(tempDir, "xact_in.xwma");
            }
            else if (e.Tag == 2) // ADPCM (already PC-friendly, but decode for uniformity)
            {
                int blockAlign = (e.Align + 22) * ch;
                rw.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); rw.Write(50);
                rw.Write((ushort)2); rw.Write((ushort)ch); rw.Write(rate); rw.Write(rate * blockAlign / Math.Max(1, ((blockAlign / ch) - 6) * 2)); rw.Write((ushort)blockAlign); rw.Write((ushort)4); rw.Write((ushort)32);
                rw.Write((ushort)(((blockAlign / ch) - 6) * 2)); rw.Write((ushort)7);
                short[] coef = { 256, 0, 512, -256, 0, 0, 192, 64, 240, 0, 460, -208, 392, -232 };
                foreach (var c in coef) rw.Write(c);
                inFile = Path.Combine(tempDir, "xact_in.wav");
            }
            else throw new InvalidDataException("unknown wave format " + e.Tag);
            rw.Write(Encoding.ASCII.GetBytes("data")); rw.Write(data.Length); rw.Write(data); rw.Flush();
            using (var f = File.Create(inFile))
            {
                var bw = new BinaryWriter(f);
                bw.Write(Encoding.ASCII.GetBytes("RIFF")); bw.Write((int)riff.Length); bw.Write(riff.ToArray());
            }
            ffmpeg.Run($"-i \"{inFile}\" -c:a pcm_s16le \"{outFile}\"");
            var (pcmOut, och, orate) = ReadWav(outFile);
            // trim decoder padding to the length XACT recorded
            if (e.Duration > 0)
            {
                long want = (long)e.Duration * och * 2;
                if (want < pcmOut.Length) Array.Resize(ref pcmOut, (int)want);
            }
            return (pcmOut, och, orate);
        }

        static (byte[] pcm, int ch, int rate) ReadWav(string path)
        {
            var b = File.ReadAllBytes(path);
            int p = 12, ch = 2, rate = 44100; byte[] pcm = null;
            while (p + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, p, 4); int sz = BitConverter.ToInt32(b, p + 4);
                if (id == "fmt ") { ch = BitConverter.ToUInt16(b, p + 10); rate = BitConverter.ToInt32(b, p + 12); }
                else if (id == "data") { if (sz < 0 || p + 8 + sz > b.Length) sz = b.Length - p - 8; pcm = new byte[sz]; Buffer.BlockCopy(b, p + 8, pcm, 0, sz); }
                p += 8 + sz + (sz & 1);
            }
            if (pcm == null) throw new InvalidDataException("ffmpeg produced no audio");
            return (pcm, ch, rate);
        }
    }
}
