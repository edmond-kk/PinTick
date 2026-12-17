using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JsonMap = System.Collections.Generic.Dictionary<string, object>;

namespace PinTick
{
    // One call is one transaction. Work on copies so validation and save failures leave the UI alone.
    internal sealed partial class TaskApi
    {
        private readonly MemoStore store;
        private readonly DateTime today = DateTime.Today;
        // Archive moves only change visibility marks. All other writes only change memo.json.
        private readonly Action<List<MemoTask>, BoardOptions> save;

        internal TaskApi(MemoStore store, Action<List<MemoTask>, BoardOptions> save)
        {
            this.store = store;
            this.save = save;
        }

        private static void CheckFields(JsonMap row, params string[] keys)
        {
            if (row == null) throw new ArgumentException("缺少对象参数。");
            foreach (string key in row.Keys)
                if (!keys.Contains(key)) throw new ArgumentException("不支持的字段：" + key);
        }

        private static object Field(JsonMap row, string key)
        {
            object value;
            return row.TryGetValue(key, out value) ? value : null;
        }

        private static object[] Rows(JsonMap args, string key)
        {
            var rows = Field(args, key) as object[];
            if (rows == null || rows.Length == 0 || rows.Length > 100)
                throw new ArgumentException(key + " 需要 1 至 100 项。");
            return rows;
        }

        private static string Title(object value)
        {
            var text = value as string;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 1024 || text.Contains("\0"))
                throw new ArgumentException("标题不能为空或超过 1024 个字符。");
            return text.Trim();
        }

        private static string Time(long ticks)
        {
            return ticks <= 0 ? null : new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("o");
        }

        private static MemoTask Add(List<MemoTask> list, string title, List<string> skipped)
        {
            if (list.Any(item => string.Equals(item.Text.Trim(), title, StringComparison.OrdinalIgnoreCase)))
            {
                skipped.Add(title);
                return null;
            }
            var task = new MemoTask { Id = Guid.NewGuid(), Text = title, CreatedAt = DateTime.UtcNow.Ticks };
            list.Add(task);
            return task;
        }

        private static MemoTask Find(IEnumerable<MemoTask> tasks, object key)
        {
            Guid id;
            if (Guid.TryParse(key as string, out id))
                foreach (var task in tasks)
                    if (task.Id == id || (task.HasChildren && task.Children.Any(c => c.Id == id)))
                        return task;
            throw new ArgumentException("找不到对应任务，请重新读取清单。");
        }

        private static DateTime? DateArgument(JsonMap args, string key)
        {
            if (!args.ContainsKey(key)) return null;
            DateTime day;
            if (!DateTime.TryParseExact(args[key] as string, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out day))
                throw new ArgumentException(key + " 应为 YYYY-MM-DD 格式的本地日期。");
            return day;
        }

        private static int PageArgument(JsonMap args, string key, int fallback, int min, int max)
        {
            if (!args.ContainsKey(key)) return fallback;
            if (!(args[key] is int) || (int)args[key] < min || (int)args[key] > max)
                throw new ArgumentException(key + " 超出可用范围。");
            return (int)args[key];
        }

        private object ListArchive(JsonMap args)
        {
            CheckFields(args, "start_date", "end_date", "offset", "limit");
            DateTime? from = DateArgument(args, "start_date"), to = DateArgument(args, "end_date");
            if (from > to) throw new ArgumentException("开始日期不能晚于结束日期。");
            int offset = PageArgument(args, "offset", 0, 0, int.MaxValue);
            int limit = PageArgument(args, "limit", 50, 1, 100);
            Func<MemoTask, bool> matches = item =>
            {
                if (!item.Done) return false;
                var date = new DateTime(item.CompletedAt, DateTimeKind.Utc).ToLocalTime().Date;
                return (!from.HasValue || date >= from.Value) && (!to.HasValue || date <= to.Value);
            };
            // A child can be completed days before its parent. Keep its group for context.
            var groups = store.Archived.Select(parent => new {
                parent, inRange = matches(parent),
                children = parent.HasChildren ? parent.Children.Where(matches).ToList() : new List<MemoTask>()
            }).Where(group => group.inRange || group.children.Count > 0)
              .OrderByDescending(group => group.inRange ? group.parent.CompletedAt : group.children.Max(c => c.CompletedAt))
              .ThenBy(group => group.parent.Id).ToList();
            var page = groups.Skip(offset).Take(limit).Select(group => {
                var row = Describe(group.parent, matches);
                row["completed_in_range"] = group.inRange;
                return row;
            }).ToArray();
            return new {
                local_date = MemoTask.DateText(today),
                total_groups = groups.Count,
                next_offset = offset + page.Length < groups.Count ? (int?)(offset + page.Length) : null,
                tasks = page
            };
        }

