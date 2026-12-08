// Rewrites Xbox 360 XNA assemblies so they run on Windows with FNA (.NET Framework 4.x).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace XbligPort
{
    public sealed class RetargetReport
    {
        public readonly List<string> Lines = new List<string>();
        public readonly SortedSet<string> Missing = new SortedSet<string>();
        public int TrialHooks, InputHooks, XboxApiHooks, Xna3Shims, SpinLoops;
        public bool Requires32Bit;
        public string XnaVersion;
    }

    public sealed class Retargeter
    {
        static readonly byte[] DesktopToken = { 0xb7, 0x7a, 0x5c, 0x56, 0x19, 0x34, 0xe0, 0x89 };
        static readonly byte[] MsToken = { 0xb0, 0x3f, 0x5f, 0x7f, 0x11, 0xd5, 0x0a, 0x3a };

        // Xbox/Silverlight-profile framework assemblies -> desktop .NET Framework 4 assemblies
        static readonly Dictionary<string, (string name, byte[] token)> Framework = new Dictionary<string, (string, byte[])>(StringComparer.OrdinalIgnoreCase)
        {
            ["mscorlib"] = ("mscorlib", DesktopToken),
            ["System"] = ("System", DesktopToken),
            ["System.Core"] = ("System.Core", DesktopToken),
            ["System.Xml"] = ("System.Xml", DesktopToken),
            ["System.Xml.Linq"] = ("System.Xml.Linq", DesktopToken),
            ["System.Xml.Serialization"] = ("System.Xml", DesktopToken),
            ["System.Runtime.Serialization"] = ("System.Runtime.Serialization", DesktopToken),
            ["System.Net"] = ("System", DesktopToken),
            ["System.Data"] = ("System.Data", DesktopToken),
            ["Microsoft.VisualBasic"] = ("Microsoft.VisualBasic", MsToken),
        };

        readonly HashSet<string> fnaTypes, stubTypes;
        readonly string runtimeDir;
        readonly ModuleDefinition compat;
        readonly AssemblyNameDefinition fnaName, stubName, compatName;
        readonly HashSet<string> compatTypes;

        // XNA 3.x types that moved namespace in XNA 4.0
        static readonly Dictionary<string, string> Renamed = new Dictionary<string, string>
        {
            ["Microsoft.Xna.Framework.Graphics.Color"] = "Microsoft.Xna.Framework.Color",
            ["Microsoft.Xna.Framework.Graphics.RenderTarget"] = "Microsoft.Xna.Framework.Graphics.RenderTarget2D",
        };

        /// <summary>XNA 3.x types whose kind changed (struct -> class); only references to an XNA 3.x assembly are renamed.</summary>
        static readonly Dictionary<string, string> RenamedXna3 = new Dictionary<string, string>
        {
            ["Microsoft.Xna.Framework.Graphics.DisplayMode"] = "Microsoft.Xna.Framework.Graphics.Xna3DisplayMode",
            ["Microsoft.Xna.Framework.Graphics.DisplayModeCollection"] = "Microsoft.Xna.Framework.Graphics.Xna3DisplayModeCollection",
        };

        public Retargeter(string runtimeDir)
        {
            this.runtimeDir = runtimeDir;
            fnaTypes = TypeNames(Path.Combine(runtimeDir, "FNA.dll"));
            stubTypes = TypeNames(Path.Combine(runtimeDir, "FNA.NetStub.dll"));
            compat = ModuleDefinition.ReadModule(Path.Combine(runtimeDir, "XbligCompat.dll"));
            using (var a = AssemblyDefinition.ReadAssembly(Path.Combine(runtimeDir, "FNA.dll"))) fnaName = a.Name;
            using (var a = AssemblyDefinition.ReadAssembly(Path.Combine(runtimeDir, "FNA.NetStub.dll"))) stubName = a.Name;
            compatName = compat.Assembly.Name;
            compatTypes = new HashSet<string>(compat.Types.Where(t => t.IsPublic).Select(t => t.FullName));
        }

        static HashSet<string> TypeNames(string path)
        {
            var set = new HashSet<string>();
            using var m = ModuleDefinition.ReadModule(path);
            foreach (var t in m.GetTypes()) if (t.IsPublic || t.IsNestedPublic) set.Add(t.FullName);
            return set;
        }

        /// <summary>True if the assembly was compiled with unsafe code (pointers), which assumes 32-bit pointers on Xbox.</summary>
        public static bool HasUnsafeCode(string path)
        {
            try
            {
                using var m = ModuleDefinition.ReadModule(path);
                if (m.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Security.UnverifiableCodeAttribute")) return true;
                foreach (var t in m.GetTypes())
                {
                    if (t.Fields.Any(f => f.FieldType.IsPointer)) return true;
                    foreach (var meth in t.Methods)
                    {
                        if (meth.Parameters.Any(p => p.ParameterType.IsPointer) || meth.ReturnType.IsPointer) return true;
                        if (meth.HasBody && meth.Body.Variables.Any(v => v.VariableType.IsPointer || v.IsPinned)) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        static bool IsXna(string asm) => asm.StartsWith("Microsoft.Xna.Framework", StringComparison.OrdinalIgnoreCase);

        public void Process(string path, ICollection<string> localAssemblyNames, RetargetReport rep)
        {
            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Path.GetDirectoryName(path));
            resolver.AddSearchDirectory(runtimeDir);
            string fw = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework\v4.0.30319");
            if (Directory.Exists(fw)) resolver.AddSearchDirectory(fw);

            var module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(path)),
                new ReaderParameters { AssemblyResolver = resolver, ReadingMode = ReadingMode.Immediate });
            string fname = Path.GetFileName(path);

            // XBLIG assemblies are pure IL, so they usually run fine as 64-bit. Games with unsafe (pointer) code were
            // written for the Xbox's 32-bit pointers, so the caller sets rep.Requires32Bit and their .exe runs 32-bit.
            if ((module.Attributes & ModuleAttributes.ILOnly) != 0)
            {
                module.Attributes &= ~(ModuleAttributes.Required32Bit | ModuleAttributes.Preferred32Bit);
                module.Architecture = TargetArchitecture.I386;  // = "AnyCPU" when the 32-bit flags are clear
                if (rep.Requires32Bit && module.Kind != ModuleKind.Dll) module.Attributes |= ModuleAttributes.Required32Bit;
            }
            else if ((module.Attributes & ModuleAttributes.Required32Bit) != 0) rep.Requires32Bit = true;

            // ---- 0. strong names -----------------------------------------------------------
            // Rewriting a signed assembly breaks its signature, and a signed assembly may not load unsigned ones
            // such as FNA. Drop the game's own signatures, and the key tokens in references between its assemblies.
            if (module.Assembly != null && module.Assembly.Name.HasPublicKey)
            {
                module.Assembly.Name.PublicKey = Array.Empty<byte>();
                module.Assembly.Name.HasPublicKey = false;
                module.Attributes &= ~ModuleAttributes.StrongNameSigned;
            }
            foreach (var r in module.AssemblyReferences)
                if (localAssemblyNames.Contains(r.Name)) { r.PublicKeyToken = Array.Empty<byte>(); r.PublicKey = Array.Empty<byte>(); r.HasPublicKey = false; }

            // ---- 1. assembly references -------------------------------------------------
            var refs = module.AssemblyReferences;
            var fnaRef = refs.FirstOrDefault(r => r.Name == "FNA") ?? new AssemblyNameReference("FNA", fnaName.Version);
            var stubRef = refs.FirstOrDefault(r => r.Name == "FNA.NetStub") ?? new AssemblyNameReference("FNA.NetStub", stubName.Version);
            var redirect = new Dictionary<AssemblyNameReference, AssemblyNameReference>();
            var canonical = new Dictionary<string, AssemblyNameReference>(StringComparer.OrdinalIgnoreCase);
            bool usesXna = false;
            foreach (var r in refs.ToList())
            {
                if (IsXna(r.Name)) { usesXna = true; rep.XnaVersion ??= r.Version.ToString(); continue; }
                if (Framework.TryGetValue(r.Name, out var target))
                {
                    if (canonical.TryGetValue(target.name, out var existing)) { redirect[r] = existing; continue; }
                    r.Name = target.name; r.Version = new Version(4, 0, 0, 0); r.PublicKeyToken = target.token; r.Culture = "";
                    if (r.Name == "Microsoft.VisualBasic") r.Version = new Version(10, 0, 0, 0);
                    r.IsRetargetable = false;
                    canonical[target.name] = r;
                }
            }

            if (usesXna)
            {
                if (!refs.Contains(fnaRef)) refs.Add(fnaRef);
                if (!refs.Contains(stubRef)) refs.Add(stubRef);
            }

            // retarget type references
            foreach (var tr in module.GetTypeReferences())
            {
                if (tr.Scope is AssemblyNameReference an)
                {
                    if (redirect.TryGetValue(an, out var to)) { tr.Scope = to; continue; }
                    if (IsXna(an.Name))
                    {
                        if (tr.DeclaringType == null && Renamed.TryGetValue(tr.FullName, out var newName))
                        {
                            int dot = newName.LastIndexOf('.');
                            tr.Namespace = newName.Substring(0, dot); tr.Name = newName.Substring(dot + 1);
                        }
                        else if (tr.DeclaringType == null && an.Version != null && an.Version.Major < 4 && RenamedXna3.TryGetValue(tr.FullName, out var newName3))
                        {
                            int dot = newName3.LastIndexOf('.');
                            tr.Namespace = newName3.Substring(0, dot); tr.Name = newName3.Substring(dot + 1);
                            tr.IsValueType = true;
                        }
                        string cecilName = tr.FullName;
                        if (fnaTypes.Contains(cecilName)) tr.Scope = fnaRef;
                        else if (stubTypes.Contains(cecilName)) tr.Scope = stubRef;
                        else if (compatTypes.Contains(cecilName))
                        {
                            var cref = refs.FirstOrDefault(r => r.Name == compatName.Name);
                            if (cref == null) { cref = new AssemblyNameReference(compatName.Name, compatName.Version); refs.Add(cref); }
                            tr.Scope = cref;
                        }
                        else
                        {
                            bool stubNs = tr.Namespace.StartsWith("Microsoft.Xna.Framework.GamerServices") || tr.Namespace.StartsWith("Microsoft.Xna.Framework.Net");
                            tr.Scope = stubNs ? stubRef : fnaRef;
                            rep.Missing.Add($"type {cecilName} (from {an.Name})");
                        }
                    }
                }
            }
            // exported/forwarded types and custom-attribute blobs are rare in XBLIG; drop now-unused refs
            foreach (var r in refs.ToList())
            {
                if (IsXna(r.Name) || redirect.ContainsKey(r)) refs.Remove(r);
            }
            if (usesXna && !module.GetTypeReferences().Any(t => t.Scope == stubRef) && !module.GetMemberReferences().Any(m => m.DeclaringType.Scope == stubRef))
                refs.Remove(stubRef);

            // XNA 3.x structs that became classes fail with "value type mismatch" when the type loads; name them in the report.
            foreach (var tr in module.GetTypeReferences())
            {
                if (!tr.IsValueType || !(tr.Scope is AssemblyNameReference sc) || (sc != fnaRef && sc != stubRef)) continue;
                TypeDefinition td = null;
                try { td = tr.Resolve(); } catch { }
                if (td != null && !td.IsValueType) rep.Missing.Add($"type {tr.FullName} (a struct in XNA 3.x, a class in FNA)");
            }

            // ---- 2. hook Xbox-only behaviour ---------------------------------------------
            var trialGet = Import(module, "XbligCompat.Trial", "get_IsTrialMode");
            var padGet1 = Import(module, "XbligCompat.Input", "GetState", 1);
            var padGet2 = Import(module, "XbligCompat.Input", "GetState", 2);
            var padCaps = Import(module, "XbligCompat.Input", "GetCapabilities", 1);
            var affinity = Import(module, "XbligCompat.XboxApi", "SetProcessorAffinity", 2);
            var runGame = Import(module, "XbligCompat.Boot", "RunGame", 1);
            var exitGame = Import(module, "XbligCompat.Boot", "ExitGame", 1);
            var setFixedStep = Import(module, "XbligCompat.Boot", "SetFixedTimeStep", 2);
            var setBackBufferHeight = Import(module, "XbligCompat.Boot", "SetPreferredBackBufferHeight", 2);
            var contentLoad = Import(module, "XbligCompat.Boot", "ContentLoad", 2);
            var constrainedFix = new List<(MethodDefinition, Instruction)>();
            var pathFix = new List<(MethodDefinition, Instruction)>();
            foreach (var type in module.GetTypes())
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (var ins in method.Body.Instructions)
                    {
                        if (ins.OpCode == OpCodes.Newobj && ins.Operand is MethodReference ctor && IsPathApi(ctor, true))
                        { pathFix.Add((method, ins)); continue; }
                        if (ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Callvirt) continue;
                        if (!(ins.Operand is MethodReference mr)) continue;
                        string dt = mr.DeclaringType.FullName;
                        if (ins.OpCode == OpCodes.Call && IsPathApi(mr, false)) { pathFix.Add((method, ins)); continue; }
                        if (dt == "Microsoft.Xna.Framework.GamerServices.Guide" && mr.Name == "get_IsTrialMode")
                        { ins.OpCode = OpCodes.Call; ins.Operand = trialGet; rep.TrialHooks++; }
                        else if (dt == "Microsoft.Xna.Framework.Input.GamePad" && mr.Name == "GetState" && mr.Parameters.Count <= 2)
                        { ins.Operand = mr.Parameters.Count == 1 ? padGet1 : padGet2; rep.InputHooks++; }
                        else if (dt == "Microsoft.Xna.Framework.Input.GamePad" && mr.Name == "GetCapabilities" && mr.Parameters.Count == 1)
                        { ins.Operand = padCaps; rep.InputHooks++; }
                        else if (dt == "Microsoft.Xna.Framework.Content.ContentManager" && mr.Name == "Load" && ins.OpCode == OpCodes.Callvirt &&
                                 mr is GenericInstanceMethod loadGim && loadGim.GenericArguments.Count == 1 && mr.Parameters.Count == 1)
                        {
                            // content.Load<T>(name) -> Boot.ContentLoad<T>(content, name): names the asset when loading fails.
                            // Only virtual calls; a subclass's "base.Load<T>" (call) stays as it is.
                            var g = new GenericInstanceMethod(contentLoad);
                            g.GenericArguments.Add(loadGim.GenericArguments[0]);
                            if (ins.Previous != null && ins.Previous.OpCode == OpCodes.Constrained) constrainedFix.Add((method, ins.Previous));
                            ins.OpCode = OpCodes.Call; ins.Operand = g;
                        }
                        else if (dt == "Microsoft.Xna.Framework.Game" && mr.Name == "Run" && mr.Parameters.Count == 0)
                        {
                            // generic code calls it as "constrained. T callvirt Run" on a T&; load and box the object instead
                            if (ins.Previous != null && ins.Previous.OpCode == OpCodes.Constrained) constrainedFix.Add((method, ins.Previous));
                            ins.OpCode = OpCodes.Call; ins.Operand = runGame; rep.XboxApiHooks++;
                        }
                        else if (dt == "System.IO.IsolatedStorage.IsolatedStorageFile" && mr.Parameters.Count == 0 &&
                                 (mr.Name == "GetUserStoreForApplication" || mr.Name == "GetMachineStoreForApplication"))
                        {
                            // On Windows the "application" store only exists for ClickOnce apps and throws otherwise;
                            // the per-assembly store behaves like the Xbox's per-game storage.
                            ins.Operand = new MethodReference(mr.Name.Replace("Application", "Assembly"), mr.ReturnType, mr.DeclaringType) { HasThis = false };
                            rep.XboxApiHooks++;
                        }
                        else if (dt == "Microsoft.Xna.Framework.Game" && mr.Name == "Exit" && mr.Parameters.Count == 0 && ins.OpCode != OpCodes.Ldftn && ins.OpCode != OpCodes.Ldvirtftn)
                        {
                            if (ins.Previous != null && ins.Previous.OpCode == OpCodes.Constrained) constrainedFix.Add((method, ins.Previous));
                            ins.OpCode = OpCodes.Call; ins.Operand = exitGame;
                        }
                        else if (dt == "Microsoft.Xna.Framework.Game" && mr.Name == "set_IsFixedTimeStep" && mr.Parameters.Count == 1)
                        {
                            if (ins.Previous != null && ins.Previous.OpCode == OpCodes.Constrained) constrainedFix.Add((method, ins.Previous));
                            ins.OpCode = OpCodes.Call; ins.Operand = setFixedStep; rep.XboxApiHooks++;
                        }
                        else if (dt == "Microsoft.Xna.Framework.GraphicsDeviceManager" && mr.Name == "set_PreferredBackBufferHeight" && mr.Parameters.Count == 1)
                        {
                            if (ins.Previous != null && ins.Previous.OpCode == OpCodes.Constrained) constrainedFix.Add((method, ins.Previous));
                            ins.OpCode = OpCodes.Call; ins.Operand = setBackBufferHeight; rep.XboxApiHooks++;
                        }
                        else if (dt == "System.Threading.Thread" && mr.Name == "SetProcessorAffinity")
                        { ins.OpCode = OpCodes.Call; ins.Operand = affinity; rep.XboxApiHooks++; }
                    }
                }
            if (pathFix.Count > 0)
            {
                var xboxPath = Import(module, "XbligCompat.Boot", "XboxPath", 1);
                foreach (var (m, call) in pathFix) FixPathArgs(m, call, xboxPath);
                rep.XboxApiHooks += pathFix.Count;
            }
            foreach (var (m, pre) in constrainedFix)
            {
                var t = (TypeReference)pre.Operand;
                pre.OpCode = OpCodes.Ldobj;
                m.Body.GetILProcessor().InsertAfter(pre, Instruction.Create(OpCodes.Box, t));
            }
            if (rep.TrialHooks + rep.InputHooks + rep.XboxApiHooks > 0 && !refs.Any(r => r.Name == "XbligCompat"))
            { /* Import() already added the XbligCompat reference */ }

            // ---- 2c. non-virtual calls to abstract framework members ---------------------------------
            // The Xbox's Compact Framework implemented some members that are abstract on the desktop
            // (e.g. Type.UnderlyingSystemType). "call" on an abstract method is invalid IL there, so use callvirt.
            foreach (var type in module.GetTypes())
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (var ins in method.Body.Instructions)
                    {
                        if (ins.OpCode != OpCodes.Call || !(ins.Operand is MethodReference cm) || !cm.HasThis || cm is MethodDefinition) continue;
                        if (!(cm.DeclaringType.Scope is AssemblyNameReference cs) || !(canonical.ContainsKey(cs.Name) || cs.Name == "mscorlib" || cs.Name.StartsWith("System"))) continue;
                        if (cm.DeclaringType.IsValueType) continue;
                        MethodDefinition cd = null;
                        try { cd = cm.Resolve(); } catch { }
                        if (cd != null && cd.IsAbstract) { ins.OpCode = OpCodes.Callvirt; rep.XboxApiHooks++; }
                    }
                }

            // ---- 2b. Color locals filled in through "ref" before being set ------------------------
            // e.g. "Color c; HsvToRgb(h, s, v, ref c);" where the helper only sets R, G and B. The local starts as
            // transparent black on PC, so whatever is drawn with it is invisible; on the Xbox it came out opaque.
            // Start such locals as opaque black instead.
            if (usesXna)
            {
                MethodReference getBlack = null;
                foreach (var type in module.GetTypes())
                    foreach (var method in type.Methods)
                    {
                        if (!method.HasBody || !method.Body.HasVariables) continue;
                        var colorVars = method.Body.Variables.Where(v => v.VariableType.FullName == "Microsoft.Xna.Framework.Color").ToList();
                        if (colorVars.Count == 0) continue;
                        var fix = new List<VariableDefinition>();
                        foreach (var v in colorVars)
                        {
                            foreach (var ins in method.Body.Instructions)
                            {
                                var lv = LocalOf(ins, method.Body);
                                if (lv != v) continue;
                                bool addr = ins.OpCode == OpCodes.Ldloca || ins.OpCode == OpCodes.Ldloca_S;
                                if (addr && ins.Next != null && ins.Next.OpCode == OpCodes.Initobj) break;
                                if (addr && ins.Next != null && ins.Next.OpCode == OpCodes.Call && ((MethodReference)ins.Next.Operand).Name == ".ctor") break;
                                if (addr && FlowsIntoRefArg(ins)) fix.Add(v);
                                break;   // first use decides
                            }
                        }
                        if (fix.Count == 0) continue;
                        if (getBlack == null)
                            getBlack = new MethodReference("get_Black", new TypeReference("Microsoft.Xna.Framework", "Color", module, fnaRef, true), new TypeReference("Microsoft.Xna.Framework", "Color", module, fnaRef, true)) { HasThis = false };
                        var il = method.Body.GetILProcessor();
                        var first = method.Body.Instructions[0];
                        foreach (var v in fix)
                        {
                            il.InsertBefore(first, Instruction.Create(OpCodes.Call, getBlack));
                            il.InsertBefore(first, Instruction.Create(OpCodes.Stloc, v));
                        }
                        // keep branch targets and handlers that pointed at the old first instruction: they still do,
                        // and the new instructions run once at entry.
                        rep.XboxApiHooks += fix.Count;
                    }
            }

            // ---- 2a. busy-wait loops ----------------------------------------------------------
            // Xbox's .NET Compact Framework re-read fields on every pass of a spin loop such as
            // "while (!Ready) { }". The desktop JIT may load the field once and spin forever, so put
            // a memory barrier inside short loops that only read state (no stores, no other calls).
            var barrier = new MethodReference("MemoryBarrier", module.TypeSystem.Void, new TypeReference("System.Threading", "Thread", module, module.TypeSystem.CoreLibrary)) { HasThis = false };
            foreach (var type in module.GetTypes())
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    var ins = method.Body.Instructions;
                    for (int j = 0; j < ins.Count; j++)
                    {
                        if (ins[j].OpCode.FlowControl != FlowControl.Cond_Branch && ins[j].OpCode.FlowControl != FlowControl.Branch) continue;
                        if (!(ins[j].Operand is Instruction target)) continue;
                        int i = ins.IndexOf(target);
                        if (i < 0 || i > j || j - i > 16) continue;
                        bool pure = true;
                        for (int k = i; k < j && pure; k++)
                        {
                            var op = ins[k].OpCode;
                            if (op == OpCodes.Call || op == OpCodes.Callvirt)
                            {
                                var mr = ins[k].Operand as MethodReference;
                                pure = mr != null && mr.Name.StartsWith("get_") && mr.Parameters.Count == 0 && mr.DeclaringType.Scope == module;
                            }
                            else if (op.Code == Code.Stfld || op.Code == Code.Stsfld || op.Code == Code.Newobj || op.Code == Code.Newarr
                                     || op.FlowControl == FlowControl.Return || op.FlowControl == FlowControl.Throw
                                     || op.Code.ToString().StartsWith("Stelem") || op.Code.ToString().StartsWith("Stind")) pure = false;
                        }
                        if (!pure) continue;
                        if (!ins.Skip(i).Take(j - i).Any(x => x.OpCode.Code == Code.Ldfld || x.OpCode.Code == Code.Ldsfld || x.OpCode == OpCodes.Call || x.OpCode == OpCodes.Callvirt)) continue;
                        method.Body.GetILProcessor().InsertBefore(ins[j], Instruction.Create(OpCodes.Call, barrier));
                        j++; rep.SpinLoops++;
                    }
                }

            // ---- 2b. crash logging + working directory at startup ------------------------
            if (module.EntryPoint != null && module.EntryPoint.HasBody)
            {
                var body = module.EntryPoint.Body;
                var il = body.GetILProcessor();
                il.InsertBefore(body.Instructions[0], il.Create(OpCodes.Call, Import(module, "XbligCompat.Boot", "Init")));
            }

            // ---- 3. module settings -------------------------------------------------------
            module.RuntimeVersion = "v4.0.30319";
            // Strong-name flag is kept: .NET Framework skips signature checks for full-trust desktop apps,
            // and custom content readers in .xnb files refer to these assemblies by their public key token.
            if (module.Kind == ModuleKind.Console && module.EntryPoint != null) module.Kind = ModuleKind.Windows;

            // ---- 4. XNA 3.x shims / missing APIs ---------------------------------------------
            bool xna3 = rep.XnaVersion != null && rep.XnaVersion.StartsWith("3.") || (rep.XnaVersion != null && rep.XnaVersion.StartsWith("2."));
            var shims = compat.GetType("XbligCompat.Xna3");
            var used = new HashSet<MemberReference>();
            foreach (var type in module.GetTypes())
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (var ins in method.Body.Instructions)
                    {
                        if (ins.Operand is FieldReference fr0)
                        {
                            // XNA 3.x static fields that became properties (e.g. VertexPositionColor.VertexElements)
                            if (ins.OpCode == OpCodes.Ldsfld && fr0.DeclaringType.Scope is AssemblyNameReference fs && (fs == fnaRef || fs.Name == compatName.Name))
                            {
                                FieldDefinition fd = null;
                                try { fd = fr0.Resolve(); } catch { }
                                var getter = fd == null ? shims?.Methods.FirstOrDefault(m => m.Name == fr0.DeclaringType.Name + "_get_" + fr0.Name && m.Parameters.Count == 0) : null;
                                if (getter != null) { ins.OpCode = OpCodes.Call; ins.Operand = module.ImportReference(getter); rep.Xna3Shims++; continue; }
                            }
                            used.Add(fr0); continue;
                        }
                        if (!(ins.Operand is MethodReference mr) || mr is MethodDefinition) continue;
                        if (ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Callvirt && ins.OpCode != OpCodes.Newobj) { used.Add(mr); continue; }
                        var dts = mr.DeclaringType.Scope as AssemblyNameReference;
                        bool xnaType = dts != null && (dts == fnaRef || dts == stubRef || dts.Name == compatName.Name);
                        if (xnaType)
                        {
                            MethodDefinition resolved = null;
                            try { resolved = mr.Resolve(); } catch { }
                            var shim = FindShim(shims, mr);
                            if (shim != null && (resolved == null || xna3))
                            {
                                ins.OpCode = OpCodes.Call; ins.Operand = ShimRef(module, shim, mr); rep.Xna3Shims++; continue;
                            }
                            if (resolved == null)
                            {
                                var widened = Widen(mr);
                                if (widened != null) { ins.Operand = module.ImportReference(widened); rep.Xna3Shims++; continue; }
                            }
                        }
                        used.Add(mr);
                    }
                }
            foreach (var m in used)
            {
                try
                {
                    if (m.DeclaringType is ArrayType) continue;               // multi-dimensional array helpers are provided by the runtime
                    if (m.DeclaringType.Scope is AssemblyNameReference an && localAssemblyNames.Contains(an.Name)) continue;
                    if (m is MethodReference mref && mref.Resolve() == null) rep.Missing.Add($"method {m.FullName}");
                    else if (m is FieldReference fref && fref.Resolve() == null) rep.Missing.Add($"field {m.FullName}");
                }
                catch (Exception ex) { rep.Missing.Add($"{m.FullName} ({ex.GetType().Name})"); }
            }

            // ---- 5. interface event bridges (XNA 3.x EventHandler -> XNA 4.0 EventHandler<EventArgs>) ----
            BridgeInterfaceEvents(module, shims, rep);

            // ---- 6. custom vertex structs (XNA 3.x had no IVertexType; XNA 4.0 needs it) -------------
            if (xna3) AddVertexTypes(module, fnaRef, rep);

            // Inserted instructions can push a short branch ("br.s") out of its +-127 byte range, which Cecil would
            // write as a wrong target. Re-pick short/long branch forms for every body.
            foreach (var type in module.GetTypes())
                foreach (var method in type.Methods)
                    if (method.HasBody) { method.Body.SimplifyMacros(); method.Body.OptimizeMacros(); }

            module.Write(path);
            rep.Lines.Add($"{fname}: retargeted (XNA {rep.XnaVersion ?? "-"})");
        }

        /// <summary>
        /// A class compiled against XNA 3.x that implements IUpdateable/IDrawable declares e.g. add_EnabledChanged(EventHandler),
        /// but XNA 4.0's interface wants add_EnabledChanged(EventHandler&lt;EventArgs&gt;), so the type fails to load.
        /// Add explicit interface implementations that convert the handler and call the existing accessor.
        /// </summary>
        void BridgeInterfaceEvents(ModuleDefinition module, TypeDefinition shims, RetargetReport rep)
        {
            var convert = shims?.Methods.FirstOrDefault(m => m.Name == "EventHandler_FromGeneric");
            if (convert == null) return;
            foreach (var type in module.GetTypes())
            {
                if (type.IsInterface) continue;
                foreach (var impl in type.Interfaces.ToList())
                {
                    TypeDefinition iface;
                    try { iface = impl.InterfaceType.Resolve(); } catch { continue; }
                    if (iface == null || iface.Module.Assembly.Name.Name != "FNA") continue;
                    foreach (var im in iface.Methods.Where(m => (m.Name.StartsWith("add_") || m.Name.StartsWith("remove_")) && m.Parameters.Count == 1))
                    {
                        string want = im.Parameters[0].ParameterType.FullName;
                        if (!want.StartsWith("System.EventHandler`1")) continue;
                        if (type.Methods.Any(m => m.Overrides.Any(o => o.Name == im.Name && o.DeclaringType.FullName == iface.FullName))) continue;
                        if (type.Methods.Any(m => m.Name == im.Name && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == want)) continue;
                        var old = type.Methods.FirstOrDefault(m => m.Name == im.Name && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.EventHandler");
                        if (old == null) continue;
                        var bridge = new MethodDefinition(iface.FullName + "." + im.Name,
                            MethodAttributes.Private | MethodAttributes.Final | MethodAttributes.Virtual | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.SpecialName,
                            module.TypeSystem.Void);
                        bridge.Parameters.Add(new ParameterDefinition("value", ParameterAttributes.None, module.ImportReference(im.Parameters[0].ParameterType)));
                        var il = bridge.Body.GetILProcessor();
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldarg_1);
                        il.Emit(OpCodes.Call, module.ImportReference(convert));
                        il.Emit(old.IsVirtual ? OpCodes.Callvirt : OpCodes.Call, old);
                        il.Emit(OpCodes.Ret);
                        bridge.Overrides.Add(module.ImportReference(im));
                        type.Methods.Add(bridge);
                        rep.Xna3Shims++;
                    }
                }
            }
        }

        /// <summary>
        /// XNA 3.x vertex structs list their layout in a static VertexElement[] field; XNA 4.0 asks the struct itself
        /// through IVertexType (e.g. new VertexBuffer(device, typeof(MyVertex), ...)). Implement it for such structs.
        /// </summary>
        void AddVertexTypes(ModuleDefinition module, AssemblyNameReference fnaRef, RetargetReport rep)
        {
            const string gfx = "Microsoft.Xna.Framework.Graphics";
            TypeReference ivt = null, vdecl = null; MethodReference ivtGet = null, helper = null, fromHandle = null;
            foreach (var type in module.GetTypes())
            {
                if (!type.IsValueType || type.IsEnum || type.HasGenericParameters) continue;
                if (!type.Fields.Any(f => f.IsStatic && f.FieldType.FullName == gfx + ".VertexElement[]")) continue;
                if (type.Interfaces.Any(i => i.InterfaceType.FullName == gfx + ".IVertexType")) continue;
                if (ivt == null)
                {
                    ivt = new TypeReference(gfx, "IVertexType", module, fnaRef, false);
                    vdecl = new TypeReference(gfx, "VertexDeclaration", module, fnaRef, false);
                    ivtGet = new MethodReference("get_VertexDeclaration", vdecl, ivt) { HasThis = true };
                    helper = Import(module, "XbligCompat.Xna3", "VertexDeclarationFor", 1);
                    var corlib = module.TypeSystem.CoreLibrary;
                    var typeT = new TypeReference("System", "Type", module, corlib, false);
                    fromHandle = new MethodReference("GetTypeFromHandle", typeT, typeT) { HasThis = false };
                    fromHandle.Parameters.Add(new ParameterDefinition(new TypeReference("System", "RuntimeTypeHandle", module, corlib, true)));
                }
                type.Interfaces.Add(new InterfaceImplementation(ivt));
                var getter = new MethodDefinition(gfx + ".IVertexType.get_VertexDeclaration",
                    MethodAttributes.Private | MethodAttributes.Final | MethodAttributes.Virtual | MethodAttributes.HideBySig |
                    MethodAttributes.NewSlot | MethodAttributes.SpecialName, vdecl);
                var il = getter.Body.GetILProcessor();
                il.Emit(OpCodes.Ldtoken, type);
                il.Emit(OpCodes.Call, fromHandle);
                il.Emit(OpCodes.Call, helper);
                il.Emit(OpCodes.Ret);
                getter.Overrides.Add(ivtGet);
                type.Methods.Add(getter);
                var prop = new PropertyDefinition(gfx + ".IVertexType.VertexDeclaration", PropertyAttributes.None, vdecl) { GetMethod = getter };
                type.Properties.Add(prop);
                rep.Xna3Shims++;
            }
        }

        /// <summary>Finds XbligCompat.Xna3.{Type}_{Method} with a matching signature.</summary>
        static MethodDefinition FindShim(TypeDefinition shims, MethodReference mr)
        {
            if (shims == null) return null;
            string name = mr.DeclaringType.Name + "_" + (mr.Name == ".ctor" ? "ctor" : mr.Name);
            bool instance = mr.HasThis && mr.Name != ".ctor";
            foreach (var s in shims.Methods)
            {
                if (s.Name != name) continue;
                int extra = instance ? 1 : 0;
                if (s.Parameters.Count != mr.Parameters.Count + extra) continue;
                bool ok = true;
                int generics = mr is GenericInstanceMethod gm ? gm.GenericArguments.Count : 0;
                if (s.GenericParameters.Count != generics) continue;
                for (int i = 0; i < mr.Parameters.Count && ok; i++)
                    ok = Norm(s.Parameters[i + extra].ParameterType) == Norm(mr.Parameters[i].ParameterType);
                if (ok) return s;
            }
            return null;
        }

        /// <summary>Type name with method generic parameters written by position (T[] and !!0[] compare equal).</summary>
        static string Norm(TypeReference t)
        {
            if (t is ArrayType at) return Norm(at.ElementType) + "[]";
            if (t is ByReferenceType br) return Norm(br.ElementType) + "&";
            if (t is GenericParameter gp && gp.Type == GenericParameterType.Method) return "!!" + gp.Position;
            return t.FullName;
        }

        /// <summary>Reference to a shim, carrying over the call's generic arguments when the shim is generic.</summary>
        static MethodReference ShimRef(ModuleDefinition module, MethodDefinition shim, MethodReference call)
        {
            var target = module.ImportReference(shim);
            if (shim.HasGenericParameters && call is GenericInstanceMethod gim)
            {
                var g = new GenericInstanceMethod(target);
                foreach (var a in gim.GenericArguments) g.GenericArguments.Add(a);
                return g;
            }
            return target;
        }

        static readonly HashSet<string> SmallInts = new HashSet<string> { "System.Byte", "System.SByte", "System.Int16", "System.UInt16", "System.Char" };

        /// <summary>XNA 4.0 replaced some byte/short overloads with int ones (e.g. Color constructors). Same IL stack shape.</summary>
        static MethodDefinition Widen(MethodReference mr)
        {
            TypeDefinition t;
            try { t = mr.DeclaringType.Resolve(); } catch { return null; }
            if (t == null) return null;
            foreach (var c in t.Methods)
            {
                if (c.Name != mr.Name || c.Parameters.Count != mr.Parameters.Count || c.HasThis != mr.HasThis) continue;
                bool ok = c.ReturnType.FullName == mr.ReturnType.FullName || mr.Name == ".ctor";
                for (int i = 0; i < c.Parameters.Count && ok; i++)
                {
                    string a = mr.Parameters[i].ParameterType.FullName, b = c.Parameters[i].ParameterType.FullName;
                    ok = a == b || (SmallInts.Contains(a) && b == "System.Int32");
                }
                if (ok) return c;
            }
            return null;
        }

        static VariableDefinition LocalOf(Instruction ins, MethodBody body)
        {
            var op = ins.OpCode;
            if (ins.Operand is VariableDefinition vd) return vd;
            if (op == OpCodes.Ldloc_0 || op == OpCodes.Stloc_0) return body.Variables.Count > 0 ? body.Variables[0] : null;
            if (op == OpCodes.Ldloc_1 || op == OpCodes.Stloc_1) return body.Variables.Count > 1 ? body.Variables[1] : null;
            if (op == OpCodes.Ldloc_2 || op == OpCodes.Stloc_2) return body.Variables.Count > 2 ? body.Variables[2] : null;
            if (op == OpCodes.Ldloc_3 || op == OpCodes.Stloc_3) return body.Variables.Count > 3 ? body.Variables[3] : null;
            return null;
        }

        /// <summary>The address is the last argument of the very next call (a ref/out parameter).
        /// For an out parameter the callee assigns the whole value anyway, so treating it the same is harmless.</summary>
        static bool FlowsIntoRefArg(Instruction ldloca)
        {
            var next = ldloca.Next;
            if (next == null || (next.OpCode != OpCodes.Call && next.OpCode != OpCodes.Callvirt) || !(next.Operand is MethodReference mr)) return false;
            return mr.Parameters.Count > 0 && mr.Parameters[mr.Parameters.Count - 1].ParameterType.FullName.EndsWith("&");
        }

        static readonly HashSet<string> PathTypes = new HashSet<string> { "System.IO.File", "System.IO.Directory" };
        static readonly HashSet<string> PathCtorTypes = new HashSet<string> { "System.IO.FileStream", "System.IO.StreamReader", "System.IO.StreamWriter", "System.IO.FileInfo", "System.IO.DirectoryInfo" };

        /// <summary>File/Directory statics and file-opening constructors whose first argument is a path.</summary>
        static bool IsPathApi(MethodReference mr, bool ctor)
        {
            if (mr.Parameters.Count == 0 || mr.Parameters[0].ParameterType.FullName != "System.String") return false;
            string dt = mr.DeclaringType.FullName;
            return ctor ? mr.Name == ".ctor" && PathCtorTypes.Contains(dt) : !mr.HasThis && PathTypes.Contains(dt);
        }

        /// <summary>
        /// Xbox titles may use "\Content\..." meaning the game folder; on Windows that is the drive root.
        /// Pass the path arguments through Boot.XboxPath. The call instruction object is reused as the first
        /// new instruction so branches and handlers that target it still do.
        /// </summary>
        static void FixPathArgs(MethodDefinition m, Instruction call, MethodReference xboxPath)
        {
            var mr = (MethodReference)call.Operand;
            var op = call.OpCode;
            int n = mr.Parameters.Count;
            bool twoPaths = !mr.HasThis && (mr.Name == "Copy" || mr.Name == "Move" || mr.Name == "Replace");
            var il = m.Body.GetILProcessor();
            var locals = new VariableDefinition[n];
            for (int i = 0; i < n; i++)
            {
                locals[i] = new VariableDefinition(mr.Parameters[i].ParameterType);
                m.Body.Variables.Add(locals[i]);
            }
            var seq = new List<Instruction>();
            for (int i = n - 1; i >= 0; i--)
            {
                if ((i == 0 || (i == 1 && twoPaths)) && mr.Parameters[i].ParameterType.FullName == "System.String")
                    seq.Add(Instruction.Create(OpCodes.Call, xboxPath));
                seq.Add(Instruction.Create(OpCodes.Stloc, locals[i]));
            }
            for (int i = 0; i < n; i++) seq.Add(Instruction.Create(OpCodes.Ldloc, locals[i]));
            seq.Add(Instruction.Create(op, mr));
            call.OpCode = seq[0].OpCode; call.Operand = seq[0].Operand;
            var prev = call;
            for (int i = 1; i < seq.Count; i++) { il.InsertAfter(prev, seq[i]); prev = seq[i]; }
            m.Body.InitLocals = true;
        }

        MethodReference Import(ModuleDefinition module, string typeName, string name, int paramCount = 0)
        {
            var t = compat.GetType(typeName) ?? throw new InvalidOperationException("XbligCompat missing " + typeName);
            var m = t.Methods.First(x => x.Name == name && x.Parameters.Count == paramCount);
            return module.ImportReference(m);
        }
    }
}
