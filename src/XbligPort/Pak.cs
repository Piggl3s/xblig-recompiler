// Support for content archives that pack many .xnb files into one file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace XbligPort
{
    public static class Pak
    {
        /// <summary>
        /// EasyPak format (used by e.g. Diehard Dungeon): repeated [int32 dataLength][int16 nameLength][ascii name][data].
        /// Returns false if the file is not in this format (it is then left untouched).
        /// </summary>
        public static bool TryConvertEasyPak(string path, XnbConverter conv, string tempDir, XnbReport report, Action<string> log)
        {
            byte[] d = File.ReadAllBytes(path);
            var entries = new List<(string name, byte[] data)>();
            int p = 0;
            while (p < d.Length)
            {
                if (p + 6 > d.Length) return false;
                int len = BitConverter.ToInt32(d, p);
                int nl = BitConverter.ToUInt16(d, p + 4);
                if (len < 0 || nl == 0 || nl > 1024 || p + 6 + nl + len > d.Length) return false;
                string name = Encoding.ASCII.GetString(d, p + 6, nl);
                var data = new byte[len];
                Buffer.BlockCopy(d, p + 6 + nl, data, 0, len);
                entries.Add((name, data));
                p += 6 + nl + len;
            }
            if (entries.Count == 0) return false;

            string work = Path.Combine(tempDir, "pak_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            var o = new MemoryStream();
            int converted = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                var (name, data) = entries[i];
                byte[] outData = data;
                if (data.Length > 10 && data[0] == 'X' && data[1] == 'N' && data[2] == 'B')
                {
                    string tmp = Path.Combine(work, i + ".xnb");
                    File.WriteAllBytes(tmp, data);
                    try { conv.ConvertFile(tmp, work); outData = File.ReadAllBytes(tmp); converted++; }
                    catch (Exception ex) { report.Warnings.Add($"{Path.GetFileName(path)}:{name}: {ex.Message}"); }
                }
                var nb = Encoding.ASCII.GetBytes(name);
                o.Write(BitConverter.GetBytes(outData.Length), 0, 4);
                o.Write(BitConverter.GetBytes((ushort)nb.Length), 0, 2);
                o.Write(nb, 0, nb.Length);
                o.Write(outData, 0, outData.Length);
            }
            File.WriteAllBytes(path, o.ToArray());
            try { Directory.Delete(work, true); } catch { }
            log($"  {Path.GetFileName(path)}: converted {converted} of {entries.Count} packed assets");
            return true;
        }
    }
}
