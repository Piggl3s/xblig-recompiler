// Some engines (e.g. TorqueX) ship part of their content as .xnb byte arrays inside the assembly's
// embedded .resources, loaded through a ResourceContentManager. Those need the same Xbox -> PC conversion.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Resources;
using Mono.Cecil;

namespace XbligPort
{
    public static class EmbeddedContent
    {
        /// <summary>Converts Xbox .xnb byte arrays inside the assembly's .resources. Returns how many were converted.</summary>
        public static int Convert(string asmPath, XnbConverter conv, string gameDir, string tempDir, XnbReport report)
        {
            byte[] original = File.ReadAllBytes(asmPath);
            ModuleDefinition module;
            // Only the resources are touched here, so read lazily (nothing needs resolving)
            if (original.AsSpan().IndexOf(".resources"u8) < 0) return 0;
            try { module = ModuleDefinition.ReadModule(new MemoryStream(original), new ReaderParameters { ReadingMode = ReadingMode.Deferred }); }
            catch (Exception ex) { report.Warnings.Add($"{Path.GetFileName(asmPath)}: embedded content not checked ({ex.Message})"); return 0; }
            int converted = 0;
            using (module)
            {
                foreach (var res in module.Resources.OfType<EmbeddedResource>().ToList())
                {
                    if (!res.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) continue;
                    byte[] data = res.GetResourceData();
                    var entries = new List<(string name, string type, byte[] data)>();
                    bool any = false;
                    try
                    {
                        using var reader = new ResourceReader(new MemoryStream(data));
                        var it = reader.GetEnumerator();
                        while (it.MoveNext())
                        {
                            string key = (string)it.Key;
                            reader.GetResourceData(key, out string type, out byte[] raw);
                            if (type == "ResourceTypeCode.ByteArray" && raw.Length > 14 && raw[4] == 'X' && raw[5] == 'N' && raw[6] == 'B' && raw[7] == 'x')
                            {
                                int len = BitConverter.ToInt32(raw, 0);
                                string folder = Path.Combine(gameDir, "_embedded_content", Path.GetFileNameWithoutExtension(asmPath));
                                Directory.CreateDirectory(folder);
                                string file = Path.Combine(folder, Safe(key) + ".xnb");
                                File.WriteAllBytes(file, raw.Skip(4).Take(len).ToArray());
                                try
                                {
                                    conv.ConvertFile(file, tempDir);
                                    byte[] pc = File.ReadAllBytes(file);
                                    raw = BitConverter.GetBytes(pc.Length).Concat(pc).ToArray();
                                    any = true; converted++;
                                }
                                catch (Exception ex) { report.Warnings.Add($"{Path.GetFileName(asmPath)} resource {key}: {ex.Message}"); }
                            }
                            else if (XboxEffectStart(raw) is int at && at >= 0)
                            {
                                // a raw Xbox effect binary (e.g. DPSF's built-in shaders), passed to new Effect(device, bytes)
                                bool prefixed = at == 4;
                                int len = prefixed ? BitConverter.ToInt32(raw, 0) : raw.Length;
                                byte[] pc = conv.TranslateRawEffect(raw.Skip(at).Take(len).ToArray(),
                                    Path.Combine("_embedded", Path.GetFileNameWithoutExtension(asmPath), Safe(key)), tempDir, out string why);
                                if (pc != null) { raw = prefixed ? BitConverter.GetBytes(pc.Length).Concat(pc).ToArray() : pc; any = true; converted++; }
                                else report.Warnings.Add($"{Path.GetFileName(asmPath)} shader resource {key}: {why}");
                            }
                            entries.Add((key, type, raw));
                        }
                    }
                    catch (Exception ex) { report.Warnings.Add($"{Path.GetFileName(asmPath)}: could not read {res.Name} ({ex.Message})"); continue; }
                    if (!any) continue;
                    var ms = new MemoryStream();
                    using (var writer = new ResourceWriter(ms))
                    {
                        foreach (var (name, type, raw) in entries) writer.AddResourceData(name, type, raw);
                        writer.Generate();
                        var newRes = new EmbeddedResource(res.Name, res.Attributes, ms.ToArray());
                        int idx = module.Resources.IndexOf(res);
                        module.Resources[idx] = newRes;
                    }
                }
                if (converted > 0) module.Write(asmPath);
            }
            string tmpDir = Path.Combine(gameDir, "_embedded_content");
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            return converted;
        }

        /// <summary>Offset (0, or 4 after a length prefix) of an Xbox effect binary (big-endian 0xBCF00BCF), or -1.</summary>
        static int XboxEffectStart(byte[] raw)
        {
            foreach (int at in new[] { 4, 0 })
                if (raw.Length > at + 64 && raw[at] == 0xBC && raw[at + 1] == 0xF0 && raw[at + 2] == 0x0B && raw[at + 3] == 0xCF) return at;
            return -1;
        }

        static string Safe(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }
    }
}
