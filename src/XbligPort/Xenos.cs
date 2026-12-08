// Translates Xbox 360 XNA effects (Xenos GPU microcode inside a big-endian D3D effect container)
// into equivalent HLSL source, which is then compiled for PC with fxc (fx_2_0).
//
// The translation is mechanical: every Xenos ALU/fetch instruction becomes one HLSL statement operating on
// float4 temporaries r0..r63, so the PC shader computes exactly what the Xbox shader did.
// Supported: straight-line shaders (exec/exece/alloc), vector + scalar ALU ops used by the XNA compiler,
// 2D/cube texture fetches, vertex fetches, kill (clip), literal constants. Not supported: loops/branches,
// predication, vertex texture fetch - those effects are reported and left for a hand-written override.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace XbligPort
{
    public sealed class XenosException : Exception { public XenosException(string m) : base(m) { } }

    public static class Xenos
    {
        static uint BE(byte[] b, int o) => (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);
        static ushort BE16(byte[] b, int o) => (ushort)((b[o] << 8) | b[o + 1]);
        static float BEf(byte[] b, int o) { var t = new[] { b[o + 3], b[o + 2], b[o + 1], b[o] }; return BitConverter.ToSingle(t, 0); }
        static uint Bits(uint v, int lo, int n) => (v >> lo) & (uint)((1L << n) - 1);
        static uint Bits(ulong v, int lo, int n) => (uint)((v >> lo) & ((1UL << n) - 1));
        static string F(float f) => f.ToString("R", CultureInfo.InvariantCulture) + (f == Math.Floor(f) && !float.IsInfinity(f) && Math.Abs(f) < 1e7 ? ".0" : "");

        static readonly string[] Vec = { "add", "mul", "max", "min", "seq", "sgt", "sge", "sne", "frc", "trunc", "floor", "mad", "cndeq", "cndge", "cndgt",
            "dp4", "dp3", "dp2add", "cube", "max4", "setp_eq_push", "setp_ne_push", "setp_gt_push", "setp_ge_push",
            "kill_eq", "kill_gt", "kill_ge", "kill_ne", "dst", "maxa" };
        static readonly string[] Sca = { "adds", "adds_prev", "muls", "muls_prev", "muls_prev2", "maxs", "mins", "seqs", "sgts", "sges", "snes", "frcs", "truncs",
            "floors", "exp", "logc", "log", "rcpc", "rcpf", "rcp", "rsqc", "rsqf", "rsq", "maxas", "maxasf", "subs", "subs_prev",
            "setp_eq", "setp_ne", "setp_gt", "setp_ge", "setp_inv", "setp_pop", "setp_clr", "setp_rstr", "kills_eq", "kills_gt",
            "kills_ge", "kills_ne", "kills_one", "sqrt", "op41", "mulsc", "mulsc", "addsc", "addsc", "subsc", "subsc", "sin", "cos", "retain_prev" };

        // ------------------------------------------------------------------------------------------
        // Effect container
        // ------------------------------------------------------------------------------------------
        sealed class TypeDef { public uint Type, Class, Elements, Rows, Cols, ValueOff; public string Name; }
        sealed class Pass { public string Name; public List<(uint op, uint value)> States = new List<(uint, uint)>(); }
        sealed class Technique { public string Name; public List<Pass> Passes = new List<Pass>(); }
        sealed class Resource { public uint Tech, Pass, State, Usage; public byte[] Data; }

        sealed class Effect
        {
            public readonly byte[] B;
            public readonly List<TypeDef> Params = new List<TypeDef>();
            public readonly List<Technique> Techs = new List<Technique>();
            public readonly List<Resource> Res = new List<Resource>();
            /// <summary>Indexed objects (strings and shaders that parameters such as shader arrays point at).</summary>
            public readonly Dictionary<uint, byte[]> Objects = new Dictionary<uint, byte[]>();
            public uint Value(TypeDef t, int i) => U(8 + (int)t.ValueOff + 4 * i);
            uint U(int o) => BE(B, o);
            string Str(uint off)
            {
                int o = 8 + (int)off; int n = (int)U(o);
                int len = 0; while (len < n && B[o + 4 + len] != 0) len++;
                return Encoding.ASCII.GetString(B, o + 4, len);
            }
            TypeDef Td(uint off)
            {
                int o = 8 + (int)off;
                var t = new TypeDef { Type = U(o), Class = U(o + 4), Elements = U(o + 16) };
                uint nameOff = U(o + 8); t.Name = nameOff != 0 ? Str(nameOff) : "";
                if (t.Class <= 3) { t.Cols = U(o + 20); t.Rows = U(o + 24); }
                return t;
            }
            public Effect(byte[] b)
            {
                B = b;
                if (U(0) != 0xFEFF0901) throw new XenosException("not an effect container");
                int p = 8 + (int)U(4);
                uint np = U(p), nt = U(p + 4); p += 16;
                for (int i = 0; i < np; i++)
                {
                    uint to = U(p), vo = U(p + 4), na = U(p + 12); p += 16 + 8 * (int)na;
                    var td = Td(to); td.ValueOff = vo;
                    Params.Add(td);
                }
                for (int i = 0; i < nt; i++)
                {
                    var t = new Technique { Name = Str(U(p)) };
                    uint na = U(p + 4), npass = U(p + 8); p += 12 + 8 * (int)na;
                    for (int k = 0; k < npass; k++)
                    {
                        var ps = new Pass { Name = Str(U(p)) };
                        uint pa = U(p + 4), ns = U(p + 8); p += 12 + 8 * (int)pa;
                        for (int q = 0; q < ns; q++) { ps.States.Add((U(p), U(8 + (int)U(p + 12)))); p += 16; }
                        t.Passes.Add(ps);
                    }
                    Techs.Add(t);
                }
                uint nstr = U(p), nres = U(p + 4); p += 8;
                for (int i = 0; i < nstr; i++)
                {
                    uint id = U(p), sz = U(p + 4);
                    var data = new byte[sz]; Buffer.BlockCopy(B, p + 8, data, 0, (int)sz);
                    Objects[id] = data;
                    p += 8 + (int)((sz + 3) & ~3u);
                }
                for (int i = 0; i < nres; i++)
                {
                    var r = new Resource { Tech = U(p), Pass = U(p + 4), State = U(p + 12), Usage = U(p + 16) };
                    int sz = (int)U(p + 20); p += 24;
                    r.Data = new byte[sz]; Buffer.BlockCopy(B, p, r.Data, 0, sz);
                    p += (sz + 3) & ~3;
                    Res.Add(r);
                }
            }
        }

        // ------------------------------------------------------------------------------------------
        // One shader (Xenos container 102a110x)
        // ------------------------------------------------------------------------------------------
        sealed class Const { public string Name; public int RegSet, Reg, Count, Rows, Cols, Class, Elements; }

        sealed class Shader
        {
            public bool IsPixel;
            public List<Const> Consts = new List<Const>();
            public float[] Literals = new float[0];
            public List<(int usage, int index)> Inputs = new List<(int, int)>();
            public List<(int usage, int index)> Outputs = new List<(int, int)>();
            /// <summary>Semantics the paired pixel shader reads that this vertex shader never writes (emitted as zero).</summary>
            public List<string> ExtraOutputs = new List<string>();
            public List<(bool fetch, uint a, uint b, uint c, string cond, int block)> Instrs = new List<(bool, uint, uint, uint, string, int)>();
            public List<(int block, int target, string cond)> Jumps = new List<(int, int, string)>();
            public int Blocks;

            public Shader(byte[] blob)
            {
                uint magic = BE(blob, 0);
                if (magic != 0x102a1100 && magic != 0x102a1101) throw new XenosException("unknown shader container");
                IsPixel = magic == 0x102a1100;
                int codeOff = (int)BE(blob, 4), infoOff = (int)BE(blob, 24);
                ReadCtab(blob);
                int lit = infoOff != 0 ? (int)BE(blob, infoOff) : 0;
                if (lit > 0)
                {
                    Literals = new float[lit / 4];
                    for (int i = 0; i < Literals.Length; i++) Literals[i] = BEf(blob, codeOff + 4 * i);
                }
                var tbl = new List<uint>();
                for (int q = infoOff; q + 4 <= codeOff; q += 4) tbl.Add(BE(blob, q));
                if (!IsPixel)
                {
                    int k = tbl.IndexOf(0x290) + 1;
                    if (k <= 0) throw new XenosException("vertex shader binding table not found");
                    while (k < tbl.Count && !IsInterp(tbl[k])) { Inputs.Add(((int)((tbl[k] >> 12) & 0xF), 0)); k++; }
                    while (k < tbl.Count && IsInterp(tbl[k])) { Outputs.Add(Interp(tbl[k])); k++; }
                }
                else
                {
                    int k = tbl.FindIndex(w => (w & 0xFFFF00FF) == 0x50 || ((w & 0xFFFF0000) == 0 && (w & 0xFF) == 0xA0));
                    if (k < 0) k = tbl.Count;
                    while (k < tbl.Count && IsInterp(tbl[k])) { Inputs.Add(Interp(tbl[k])); k++; }
                }
                var words = new List<uint>();
                for (int q = codeOff + lit; q + 4 <= blob.Length; q += 4) words.Add(BE(blob, q));
                Decode(words);
            }
            // interpolator entry: low byte = usage(5 texcoord / 10 colour) << 4 | index; bits 16-19 hold a packing offset
            static bool IsInterp(uint w) => (w & 0xFFF00000) == 0 && ((w & 0xF0) == 0x50 || (w & 0xF0) == 0xA0);
            static (int, int) Interp(uint w) => ((int)((w >> 4) & 0xF), (int)(w & 0xF));

            void ReadCtab(byte[] b)
            {
                for (int o = 0; o + 20 < b.Length; o += 4)
                {
                    if (BE(b, o) != 0x1c) continue;
                    uint ver = BE(b, o + 8);
                    if (ver != 0xFFFF0300 && ver != 0xFFFE0300) continue;
                    int n = (int)BE(b, o + 12), off = (int)BE(b, o + 16);
                    for (int k = 0; k < n; k++)
                    {
                        int e = o + off + 20 * k;
                        int nm = (int)BE(b, e); int len = 0; while (b[o + nm + len] != 0) len++;
                        int ti = o + (int)BE(b, e + 12);
                        Consts.Add(new Const
                        {
                            Name = Encoding.ASCII.GetString(b, o + nm, len), RegSet = BE16(b, e + 4), Reg = BE16(b, e + 6), Count = BE16(b, e + 8),
                            Class = BE16(b, ti), Rows = BE16(b, ti + 4), Cols = BE16(b, ti + 6), Elements = BE16(b, ti + 8)
                        });
                    }
                    return;
                }
            }

            void Decode(List<uint> w)
            {
                var cfs = new List<ulong>();
                for (int i = 0; i + 2 < w.Count; i += 3)
                {
                    cfs.Add(w[i] | ((ulong)(w[i + 1] & 0xFFFF) << 32));
                    cfs.Add((w[i + 1] >> 16) | ((ulong)w[i + 2] << 16));
                    if (cfs.Any(c => { uint op = Bits(c, 44, 4); return op == 2 || op == 4 || op == 6 || op == 14; })) break;
                }
                Blocks = cfs.Count;
                for (int bi = 0; bi < cfs.Count; bi++)
                {
                    ulong cf = cfs[bi];
                    uint op = Bits(cf, 44, 4);
                    if (op == 0 || op == 12 || op == 15) continue;    // nop, alloc, mark_vs_fetch_done
                    if (op == 11)                                      // conditional / unconditional jump
                    {
                        int target = (int)Bits(cf, 0, 13);
                        if (target <= bi) throw new XenosException("backward jump (loop) not supported");
                        string jc;
                        if (Bits(cf, 13, 1) != 0) jc = "true";
                        else if (Bits(cf, 14, 1) != 0) jc = Bits(cf, 42, 1) != 0 ? "p0" : "!p0";
                        else
                        {
                            int baddr = (int)Bits(cf, 34, 8);
                            var bc = Consts.FirstOrDefault(c => c.RegSet == 0 && baddr >= c.Reg && baddr < c.Reg + Math.Max(1, c.Count));
                            if (bc == null) throw new XenosException($"jump on unnamed bool b{baddr}");
                            string bn = bc.Count > 1 ? $"{bc.Name}[{baddr - bc.Reg}]" : bc.Name;
                            jc = Bits(cf, 42, 1) != 0 ? bn : $"!{bn}";
                        }
                        Jumps.Add((bi, target, jc));
                        continue;
                    }
                    string cond = null;
                    switch (op)
                    {
                        case 1: case 2: break;                                        // exec / exec_end
                        case 3: case 4:                                              // exec if bool constant
                            {
                                int addr = (int)Bits(cf, 34, 8);
                                var bc = Consts.FirstOrDefault(c => c.RegSet == 0 && addr >= c.Reg && addr < c.Reg + Math.Max(1, c.Count));
                                if (bc == null) throw new XenosException($"conditional exec on unnamed bool b{addr}");
                                string bn = bc.Count > 1 ? $"{bc.Name}[{addr - bc.Reg}]" : bc.Name;
                                cond = Bits(cf, 42, 1) != 0 ? bn : $"!{bn}";
                                break;
                            }
                        case 5: case 6: case 13: case 14: cond = Bits(cf, 42, 1) != 0 ? "p0" : "!p0"; break; // exec if predicate
                        default: throw new XenosException($"control flow op {op} (branches/loops) not supported");
                    }
                    int addr0 = (int)Bits(cf, 0, 12), cnt = (int)Bits(cf, 12, 3); uint seq = Bits(cf, 16, 12);
                    for (int k = 0; k < cnt; k++)
                    {
                        int o = (addr0 + k) * 3;
                        if (o + 2 >= w.Count) throw new XenosException("instruction address out of range");
                        Instrs.Add((((seq >> (2 * k)) & 1) != 0, w[o], w[o + 1], w[o + 2], cond, bi));
                    }
                }
            }
        }

        // ------------------------------------------------------------------------------------------
        // HLSL generation
        // ------------------------------------------------------------------------------------------
        static readonly Dictionary<int, string> InSem = new Dictionary<int, string>
        { [0] = "POSITION", [1] = "BLENDWEIGHT", [2] = "BLENDINDICES", [3] = "NORMAL", [4] = "PSIZE", [5] = "TEXCOORD", [6] = "TANGENT", [7] = "BINORMAL", [8] = "TESSFACTOR", [10] = "COLOR", [11] = "FOG", [12] = "DEPTH", [13] = "SAMPLE" };
        /// <summary>
        /// PC shader linkage needs every pixel shader input to be written by the vertex shader. The Xbox
        /// compiler sometimes packs values (fog into another interpolator's w), leaving the pixel shader
        /// reading an interpolator the vertex shader never exports; on the Xbox that read gave zero, so do the same.
        /// </summary>
        static void MatchLinkage(Shader vs, Shader ps)
        {
            if (vs == null || ps == null || vs.IsPixel || !ps.IsPixel) return;
            var outs = new HashSet<string>(vs.Outputs.Select(OutSem));
            foreach (var i in ps.Inputs) { string sem = OutSem(i); if (!outs.Contains(sem) && !vs.ExtraOutputs.Contains(sem)) vs.ExtraOutputs.Add(sem); }
        }

        static string OutSem((int usage, int index) s) => (s.usage == 10 ? "COLOR" : "TEXCOORD") + s.index;

        static string Swz(uint s) { var c = new char[4]; for (int i = 0; i < 4; i++) c[i] = "xyzw"[(int)(((s >> (2 * i)) + i) & 3)]; return new string(c); }

        [ThreadStatic] static Dictionary<string, TypeDef> ParamInfo;

        static string ConstExpr(Shader sh, int idx, string rel = null)
        {
            foreach (var c in sh.Consts)
            {
                if (c.RegSet != 2) continue;
                int span = Math.Max(c.Count, 1);
                if (idx < c.Reg || idx >= c.Reg + span) continue;
                int k = idx - c.Reg;
                if (rel != null) return DynConst(c, $"({k} + {rel})");
                TypeDef td = null; ParamInfo?.TryGetValue(c.Name, out td);
                bool isArr = (td != null && td.Elements > 0) || c.Elements > 1;
                int rows = td != null && td.Class <= 3 ? (int)td.Rows : c.Rows, cols = td != null && td.Class <= 3 ? (int)td.Cols : c.Cols;
                int cls = td != null && td.Class <= 3 ? (int)td.Class : c.Class;
                if (cls == 2 || cls == 3) // matrix
                {
                    int perEl = cls == 3 ? cols : rows; // registers per matrix element
                    int el = perEl > 0 ? k / perEl : 0, r = perEl > 0 ? k % perEl : 0;
                    string m = c.Name + (isArr ? $"[{el}]" : "");
                    if (cls == 3) // column-major: register = column
                        return "float4(" + string.Join(",", Enumerable.Range(0, 4).Select(i => i < rows ? $"{m}[{i}][{r}]" : "0")) + ")";
                    return cols == 4 ? $"{m}[{r}]" : $"float4({m}[{r}]{Pad(cols)})";
                }
                string v = isArr ? $"{c.Name}[{k}]" : c.Name;
                if (td != null && td.Type == 1) v = $"float{Math.Max(1, cols)}({v})";
                if (cls == 0) return $"float4({v}{Pad(1)})";
                return cols >= 4 ? v : $"float4({v}{Pad(cols)})";
            }
            if (sh.Literals.Length >= 4)
            {
                int nv = sh.Literals.Length / 4, first = 256 - nv;
                if (idx >= first)
                {
                    int b = (idx - first) * 4;
                    return "float4(" + string.Join(",", Enumerable.Range(0, 4).Select(i => F(sh.Literals[b + i]))) + ")";
                }
            }
            throw new XenosException($"constant c{idx} has no name");
        }
        /// <summary>Constant register read with a run-time index (Xbox a0-relative addressing).</summary>
        static string DynConst(Const c, string k)
        {
            TypeDef td = null; ParamInfo?.TryGetValue(c.Name, out td);
            bool isArr = (td != null && td.Elements > 0) || c.Elements > 1;
            int rows = td != null && td.Class <= 3 ? (int)td.Rows : c.Rows, cols = td != null && td.Class <= 3 ? (int)td.Cols : c.Cols;
            int cls = td != null && td.Class <= 3 ? (int)td.Class : c.Class;
            if (cls == 2 || cls == 3)
            {
                int perEl = cls == 3 ? cols : rows;
                string m = isArr ? $"{c.Name}[{k} / {perEl}]" : c.Name;
                string r = $"({k} % {perEl})";
                if (cls == 3) return "float4(" + string.Join(",", Enumerable.Range(0, 4).Select(i => i < rows ? $"{m}[{i}][{r}]" : "0")) + ")";
                return cols == 4 ? $"{m}[{r}]" : $"float4({m}[{r}]{Pad(cols)})";
            }
            if (!isArr) throw new XenosException($"relative addressing into non-array constant {c.Name}");
            string v = $"{c.Name}[{k}]";
            if (cls == 0) return $"float4({v}{Pad(1)})";
            return cols >= 4 ? v : $"float4({v}{Pad(cols)})";
        }

        static string Pad(int cols) => cols >= 4 ? "" : "," + string.Join(",", Enumerable.Repeat("0", 4 - Math.Max(cols, 1)));

        [ThreadStatic] static HashSet<int> MissingSamplers;

        static string Translate(Shader sh, string fname, Dictionary<int, string> samplers, out string outStruct)
        {
            var L = new StringBuilder();
            outStruct = null;
            L.AppendLine("    float4 " + string.Join(", ", Enumerable.Range(0, 64).Select(i => $"r{i} = 0")) + ";");
            L.AppendLine("    float ps = 0; float3 cubedir = 0; bool p0 = false; int a0 = 0; float3 gradH = 0, gradV = 0; float texlod = 0;");
            var args = new List<string>();
            var exports = new SortedSet<int>();
            if (sh.IsPixel)
            {
                for (int k = 0; k < sh.Inputs.Count; k++) { args.Add($"float4 i{k} : {OutSem(sh.Inputs[k])}"); L.AppendLine($"    r{k} = i{k};"); }
                L.AppendLine("    float4 oC0 = 0;");
            }
            else
            {
                var seen = new Dictionary<int, int>();
                for (int k = 0; k < sh.Inputs.Count; k++)
                {
                    int u = sh.Inputs[k].usage;
                    if (!InSem.TryGetValue(u, out string sem)) throw new XenosException($"vertex input usage {u}");
                    seen.TryGetValue(u, out int idx); seen[u] = idx + 1;
                    args.Add($"float4 v{k} : {sem}{idx}");
                }
                L.AppendLine($"    {fname}_Out o = ({fname}_Out)0;");
            }
            int fetchN = 0;
            bool hasCube = sh.Instrs.Any(i => !i.fetch && Vec[Bits(i.c, 24, 5)] == "cube");
            string relNext0 = null, relNext1 = null; int constSlot = 0;
            string Src(uint reg, uint temp, uint s, uint neg, uint absc)
            {
                string r;
                if (temp != 0) { r = $"r{reg & 0x3F}"; if ((reg & 0x80) != 0) r = $"abs({r})"; }
                else
                {
                    string rel = constSlot++ == 0 ? relNext0 : relNext1;
                    r = ConstExpr(sh, (int)reg, rel); if (absc != 0) r = $"abs({r})";
                }
                string e = $"({r}).{Swz(s)}";
                return neg != 0 ? $"(-{e})" : e;
            }
            string Dest(uint exp, uint d)
            {
                if (exp == 0) return $"r{d}";
                if (sh.IsPixel) { if (d != 0) throw new XenosException($"pixel shader export {d} (MRT/depth) not supported"); return "oC0"; }
                if (d == 62) return "o.pos";
                if (d == 63) return "o.psize";
                if (d >= 16) throw new XenosException($"vertex export {d}");
                exports.Add((int)d); return $"o.t{d}";
            }
            bool jumps = sh.Jumps.Count > 0;
            if (jumps) L.AppendLine("    int jt = 0;   // control-flow target: blocks before it are skipped (forward jumps only)");
            int curBlock = -1;
            void CloseBlock()
            {
                if (curBlock < 0) return;
                if (jumps) L.AppendLine("    }");
                foreach (var j in sh.Jumps.Where(j => j.block == curBlock)) L.AppendLine($"    if (jt <= {j.block} && ({j.cond})) jt = {j.target};");
            }
            var items = sh.Instrs.Select(i => (i, isJump: false)).ToList();
            foreach (var j in sh.Jumps) if (!sh.Instrs.Any(i => i.block == j.block)) items.Add(((false, 0u, 0u, 0u, (string)null, j.block), true));
            items = items.OrderBy(x => x.i.block).ToList();
            foreach (var (item, isJump) in items)
            {
                var (fetch, a, b, c, cfCond, blk) = item;
                if (blk != curBlock)
                {
                    CloseBlock(); curBlock = blk;
                    if (jumps) L.AppendLine($"    [flatten] if (jt <= {blk}) {{");
                }
                if (isJump) continue;
                string cond = cfCond;
                void AddCond(string x) { cond = cond == null ? x : $"({cond}) && ({x})"; }
                if (fetch)
                {
                    if (Bits(b, 31, 1) != 0 && Bits(a, 0, 5) != 0) AddCond(Bits(c, 31, 1) != 0 ? "p0" : "!p0");
                    uint fop = Bits(a, 0, 5), srcr = Bits(a, 5, 6), dst = Bits(a, 12, 6), ci = Bits(a, 20, 5);
                    string ds = new string(Enumerable.Range(0, 4).Select(j => "xyzw01?_"[(int)Bits(b, 3 * j, 3)]).ToArray());
                    if (fop == 0)
                    {
                        if (sh.IsPixel) throw new XenosException("vertex fetch in pixel shader");
                        if (fetchN >= sh.Inputs.Count) throw new XenosException("more vertex fetches than declared inputs");
                        string v = $"v{fetchN++}";
                        for (int j = 0; j < 4; j++)
                        {
                            char ch = ds[j];
                            if ("xyzw".IndexOf(ch) >= 0) L.AppendLine($"    r{dst}.{"xyzw"[j]} = {v}.{ch};");
                            else if (ch == '0' || ch == '1') L.AppendLine($"    r{dst}.{"xyzw"[j]} = {ch};");
                        }
                        continue;
                    }
                    uint sswz = Bits(a, 26, 6);
                    string ss = new string(Enumerable.Range(0, 3).Select(j => "xyzw"[(int)Bits(sswz, 2 * j, 2)]).ToArray());
                    if (fop == 18 || fop == 24 || fop == 25 || fop == 26)
                    {
                        if (!sh.IsPixel) throw new XenosException("gradient/LOD fetch op in vertex shader");
                        if (cond != null) L.AppendLine($"    [flatten] if ({cond})");
                        if (fop == 18) // getTextureGradients: (ddx(u), ddy(u), ddx(v), ddy(v))
                        {
                            L.AppendLine($"    {{ float4 t = float4(ddx(r{srcr}.{ss[0]}), ddy(r{srcr}.{ss[0]}), ddx(r{srcr}.{ss[1]}), ddy(r{srcr}.{ss[1]}));");
                            for (int j = 0; j < 4; j++)
                            {
                                char ch = ds[j];
                                if ("xyzw".IndexOf(ch) >= 0) L.AppendLine($"      r{dst}.{"xyzw"[j]} = t.{ch};");
                                else if (ch == '0' || ch == '1') L.AppendLine($"      r{dst}.{"xyzw"[j]} = {ch};");
                            }
                            L.AppendLine("    }");
                        }
                        else if (fop == 24) L.AppendLine($"    texlod = r{srcr}.{ss[0]};");
                        else if (fop == 25) L.AppendLine($"    gradH = r{srcr}.{ss};");
                        else L.AppendLine($"    gradV = r{srcr}.{ss};");
                        continue;
                    }
                    if (fop != 1) throw new XenosException($"fetch op {fop} not supported");
                    if (!sh.IsPixel) throw new XenosException("vertex texture fetch not supported");
                    if (!samplers.TryGetValue((int)ci, out string samp)) { samp = $"__s{ci}"; MissingSamplers.Add((int)ci); }
                    bool cube = hasCube && ss[2] != ss[0] && ss[2] != ss[1];
                    string uv = $"r{srcr}.{ss.Substring(0, 2)}";
                    string tf;
                    bool regGrad = Bits(c, 0, 1) != 0, regLod = Bits(b, 29, 1) != 0;
                    if (cube) tf = regLod ? $"texCUBElod({samp}, float4(cubedir, texlod))" : regGrad ? $"texCUBEgrad({samp}, cubedir, gradH, gradV)" : $"texCUBE({samp}, cubedir)";
                    else if (regLod) tf = $"tex2Dlod({samp}, float4({uv}, 0, texlod))";
                    else if (regGrad) tf = $"tex2Dgrad({samp}, {uv}, gradH.xy, gradV.xy)";
                    else tf = $"tex2D({samp}, {uv})";
                    if (Bits(c, 16, 15) != 0) L.AppendLine("    // note: texel offset on this fetch was ignored");
                    if (cond != null) L.AppendLine($"    [flatten] if ({cond})");
                    L.AppendLine($"    {{ float4 t = {tf};");
                    for (int j = 0; j < 4; j++)
                    {
                        char ch = ds[j];
                        if ("xyzw".IndexOf(ch) >= 0) L.AppendLine($"      r{dst}.{"xyzw"[j]} = t.{ch};");
                        else if (ch == '0' || ch == '1') L.AppendLine($"      r{dst}.{"xyzw"[j]} = {ch};");
                    }
                    L.AppendLine("    }");
                    continue;
                }
                uint vd = Bits(a, 0, 6), sd = Bits(a, 8, 6), absc = Bits(a, 7, 1), exp = Bits(a, 15, 1);
                uint vm = Bits(a, 16, 4), sm = Bits(a, 20, 4), vcl = Bits(a, 24, 1), scl = Bits(a, 25, 1), sop = Bits(a, 26, 6);
                uint s3s = Bits(b, 0, 8), s2s = Bits(b, 8, 8), s1s = Bits(b, 16, 8);
                uint n3 = Bits(b, 24, 1), n2 = Bits(b, 25, 1), n1 = Bits(b, 26, 1);
                if (Bits(b, 28, 1) != 0) AddCond(Bits(b, 27, 1) != 0 ? "p0" : "!p0");
                {
                    // constant relative addressing: bit 31 = const slot 0, bit 30 = const slot 1; bit 29 = use a0 (else loop counter)
                    string relKind = Bits(b, 29, 1) != 0 ? "a0" : null;
                    if ((Bits(b, 31, 1) != 0 || Bits(b, 30, 1) != 0) && relKind == null) throw new XenosException("loop-relative constant addressing not supported");
                    relNext0 = Bits(b, 31, 1) != 0 ? relKind : null;
                    relNext1 = Bits(b, 30, 1) != 0 ? relKind : null;
                    constSlot = 0;
                }
                var pre = new StringBuilder();   // statements that must run before the result block (clip, setp)
                uint s3r = Bits(c, 0, 8), s2r = Bits(c, 8, 8), s1r = Bits(c, 16, 8);
                uint vop = Bits(c, 24, 5), s3t = Bits(c, 29, 1), s2t = Bits(c, 30, 1), s1t = Bits(c, 31, 1);
                string vname = vop < Vec.Length ? Vec[vop] : "v" + vop;
                string S1 = null, S2 = null, S3 = null;
                string vexpr = null;
                if (vm != 0 || vname.StartsWith("kill") || vname == "cube" || vname.StartsWith("setp"))
                {
                    S1 = Src(s1r, s1t, s1s, n1, absc); S2 = Src(s2r, s2t, s2s, n2, absc);
                    switch (vname)
                    {
                        case "add": vexpr = $"{S1} + {S2}"; break;
                        case "mul": vexpr = $"{S1} * {S2}"; break;
                        case "max": vexpr = $"max({S1}, {S2})"; break;
                        case "min": vexpr = $"min({S1}, {S2})"; break;
                        case "mad": S3 = Src(s3r, s3t, s3s, n3, absc); vexpr = $"{S1} * {S2} + {S3}"; break;
                        case "dp4": vexpr = $"dot({S1}, {S2}).xxxx"; break;
                        case "dp3": vexpr = $"dot(({S1}).xyz, ({S2}).xyz).xxxx"; break;
                        case "dp2add": S3 = Src(s3r, s3t, s3s, n3, absc); vexpr = $"(dot(({S1}).xy, ({S2}).xy) + ({S3}).x).xxxx"; break;
                        case "seq": vexpr = $"float4({S1} == {S2})"; break;
                        case "sgt": vexpr = $"float4({S1} > {S2})"; break;
                        case "sge": vexpr = $"float4({S1} >= {S2})"; break;
                        case "sne": vexpr = $"float4({S1} != {S2})"; break;
                        case "frc": vexpr = $"frac({S1})"; break;
                        case "trunc": vexpr = $"trunc({S1})"; break;
                        case "floor": vexpr = $"floor({S1})"; break;
                        case "cndeq": S3 = Src(s3r, s3t, s3s, n3, absc); vexpr = $"(({S1}) == 0 ? {S2} : {S3})"; break;
                        case "cndge": S3 = Src(s3r, s3t, s3s, n3, absc); vexpr = $"(({S1}) >= 0 ? {S2} : {S3})"; break;
                        case "cndgt": S3 = Src(s3r, s3t, s3s, n3, absc); vexpr = $"(({S1}) > 0 ? {S2} : {S3})"; break;
                        case "max4": vexpr = $"max(max(({S1}).x, ({S1}).y), max(({S1}).z, ({S1}).w)).xxxx"; break;
                        case "cube": pre.AppendLine($"      cubedir = float3(({S1}).z, ({S1}).w, ({S1}).x);"); break;
                        case "kill_eq": pre.AppendLine($"      clip(any({S1} == {S2}) ? -1 : 1);"); break;
                        case "kill_gt": pre.AppendLine($"      clip(any({S1} > {S2}) ? -1 : 1);"); break;
                        case "kill_ge": pre.AppendLine($"      clip(any({S1} >= {S2}) ? -1 : 1);"); break;
                        case "kill_ne": pre.AppendLine($"      clip(any({S1} != {S2}) ? -1 : 1);"); break;
                        case "setp_eq_push": vexpr = $"((({S1}).x == 0 && ({S2}).x == 0) ? 0 : ({S1}).x + 1).xxxx"; pre.AppendLine($"      bool np = ({S1}).w == 0 && ({S2}).w == 0;"); break;
                        case "setp_ne_push": vexpr = $"((({S1}).x != 0 && ({S2}).x == 0) ? 0 : ({S1}).x + 1).xxxx"; pre.AppendLine($"      bool np = ({S1}).w != 0 && ({S2}).w == 0;"); break;
                        case "setp_gt_push": vexpr = $"((({S1}).x > 0 && ({S2}).x == 0) ? 0 : ({S1}).x + 1).xxxx"; pre.AppendLine($"      bool np = ({S1}).w > 0 && ({S2}).w == 0;"); break;
                        case "setp_ge_push": vexpr = $"((({S1}).x >= 0 && ({S2}).x == 0) ? 0 : ({S1}).x + 1).xxxx"; pre.AppendLine($"      bool np = ({S1}).w >= 0 && ({S2}).w == 0;"); break;
                        default: throw new XenosException($"vector op {vname} not supported");
                    }
                    if (vname == "cube" || vname.StartsWith("kill")) vexpr = null;
                }
                string sname = sop < Sca.Length ? Sca[sop] : "s" + sop;
                string sexpr = null;
                if (!(sname == "retain_prev" && sm == 0))
                {
                    string ca = "xyzw"[(int)(s3s & 3)].ToString(), cb = "xyzw"[(int)(((s3s >> 6) + 3) & 3)].ToString();
                    string neg = n3 != 0 ? "-" : "";
                    string scalarRel = (s1t == 0 || s2t == 0) ? relNext1 : relNext0;
                    if (sop >= 42 && sop <= 47)
                    {
                        uint reg2 = (sop & 1) | (s3s & 0x3C) | (s3t << 1);
                        string K = $"({neg}{ConstExpr(sh, (int)s3r, scalarRel)}.{cb})", T = $"({neg}r{reg2}.{ca})"; // src3 negate applies to both operands
                        sexpr = sname == "mulsc" ? $"{K} * {T}" : sname == "addsc" ? $"{K} + {T}" : $"{K} - {T}";
                    }
                    else
                    {
                        string bas = s3t != 0 ? $"r{s3r & 0x3F}" : ConstExpr(sh, (int)s3r, scalarRel);
                        if (s3t != 0 && (s3r & 0x80) != 0) bas = $"abs({bas})";
                        else if (s3t == 0 && absc != 0) bas = $"abs({bas})";
                        string A = $"({neg}({bas}).{ca})", B = $"({neg}({bas}).{cb})";
                        switch (sname)
                        {
                            case "adds": sexpr = $"{A} + {B}"; break;
                            case "adds_prev": sexpr = $"{A} + ps"; break;
                            case "muls": sexpr = $"{A} * {B}"; break;
                            case "muls_prev": case "muls_prev2": sexpr = $"{A} * ps"; break;
                            case "maxs": sexpr = $"max({A}, {B})"; break;
                            case "mins": sexpr = $"min({A}, {B})"; break;
                            case "seqs": sexpr = $"float({A} == 0)"; break;
                            case "sgts": sexpr = $"float({A} > 0)"; break;
                            case "sges": sexpr = $"float({A} >= 0)"; break;
                            case "snes": sexpr = $"float({A} != 0)"; break;
                            case "frcs": sexpr = $"frac({A})"; break;
                            case "truncs": sexpr = $"trunc({A})"; break;
                            case "floors": sexpr = $"floor({A})"; break;
                            case "exp": sexpr = $"exp2({A})"; break;
                            case "logc": case "log": sexpr = $"log2({A})"; break;
                            case "rcpc": case "rcpf": case "rcp": sexpr = $"(1.0 / {A})"; break;
                            case "rsqc": case "rsqf": case "rsq": sexpr = $"rsqrt({A})"; break;
                            case "subs": sexpr = $"{A} - {B}"; break;
                            case "subs_prev": sexpr = $"{A} - ps"; break;
                            case "sqrt": sexpr = $"sqrt({A})"; break;
                            case "sin": sexpr = $"sin({A})"; break;
                            case "cos": sexpr = $"cos({A})"; break;
                            case "retain_prev": sexpr = "ps"; break;
                            case "maxas": sexpr = $"max({A}, {B})"; pre.AppendLine($"      int na = (int)clamp(floor(max({A}, {B}) + 0.5), -256, 255);"); break;
                            case "maxasf": sexpr = $"max({A}, {B})"; pre.AppendLine($"      int na = (int)clamp(floor(max({A}, {B})), -256, 255);"); break;
                            case "kills_eq": pre.AppendLine($"      clip({A} == 0 ? -1 : 1);"); sexpr = $"float({A} == 0)"; break;
                            case "kills_gt": pre.AppendLine($"      clip({A} > 0 ? -1 : 1);"); sexpr = $"float({A} > 0)"; break;
                            case "kills_ge": pre.AppendLine($"      clip({A} >= 0 ? -1 : 1);"); sexpr = $"float({A} >= 0)"; break;
                            case "kills_ne": pre.AppendLine($"      clip({A} != 0 ? -1 : 1);"); sexpr = $"float({A} != 0)"; break;
                            case "kills_one": pre.AppendLine($"      clip({A} == 1 ? -1 : 1);"); sexpr = $"float({A} == 1)"; break;
                            case "setp_eq": pre.AppendLine($"      bool sp = {A} == 0;"); sexpr = "(sp ? 0.0 : 1.0)"; break;
                            case "setp_ne": pre.AppendLine($"      bool sp = {A} != 0;"); sexpr = "(sp ? 0.0 : 1.0)"; break;
                            case "setp_gt": pre.AppendLine($"      bool sp = {A} > 0;"); sexpr = "(sp ? 0.0 : 1.0)"; break;
                            case "setp_ge": pre.AppendLine($"      bool sp = {A} >= 0;"); sexpr = "(sp ? 0.0 : 1.0)"; break;
                            case "setp_inv": pre.AppendLine($"      bool sp = {A} == 1;"); sexpr = $"(sp ? 0.0 : ({A} == 0 ? 1.0 : {A}))"; break;
                            case "setp_pop": pre.AppendLine($"      bool sp = {A} - 1 <= 0;"); sexpr = $"(sp ? 0.0 : {A} - 1)"; break;
                            case "setp_clr": pre.AppendLine("      bool sp = false;"); sexpr = "3.402823e38"; break;
                            case "setp_rstr": pre.AppendLine($"      bool sp = {A} == 0;"); sexpr = $"{A}"; break;
                            default: throw new XenosException($"scalar op {sname} not supported");
                        }
                    }
                    if (scl != 0) sexpr = $"saturate({sexpr})";
                }
                if (vexpr != null && vcl != 0) vexpr = $"saturate({vexpr})";
                if (cond != null) L.AppendLine($"    [flatten] if ({cond})");
                L.AppendLine("    {");
                L.Append(pre);
                if (vexpr != null && vm != 0) L.AppendLine($"      float4 vr = {vexpr};");
                if (sexpr != null) L.AppendLine($"      float sr = {sexpr};");
                // Exports: a component in both write masks is the constant 1 (how "float4(c, 1)" is
                // compiled); otherwise the vector and scalar results each fill their own components.
                uint one = exp != 0 ? (vm & sm) : 0u;
                if (one != 0) { vm &= ~one; sm &= ~one; }
                if (vexpr != null && vm != 0)
                {
                    string m = Mask(vm);
                    L.AppendLine($"      {Dest(exp, vd)}.{m} = vr.{m};");
                }
                if (one != 0) { string m = Mask(one); L.AppendLine($"      {Dest(exp, vd)}.{m} = {(m.Length == 1 ? "1" : $"(float{m.Length})1")};"); }
                if (sexpr != null)
                {
                    // An exporting ALU instruction sends both results to the vector destination's export
                    // register (e.g. colour.rgb from the vector unit, alpha from the scalar unit).
                    if (sm != 0) { string m = Mask(sm); L.AppendLine($"      {Dest(exp, exp != 0 ? vd : sd)}.{m} = sr.{new string('x', m.Length)};"); }
                    L.AppendLine("      ps = sr;");
                }
                string preS = pre.ToString();
                if (preS.Contains("bool sp")) L.AppendLine("      p0 = sp;");
                if (preS.Contains("bool np")) L.AppendLine("      p0 = np;");
                if (preS.Contains("int na")) L.AppendLine("      a0 = na;");
                L.AppendLine("    }");
            }
            CloseBlock();
            string head;
            if (sh.IsPixel)
            {
                L.AppendLine("    return oC0;");
                head = $"float4 {fname}({string.Join(", ", args)}) : COLOR0\n{{";
            }
            else
            {
                L.AppendLine("    return o;");
                var st = new StringBuilder();
                st.Append($"struct {fname}_Out {{ float4 pos : POSITION0; ");
                for (int k = 0; k < 16; k++)
                    if (exports.Contains(k) && k < sh.Outputs.Count) st.Append($"float4 t{k} : {OutSem(sh.Outputs[k])}; ");
                    else if (exports.Contains(k)) st.Append($"float4 t{k} : TEXCOORD{k}; ");
                var written = new HashSet<string>();
                for (int k = 0; k < 16; k++)
                    if (exports.Contains(k)) written.Add(k < sh.Outputs.Count ? OutSem(sh.Outputs[k]) : "TEXCOORD" + k);
                int x = 0;
                // outputs the shader declares but never writes still have to exist for the pixel shader (zero)
                for (int k = 0; k < sh.Outputs.Count; k++) { string sem = OutSem(sh.Outputs[k]); if (written.Add(sem)) st.Append($"float4 x{x++} : {sem}; "); }
                foreach (var sem in sh.ExtraOutputs) if (written.Add(sem)) st.Append($"float4 x{x++} : {sem}; ");
                if (L.ToString().Contains("o.psize")) st.Append("float4 psize : PSIZE0; ");
                st.Append("};");
                outStruct = st.ToString();
                head = $"{fname}_Out {fname}({string.Join(", ", args)})\n{{";
            }
            return head + "\n" + L + "}\n";
        }
        static string Mask(uint m) => new string(Enumerable.Range(0, 4).Where(i => ((m >> i) & 1) != 0).Select(i => "xyzw"[i]).ToArray());

        static string Ident(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s) sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
            if (sb.Length == 0 || char.IsDigit(sb[0])) sb.Insert(0, '_');
            return sb.ToString();
        }

        /// <summary>Translates an Xbox effect (inner fe ff 09 01 container, or the XNA 4 bcf00bcf wrapper) to HLSL source.</summary>
        public static string ToHlsl(byte[] effectBytes, List<string> notes)
        {
            byte[] fx = effectBytes;
            if (BE(fx, 0) == 0xBCF00BCF)
            {
                int k = -1;
                for (int i = 4; i + 4 <= fx.Length; i++) if (BE(fx, i) == 0xFEFF0901) { k = i; break; }
                if (k < 0) throw new XenosException("XNA 4 effect wrapper without effect");
                fx = fx.Skip(k).ToArray();
            }
            var e = new Effect(fx);
            var sb = new StringBuilder();
            sb.AppendLine("// Automatically translated from Xbox 360 shader microcode by XbligPort.");
            sb.AppendLine("// To customise, copy this file to XbligPort\\shaders\\<game title>\\<same path>.fx and edit it there.");
            sb.AppendLine();

            // translate shaders first, collecting per-shader constant info
            var shaders = new Dictionary<(uint tech, uint pass, uint state), Shader>();
            foreach (var r in e.Res.Where(r => r.Usage == 0 && r.Data.Length >= 32 && (BE(r.Data, 0) & 0xFFFFFFFE) == 0x102a1100))
                shaders[(r.Tech, r.Pass, r.State)] = new Shader(r.Data);
            // A Xenos pixel shader receives every interpolator its vertex shader exports, in r0..rN-1. When the
            // pixel shader's own table lists fewer (some compilers leave entries out), take the rest from the VS.
            foreach (var kv in shaders.Where(k => k.Value.IsPixel).ToList())
            {
                var vs = shaders.Where(k => !k.Value.IsPixel && k.Key.tech == kv.Key.tech && k.Key.pass == kv.Key.pass).Select(k => k.Value).FirstOrDefault();
                var ps = kv.Value;
                if (vs == null || ps.Inputs.Count >= vs.Outputs.Count) continue;
                bool prefixMatches = true;
                for (int i = 0; i < ps.Inputs.Count; i++) if (ps.Inputs[i] != vs.Outputs[i]) prefixMatches = false;
                if (!prefixMatches) continue;
                for (int i = ps.Inputs.Count; i < vs.Outputs.Count; i++) ps.Inputs.Add(vs.Outputs[i]);
            }
            // sampler -> texture names (string resources attached to sampler parameters)
            var samplerTexture = new Dictionary<string, string>();
            foreach (var r in e.Res.Where(r => r.Usage == 1 && r.Tech == 0xFFFFFFFF && r.Pass < e.Params.Count))
            {
                string s = Encoding.ASCII.GetString(r.Data).TrimEnd('\0');
                samplerTexture[e.Params[(int)r.Pass].Name] = s;
            }
            // constant/sampler declarations: effect parameters, typed from the effect's own type info
            var declared = new HashSet<string>();
            var samplerReg = new Dictionary<string, int>();
            foreach (var sh in shaders.Values) foreach (var c in sh.Consts) if (c.RegSet == 3) samplerReg[c.Name] = c.Reg;
            var matrixClass = new Dictionary<string, int>();
            foreach (var sh in shaders.Values) foreach (var c in sh.Consts) if (c.RegSet == 2 && (c.Class == 2 || c.Class == 3)) matrixClass[c.Name] = c.Class;
            DeclareParams(e, sb, samplerTexture, samplerReg, declared, notes);
            // anything a shader references that wasn't a top-level parameter (rare)
            foreach (var sh in shaders.Values)
                foreach (var c in sh.Consts.Where(c => !declared.Contains(c.Name)))
                {
                    declared.Add(c.Name);
                    if (c.RegSet == 3) sb.AppendLine($"sampler {c.Name} : register(s{c.Reg});");
                    else if (c.Class == 2 || c.Class == 3) sb.AppendLine($"{(c.Class == 2 ? "row_major " : "")}float{c.Rows}x{c.Cols} {c.Name};");
                    else sb.AppendLine($"float{Math.Max(1, c.Cols)} {c.Name};");
                }
            sb.AppendLine();

            MissingSamplers = new HashSet<int>();
            ParamInfo = new Dictionary<string, TypeDef>();
            foreach (var p in e.Params) if (!string.IsNullOrEmpty(p.Name)) ParamInfo[p.Name] = p;
            foreach (var kv in shaders.Where(k => k.Value.IsPixel))
                MatchLinkage(shaders.Where(k => !k.Value.IsPixel && k.Key.tech == kv.Key.tech && k.Key.pass == kv.Key.pass).Select(k => k.Value).FirstOrDefault(), kv.Value);
            var funcs = new StringBuilder();
            var names = new Dictionary<(uint, uint, uint), string>();
            int n = 0;
            foreach (var kv in shaders.OrderBy(k => k.Key.tech).ThenBy(k => k.Key.pass).ThenBy(k => k.Key.state))
            {
                var sh = kv.Value;
                string fname = (sh.IsPixel ? "PS_" : "VS_") + Ident(e.Techs[(int)kv.Key.tech].Name) + "_" + (n++);
                var samplers = sh.Consts.Where(c => c.RegSet == 3).GroupBy(c => c.Reg).ToDictionary(g => g.Key, g => g.First().Name);
                string code = Translate(sh, fname, samplers, out string st);
                if (st != null) funcs.AppendLine(st);
                funcs.AppendLine(code);
                names[kv.Key] = fname;
            }
            // Shader arrays (VertexShader VSArray[n] = { ... }), chosen in a pass by an index expression such as
            // VSArray[ShaderIndex] - the layout of XNA's BasicEffect sample and of FNA's own stock effects.
            var arrayDecls = new StringBuilder();
            var arrays = e.Params.Where(q => (q.Type == 15 || q.Type == 16) && q.Elements > 0 && !string.IsNullOrEmpty(q.Name)).ToList();
            var arrayShaders = new Dictionary<string, List<Shader>>();
            foreach (var a in arrays)
            {
                var list = new List<Shader>();
                for (int i = 0; i < a.Elements; i++)
                {
                    byte[] d;
                    list.Add(e.Objects.TryGetValue(e.Value(a, i), out d) && d.Length >= 32 && (BE(d, 0) & 0xFFFFFFFE) == 0x102a1100 ? new Shader(d) : null);
                }
                arrayShaders[a.Name] = list;
            }
            // pixel shader i usually pairs with vertex shader i: fill its missing inputs from that one
            var vsArr = arrays.FirstOrDefault(a => a.Type == 16); var psArr = arrays.FirstOrDefault(a => a.Type == 15);
            if (vsArr != null && psArr != null && vsArr.Elements == psArr.Elements)
                for (int i = 0; i < psArr.Elements; i++)
                {
                    var vs = arrayShaders[vsArr.Name][i]; var ps = arrayShaders[psArr.Name][i];
                    if (vs == null || ps == null || ps.Inputs.Count >= vs.Outputs.Count) continue;
                    bool prefix = true;
                    for (int k = 0; k < ps.Inputs.Count; k++) if (ps.Inputs[k] != vs.Outputs[k]) prefix = false;
                    if (prefix) for (int k = ps.Inputs.Count; k < vs.Outputs.Count; k++) ps.Inputs.Add(vs.Outputs[k]);
                }
            if (vsArr != null && psArr != null && vsArr.Elements == psArr.Elements)
                for (int i = 0; i < psArr.Elements; i++) MatchLinkage(arrayShaders[vsArr.Name][i], arrayShaders[psArr.Name][i]);
            foreach (var a in arrays)
            {
                bool isVs = a.Type == 16;
                var entries = new List<string>();
                var list = arrayShaders[a.Name];
                for (int i = 0; i < list.Count; i++)
                {
                    var sh = list[i];
                    if (sh == null) { entries.Add("NULL"); continue; }
                    string fname = (isVs ? "VS_" : "PS_") + Ident(a.Name) + "_" + i;
                    foreach (var c in sh.Consts.Where(c => !declared.Contains(c.Name)))
                    {
                        declared.Add(c.Name);
                        if (c.RegSet == 3) sb.AppendLine($"sampler {c.Name} : register(s{c.Reg});");
                        else if (c.Class == 2 || c.Class == 3) sb.AppendLine($"{(c.Class == 2 ? "row_major " : "")}float{c.Rows}x{c.Cols} {c.Name};");
                        else sb.AppendLine($"float{Math.Max(1, c.Cols)} {c.Name};");
                    }
                    var samplers = sh.Consts.Where(c => c.RegSet == 3).GroupBy(c => c.Reg).ToDictionary(g => g.Key, g => g.First().Name);
                    string code = Translate(sh, fname, samplers, out string st);
                    if (st != null) funcs.AppendLine(st);
                    funcs.AppendLine(code);
                    entries.Add($"compile {(isVs ? "vs_3_0" : "ps_3_0")} {fname}()");
                }
                arrayDecls.AppendLine($"{(isVs ? "VertexShader" : "PixelShader")} {Ident(a.Name)}[{list.Count}] =\n{{\n    {string.Join(",\n    ", entries)}\n}};");
            }
            foreach (int ms in MissingSamplers.OrderBy(x => x)) sb.AppendLine($"sampler __s{ms} : register(s{ms});");
            sb.Append(funcs);
            sb.Append(arrayDecls);

            for (int t = 0; t < e.Techs.Count; t++)
            {
                var tech = e.Techs[t];
                sb.AppendLine($"technique {Ident(tech.Name)}\n{{");
                for (int p = 0; p < tech.Passes.Count; p++)
                {
                    var pass = tech.Passes[p];
                    sb.AppendLine($"    pass {Ident(pass.Name)}\n    {{");
                    for (int s = 0; s < pass.States.Count; s++)
                    {
                        var (op, val) = pass.States[s];
                        if (op == 0x5c || op == 0x5d)
                        {
                            if (names.TryGetValue(((uint)t, (uint)p, (uint)s), out string fn))
                                sb.AppendLine($"        {(op == 0x5c ? "VertexShader" : "PixelShader")} = compile {(op == 0x5c ? "vs_3_0" : "ps_3_0")} {fn}();");
                            else
                            {
                                string sel = ArraySelector(e, (uint)t, (uint)p, (uint)s, notes);
                                if (sel != null) sb.AppendLine($"        {(op == 0x5c ? "VertexShader" : "PixelShader")} = ({sel});");
                            }
                            continue;
                        }
                        string rs = RenderState(op, val);
                        if (rs != null) sb.AppendLine("        " + rs);
                        else if (op != 0x83) notes.Add($"technique {tech.Name}: render state 0x{op:X} = {val} ignored");
                    }
                    sb.AppendLine("    }");
                }
                sb.AppendLine("}");
            }
            return sb.ToString();
        }

        /// <summary>
        /// A pass state that picks a shader out of an array ("VSArray[ShaderIndex]") is stored as the array's name
        /// followed by a small preshader computing the index. Rebuild the expression from the parameters it reads:
        /// one scalar parameter -> Array[p]; an int array plus a scalar -> Array[indices[p]].
        /// </summary>
        static string ArraySelector(Effect e, uint tech, uint pass, uint state, List<string> notes)
        {
            var r = e.Res.FirstOrDefault(x => x.Usage == 2 && x.Tech == tech && x.Pass == pass && x.State == state);
            if (r == null || r.Data.Length < 8) return null;
            int len = (int)BE(r.Data, 0);
            if (len <= 0 || 4 + len > r.Data.Length) return null;
            string array = Encoding.ASCII.GetString(r.Data, 4, len).TrimEnd('\0');
            if (!e.Params.Any(q => q.Name == array)) return null;
            string body = Encoding.ASCII.GetString(r.Data, 4 + len, r.Data.Length - 4 - len);
            var used = e.Params.Where(q => q.Type >= 1 && q.Type <= 3 && !string.IsNullOrEmpty(q.Name) && body.Contains(q.Name + "\0")).ToList();
            var scalar = used.Where(q => q.Elements == 0 && q.Class == 0).ToList();
            var lookup = used.Where(q => q.Elements > 0).ToList();
            if (scalar.Count == 1 && lookup.Count == 0) return $"{Ident(array)}[{scalar[0].Name}]";
            if (scalar.Count == 1 && lookup.Count == 1) return $"{Ident(array)}[{lookup[0].Name}[{scalar[0].Name}]]";
            notes.Add($"shader array {array}: selector uses {string.Join(", ", used.Select(q => q.Name))}; using element 0");
            return $"{Ident(array)}[0]";
        }

        /// <summary>
        /// The parameter's default value from the effect (e.g. DiffuseColor = 1, Alpha = 1). Without it the PC
        /// effect starts at zero, so a game that never sets a parameter draws black or fully transparent.
        /// </summary>
        static string Initializer(Effect e, TypeDef p)
        {
            try
            {
                int per = p.Class == 0 ? 1 : (int)Math.Max(1, p.Rows * p.Cols);
                int count = per * (int)Math.Max(1, p.Elements);
                if (count > 256 || p.ValueOff == 0) return "";
                var vals = new List<string>();
                bool any = false;
                for (int i = 0; i < count; i++)
                {
                    uint raw = e.Value(p, i);
                    if (raw != 0) any = true;
                    if (p.Type == 1) vals.Add(raw != 0 ? "true" : "false");
                    else if (p.Type == 2) vals.Add(((int)raw).ToString(CultureInfo.InvariantCulture));
                    else
                    {
                        float f = BitConverter.ToSingle(BitConverter.GetBytes(raw), 0);
                        if (float.IsNaN(f) || float.IsInfinity(f)) return "";
                        vals.Add(F(f));
                    }
                }
                if (!any) return "";
                return count == 1 ? " = " + vals[0] : " = { " + string.Join(", ", vals) + " }";
            }
            catch { return ""; }
        }

        /// <summary>Names of the scalar parameters read by shader-array selectors (e.g. ShaderIndex).</summary>
        static HashSet<string> SelectorParams(Effect e)
        {
            var set = new HashSet<string>();
            foreach (var r in e.Res.Where(x => x.Usage == 2 && x.Data != null))
            {
                string body = Encoding.ASCII.GetString(r.Data);
                foreach (var q in e.Params)
                    if (!string.IsNullOrEmpty(q.Name) && q.Class == 0 && q.Elements == 0 && body.Contains(q.Name + "\0")) set.Add(q.Name);
            }
            return set;
        }

        static void DeclareParams(Effect e, StringBuilder sb, Dictionary<string, string> samplerTexture, Dictionary<string, int> samplerReg, HashSet<string> declared, List<string> notes)
        {
            foreach (var p in e.Params)
                {
                    string name = p.Name; if (string.IsNullOrEmpty(name)) continue;
                    string arr = p.Elements > 0 ? $"[{p.Elements}]" : "";
                    switch (p.Type)
                    {
                        case 1: case 2: case 3:
                            {
                                string bt = p.Type == 1 ? "bool" : p.Type == 2 ? "int" : "float";
                                // An int that picks a shader out of an array is read as a float by the effect's
                                // selector; FNA stores int parameters as integer bits, so declare it float.
                                if (p.Type == 2 && p.Class == 0 && p.Elements == 0 && SelectorParams(e).Contains(name)) bt = "float";
                                string t;
                                if (p.Class == 0) t = bt;
                                else if (p.Class == 1) t = bt + p.Cols;
                                else if (p.Class == 2 || p.Class == 3) t = (p.Class == 2 ? "row_major " : "") + $"{bt}{p.Rows}x{p.Cols}";
                                else { notes.Add($"parameter {name}: struct parameters are not supported"); continue; }
                                sb.AppendLine($"{t} {name}{arr}{Initializer(e, p)};");
                                declared.Add(name);
                                break;
                            }
                        case 4: break; // string
                        case 5: case 6: case 7: case 8: case 9: sb.AppendLine($"texture {name};"); declared.Add(name); break;
                        case 10: case 11: case 12: case 13: case 14:
                            {
                                if (samplerTexture.TryGetValue(name, out string tex) && e.Params.Any(q => q.Name == tex))
                                    sb.AppendLine($"sampler {name} = sampler_state {{ Texture = <{tex}>; }};");
                                else if (samplerReg.TryGetValue(name, out int reg)) sb.AppendLine($"sampler {name} : register(s{reg});");
                                else sb.AppendLine($"sampler {name};");
                                declared.Add(name);
                                break;
                            }
                        default: break;
                    }
                }
        }

        /// <summary>Stand-in for an effect that cannot be translated: same parameters and technique/pass names
        /// (so the game's code keeps working), drawing textured, vertex-coloured pixels.</summary>
        public static string FallbackHlsl(byte[] effectBytes, List<string> notes)
        {
            byte[] fx = effectBytes;
            if (BE(fx, 0) == 0xBCF00BCF)
            {
                int k = -1;
                for (int i = 4; i + 4 <= fx.Length; i++) if (BE(fx, i) == 0xFEFF0901) { k = i; break; }
                if (k < 0) throw new XenosException("XNA 4 effect wrapper without effect");
                fx = fx.Skip(k).ToArray();
            }
            var e = new Effect(fx);
            var sb = new StringBuilder();
            sb.AppendLine("// XbligPort could not translate this Xbox 360 effect; this simple stand-in keeps the game running.");
            sb.AppendLine("// Write a proper replacement at XbligPort\\shaders\\<game title>\\<same path>.fx");
            var samplerTexture = new Dictionary<string, string>();
            foreach (var r in e.Res.Where(r => r.Usage == 1 && r.Tech == 0xFFFFFFFF && r.Pass < e.Params.Count))
                samplerTexture[e.Params[(int)r.Pass].Name] = Encoding.ASCII.GetString(r.Data).TrimEnd('\0');
            var declared = new HashSet<string>();
            DeclareParams(e, sb, samplerTexture, new Dictionary<string, int>(), declared, notes);
            string firstSampler = e.Params.FirstOrDefault(p => p.Type >= 10 && p.Type <= 12 && declared.Contains(p.Name))?.Name;
            sb.AppendLine();
            sb.AppendLine("float4 XbligFallbackPS(float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR0");
            sb.AppendLine("{");
            sb.AppendLine(firstSampler != null ? $"    return tex2D({firstSampler}, uv) * color;" : "    return color;");
            sb.AppendLine("}");
            foreach (var t in e.Techs)
            {
                sb.AppendLine($"technique {Ident(t.Name)}\n{{");
                foreach (var p in t.Passes) sb.AppendLine($"    pass {Ident(p.Name)} {{ PixelShader = compile ps_2_0 XbligFallbackPS(); }}");
                sb.AppendLine("}");
            }
            return sb.ToString();
        }

        static string Blend(uint v) => v switch
        {
            0 => "Zero", 1 => "One", 4 => "SrcColor", 5 => "InvSrcColor", 6 => "SrcAlpha", 7 => "InvSrcAlpha",
            8 => "DestColor", 9 => "InvDestColor", 10 => "DestAlpha", 11 => "InvDestAlpha", 16 => "SrcAlphaSat", _ => null
        };

        // Xbox 360 effect state ids observed in XNA effects (D3D9-style table)
        static string RenderState(uint op, uint v)
        {
            switch (op)
            {
                case 0x0: return $"ZEnable = {(v != 0 ? "true" : "false")};";
                case 0x2: return $"ZWriteEnable = {(v != 0 ? "true" : "false")};";
                case 0x6: return v == 0 ? "CullMode = None;" : v == 2 ? "CullMode = CW;" : "CullMode = CCW;";
                // blending (Xbox blend factor numbering: 0 Zero, 1 One, 4.. colour/alpha factors)
                case 0xA: return $"AlphaBlendEnable = {(v != 0 ? "true" : "false")};";
                case 0x4: return Blend(v) is string sb ? $"SrcBlend = {sb};" : null;
                case 0x5: return Blend(v) is string db ? $"DestBlend = {db};" : null;
                case 0x2B: return v switch { 0 => "BlendOp = Add;", 1 => "BlendOp = Subtract;", 2 => "BlendOp = Min;", 3 => "BlendOp = Max;", 4 => "BlendOp = RevSubtract;", _ => null };
                default: return null;
            }
        }
    }
}
