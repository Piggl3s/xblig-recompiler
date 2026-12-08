// Replaces Xbox 360 effects (which contain Xenos GPU microcode) with PC versions written in HLSL.
// Overrides live in  <tool folder>\shaders\<Game title>\<path inside game folder>\<name>.fx
// and are compiled (profile fx_2_0) into D3D9 effects that FNA loads. The compiler is d3dcompiler_47.dll, which ships
// with Windows 10 and 11; fxc.exe from the Windows SDK is only used if that DLL cannot be loaded.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace XbligPort
{
    public static class Shaders
    {
        /// <summary>Marker passed around in place of an fxc.exe path when the built-in compiler is used.</summary>
        public const string BuiltIn = "d3dcompiler_47.dll";

        [System.Runtime.InteropServices.DllImport("d3dcompiler_47.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int D3DCompileFromFile(string fileName, IntPtr defines, IntPtr include, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStr)] string entryPoint,
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStr)] string target, uint flags1, uint flags2, out IntPtr code, out IntPtr errors);

        // ID3DBlob vtable: 0 QueryInterface, 1 AddRef, 2 Release, 3 GetBufferPointer, 4 GetBufferSize
        delegate IntPtr BlobPtr(IntPtr self);
        delegate UIntPtr BlobSize(IntPtr self);
        delegate uint BlobRelease(IntPtr self);
        static byte[] BlobBytes(IntPtr blob)
        {
            if (blob == IntPtr.Zero) return null;
            IntPtr vt = System.Runtime.InteropServices.Marshal.ReadIntPtr(blob);
            T Fn<T>(int i) => System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<T>(System.Runtime.InteropServices.Marshal.ReadIntPtr(vt, i * IntPtr.Size));
            IntPtr p = Fn<BlobPtr>(3)(blob);
            int n = (int)Fn<BlobSize>(4)(blob).ToUInt64();
            var bytes = new byte[n];
            System.Runtime.InteropServices.Marshal.Copy(p, bytes, 0, n);
            Fn<BlobRelease>(2)(blob);
            return bytes;
        }

        static bool? builtInOk;
        static bool BuiltInAvailable()
        {
            if (builtInOk == null)
            {
                try { builtInOk = OperatingSystem.IsWindows() && System.Runtime.InteropServices.NativeLibrary.TryLoad("d3dcompiler_47.dll", out _); }
                catch { builtInOk = false; }
            }
            return builtInOk.Value;
        }

        static byte[] CompileBuiltIn(string fxPath, out string error)
        {
            error = null;
            const uint OptimizationLevel3 = 1 << 15;
            IntPtr standardInclude = (IntPtr)1; // D3D_COMPILE_STANDARD_FILE_INCLUDE: #include relative to the .fx file
            int hr = D3DCompileFromFile(Path.GetFullPath(fxPath), IntPtr.Zero, standardInclude, null, "fx_2_0", OptimizationLevel3, 0, out IntPtr code, out IntPtr errors);
            byte[] err = BlobBytes(errors);
            byte[] bytes = BlobBytes(code);
            if (hr < 0 || bytes == null)
            {
                error = err != null ? Encoding.ASCII.GetString(err).TrimEnd('\0', ' ', '\r', '\n') : $"error 0x{hr:X8}";
                return null;
            }
            return bytes;
        }

        /// <summary>Returns the shader compiler to use: the built-in one, or an fxc.exe path, or null if neither exists.</summary>
        public static string FindCompiler(string toolDir) => BuiltInAvailable() ? BuiltIn : FindFxc(toolDir);

        public static string FindFxc(string toolDir)
        {
            string local = Path.Combine(toolDir, "fxc.exe");
            if (File.Exists(local)) return local;
            foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                string kits = Path.Combine(pf, "Windows Kits");
                if (!Directory.Exists(kits)) continue;
                var found = Directory.EnumerateFiles(kits, "fxc.exe", SearchOption.AllDirectories)
                    .Where(p => p.Contains(Path.DirectorySeparatorChar + "x64" + Path.DirectorySeparatorChar))
                    .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>Compiles every override .fx for this game and writes it over the matching .xnb. Returns the replaced .xnb paths.</summary>
        public static List<string> ApplyOverrides(string shadersRoot, string gameOutDir, string fxc, string tempDir, XnbReport report, Action<string> log)
        {
            var replaced = new List<string>();
            if (!Directory.Exists(shadersRoot)) return replaced;
            foreach (var fx in Directory.EnumerateFiles(shadersRoot, "*.fx", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(shadersRoot, fx);
                if (string.IsNullOrWhiteSpace(File.ReadAllText(fx))) continue;   // an empty file switches an override off
                string target = Path.Combine(gameOutDir, Path.ChangeExtension(rel, ".xnb"));
                if (!File.Exists(target)) { report.Warnings.Add($"shader override {rel}: no matching {Path.ChangeExtension(rel, ".xnb")} in game"); continue; }
                if (fxc == null) { report.Warnings.Add($"shader override {rel}: no shader compiler found (needs Windows 10 or later) - cannot compile"); continue; }
                byte[] code = Compile(fxc, fx, tempDir, out string err);
                if (code == null) { report.Warnings.Add($"shader override {rel}: compile failed: {err}"); continue; }
                WriteEffectXnb(target, code);
                replaced.Add(target);
                log($"  shader {rel}: replaced with PC version");
            }
            return replaced;
        }

        /// <summary>Compiles an .fx file to a D3D9 effect (fx_2_0). Returns null and the compiler output on failure.</summary>
        public static byte[] Compile(string fxc, string fxPath, string tempDir, out string error)
        {
            error = null;
            if (fxc == BuiltIn) return CompileBuiltIn(fxPath, out error);
            string outFile = Path.Combine(tempDir, "shader.fxb");
            if (File.Exists(outFile)) File.Delete(outFile);
            var psi = new ProcessStartInfo(fxc, $"/nologo /T fx_2_0 /O3 /Fo \"{outFile}\" \"{fxPath}\"")
            { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
            using (var p = Process.Start(psi))
            {
                var errTask = p.StandardError.ReadToEndAsync();
                p.StandardOutput.ReadToEnd(); p.WaitForExit();
                string err = errTask.Result;
                if (p.ExitCode != 0 || !File.Exists(outFile)) { error = err.Trim(); return null; }
            }
            byte[] code = File.ReadAllBytes(outFile);
            File.Delete(outFile);
            return code;
        }

        public static void WriteEffectXnb(string path, byte[] code)
        {
            var body = new MemoryStream();
            var w = new BinaryWriter(body);
            w.Write((byte)1); // one type reader
            string reader = "Microsoft.Xna.Framework.Content.EffectReader, Microsoft.Xna.Framework.Graphics, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553";
            w.Write(reader);  // BinaryWriter writes 7-bit length-prefixed UTF8, as XNB expects
            w.Write(0);       // reader version
            w.Write((byte)0); // shared resources
            w.Write((byte)1); // object type = reader #1
            w.Write(code.Length);
            w.Write(code);
            w.Flush();
            var payload = body.ToArray();
            using var f = File.Create(path);
            f.Write(Encoding.ASCII.GetBytes("XNBw"), 0, 4);
            f.WriteByte(5);
            f.WriteByte(0x01); // HiDef
            f.Write(BitConverter.GetBytes(payload.Length + 10), 0, 4);
            f.Write(payload, 0, payload.Length);
        }
    }
}
