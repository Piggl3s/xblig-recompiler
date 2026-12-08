// Converts Xbox 360 XNA content (.xnb, platform 'x') into Windows content (platform 'w') that FNA can load.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace XbligPort
{
    public sealed class XnbReport
    {
        public int Converted, Copied, Skipped;
        public readonly List<string> Warnings = new List<string>();
        public readonly Dictionary<string, int> Kinds = new Dictionary<string, int>();
        public void Count(string k) { Kinds.TryGetValue(k, out int n); Kinds[k] = n + 1; }
    }

    public sealed class XnbConverter
    {
        readonly Ffmpeg ffmpeg;
        readonly XnbReport report;
        public XnbConverter(Ffmpeg ffmpeg, XnbReport report) { this.ffmpeg = ffmpeg; this.report = report; }
        /// <summary>fxc.exe used to compile translated Xbox shaders (null = leave them untranslated).</summary>
        public string Fxc;
        /// <summary>Game output folder; translated .fx sources are saved under &lt;GameDir&gt;\_translated_shaders.</summary>
        public string GameDir;
        public int ShadersTranslated, FallbackShaders;

        /// <summary>
        /// Translates an Xbox effect binary that a game keeps outside .xnb files (for example as a byte[] resource
        /// passed to new Effect(device, bytes)) and returns PC effect bytecode, or null with the reason in why.
        /// </summary>
        public byte[] TranslateRawEffect(byte[] code, string label, string tempDir, out string why)
        {
            string fake = Path.Combine(tempDir, "raw_effect.xnb");
            bool ok = TranslateEffect(code, GameDir != null ? Path.Combine(GameDir, label + ".xnb") : fake, tempDir, out why, fake);
            if (!ok || !File.Exists(fake)) return null;
            byte[] xnb = File.ReadAllBytes(fake);
            File.Delete(fake);
            // header(10) + 1 reader + reader name + version(4) + shared(1) + typeid(1) + int32 length + code
            int o = 10, n = xnb[o++];
            for (int i = 0; i < n; i++) { int len = 0, shift = 0; byte b; do { b = xnb[o++]; len |= (b & 0x7F) << shift; shift += 7; } while ((b & 0x80) != 0); o += len + 4; }
            o += 2;
            int size = BitConverter.ToInt32(xnb, o);
            return xnb.Skip(o + 4).Take(size).ToArray();
        }

        bool TranslateEffect(byte[] code, string xnbPath, string tempDir, out string why, string writeTo = null)
        {
            writeTo ??= xnbPath;
            why = null;
            string fx;
            var notes = new List<string>();
            bool fallback = false;
            try { fx = Xenos.ToHlsl(code, notes); }
            catch (Exception ex)
            {
                why = "cannot translate (" + ex.Message + ")";
                try { fx = Xenos.FallbackHlsl(code, notes); fallback = true; }
                catch { return false; }
            }
            string rel = GameDir != null ? Path.GetRelativePath(GameDir, xnbPath) : Path.GetFileName(xnbPath);
            string dumpDir = GameDir != null ? Path.Combine(GameDir, "_translated_shaders") : tempDir;
            string fxPath = Path.Combine(dumpDir, Path.ChangeExtension(rel, ".fx"));
            Directory.CreateDirectory(Path.GetDirectoryName(fxPath));
            File.WriteAllText(fxPath, fx);
            if (Fxc == null) { why = "no shader compiler found (needs Windows 10 or later) - translated source saved to " + fxPath; return false; }
            byte[] compiled = Shaders.Compile(Fxc, fxPath, tempDir, out string err);
            if (compiled == null && !fallback)
            {
                var first = (err ?? "").Split('\n').FirstOrDefault(l => l.Contains("error")) ?? err;
                why = "translated but did not compile: " + first?.Trim();
                // keep the translated source for reference, but install the stand-in so the game can run
                try
                {
                    File.Move(fxPath, Path.ChangeExtension(fxPath, ".failed.fx"), true);
                    File.WriteAllText(fxPath, Xenos.FallbackHlsl(code, new List<string>()));
                    compiled = Shaders.Compile(Fxc, fxPath, tempDir, out err);
                    fallback = compiled != null;
                }
                catch { }
            }
            if (compiled == null) { why ??= "stand-in did not compile: " + err; return false; }
            if (fallback)
            {
                Shaders.WriteEffectXnb(writeTo, compiled);
                report.Warnings.Add($"{rel}: Xbox shader {why}; installed a simple stand-in shader (visuals may differ) - see _translated_shaders");
                FallbackShaders++;
                return true;
            }
            Shaders.WriteEffectXnb(writeTo, compiled);
            foreach (var n in notes) report.Warnings.Add($"{xnbPath}: {n}");
            ShadersTranslated++;
            return true;
        }

        // ---- small binary helpers -------------------------------------------------
        sealed class Reader
        {
            public readonly byte[] B; public int P;
            public Reader(byte[] b) { B = b; }
            public int V7() { int r = 0, s = 0; while (true) { byte c = B[P++]; r |= (c & 0x7F) << s; s += 7; if ((c & 0x80) == 0) return r; } }
            public int I32() { int v = BitConverter.ToInt32(B, P); P += 4; return v; }
            public byte[] Take(int n) { var r = new byte[n]; Buffer.BlockCopy(B, P, r, 0, n); P += n; return r; }
            public string Str() { int n = V7(); string s = Encoding.UTF8.GetString(B, P, n); P += n; return s; }
            public byte[] Rest() => Take(B.Length - P);
        }
        static void W7(Stream s, int n) { while (true) { int c = n & 0x7F; n >>= 7; if (n != 0) s.WriteByte((byte)(c | 0x80)); else { s.WriteByte((byte)c); return; } } }
        static void WStr(Stream s, string str) { var b = Encoding.UTF8.GetBytes(str); W7(s, b.Length); s.Write(b, 0, b.Length); }
        static void WI32(Stream s, int v) => s.Write(BitConverter.GetBytes(v), 0, 4);

        static readonly Regex XboxCorlib = new Regex(@"Version=(2\.0\.5\.0|3\.5\.0\.0|3\.7\.0\.0), Culture=neutral, PublicKeyToken=(7cec85d7bea7798e|969db8053d3322ac|1c9e259686f921e0)", RegexOptions.Compiled);
        static string FixReaderName(string n) => XboxCorlib.Replace(n, "Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
        static string ShortReader(string n)
        {
            n = Regex.Replace(n, @"\[\[.*\]\]", "");
            n = n.Split(',')[0];
            return n.Substring(n.LastIndexOf('.') + 1);
        }

        // ---- textures ----------------------------------------------------------------
        // element swap size per SurfaceFormat (XNA 4.0 numbering)
        static int SwapSize(int fmt) => fmt switch
        {
            0 => 4,                       // Color
            1 or 2 or 3 => 2,             // Bgr565, Bgra5551, Bgra4444
            4 or 5 or 6 => 2,             // Dxt1/3/5: 16-bit words
            7 => 2, 8 or 9 => 4,          // NormalizedByte2, NormalizedByte4, Rgba1010102
            10 or 11 => 2,                // Rg32, Rgba64
            12 => 1,                      // Alpha8
            13 or 14 or 15 => 4,          // Single, Vector2, Vector4
            16 or 17 or 18 or 19 => 2,    // HalfSingle, HalfVector2, HalfVector4, HdrBlendable
            _ => -1
        };
        // XNA 3.x SurfaceFormat -> XNA 4.0 SurfaceFormat (only the ones textures normally use)
        static int Fmt3to4(int f) => f switch
        {
            1 => 0,                     // Color
            9 => 1, 10 => 2, 12 => 3,   // Bgr565, Bgra5551, Bgra4444
            15 => 12,                   // Alpha8
            28 => 4, 30 => 5, 32 => 6,  // Dxt1, Dxt3, Dxt5
            22 => 13, 23 => 14, 24 => 15, 25 => 16, 26 => 17, 27 => 18, // Single, Vector2/4, Half*
            _ => -100 - f
        };

        static void Swap(byte[] d, int size)
        {
            if (size == 2) for (int i = 0; i + 1 < d.Length; i += 2) { byte t = d[i]; d[i] = d[i + 1]; d[i + 1] = t; }
            else if (size == 4) for (int i = 0; i + 3 < d.Length; i += 4) { byte a = d[i], b = d[i + 1]; d[i] = d[i + 3]; d[i + 1] = d[i + 2]; d[i + 2] = b; d[i + 3] = a; }
        }

        void ConvertTexturePixels(byte[] data, int fmt, string name)
        {
            int ss = SwapSize(fmt);
            if (ss < 0) { report.Warnings.Add($"{name}: unknown texture format {fmt}, left unchanged"); return; }
            Swap(data, ss);
        }

        void Texture2D(Reader r, Stream o, int version, string name)
        {
            int fmt = r.I32();
            if (version < 5) fmt = Fmt3to4(fmt);
            if (fmt < 0) { report.Warnings.Add($"{name}: unsupported XNA3 texture format {-fmt - 100}"); fmt = 0; }
            int w = r.I32(), h = r.I32(), mips = r.I32();
            WI32(o, fmt); WI32(o, w); WI32(o, h); WI32(o, mips);
            for (int m = 0; m < mips; m++)
            {
                int sz = r.I32(); var px = r.Take(sz);
                ConvertTexturePixels(px, fmt, name);
                WI32(o, sz); o.Write(px, 0, sz);
            }
        }

        void Texture3D(Reader r, Stream o, int version, string name)
        {
            int fmt = r.I32(), w = r.I32(), h = r.I32(), dpt = r.I32(), mips = r.I32();
            if (version < 5) fmt = Math.Max(0, Fmt3to4(fmt));
            WI32(o, fmt); WI32(o, w); WI32(o, h); WI32(o, dpt); WI32(o, mips);
            for (int m = 0; m < mips; m++) { int sz = r.I32(); var px = r.Take(sz); ConvertTexturePixels(px, fmt, name); WI32(o, sz); o.Write(px, 0, sz); }
        }

        void TextureCube(Reader r, Stream o, int version, string name)
        {
            int fmt = r.I32(), size = r.I32(), mips = r.I32();
            if (version < 5) fmt = Math.Max(0, Fmt3to4(fmt));
            WI32(o, fmt); WI32(o, size); WI32(o, mips);
            for (int f = 0; f < 6; f++)
                for (int m = 0; m < mips; m++) { int sz = r.I32(); var px = r.Take(sz); ConvertTexturePixels(px, fmt, name); WI32(o, sz); o.Write(px, 0, sz); }
        }

        // ---- audio -------------------------------------------------------------------
        void SoundEffect(Reader r, Stream o, string name, string tempDir)
        {
            int fs = r.I32(); var fmt = r.Take(fs);
            int ds = r.I32(); var data = r.Take(ds);
            int loopStart = r.I32(), loopLen = r.I32(), dur = r.I32();
            ushort tag = (ushort)((fmt[0] << 8) | fmt[1]);  // Xbox: big-endian WAVEFORMATEX
            ushort leTag = BitConverter.ToUInt16(fmt, 0);
            byte[] pcm; int ch, rate;
            if (tag == 0x0166 || tag == 0x0165)
            {
                // XMA / XMA2: swap every header field to little-endian and let FFmpeg decode it.
                var le = (byte[])fmt.Clone();
                SwapWaveFormat(le, tag == 0x0166);
                string inWav = Path.Combine(tempDir, "xma_in.wav"), outWav = Path.Combine(tempDir, "xma_out.wav");
                using (var f = File.Create(inWav))
                {
                    var riff = new MemoryStream();
                    riff.Write(Encoding.ASCII.GetBytes("WAVEfmt "), 0, 8); WI32(riff, le.Length); riff.Write(le, 0, le.Length);
                    riff.Write(Encoding.ASCII.GetBytes("data"), 0, 4); WI32(riff, data.Length); riff.Write(data, 0, data.Length);
                    f.Write(Encoding.ASCII.GetBytes("RIFF"), 0, 4); WI32(f, (int)riff.Length); riff.Position = 0; riff.CopyTo(f);
                }
                ffmpeg.Run($"-i \"{inWav}\" -c:a pcm_s16le \"{outWav}\"");
                (pcm, ch, rate) = ReadWav(outWav);
                int sampleRate = BE32(fmt, 4);
                if (tag == 0x0166)
                {
                    // trim the padding XMA adds to whole frames, using PlayLength from the XMA2 header
                    int playLen = BE32(fmt, 18 + 2 + 4 + 4 + 4 + 4);
                    if (playLen > 0)
                    {
                        long frames = (long)playLen * rate / Math.Max(1, sampleRate);
                        long bytes = frames * ch * 2;
                        if (bytes > 0 && bytes < pcm.Length) Array.Resize(ref pcm, (int)bytes);
                    }
                }
            }
            else if (tag == 0x0001)
            {
                ch = BE16(fmt, 2); rate = BE32(fmt, 4); int bits = BE16(fmt, 14);
                pcm = data;
                if (bits == 16) Swap(pcm, 2);
            }
            else if (leTag == 0x0001 || leTag == 0x0002)
            {
                // already little-endian PCM/ADPCM (rare on Xbox) - pass through untouched
                WI32(o, fs); o.Write(fmt, 0, fs); WI32(o, ds); o.Write(data, 0, ds);
                WI32(o, loopStart); WI32(o, loopLen); WI32(o, dur);
                return;
            }
            else throw new InvalidDataException($"unsupported sound format 0x{tag:X4}");

            int frameCount = pcm.Length / (ch * 2);
            var wfx = new MemoryStream();
            wfx.Write(BitConverter.GetBytes((ushort)1), 0, 2); wfx.Write(BitConverter.GetBytes((ushort)ch), 0, 2);
            WI32(wfx, rate); WI32(wfx, rate * ch * 2);
            wfx.Write(BitConverter.GetBytes((ushort)(ch * 2)), 0, 2); wfx.Write(BitConverter.GetBytes((ushort)16), 0, 2);
            wfx.Write(BitConverter.GetBytes((ushort)0), 0, 2);
            var wb = wfx.ToArray();
            WI32(o, wb.Length); o.Write(wb, 0, wb.Length);
            WI32(o, pcm.Length); o.Write(pcm, 0, pcm.Length);
            // keep the original loop region if it was set, scaled to the new sample rate
            if (loopLen > 0 && loopStart + loopLen < frameCount + 256) { WI32(o, loopStart); WI32(o, Math.Min(loopLen, frameCount - loopStart)); }
            else { WI32(o, 0); WI32(o, frameCount); }
            WI32(o, (int)(frameCount * 1000L / rate));
        }

        static void SwapWaveFormat(byte[] f, bool xma2)
        {
            void S16(int o) { if (o + 1 < f.Length) { byte t = f[o]; f[o] = f[o + 1]; f[o + 1] = t; } }
            void S32(int o) { if (o + 3 < f.Length) Array.Reverse(f, o, 4); }
            S16(0); S16(2); S32(4); S32(8); S16(12); S16(14); S16(16);
            if (xma2 && f.Length >= 52)
            {
                S16(18); S32(20); S32(24); S32(28); S32(32); S32(36); S32(40); S32(44); /* 48,49 bytes */ S16(50);
            }
            else if (!xma2)
            {
                for (int o = 18; o + 1 < f.Length; o += 2) S16(o);
            }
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

        void Song(Reader r, Stream o, string xnbPath)
        {
            string file = r.Str();
            var rest = r.Rest();
            string dir = Path.GetDirectoryName(xnbPath);
            string src = Path.Combine(dir, file.Replace('\\', Path.DirectorySeparatorChar));
            string ogg = Path.ChangeExtension(file, ".ogg");
            string dst = Path.Combine(dir, ogg.Replace('\\', Path.DirectorySeparatorChar));
            if (File.Exists(src) && !src.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
            {
                ffmpeg.Run($"-i \"{src}\" -vn -c:a libvorbis -q:a 6 \"{dst}\"");
                File.Delete(src);
            }
            else if (!File.Exists(dst)) report.Warnings.Add($"{xnbPath}: song file '{file}' not found");
            WStr(o, ogg);
            o.Write(rest, 0, rest.Length);
        }

        void Video(Reader r, Stream o, string xnbPath)
        {
            // VideoReader (XNA 4): ReadObject<string> filename, then typed int/int/int/float/int fields
            int strType = r.V7();
            string file = r.Str();
            var rest = r.Rest();
            string dir = Path.GetDirectoryName(xnbPath);
            string src = Path.Combine(dir, file.Replace('\\', Path.DirectorySeparatorChar));
            string ogv = Path.ChangeExtension(file, ".ogv");
            string dst = Path.Combine(dir, ogv.Replace('\\', Path.DirectorySeparatorChar));
            if (File.Exists(src) && !src.EndsWith(".ogv", StringComparison.OrdinalIgnoreCase))
            {
                try { ffmpeg.Run($"-y -i \"{src}\" -c:v libtheora -q:v 8 -c:a libvorbis -q:a 6 \"{dst}\""); }
                catch (Exception ex) { report.Warnings.Add($"{xnbPath}: {ex.Message}"); }
                if (File.Exists(dst) && new FileInfo(dst).Length > 0) File.Delete(src);
                else report.Warnings.Add($"{xnbPath}: video '{file}' could not be converted to Ogg Theora");
            }
            W7(o, strType);
            WStr(o, ogv);
            o.Write(rest, 0, rest.Length);
        }

        // ---- main entry ---------------------------------------------------------------
        public void ConvertFile(string path, string tempDir)
        {
            byte[] d = File.ReadAllBytes(path);
            if (d.Length < 10 || d[0] != 'X' || d[1] != 'N' || d[2] != 'B') { report.Skipped++; return; }
            char plat = (char)d[3]; int version = d[4]; byte flags = d[5];
            if (plat != 'x') { report.Skipped++; return; } // already PC content
            byte[] body = LzxDecoder.DecompressXnb(d);
            var r = new Reader(body);
            int n = r.V7();
            var readers = new List<(string name, int ver)>();
            for (int i = 0; i < n; i++) { string nm = r.Str(); int v = r.I32(); readers.Add((nm, v)); }
            int shared = r.V7();
            int typeId = r.V7();
            string main = typeId > 0 ? ShortReader(readers[typeId - 1].name) : "null";
            report.Count(main);

            var o = new MemoryStream();
            W7(o, n);
            foreach (var (nm, v) in readers) { WStr(o, FixReaderName(nm)); WI32(o, v); }
            long sharedPos = o.Position;
            W7(o, shared);
            W7(o, typeId);
            if (main == "ModelReader" && version < 5)
            {
                // the shared-resource count changes (vertex/index buffers become shared in XNA 4)
                var m = new MemoryStream();
                if (ModelXna3(r, m, readers, shared, path, out int newShared))
                {
                    o.SetLength(sharedPos); o.Position = sharedPos;
                    W7(o, newShared); W7(o, typeId);
                    m.Position = 0; m.CopyTo(o);
                    WriteXnb(path, o.ToArray(), version, flags);
                    report.Converted++;
                    return;
                }
                // ModelXna3 rewound the reader and logged why; fall through and copy unchanged
            }
            string rel = path;
            bool handled = true;
            switch (main)
            {
                case "Texture2DReader": Texture2D(r, o, version, rel); break;
                case "Texture3DReader": Texture3D(r, o, version, rel); break;
                case "TextureCubeReader": TextureCube(r, o, version, rel); break;
                case "SpriteFontReader":
                    {
                        int texType = r.V7(); W7(o, texType);
                        if (texType > 0 && ShortReader(readers[texType - 1].name) == "Texture2DReader") Texture2D(r, o, version, rel);
                        else handled = false;
                        var rest = r.Rest(); o.Write(rest, 0, rest.Length);
                        break;
                    }
                case "SoundEffectReader": SoundEffect(r, o, rel, tempDir); break;
                case "SongReader": Song(r, o, path); break;
                case "VideoReader": Video(r, o, path); break;
                case "EffectReader":
                    {
                        int start = r.P;
                        int size = r.I32();
                        var code = r.Take(size);
                        if (TranslateEffect(code, path, tempDir, out string why)) { report.Converted++; return; }
                        r.P = start;
                        report.Warnings.Add($"{rel}: custom shader compiled for Xbox 360 - needs a PC replacement (Effect) - {why}");
                        handled = false; break;
                    }
                default: handled = false; break;
            }
            if (!handled || main == "EffectReader")
            {
                // unknown/custom container types: find GPU objects nested inside them and fix their byte order in place
                // models: walk the model itself and only look for GPU data in the shared resources after it -
                // a byte-pattern search can mistake mesh/part fields for an index buffer and swap them
                int scanFrom = r.P;
                if (main == "ModelReader" && version >= 5)
                {
                    int after = ModelXna4End(r.B, r.P);
                    if (after > 0)
                    {
                        // after > 0 lands either on the shared resources or on a model tag (e.g. animation data);
                        // find the exact spot where the shared resources start so the tag is left untouched
                        int chain = SharedChainStart(r.B, after, readers, shared);
                        scanFrom = chain >= 0 ? chain : after;
                    }
                }
                int patched = main == "EffectReader" ? 0 : PatchNested(r.B, scanFrom, readers, version);
                var rest = r.Rest(); o.Write(rest, 0, rest.Length);
                if (patched > 0) { WriteXnb(path, o.ToArray(), version, flags); report.Converted++; return; }
                foreach (var (nm, _) in readers)
                {
                    string s = ShortReader(nm);
                    if (s is "Texture2DReader" or "TextureCubeReader" or "VertexBufferReader" or "IndexBufferReader" or "ModelReader" or "SoundEffectReader" or "EffectReader")
                    {
                        if (main != "EffectReader" && r.B.Length > 16384) report.Warnings.Add($"{rel}: '{main}' may contain {s} data that is still in Xbox byte order (not converted yet)");
                        break;
                    }
                }
            }
            WriteXnb(path, o.ToArray(), version, flags);
            report.Converted++;
        }

        // ---- GPU objects nested inside other content (models, custom readers, arrays) ---------------
        static int TexBytes(int fmt, int w, int h)
        {
            switch (fmt)
            {
                case 4: return Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 8;           // Dxt1
                case 5: case 6: return Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 16; // Dxt3/5
                case 0: case 8: case 9: case 10: case 13: case 17: return w * h * 4;
                case 1: case 2: case 3: case 7: case 16: return w * h * 2;
                case 11: case 14: case 18: case 19: return w * h * 8;
                case 15: return w * h * 16;
                case 12: return w * h;
                default: return -1;
            }
        }

        /// <summary>
        /// A model's shared resources (vertex/index buffers and stock effects) are the last thing in the file and
        /// each has a fixed layout, so their start is the first offset from which exactly <paramref name="count"/>
        /// of them parse back to back and end at the end of the file. -1 if none does.
        /// </summary>
        static int SharedChainStart(byte[] b, int from, List<(string name, int ver)> readers, int count)
        {
            if (count <= 0) return -1;
            for (int s = from; s < b.Length; s++)
                if (ChainEnd(b, s, readers, count) == b.Length) return s;
            return -1;
        }

        static int ChainEnd(byte[] b, int p, List<(string name, int ver)> readers, int count)
        {
            try
            {
                int V7() { int r = 0, sh = 0; while (true) { if (sh > 28) throw new InvalidDataException(); byte x = b[p++]; r |= (x & 0x7F) << sh; sh += 7; if ((x & 0x80) == 0) return r; } }
                int I() { int v = BitConverter.ToInt32(b, p); p += 4; return v; }
                void Ext() { int n = V7(); if (n < 0 || n > 4096) throw new InvalidDataException(); p += n; }
                for (int k = 0; k < count; k++)
                {
                    int t = V7();
                    if (t < 1 || t > readers.Count) return -1;
                    switch (ShortReader(readers[t - 1].name))
                    {
                        case "VertexBufferReader":
                            {
                                int stride = I(), n = I();
                                if (stride < 4 || stride > 1024 || n < 1 || n > 32) return -1;
                                p += 16 * n;
                                int vc = I();
                                if (vc < 1 || (long)vc * stride > b.Length - p) return -1;
                                p += vc * stride; break;
                            }
                        case "IndexBufferReader":
                            {
                                if (b[p] > 1) return -1;
                                bool sixteen = b[p++] == 1; int sz = I();
                                if (sz < 2 || sz > b.Length - p || sz % (sixteen ? 2 : 4) != 0) return -1;
                                p += sz; break;
                            }
                        case "BasicEffectReader": Ext(); p += 44; if (b[p++] > 1) return -1; break;
                        case "SkinnedEffectReader": Ext(); p += 48; break;
                        case "AlphaTestEffectReader": Ext(); p += 24; if (b[p++] > 1) return -1; break;
                        case "DualTextureEffectReader": Ext(); Ext(); p += 16; if (b[p++] > 1) return -1; break;
                        case "EnvironmentMapEffectReader": Ext(); Ext(); p += 48; break;
                        default: return -1;   // effect materials etc.: layout not known here
                    }
                    if (p > b.Length) return -1;
                }
                return p;
            }
            catch { return -1; }
        }

        /// <summary>
        /// Offset just past an XNA 4.0 Model object (bones, meshes, parts, root bone, model tag), i.e. where its
        /// shared resources (vertex/index buffers, effects) begin. -1 if the layout is not the expected one.
        /// </summary>
        static int ModelXna4End(byte[] b, int p)
        {
            try
            {
                int V7() { int r = 0, sh = 0; while (true) { byte x = b[p++]; r |= (x & 0x7F) << sh; sh += 7; if ((x & 0x80) == 0) return r; } }
                uint U() { uint v = BitConverter.ToUInt32(b, p); p += 4; return v; }
                void Str() { int n = V7(); p += n; }
                void NullOrString() { if (V7() != 0) Str(); }   // StringReader objects in this file are written inline
                uint bones = U();
                if (bones > 100000) return -1;
                int BoneRef() { if (bones <= 255) return b[p++]; return (int)U(); }
                for (uint i = 0; i < bones; i++) { NullOrString(); p += 64; }
                for (uint i = 0; i < bones; i++) { BoneRef(); uint c = U(); if (c > bones) return -1; for (uint j = 0; j < c; j++) BoneRef(); }
                uint meshes = U();
                if (meshes > 100000) return -1;
                for (uint m = 0; m < meshes; m++)
                {
                    NullOrString(); BoneRef(); p += 16;           // name, parent bone, bounding sphere
                    if (V7() != 0) return -1;                      // mesh tag object: layout unknown
                    uint parts = U();
                    if (parts > 100000) return -1;
                    for (uint q = 0; q < parts; q++)
                    {
                        p += 16;                                   // vertex offset, vertex count, start index, primitive count
                        if (V7() != 0) return -1;                  // part tag object
                        V7(); V7(); V7();                          // shared vertex buffer, index buffer, effect
                    }
                }
                BoneRef();                                         // root bone
                int tagAt = p;
                if (V7() != 0) return tagAt;                       // model tag object (e.g. skinning data): scan from it
                return p <= b.Length ? p : -1;
            }
            catch { return -1; }
        }

        int PatchNested(byte[] b, int start, List<(string name, int ver)> readers, int version)
        {
            var kind = new Dictionary<int, string>();
            for (int i = 0; i < readers.Count; i++)
            {
                string k = ShortReader(readers[i].name);
                if (k is "Texture2DReader" or "TextureCubeReader" or "VertexBufferReader" or "IndexBufferReader") kind[i + 1] = k;
            }
            if (kind.Count == 0) return 0;
            int count = 0;
            int I(int o) => o + 4 <= b.Length ? BitConverter.ToInt32(b, o) : -1;
            for (int p = start; p < b.Length - 8; p++)
            {
                if (!kind.TryGetValue(b[p], out string k)) continue;
                int q = p + 1, end = -1;
                var swaps = new List<(int off, int len, int size)>();
                if (k == "Texture2DReader" || k == "TextureCubeReader")
                {
                    int fmt = I(q); bool cube = k == "TextureCubeReader";
                    int w = I(q + 4), h = cube ? w : I(q + 8), mips = I(q + (cube ? 8 : 12));
                    if (version < 5) fmt = Fmt3to4(fmt);
                    if (fmt < 0 || w < 1 || h < 1 || w > 16384 || h > 16384 || mips < 1 || mips > 15) continue;
                    int at = q + (cube ? 12 : 16); bool ok = true;
                    for (int f = 0; f < (cube ? 6 : 1) && ok; f++)
                        for (int m = 0; m < mips && ok; m++)
                        {
                            int sz = I(at), exp = TexBytes(fmt, Math.Max(1, w >> m), Math.Max(1, h >> m));
                            if (sz <= 0 || at + 4 + sz > b.Length || (m == 0 && exp > 0 && sz != exp)) { ok = false; break; }
                            swaps.Add((at + 4, sz, SwapSize(fmt))); at += 4 + sz;
                        }
                    if (!ok) continue;
                    if (version < 5) { var nf = BitConverter.GetBytes(fmt); Buffer.BlockCopy(nf, 0, b, q, 4); }
                    end = at;
                }
                else if (k == "VertexBufferReader" && version >= 5)
                {
                    int stride = I(q), n = I(q + 4);
                    if (stride < 4 || stride > 1024 || n < 1 || n > 32) continue;
                    var els = new List<(int off, int fmt)>(); bool ok = true;
                    for (int e = 0; e < n; e++)
                    {
                        int off = I(q + 8 + 16 * e), fmt = I(q + 12 + 16 * e), use = I(q + 16 + 16 * e), idx = I(q + 20 + 16 * e);
                        if (off < 0 || off >= stride || fmt < 0 || fmt > 11 || use < 0 || use > 12 || idx < 0 || idx > 15) { ok = false; break; }
                        els.Add((off, fmt));
                    }
                    if (!ok) continue;
                    int vc = I(q + 8 + 16 * n), data = q + 12 + 16 * n;
                    if (vc < 1 || (long)vc * stride > b.Length - data) continue;
                    foreach (var (off, fmt) in els)
                    {
                        int size = fmt switch { 0 => 4, 1 => 8, 2 => 12, 3 => 16, 4 or 5 or 6 or 8 or 10 => 4, _ => 8 };
                        int sw = fmt <= 5 ? 4 : 2;
                        for (int v = 0; v < vc; v++) swaps.Add((data + v * stride + off, size, sw));
                    }
                    end = data + vc * stride;
                }
                else if (k == "IndexBufferReader")
                {
                    if (b[q] > 1) continue;
                    int sz = I(q + 1);
                    if (sz < 2 || q + 5 + sz > b.Length || sz % (b[q] == 1 ? 2 : 4) != 0) continue;
                    swaps.Add((q + 5, sz, b[q] == 1 ? 2 : 4));
                    end = q + 5 + sz;
                }
                if (end < 0) continue;
                foreach (var (off, len, size) in swaps)
                {
                    if (size == 2) for (int i = off; i + 1 < off + len; i += 2) { byte t = b[i]; b[i] = b[i + 1]; b[i + 1] = t; }
                    else if (size == 4) for (int i = off; i + 3 < off + len; i += 4) Array.Reverse(b, i, 4);
                }
                count++;
                p = end - 1;
            }
            return count;
        }

        static void WriteXnb(string path, byte[] payload, int version, byte flags)
        {
            using (var f = File.Create(path))
            {
                f.Write(Encoding.ASCII.GetBytes("XNBw"), 0, 4);
                f.WriteByte((byte)Math.Max(version, 5)); // XNA 3.x content (v4) is rewritten in 4.0 layout
                f.WriteByte((byte)(flags & 0x01)); // keep HiDef bit, drop compression
                WI32(f, payload.Length + 10);
                f.Write(payload, 0, payload.Length);
            }
        }

        // ---- XNA 3.1 models ------------------------------------------------------------
        // XNA 3 stores one vertex buffer + index buffer per mesh inline, with vertex declarations in a table,
        // and GPU data in Xbox (big-endian) byte order. XNA 4 wants them as shared resources with the
        // declaration embedded in the vertex buffer.
        static int VFmt3to4(int f) => f switch
        {
            0 => 0, 1 => 1, 2 => 2, 3 => 3, 4 => 4, 5 => 5, 6 => 6, 7 => 7, 9 => 8, 10 => 9, 15 => 10, 16 => 11,
            8 => 4, // Rgba32 -> Color layout
            _ => -1
        };
        static int VUsage3to4(int u) => u switch
        {
            0 => 0, 1 => 7, 2 => 6, 3 => 3, 4 => 10, 5 => 2, 6 => 5, 7 => 4, 8 => 12, 10 => 1, 11 => 9, 12 => 8, 13 => 11, _ => -1
        };
        static int VFmtSize(int f3) => f3 switch
        {
            0 => 4, 1 => 8, 2 => 12, 3 => 16, 4 or 5 or 6 or 8 or 9 or 11 or 13 or 14 or 15 => 4, 7 or 10 or 12 or 16 => 8, _ => 0
        };
        static int VFmtSwap(int f3) => f3 switch
        {
            0 or 1 or 2 or 3 or 4 or 5 or 8 or 13 or 14 => 4, _ => 2
        };

        sealed class Decl3 { public int[] Offset, Format, Usage, Index; public int Stride; }
        sealed class Mesh3 { public string Name; public int Bone; public byte[] Sphere; public byte[] Vb; public bool Ib16; public byte[] Ib; public List<int[]> Parts = new List<int[]>(); }

        bool ModelXna3(Reader r, Stream o, List<(string name, int ver)> readers, int shared, string name, out int newShared)
        {
            newShared = shared;
            int start = r.P;
            try
            {
                string Kind(int t) => t == 0 ? null : ShortReader(readers[t - 1].name);
                string ReadStringObj()
                {
                    int t = r.V7(); if (t == 0) return null;
                    if (Kind(t) != "StringReader") throw new InvalidDataException("unexpected " + Kind(t));
                    return r.Str();
                }
                void SkipNullOrString() { ReadStringObj(); }
                int boneCount = r.I32();
                var bonesOut = new MemoryStream();
                WI32(bonesOut, boneCount);
                for (int i = 0; i < boneCount; i++)
                {
                    string bn = ReadStringObj();
                    WriteStringObj(bonesOut, bn, readers);
                    bonesOut.Write(r.Take(64), 0, 64);
                }
                bool byteRef = boneCount + 1 <= 255;
                int BoneRef() { if (byteRef) return r.B[r.P++]; return r.I32(); }
                void WBoneRef(Stream s, int v) { if (byteRef) s.WriteByte((byte)v); else WI32(s, v); }
                for (int i = 0; i < boneCount; i++)
                {
                    WBoneRef(bonesOut, BoneRef());
                    int cc = r.I32(); WI32(bonesOut, cc);
                    for (int k = 0; k < cc; k++) WBoneRef(bonesOut, BoneRef());
                }
                int declCount = r.I32();
                var decls = new List<Decl3>();
                for (int i = 0; i < declCount; i++)
                {
                    int t = r.V7();
                    if (Kind(t) != "VertexDeclarationReader") throw new InvalidDataException("decl");
                    int n = r.I32(); var d = new Decl3 { Offset = new int[n], Format = new int[n], Usage = new int[n], Index = new int[n] };
                    for (int k = 0; k < n; k++)
                    {
                        short stream = BitConverter.ToInt16(r.B, r.P); short off = BitConverter.ToInt16(r.B, r.P + 2);
                        d.Format[k] = r.B[r.P + 4]; d.Usage[k] = r.B[r.P + 6]; d.Index[k] = r.B[r.P + 7]; d.Offset[k] = off;
                        r.P += 8;
                        if (stream != 0) throw new InvalidDataException("multi-stream vertex declaration");
                        d.Stride = Math.Max(d.Stride, off + VFmtSize(d.Format[k]));
                    }
                    decls.Add(d);
                }
                int meshCount = r.I32();
                var meshes = new List<Mesh3>();
                for (int i = 0; i < meshCount; i++)
                {
                    var m = new Mesh3 { Name = ReadStringObj(), Bone = BoneRef(), Sphere = r.Take(16) };
                    int t = r.V7(); if (Kind(t) != "VertexBufferReader") throw new InvalidDataException("vb");
                    m.Vb = r.Take(r.I32());
                    t = r.V7(); if (Kind(t) != "IndexBufferReader") throw new InvalidDataException("ib");
                    m.Ib16 = r.B[r.P++] != 0; m.Ib = r.Take(r.I32());
                    SkipNullOrString(); // mesh tag
                    int pc = r.I32();
                    for (int k = 0; k < pc; k++)
                    {
                        int so = r.I32(), bv = r.I32(), nv = r.I32(), si = r.I32(), prim = r.I32(), di = r.I32();
                        if (r.V7() != 0) throw new InvalidDataException("part tag");
                        int eff = r.V7();
                        m.Parts.Add(new[] { so, bv, nv, si, prim, di, eff });
                    }
                    meshes.Add(m);
                }
                int rootBone = BoneRef();
                byte[] tail = r.Rest(); // model tag + shared resources (effects) - same layout in XNA 4

                // new shared resources: original ones first (so effect indices stay), then VBs, then IBs
                int vbReader = readers.FindIndex(x => ShortReader(x.name) == "VertexBufferReader") + 1;
                int ibReader = readers.FindIndex(x => ShortReader(x.name) == "IndexBufferReader") + 1;
                var extra = new MemoryStream();
                int next = shared;
                var vbKeys = new Dictionary<string, int>();
                var partRefs = new List<int[]>();
                foreach (var m in meshes)
                {
                    int ibRef = 0;
                    foreach (var p in m.Parts)
                    {
                        var d = decls[p[5]];
                        string key = meshes.IndexOf(m) + ":" + p[0] + ":" + p[5];
                        if (!vbKeys.TryGetValue(key, out int vbRef))
                        {
                            int count = (m.Vb.Length - p[0]) / d.Stride;
                            var data = new byte[count * d.Stride];
                            Buffer.BlockCopy(m.Vb, p[0], data, 0, data.Length);
                            for (int v = 0; v < count; v++)
                                for (int e = 0; e < d.Format.Length; e++)
                                {
                                    int at = v * d.Stride + d.Offset[e], sz = VFmtSize(d.Format[e]), sw = VFmtSwap(d.Format[e]);
                                    for (int q = 0; q + sw <= sz; q += sw) Array.Reverse(data, at + q, sw);
                                    if (d.Format[e] == 4) { byte tb = data[at]; data[at] = data[at + 2]; data[at + 2] = tb; } // BGRA -> RGBA
                                }
                            W7(extra, vbReader);
                            WI32(extra, d.Stride); WI32(extra, d.Format.Length);
                            for (int e = 0; e < d.Format.Length; e++)
                            {
                                int f4 = VFmt3to4(d.Format[e]), u4 = VUsage3to4(d.Usage[e]);
                                if (f4 < 0 || u4 < 0) throw new InvalidDataException($"vertex element format {d.Format[e]}/{d.Usage[e]}");
                                WI32(extra, d.Offset[e]); WI32(extra, f4); WI32(extra, u4); WI32(extra, d.Index[e]);
                            }
                            WI32(extra, count); extra.Write(data, 0, data.Length);
                            vbRef = ++next; vbKeys[key] = vbRef;
                        }
                        if (ibRef == 0)
                        {
                            var ib = (byte[])m.Ib.Clone();
                            Swap(ib, m.Ib16 ? 2 : 4);
                            W7(extra, ibReader); extra.WriteByte((byte)(m.Ib16 ? 1 : 0)); WI32(extra, ib.Length); extra.Write(ib, 0, ib.Length);
                            ibRef = ++next;
                        }
                        partRefs.Add(new[] { vbRef, ibRef });
                    }
                }
                newShared = next;

                o.Write(bonesOut.ToArray(), 0, (int)bonesOut.Length);
                WI32(o, meshCount);
                int pi = 0;
                foreach (var m in meshes)
                {
                    WriteStringObj(o, m.Name, readers);
                    WBoneRef(o, m.Bone);
                    o.Write(m.Sphere, 0, 16);
                    W7(o, 0); // mesh tag
                    WI32(o, m.Parts.Count);
                    foreach (var p in m.Parts)
                    {
                        WI32(o, p[1]); WI32(o, p[2]); WI32(o, p[3]); WI32(o, p[4]);
                        W7(o, 0); // part tag
                        W7(o, partRefs[pi][0]); W7(o, partRefs[pi][1]); W7(o, p[6]);
                        pi++;
                    }
                }
                WBoneRef(o, rootBone);
                o.Write(tail, 0, tail.Length);
                extra.Position = 0; extra.CopyTo(o);
                return true;
            }
            catch (Exception ex)
            {
                report.Warnings.Add($"{name}: model conversion failed ({ex.Message})");
                r.P = start;
                return false;
            }
        }

        static void WriteStringObj(Stream s, string str, List<(string name, int ver)> readers)
        {
            if (str == null) { W7(s, 0); return; }
            W7(s, readers.FindIndex(x => ShortReader(x.name) == "StringReader") + 1);
            WStr(s, str);
        }

        static int BE32(byte[] d, int o) => (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3];
        static int BE16(byte[] d, int o) => (d[o] << 8) | d[o + 1];
    }
}
