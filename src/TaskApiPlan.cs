using System;
using System.Collections.Generic;
using System.Linq;
using JsonMap = System.Collections.Generic.Dictionary<string, object>;

namespace PinTick
{
    internal sealed partial class TaskApi
    {
        private static JsonMap Summary(MemoTask task)
        {
            return new JsonMap {
                { "id", task.Id.ToString() }, { "title", task.Text }, { "done", task.Done },
                { "created_at", Time(task.CreatedAt) }, { "completed_at", Time(task.CompletedAt) }
            };
        }

        private JsonMap Describe(MemoTask task) { return Describe(task, null); }

        private JsonMap Describe(MemoTask task, Func<MemoTask, bool> includeChild)
        {
            var row = Summary(task);
            row["children"] = null;
            if (task.HasChildren)
            {
                var shares = task.WorkloadShares(false);
                var children = new List<JsonMap>();
                for (int i = 0; i < task.Children.Count; i++)
                {
                    var child = task.Children[i];
                    if (includeChild != null && !includeChild(child)) continue;
                    var detail = Summary(child);
                    detail["weight"] = shares[i];
                    children.Add(detail);
                }
                row["children"] = children;
            }
            else if (includeChild != null) row["children"] = new JsonMap[0];

            DateTime start, end;
            bool hasEnd = MemoTask.ReadDate(task.EndDate, out end);
            int? expected = null;
            if (hasEnd && MemoTask.ReadDate(task.StartDate, out start) && start <= end &&
                MemoTask.WorkingDays(start, end, store.Options.Workdays) > 0)
                expected = MemoTask.Estimate(start, end, today, store.Options.Workdays);

            double? progress = task.Done || task.ShowProgress ? (double?)task.ActualProgress : null;
            row["start_date"] = task.StartDate;
            row["end_date"] = task.EndDate;
            row["progress"] = progress;
            row["progress_visible"] = task.ShowProgress;
            row["progress_source"] = task.HasChildren ? "children" : task.Done ? "completed" :
                task.ManualProgress.HasValue ? "manual" : task.ShowProgress ? "schedule" : "unset";
            row["expected_progress"] = expected;
            row["behind_schedule"] = task.Done ? false :
                (expected.HasValue && progress.HasValue ? (bool?)(progress.Value < expected.Value) : null);
            row["overdue"] = !task.Done && hasEnd && end < today;
            return row;
        }

        private object ListTasks(List<MemoTask> tasks, JsonMap args)
        {
            CheckFields(args, "filter");
            string filter = args.ContainsKey("filter") ? args["filter"] as string : "all";
            if (filter != "all" && filter != "overdue" && filter != "behind_schedule")
                throw new ArgumentException("filter 可选 all、overdue 或 behind_schedule。");
            int mask = store.Options.Workdays;
            return new {
                local_date = MemoTask.DateText(today),
                workdays = Enumerable.Range(1, 7).Where(day => (mask & (1 << (day - 1))) != 0).ToArray(),
                tasks = tasks.Select(Describe).Where(t => filter == "all" || Equals(t[filter], true)).ToArray()
            };
        }

        private static string ReadPlanDate(JsonMap row, string key, string previous)
        {
            if (!row.ContainsKey(key)) return previous;
            if (row[key] == null) return null;
            return MemoTask.DateText(DateArgument(row, key).Value);
        }

        private MemoTask ApplyPlan(MemoTask task, JsonMap row, bool creating, long now)
        {
            if (row.ContainsKey("start_date") || row.ContainsKey("end_date"))
            {
                task.StartDate = ReadPlanDate(row, "start_date", task.StartDate);
                task.EndDate = ReadPlanDate(row, "end_date", task.EndDate);
                if (task.Scheduled)
                {
                    DateTime start, end;
                    if (!MemoTask.ReadDate(task.StartDate, out start) || !MemoTask.ReadDate(task.EndDate, out end) || start > end)
                        throw new ArgumentException("开始日期不能晚于结束日期。");
                    if (MemoTask.WorkingDays(start, end, store.Options.Workdays) == 0)
                        throw new ArgumentException("这段日期没有工作日，请调整日期。");
                }
                else task.HideScheduledProgress = false;
            }
            if (row.ContainsKey("progress"))
            {
                if (task.HasChildren) throw new ArgumentException("有子项时由子项占比自动计算进度。");
                if (row["progress"] == null)
                {
                    task.ManualProgress = null;
                    task.HideScheduledProgress = task.Scheduled;
                }
                else
                {
                    int value = PageArgument(row, "progress", 0, 0, 100);
                    if ((value == 100) != task.Done) task = task.WithCompletion(value == 100, now);
                    if (value < 100) task.ManualProgress = value;
                    task.HideScheduledProgress = false;
                }
            }
            if (row.ContainsKey("weights")) ApplyWeights(task, row["weights"], creating);
            return task;
        }

        private static decimal Percentage(object input)
        {
            if (!(input is int || input is decimal || input is double || input is long))
                throw new ArgumentException("占比必须为数字。");
            decimal value = Convert.ToDecimal(input);
            if (value < 0 || value > 100 || decimal.Round(value, 2) != value)
                throw new ArgumentException("占比应为 0 至 100，最多保留两位小数。");
            return value;
        }

        private static void ApplyWeights(MemoTask task, object input, bool creating)
        {
            if (!task.HasChildren) throw new ArgumentException("请先添加子项。");
            if (input == null)
            {
                task.ApplyWorkload(task.WorkloadShares(true));
                return;
            }
            var rows = input as object[];
            if (rows == null || rows.Length != task.Children.Count)
                throw new ArgumentException("请一次指定全部子项的占比。");
            decimal[] values;
            if (creating) values = rows.Select(Percentage).ToArray();
            else
            {
                // Match by id so reordering the group cannot reassign someone's share.
                var weights = new Dictionary<Guid, decimal>();
                foreach (var entry in rows)
                {
                    var pair = entry as JsonMap;
                    CheckFields(pair, "id", "weight");
                    Guid id = ReadId(Field(pair, "id"));
                    if (weights.ContainsKey(id)) throw new ArgumentException("子项编号重复。");
                    weights.Add(id, Percentage(Field(pair, "weight")));
                }
                if (task.Children.Any(child => !weights.ContainsKey(child.Id)))
                    throw new ArgumentException("子项已变化，请重新读取清单。");
                values = task.Children.Select(c => weights[c.Id]).ToArray();
            }
            if (values.Sum() != 100) throw new ArgumentException("全部子项占比之和必须为 100%。");
            task.ApplyWorkload(values);
        }
    }
}
