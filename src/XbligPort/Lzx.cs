// LZX decompressor for XNA compressed .xnb files (algorithm per libmspack / MS-CAB LZX).
using System;
using System.IO;

namespace XbligPort
{
    sealed class LzxBits
    {
        readonly byte[] d; readonly int end;
        public int Pos; uint buf; int left;
        public LzxBits(byte[] data, int start, int length) { d = data; Pos = start; end = start + length; }
        public void Reset() { buf = 0; left = 0; }
        public void Ensure(int n)
        {
            while (left < n)
            {
                int b0 = Pos < end ? d[Pos] : 0;
                int b1 = Pos + 1 < end ? d[Pos + 1] : 0;
                Pos += 2;
                buf |= (uint)((b1 << 8) | b0) << (16 - left);
                left += 16;
            }
        }
        public uint Peek(int n) => buf >> (32 - n);
        public void Remove(int n) { buf <<= n; left -= n; }
        public uint Read(int n)
        {
            if (n == 0) return 0;
            Ensure(n); uint v = Peek(n); Remove(n); return v;
        }
        public int BitsLeft => left;
        public byte[] Data => d;
    }

    sealed class HuffTable
    {
        public ushort[] Sym; public byte[] Len; public int Max;
        public static HuffTable Make(byte[] lens, int count)
        {
            int mx = 0;
            for (int i = 0; i < count; i++) if (lens[i] > mx) mx = lens[i];
            var t = new HuffTable { Max = mx };
            if (mx == 0) return t;
            t.Sym = new ushort[1 << mx]; t.Len = new byte[1 << mx];
            int code = 0;
            for (int L = 1; L <= mx; L++)
            {
                for (int s = 0; s < count; s++)
                {
                    if (lens[s] != L) continue;
                    int start = code << (mx - L), cnt = 1 << (mx - L);
                    for (int k = start; k < start + cnt; k++) { t.Sym[k] = (ushort)s; t.Len[k] = (byte)L; }
                    code++;
                }
                code <<= 1;
            }
            return t;
        }
        public int Read(LzxBits b)
        {
            b.Ensure(Max);
            uint idx = b.Peek(Max);
            int l = Len[idx];
            if (l == 0) throw new InvalidDataException("LZX: bad huffman code");
            b.Remove(l);
            return Sym[idx];
        }
    }

    public sealed class LzxDecoder
    {
        static readonly int[] ExtraBits = new int[52];
        static readonly int[] PositionBase = new int[51];
        static LzxDecoder()
        {
            int j = 0;
            for (int i = 0; i <= 50; i += 2)
            {
                ExtraBits[i] = ExtraBits[i + 1] = j;
                if (i != 0 && j < 17) j++;
            }
            for (int i = 1; i < 51; i++) PositionBase[i] = PositionBase[i - 1] + (1 << ExtraBits[i - 1]);
        }

        readonly byte[] window; readonly int wsize; readonly int mainElements;
        uint R0 = 1, R1 = 1, R2 = 1;
        bool headerRead; int blockRemaining, blockType, blockLength;
        int pos;
        readonly byte[] mainLens, lenLens;
        HuffTable mainT, lenT, alignedT;

        public LzxDecoder(int windowBits = 16)
        {
            wsize = 1 << windowBits;
            window = new byte[wsize];
            for (int i = 0; i < wsize; i++) window[i] = 0xDC;
            int posnSlots = windowBits switch { 15 => 30, 16 => 32, 17 => 34, 18 => 36, 19 => 38, 20 => 42, _ => 50 };
            mainElements = 256 + (posnSlots << 3);
            mainLens = new byte[mainElements];
            lenLens = new byte[249];
        }

        void ReadLengths(LzxBits b, byte[] lens, int first, int last)
        {
            var pre = new byte[20];
            for (int i = 0; i < 20; i++) pre[i] = (byte)b.Read(4);
            var pt = HuffTable.Make(pre, 20);
            int x = first;
            while (x < last)
            {
                int z = pt.Read(b);
                if (z == 17) { int y = (int)b.Read(4) + 4; for (int k = 0; k < y; k++) lens[x++] = 0; }
                else if (z == 18) { int y = (int)b.Read(5) + 20; for (int k = 0; k < y; k++) lens[x++] = 0; }
                else if (z == 19)
                {
                    int y = (int)b.Read(1) + 4;
                    z = pt.Read(b);
                    z = lens[x] - z; if (z < 0) z += 17;
                    for (int k = 0; k < y; k++) lens[x++] = (byte)z;
                }
                else { z = lens[x] - z; if (z < 0) z += 17; lens[x++] = (byte)z; }
            }
        }

