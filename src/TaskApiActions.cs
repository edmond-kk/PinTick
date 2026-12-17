using System;
using System.Collections.Generic;
using System.Linq;
using JsonMap = System.Collections.Generic.Dictionary<string, object>;

namespace PinTick
{
    internal sealed partial class TaskApi
    {
        private static Guid ReadId(object value)
        {
            Guid id;
            if (!Guid.TryParse(value as string, out id)) throw new ArgumentException("请使用清单中的任务编号。");
            return id;
        }

        private static Guid[] AllIds(object value, List<MemoTask> siblings)
        {
            var raw = value as object[];
            if (raw == null || raw.Length != siblings.Count)
                throw new ArgumentException("请提供当前同级全部任务的编号。");
            var ids = raw.Select(ReadId).ToArray();
            if (!new HashSet<Guid>(ids).SetEquals(siblings.Select(item => item.Id)))
                throw new ArgumentException("编号重复或任务列表已变化，请重新读取清单。");
            return ids;
        }

        private object Reorder(List<MemoTask> current, JsonMap args)
        {
            CheckFields(args, "parent_id", "ordered_ids");
            MemoTask parent = null;
            if (args.ContainsKey("parent_id"))
            {
                Guid parentId = ReadId(args["parent_id"]);
                parent = current.FirstOrDefault(t => t.Id == parentId);
                if (parent == null || !parent.HasChildren) throw new ArgumentException("找不到包含子项的父待办。");
            }
            var siblings = parent == null ? current : parent.Children;
            var ids = AllIds(Field(args, "ordered_ids"), siblings);
            if (!siblings.Select(item => item.Id).SequenceEqual(ids))
            {
                var byId = siblings.ToDictionary(item => item.Id);
                var sorted = ids.Select(id => byId[id]).ToList();
                if (parent == null) save(sorted, null);
                else
                {
                    var next = current.ToList();
                    var updated = parent.Copy();
                    updated.Children = sorted;
                    next[next.IndexOf(parent)] = updated;
                    save(next, null);
                }
            }
            return new { parent_id = Field(args, "parent_id"), ordered_ids = ids };
        }

        private static void CheckTarget(JsonMap row, MemoTask task, HashSet<Guid> ids)
        {
            if (task == null || task.Text != (Field(row, "expected_title") as string) || !ids.Add(task.Id))
                throw new ArgumentException("任务不存在、标题已变化或编号重复，请重新读取清单。");
        }

        private object Delete(List<MemoTask> current, JsonMap args)
        {
            CheckFields(args, "tasks");
            var ids = new HashSet<Guid>();
            var removed = new List<JsonMap>();
            var parents = new HashSet<MemoTask>();
            foreach (object item in Rows(args, "tasks"))
            {
                var row = item as JsonMap;
                CheckFields(row, "id", "expected_title", "expected_child_ids");
                Guid id = ReadId(Field(row, "id"));
                var root = Find(current, row["id"]);
                var target = root.Id == id ? root : root.Children.First(c => c.Id == id);
                CheckTarget(row, target, ids);
                if (target.HasChildren || row.ContainsKey("expected_child_ids"))
                    AllIds(Field(row, "expected_child_ids"), target.Children ?? new List<MemoTask>());
                if (target != root) parents.Add(root);
                removed.Add(Summary(target));
            }
            var next = current.Where(t => !ids.Contains(t.Id)).ToList();
            var changed = new List<MemoTask>();
            foreach (var parent in parents)
            {
                if (ids.Contains(parent.Id)) throw new ArgumentException("不能同时删除整组和组内子项。");
                var updated = parent.Copy();
                updated.Children = parent.Children.Where(c => !ids.Contains(c.Id)).ToList();
                updated.RebalanceAfterRemoval();
                if (!updated.HasChildren) { updated.Children = null; updated.Expanded = false; }
                updated.SyncCompletionFromChildren();
                next[next.IndexOf(parent)] = updated;
                changed.Add(updated);
            }
            MoveToggled(current, next);
            save(next, null);
            return new { deleted = removed, updated = changed.Select(Describe).ToArray() };
        }

        private object MoveArchive(List<MemoTask> current, JsonMap args, bool restore)
        {
            CheckFields(args, "tasks");
            var source = restore ? store.Archived : current;
            var ids = new HashSet<Guid>();
            var targets = new List<MemoTask>();
            foreach (object item in Rows(args, "tasks"))
            {
                var row = item as JsonMap;
                CheckFields(row, "id", "expected_title");
                Guid id = ReadId(Field(row, "id"));
                var task = source.FirstOrDefault(t => t.Id == id);
                CheckTarget(row, task, ids);
                if (!BoardOptions.CanArchive(task)) throw new ArgumentException("仅可归档已完成的整项待办。");
                targets.Add(task);
            }
            var options = store.Options.Copy();
            options.Marks.RemoveAll(m => ids.Contains(m.Id));
            options.Marks.AddRange(targets.Select(t => new ArchiveMark {
                Id = t.Id, CompletedAt = t.CompletedAt, Restored = restore
            }));
            var next = restore ? current.Concat(targets).ToList() : current.Where(t => !ids.Contains(t.Id)).ToList();
            save(next, options);
            // Keep the same list instance for an open archive window.
            if (restore) store.Archived.RemoveAll(t => ids.Contains(t.Id));
            else store.Archived.AddRange(targets);
            return new { archived = !restore, updated = targets.Select(Describe).ToArray() };
        }

        private static void MoveToggled(List<MemoTask> current, List<MemoTask> next)
        {
            var previous = current.ToDictionary(t => t.Id);
            var moved = next.Where(t => !previous.ContainsKey(t.Id) || previous[t.Id].Done != t.Done).ToList();
            if (moved.Count == 0) return;
            var ids = new HashSet<Guid>(moved.Select(t => t.Id));
            next.RemoveAll(t => ids.Contains(t.Id));
            next.InsertRange(0, moved.Where(t => !t.Done));
            next.InsertRange(next.FindLastIndex(t => !t.Done) + 1, moved.Where(t => t.Done));
        }
    }
}
