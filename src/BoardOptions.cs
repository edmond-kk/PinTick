using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace PinTick
{
    [DataContract]
    internal sealed class ArchiveMark
    {
        [DataMember] public Guid Id;
        [DataMember] public long CompletedAt;
        [DataMember] public bool Restored;
    }

    [DataContract]
    internal sealed class BoardOptions
    {
        [DataMember] public string Title = "PinTick";
        [DataMember] public int TextSize = 13;
        [DataMember] public int Spacing = 1;
        [DataMember] public bool HideControls;
        [DataMember] public bool HideFullscreen = true;
        [DataMember] public int Workdays = 31; // Monday is bit zero.
        // -1 never, 0 immediately, 1 next local day, 7 after seven days.
        [DataMember] public int ArchiveDays = 7;
        [DataMember] public List<ArchiveMark> Marks = new List<ArchiveMark>();

        [OnDeserializing]
        private void Defaults(StreamingContext context)
        {
            TextSize = 13;
            Spacing = 1;
            HideFullscreen = true;
            Workdays = 31;
            ArchiveDays = 7;
        }

        internal BoardOptions Copy()
        {
            var result = (BoardOptions)MemberwiseClone();
            result.Marks = Marks.ToList();
            return result;
        }

        internal void Normalize()
        {
            Title = string.IsNullOrWhiteSpace(Title) ? "PinTick" : Title.Trim();
            TextSize = Math.Max(11, Math.Min(22, TextSize));
            Spacing = Math.Max(0, Math.Min(2, Spacing));
            if (Workdays < 1 || Workdays > 127) Workdays = 31;
            if (ArchiveDays != -1 && ArchiveDays != 0 && ArchiveDays != 1 && ArchiveDays != 7) ArchiveDays = 7;
            if (Marks == null) Marks = new List<ArchiveMark>();
        }

        internal bool Due(MemoTask task, DateTime localNow)
        {
            if (ArchiveDays < 0 || !CanArchive(task)) return false;
            if (Marks.Any(m => m.Restored && m.Id == task.Id && m.CompletedAt == task.CompletedAt))
                return false;
            var completed = new DateTime(task.CompletedAt, DateTimeKind.Utc).ToLocalTime();
            return ArchiveDays == 0 || (ArchiveDays == 1 ? completed.Date < localNow.Date :
                completed <= localNow.AddDays(-7));
        }

        internal static bool CanArchive(MemoTask task)
        {
            return task.CompletedAt > 0 && task.CompletedAt <= DateTime.MaxValue.Ticks &&
                   (!task.HasChildren || task.Children.All(c => c.Done));
        }
    }

    internal sealed partial class MemoStore
    {
        // Keep the complete task tree in memo.json for compatibility with installed MCP helpers.
        // Only the visibility of a particular completion is recorded in preferences.json.
        internal BoardOptions Options = new BoardOptions();
        internal List<MemoTask> Archived = new List<MemoTask>();
        private string OptionsPath { get { return Path.Combine(Path.GetDirectoryName(FilePath), "preferences.json"); } }
        internal bool IsFirstRun { get { return !File.Exists(FilePath) && !File.Exists(OptionsPath); } }

        private void ReadOptions()
        {
            Archived.Clear();
            if (!File.Exists(OptionsPath))
            {
                Options = new BoardOptions();
                return;
            }
            using (var stream = File.OpenRead(OptionsPath))
                Options = (BoardOptions)new DataContractJsonSerializer(typeof(BoardOptions)).ReadObject(stream);
            if (Options == null) throw new InvalidDataException("设置文件无法读取。");
            Options.Normalize();
        }

        private void SeparateArchive(MemoState state)
        {
            if (Options.Marks.Count == 0) return;
            var done = state.Tasks.Where(BoardOptions.CanArchive).ToDictionary(t => t.Id);
            Options.Marks.RemoveAll(m => m == null || !done.ContainsKey(m.Id) || done[m.Id].CompletedAt != m.CompletedAt);
            var ids = new HashSet<Guid>(Options.Marks.Where(m => !m.Restored).Select(m => m.Id));
            Archived = state.Tasks.Where(t => ids.Contains(t.Id)).ToList();
            state.Tasks.RemoveAll(t => ids.Contains(t.Id));
        }

        internal void SaveOptions(BoardOptions options)
        {
            options.Normalize();
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string path = OptionsPath, temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = File.Create(temp))
                {
                    new DataContractJsonSerializer(typeof(BoardOptions)).WriteObject(stream, options);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                Options = options;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