        public object Execute(List<MemoTask> current, JsonMap input)
        {
            var tool = Field(input, "name") as string;
            var args = Field(input, "arguments") as JsonMap ?? new JsonMap();
            if (tool == "list_tasks") return ListTasks(current, args);
            if (tool == "list_archived_tasks") return ListArchive(args);
            if (tool == "reorder_tasks") return Reorder(current, args);
            if (tool == "delete_tasks") return Delete(current, args);
            if (tool == "archive_tasks" || tool == "restore_tasks") return MoveArchive(current, args, tool == "restore_tasks");
            if (tool != "add_tasks" && tool != "update_tasks")
                throw new ArgumentException("未知的 PinTick 工具。");
            CheckFields(args, tool == "add_tasks" ? "tasks" : "changes");
            var next = current.ToList();
            var changed = new HashSet<Guid>();
            var skipped = new List<string>();
            var seen = new HashSet<Guid>();
            var groups = new HashSet<Guid>();
            var now = DateTime.UtcNow.Ticks;

            foreach (object entry in Rows(args, tool == "add_tasks" ? "tasks" : "changes"))
            {
                var row = entry as JsonMap;
                if (row == null) throw new ArgumentException("每条任务必须是对象。");
                MemoTask old, root;
                if (tool == "add_tasks")
                {
                    bool append = row.ContainsKey("parent_id");
                    if (append) CheckFields(row, "parent_id", "subtasks");
                    else CheckFields(row, "title", "subtasks", "start_date", "end_date", "progress", "weights");
                    if (append == row.ContainsKey("title"))
                        throw new ArgumentException("每行选择 title 或 parent_id 其中一个。");
                    var subs = row.ContainsKey("subtasks") ? Rows(row, "subtasks") : new object[0];
                    if (append)
                    {
                        old = Find(next, row["parent_id"]);
                        if (old.Id != Guid.Parse((string)row["parent_id"]) || subs.Length == 0)
                            throw new ArgumentException("只能向父待办追加子项。");
                        root = old.Copy();
                    }
                    else
                    {
                        old = null;
                        root = Add(next, Title(row["title"]), skipped);
                        if (root == null) continue;
                    }
                    if (subs.Length > 0)
                    {
                        root.Children = root.HasChildren ? root.Children.ToList() : new List<MemoTask>();
                        int before = root.Children.Count;
                        foreach (object sub in subs) Add(root.Children, Title(sub), skipped);
                        if (row.ContainsKey("weights") && root.Children.Count != subs.Length)
                            throw new ArgumentException("分配占比时子项不能重名。");
                        if (before == root.Children.Count) continue;
                        root.SyncCompletionFromChildren();
                    }
                    if (!append)
                    {
                        // Completing a new task at 100% produces a replacement object.
                        root = ApplyPlan(root, row, true, now);
                        next[next.Count - 1] = root;
                    }
                }
                else
                {
                    CheckFields(row, "id", "expected_title", "done", "whole_group", "new_title",
                        "start_date", "end_date", "progress", "weights");
                    old = Find(next, Field(row, "id"));
                    var id = Guid.Parse((string)row["id"]);
                    bool child = old.Id != id;
                    var task = child ? old.Children.First(c => c.Id == id) : old;
                    if (!seen.Add(id) || task.Text != (Field(row, "expected_title") as string))
                        throw new ArgumentException("任务标题已变化或 ID 重复，请重新读取清单。");
                    var replacement = task.Copy();
                    bool plan = row.ContainsKey("start_date") || row.ContainsKey("end_date") ||
                                row.ContainsKey("progress") || row.ContainsKey("weights");
                    if (plan && child) throw new ArgumentException("日期、进度和占比请在父项设置。");
                    if (row.ContainsKey("progress") && row.ContainsKey("done"))
                        throw new ArgumentException("请勿同时指定进度和完成状态。");
                    if (row.ContainsKey("done"))
                    {
                        if (!(row["done"] is bool)) throw new ArgumentException("done 必须是布尔值。");
                        if (task.HasChildren && !Equals(Field(row, "whole_group"), true))
                            throw new ArgumentException("请按子项更新，整组操作需要 whole_group。");
                        if (task.HasChildren && changed.Contains(old.Id) || child && groups.Contains(old.Id))
                            throw new ArgumentException("不能同时更新整组及其子项。");
                        if (task.HasChildren) groups.Add(old.Id);
                        replacement = task.WithCompletion((bool)row["done"], now);
                    }
                    else if (!row.ContainsKey("new_title") && !plan)
                        throw new ArgumentException("未指定要修改的内容。");
                    if (plan) replacement = ApplyPlan(replacement, row, false, now);
                    if (row.ContainsKey("new_title")) replacement.Text = Title(row["new_title"]);
                    if (!plan && replacement.Text == task.Text && replacement.Done == task.Done &&
                        !(task.HasChildren && row.ContainsKey("done") && task.Children.Any(c => c.Done != replacement.Done)))
                        continue;
                    root = replacement;
                    if (child)
                    {
                        root = old.Copy();
                        root.Children = old.Children.Select(c => c.Id == id ? replacement : c).ToList();
                        if (task.Done != replacement.Done) root.SyncCompletionFromChildren();
                    }
                }
                if (old != null) next[next.IndexOf(old)] = root;
                changed.Add(root.Id);
            }
            if (changed.Count > 0)
            {
                MoveToggled(current, next);
                save(next, null);
            }
            return new { updated = next.Where(t => changed.Contains(t.Id)).Select(Describe).ToArray(), skipped };
        }
    }

    internal sealed partial class BoardWindow
    {
        internal object ApplyTool(JsonMap request)
        {
            if (!LocalPlugin.Active(System.IO.Path.GetDirectoryName(store.FilePath)))
                throw new InvalidOperationException("PinTick 插件已停用。");
            var api = new TaskApi(store, (next, options) =>
            {
                if (exitRequested || editingId.HasValue || finishingInput || dragItem != null || draftPhoto != null || taskEditor != null)
                    throw new InvalidOperationException("PinTick 正在编辑或拖动，请稍后重试。");
                if (options != null) store.SaveOptions(options);
                else if (!Commit(next, Topmost))
                    throw new InvalidOperationException("PinTick 未能保存修改。");
                var keep = new HashSet<Guid>(next.Select(t => t.Id));
                for (int i = tasks.Count - 1; i >= 0; i--)
                    if (!keep.Contains(tasks[i].Id)) tasks.RemoveAt(i);
                for (int i = 0; i < next.Count; i++)
                {
                    if (i < tasks.Count && tasks[i] == next[i]) continue;
                    int from = -1;
                    for (int j = i; j < tasks.Count; j++)
                        if (tasks[j].Id == next[i].Id) { from = j; break; }
                    if (from < 0) tasks.Insert(i, next[i]);
                    else
                    {
                        if (from != i) tasks.Move(from, i);
                        tasks[i] = next[i];
                    }
                }
                UpdateEmptyState();
            });
            int archived = store.Archived.Count;
            var result = api.Execute(tasks.ToList(), request);
            if (preferencesWindow != null && archived != store.Archived.Count) preferencesWindow.RefreshArchive();
            return result;
        }
    }
}