        public void Decompress(byte[] input, int inStart, int inLen, Stream output, int outLen)
        {
            var b = new LzxBits(input, inStart, inLen);
            if (!headerRead)
            {
                if (b.Read(1) != 0) { b.Read(16); b.Read(16); }
                headerRead = true;
            }
            int togo = outLen;
            while (togo > 0)
            {
                if (blockRemaining == 0)
                {
                    if (blockType == 3)
                    {
                        if ((blockLength & 1) != 0) b.Pos++;
                        b.Reset();
                    }
                    blockType = (int)b.Read(3);
                    int hi = (int)b.Read(16), lo = (int)b.Read(8);
                    blockRemaining = blockLength = (hi << 8) | lo;
                    if (blockType == 2)
                    {
                        var al = new byte[8];
                        for (int i = 0; i < 8; i++) al[i] = (byte)b.Read(3);
                        alignedT = HuffTable.Make(al, 8);
                    }
                    if (blockType == 1 || blockType == 2)
                    {
                        ReadLengths(b, mainLens, 0, 256);
                        ReadLengths(b, mainLens, 256, mainElements);
                        mainT = HuffTable.Make(mainLens, mainElements);
                        ReadLengths(b, lenLens, 0, 249);
                        lenT = HuffTable.Make(lenLens, 249);
                    }
                    else if (blockType == 3)
                    {
                        b.Ensure(16);
                        if (b.BitsLeft > 16) b.Pos -= 2;
                        int p = b.Pos; var d = b.Data;
                        R0 = BitConverter.ToUInt32(d, p); R1 = BitConverter.ToUInt32(d, p + 4); R2 = BitConverter.ToUInt32(d, p + 8);
                        b.Pos = p + 12; b.Reset();
                    }
                    else throw new InvalidDataException("LZX: bad block type " + blockType);
                }
                while (blockRemaining > 0 && togo > 0)
                {
                    int thisRun = Math.Min(blockRemaining, togo);
                    togo -= thisRun; blockRemaining -= thisRun;
                    pos &= wsize - 1;
                    if (blockType == 3)
                    {
                        Buffer.BlockCopy(b.Data, b.Pos, window, pos, thisRun);
                        b.Pos += thisRun; pos += thisRun; thisRun = 0;
                    }
                    else
                    {
                        bool aligned = blockType == 2;
                        while (thisRun > 0)
                        {
                            int me = mainT.Read(b);
                            if (me < 256) { window[pos & (wsize - 1)] = (byte)me; pos++; thisRun--; continue; }
                            me -= 256;
                            int ml = me & 7;
                            if (ml == 7) ml += lenT.Read(b);
                            ml += 2;
                            uint mo = (uint)(me >> 3);
                            if (mo > 2)
                            {
                                int extra = ExtraBits[mo];
                                if (!aligned)
                                {
                                    if (mo != 3) mo = (uint)(PositionBase[mo] - 2) + b.Read(extra);
                                    else mo = 1;
                                }
                                else
                                {
                                    mo = (uint)(PositionBase[mo] - 2);
                                    if (extra > 3) { mo += b.Read(extra - 3) << 3; mo += (uint)alignedT.Read(b); }
                                    else if (extra == 3) mo += (uint)alignedT.Read(b);
                                    else if (extra > 0) mo += b.Read(extra);
                                    else mo = 1;
                                }
                                R2 = R1; R1 = R0; R0 = mo;
                            }
                            else if (mo == 0) mo = R0;
                            else if (mo == 1) { mo = R1; R1 = R0; R0 = mo; }
                            else { mo = R2; R2 = R0; R0 = mo; }
                            thisRun -= ml;
                            int src = (int)((pos - mo) & (uint)(wsize - 1));
                            for (int k = 0; k < ml; k++)
                            {
                                window[pos & (wsize - 1)] = window[src];
                                pos++; src = (src + 1) & (wsize - 1);
                            }
                        }
                    }
                    if (thisRun < 0) blockRemaining -= -thisRun;
                }
            }
            int endPos = pos & (wsize - 1);
            if (endPos == 0) endPos = wsize;
            output.Write(window, endPos - outLen, outLen);
        }

        /// <summary>Returns the XNB body (everything after the 10-byte header), decompressed if needed.</summary>
        public static byte[] DecompressXnb(byte[] data)
        {
            byte flags = data[5];
            int size = BitConverter.ToInt32(data, 6);
            if ((flags & 0x80) == 0)
            {
                var body = new byte[size - 10];
                Buffer.BlockCopy(data, 10, body, 0, body.Length);
                return body;
            }
            if ((flags & 0x40) != 0) throw new InvalidDataException("LZ4-compressed XNB not supported");
            int dsize = BitConverter.ToInt32(data, 10);
            int p = 14;
            var dec = new LzxDecoder(16);
            var ms = new MemoryStream(dsize);
            while (p < size && ms.Length < dsize)
            {
                int hi = data[p], lo = data[p + 1];
                int block = (hi << 8) | lo, frame = 0x8000;
                if (hi == 0xFF)
                {
                    frame = (data[p + 1] << 8) | data[p + 2];
                    block = (data[p + 3] << 8) | data[p + 4];
                    p += 5;
                }
                else p += 2;
                if (block == 0 || frame == 0) break;
                dec.Decompress(data, p, block, ms, frame);
                p += block;
            }
            if (ms.Length != dsize) throw new InvalidDataException($"LZX: size mismatch {ms.Length} != {dsize}");
            return ms.ToArray();
        }
    }
}
