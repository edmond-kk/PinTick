using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace PinTick
{
    [DataContract]
    public sealed partial class MemoTask : INotifyPropertyChanged
    {
        [DataMember(IsRequired = true)] public Guid Id { get; set; }
        [DataMember(IsRequired = true)]
        public string Text
        {
            get { return text; }
            set
            {
                if (text == value)
                    return;
                text = value;
                Notify("Text");
                Notify("RowText");
                Notify("ExpandLabel");
                Notify("ToggleLabel");
                Notify("MenuLabel");
            }
        }
        [DataMember] public long CreatedAt { get; set; }
        [DataMember] public long CompletedAt { get; set; }
        [DataMember(EmitDefaultValue = false)] public List<MemoTask> Children { get; set; }

        private string text;
        private bool expanded;
        private string draftText;
        private string childDraft;
        public event PropertyChangedEventHandler PropertyChanged;

        public bool Expanded
        {
            get { return expanded; }
            set
            {
                if (expanded == value)
                    return;
                expanded = value;
                Notify("Expanded");
            }
        }

        public string DraftText
        {
            get { return draftText; }
            set
            {
                if (draftText == value)
                    return;
                bool wasEditing = IsEditing;
                draftText = value;
                Notify("RowText");
                if (wasEditing != IsEditing)
                    Notify("IsEditing");
            }
        }

        public bool IsEditing { get { return DraftText != null; } }

        public string RowText
        {
            get { return DraftText ?? Text; }
            set
            {
                if (IsEditing)
                    DraftText = value;
            }
        }

        public string ChildDraft
        {
            get { return childDraft; }
            set
            {
                if (childDraft == value)
                    return;
                bool wasAdding = IsAddingChild;
                childDraft = value;
                Notify("ChildDraft");
                if (IsAddingChild != wasAdding)
                {
                    Notify("IsAddingChild");
                    Notify("HasChildRows");
                }
            }
        }

        public bool IsAddingChild { get { return ChildDraft != null; } }
        public bool HasChildRows { get { return HasChildren || IsAddingChild; } }

        internal void ContinueChildInput(List<MemoTask> savedChildren)
        {
            Children = savedChildren;
            ManualProgress = null;
            HideScheduledProgress = false;
            ChildDraft = string.Empty;
            Notify("Children");
            Notify("HasChildren");
            Notify("ChildProgress");
            Notify("ActualProgress");
            Notify("ShowProgress");
        }

        private void Notify(string property)
        {
            var handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(property));
        }

        public bool Done { get { return CompletedAt != 0; } }
        public string CompletionDate
        {
            get { return new DateTime(CompletedAt, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm"); }
        }
        public bool HasChildren { get { return Children != null && Children.Count != 0; } }
        public string ChildProgress { get { return HasChildren ? Children.Count(child => child.Done) + "/" + Children.Count : ""; } }
        public string ExpandLabel { get { return "子待办：" + Text; } }
        public string ToggleLabel { get { return (Done ? "恢复待办：" : "完成待办：") + Text; } }
        public string MenuLabel { get { return "待办操作：" + Text; } }

        public MemoTask Copy()
        {
            return new MemoTask
            {
                Id = Id,
                Text = Text,
                CreatedAt = CreatedAt,
                CompletedAt = CompletedAt,
                Children = Children,
                StartDate = StartDate,
                EndDate = EndDate,
                ManualProgress = ManualProgress,
                HideScheduledProgress = HideScheduledProgress,
                Weight = Weight,
                workdays = workdays,
                Expanded = Expanded,
                DraftText = DraftText,
                ChildDraft = ChildDraft
            };
        }

        public MemoTask WithCompletion(bool done, long now)
        {
            var task = Copy();
            // A manual percentage is the point to resume from when reopening a task.
            if (HasChildren) task.ManualProgress = null;
            task.CompletedAt = done ? (Done ? CompletedAt : now) : 0;
            if (HasChildren)
                task.Children = Children.Select(child => child.WithCompletion(done, now)).ToList();
            return task;
        }

        public void SyncCompletionFromChildren()
        {
            ManualProgress = null;
            HideScheduledProgress = false;
            if (!HasChildren)
                return;
            if (Children.Any(child => !child.Done))
                CompletedAt = 0;
            else if (!Done)
                CompletedAt = Children.Max(child => child.CompletedAt);
        }
    }

    [DataContract]
    internal sealed class MemoState
    {
        [DataMember(IsRequired = true)] public int Version = 2;
        [DataMember(IsRequired = true)] public List<MemoTask> Tasks = new List<MemoTask>();
        [DataMember] public bool Ordered = true;
        [DataMember] public bool Topmost;
        [DataMember] public WindowBounds Bounds;
        public const int DefaultOpacity = 75;
        [DataMember(Name = "WarmOpacity")] public int BackgroundOpacity = DefaultOpacity;
        [DataMember(EmitDefaultValue = false)] public string AccentColor;
        [DataMember(EmitDefaultValue = false)] public PhotoLayout Photo;
        // Modifier flags in the high byte, virtual key in the low byte. Alt + VK_OEM_3.
        public const int DefaultShortcut = 0x01C0;
        [DataMember(EmitDefaultValue = false)] public int ToggleShortcut = DefaultShortcut;
        public const int DefaultPassShortcut = 0x03C0; // Ctrl + Alt + VK_OEM_3
        [DataMember] public int PassShortcut = DefaultPassShortcut;

        internal MemoState WithArchive(List<MemoTask> archive)
        {
            if (archive.Count == 0) return this;
            var result = (MemoState)MemberwiseClone();
            result.Tasks = Tasks.Concat(archive).ToList();
            return result;
        }

        // Old files omitted the default opacity. An explicit zero now means transparent.
        [OnDeserializing]
        private void SetDefaults(StreamingContext context)
        {
            BackgroundOpacity = DefaultOpacity;
            PassShortcut = DefaultPassShortcut;
        }
    }

    [DataContract]
    internal sealed class WindowBounds
    {
        [DataMember] public int X;
        [DataMember] public int Y;
        [DataMember] public double Width;
        [DataMember] public double Height;
        [DataMember] public int LayoutVersion;
    }

    internal sealed partial class MemoStore
    {
        private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(MemoState));
        public string FilePath { get; private set; }

        public MemoStore(string directory)
        {
            Root = Path.GetFullPath(directory);
            FilePath = Path.Combine(Root, "memo.json");
        }

        public void MigrateFrom(string oldDirectory)
        {
            if (File.Exists(FilePath))
                return;

            string directory = Path.GetDirectoryName(FilePath);
            var previous = new MemoStore(oldDirectory);
            if (!File.Exists(previous.FilePath))
            {
                Directory.CreateDirectory(directory);
                return;
            }

            // Validate before moving anything. A sibling directory rename keeps all assets together.
            var saved = previous.Load();
            if (!Directory.Exists(directory))
            {
                try
                {
                    Directory.Move(oldDirectory, directory);
                    return;
                }
                catch (IOException)
                {
                    // A shared handle may prevent renaming but still permit copying.
                    Directory.CreateDirectory(directory);
                }
            }

            // An existing folder may contain unrelated files. Import just the active background
            // and publish the original JSON last, so an interrupted import can be retried.
            if (saved.Photo != null && saved.Photo.Valid)
            {
                string source = saved.Photo.FileName(previous);
                string target = saved.Photo.FileName(this);
                if (File.Exists(source) && !File.Exists(target))
                    CopyForMigration(source, target);
            }
            CopyForMigration(previous.FilePath, FilePath);
        }

        private static void CopyForMigration(string source, string target)
        {
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(source, temporary);
                File.Move(temporary, target);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        public MemoState Load()
        {
            ReadOptions();
            try
            {
                using (var file = File.OpenRead(FilePath))
                {
                    var state = (MemoState)serializer.ReadObject(file);
                    if (state == null || state.Version < 1 || state.Version > 3 || !ValidTasks(state.Tasks))
                        throw new InvalidDataException("数据文件的格式无法识别。");
                    if (state.BackgroundOpacity < 0 || state.BackgroundOpacity > 100)
                        state.BackgroundOpacity = MemoState.DefaultOpacity;
                    // The previous single-key default was zero, usually omitted from JSON.
                    if (state.ToggleShortcut == 0)
                        state.ToggleShortcut = MemoState.DefaultShortcut;
                    // Older files stored creation order and sorted the list only for display.
                    if (!state.Ordered)
                    {
                        state.Tasks = state.Tasks.OrderBy(task => task.Done)
                            .ThenByDescending(task => task.Done ? task.CompletedAt : task.CreatedAt).ToList();
                        state.Ordered = true;
                    }
                    SeparateArchive(state);
                    return state;
                }
            }
            catch (FileNotFoundException)
            {
                return new MemoState();
            }
            catch (DirectoryNotFoundException)
            {
                return new MemoState();
            }
        }

        private static bool ValidTasks(List<MemoTask> tasks)
        {
            if (tasks == null)
                return false;
            var ids = new HashSet<Guid>();
            foreach (var task in tasks)
            {
                if (!ValidTask(task, ids))
                    return false;
                if (task.HasChildren && task.Children.Any(child => !ValidTask(child, ids) || child.HasChildren))
                    return false;
            }
            return true;
        }

        // A local import can be staged while a previous build still owns the checklist.
        // Consume it only at desktop startup under the board mutex, never in an MCP read.
        internal void ImportPendingTasks(MemoState state)
        {
            string path = Path.Combine(Path.GetDirectoryName(FilePath), "pending-tasks.json");
            if (!File.Exists(path)) return;
            MemoState incoming;
            using (var file = File.OpenRead(path))
                incoming = (MemoState)serializer.ReadObject(file);
            if (incoming == null || incoming.Version != 3 || !ValidTasks(incoming.Tasks))
                throw new InvalidDataException("无法读取待导入的清单。");
            var ids = new HashSet<Guid>(state.Tasks.Concat(Archived).Select(t => t.Id));
            var additions = incoming.Tasks.Where(t => !ids.Contains(t.Id)).ToList();
            if (additions.Count > 0)
            {
                var original = state.Tasks;
                var merged = additions.Concat(original).ToList();
                if (!ValidTasks(merged.Concat(Archived).ToList())) throw new InvalidDataException("待办编号重复。");
                state.Tasks = merged;
                try { Save(state); }
                catch { state.Tasks = original; throw; }
            }
            File.Delete(path);
        }

        private static bool ValidTask(MemoTask task, HashSet<Guid> ids)
        {
            return task != null && task.Id != Guid.Empty && !string.IsNullOrWhiteSpace(task.Text) && ids.Add(task.Id);
        }

        public void Save(MemoState state)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var complete = state.WithArchive(Archived);
                    // Older offline helpers would silently strip scheduling fields on a write.
                    if (complete.Tasks.Any(t => t.HasPlanData)) complete.Version = 3;
                    serializer.WriteObject(file, complete);
                    file.Flush(true);
                }

                if (File.Exists(FilePath))
                    File.Replace(temporary, FilePath, null);
                else
                    File.Move(temporary, FilePath);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
