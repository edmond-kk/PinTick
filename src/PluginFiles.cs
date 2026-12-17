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
        private readonly List<Edit> removals = new List<Edit>();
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

        internal void Transfer(string source, string target, bool required)
        {
            if (File.Exists(target) || Directory.Exists(target))
                throw new InvalidDataException("目标位置已有 " + Path.GetFileName(target) + "，请选择其他文件夹。");
            var data = Read(source);
            if (data == null)
            {
                if (required) throw new FileNotFoundException("找不到原数据文件。", source);
                return;
            }
            Add(target, null, data);
            removals.Add(new Edit { Path = source, Before = data });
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
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(data, 0, data.Length);
                    output.Flush(true);
                }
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
                // Publish the location only after all destination files exist, then retire the originals.
                edits.AddRange(removals);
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
                    catch (Exception)
                    {
                        // Never discard the destination if restoring the source fails.
                        if (removals.Count != 0)
                            throw new InvalidDataException("无法完整恢复原数据，已保留副本，请检查两个目录。");
                        failed = true;
                    }
                }
                if (failed) throw new IOException("部分变更未能回滚，请检查原目录和目标目录。");
                throw;
            }
        }
    }
}
