using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace PinTick
{
    // Prepare every edit first. A bad config or concurrent client write must not leave a half install.
    internal sealed class PluginFiles
    {
        private sealed class Edit
        {
            public string Path;
            public byte[] Before, After;
        }

        private readonly List<Edit> edits = new List<Edit>();
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal bool Changed { get { return edits.Count != 0; } }

        internal void Text(string path, Func<string, string> edit)
        {
            byte[] before = Read(path);
            var value = before == null ? null : Utf8.GetString(before);
            bool bom = value != null && value.StartsWith("\uFEFF", StringComparison.Ordinal);
            if (bom) value = value.Substring(1);
            string next = edit(value);
            if (next == value) return;
            Add(path, before, next == null ? null : Utf8.GetBytes(bom ? "\uFEFF" + next : next));
        }

        internal void Copy(string source, string destination)
        {
            Add(destination, Read(destination), File.ReadAllBytes(source));
        }

        private static byte[] Read(string path)
        {
            try { return File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private static bool Same(byte[] a, byte[] b)
        {
            return a == b || (a != null && b != null && a.SequenceEqual(b));
        }

        private void Add(string path, byte[] before, byte[] after)
        {
            if (!Same(before, after)) edits.Add(new Edit { Path = path, Before = before, After = after });
        }

        private static void Write(string path, byte[] previous, byte[] data)
        {
            if (!Same(Read(path), previous))
                throw new IOException("客户端配置刚刚发生变化，请重试。");
            if (data == null) { File.Delete(path); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, data);
                if (previous == null) File.Move(temp, path);
                else File.Replace(temp, path, null);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal void Commit()
        {
            int applied = 0;
            try
            {
                foreach (var edit in edits)
                {
                    Write(edit.Path, edit.Before, edit.After);
                    applied++;
                }
            }
            catch
            {
                bool failed = false;
                while (applied > 0)
                {
                    var edit = edits[--applied];
                    try { Write(edit.Path, edit.After, edit.Before); }
                    catch (Exception) { failed = true; }
                }
                if (failed) throw new IOException("客户端正在改写配置，部分变更未能回滚。请关闭客户端后重试。");
                throw;
            }
        }
    }
}
