using System;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;

namespace PinTick
{
    public sealed partial class MemoTask
    {
        [DataMember(EmitDefaultValue = false)] public string StartDate { get; set; }
        [DataMember(EmitDefaultValue = false)] public string EndDate { get; set; }
        [DataMember(EmitDefaultValue = false)] public int? ManualProgress { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool HideScheduledProgress { get; set; }
        [DataMember(EmitDefaultValue = false)] public decimal? Weight { get; set; }
        private int workdays = 31;

        internal bool HasPlanData
        {
            get { return StartDate != null || EndDate != null || ManualProgress.HasValue ||
                (HasChildren && Children.Any(c => c.Weight.HasValue)); }
        }

        public bool Scheduled { get { return !string.IsNullOrEmpty(StartDate) && !string.IsNullOrEmpty(EndDate); } }
        public bool ShowProgress
        {
            get { return !Done && (HasChildren || ManualProgress.HasValue || (Scheduled && !HideScheduledProgress)); }
        }

        internal static bool ReadDate(string text, out DateTime day)
        {
            return DateTime.TryParseExact(text, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
        }

        internal static string DateText(DateTime day)
        {
            return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        internal static int WorkingDays(DateTime start, DateTime end, int mask)
        {
            int days = (end.Date - start.Date).Days + 1;
            if (days <= 0) return 0;
            int first = ((int)start.DayOfWeek + 6) % 7;
            int count = 0;
            for (int i = 0; i < 7; i++)
                if ((mask & (1 << ((first + i) % 7))) != 0)
                    count += days / 7 + (i < days % 7 ? 1 : 0);
            return count;
        }

        internal static int Estimate(DateTime start, DateTime end, DateTime today, int mask)
        {
            if (today.Date < start.Date) return 0;
            if (today.Date >= end.Date) return 100;
            int total = WorkingDays(start, end, mask);
            if (total == 0) return 0;
            int elapsed = WorkingDays(start, today, mask);
            return Percent(elapsed * 100.0 / total, elapsed == total);
        }

        private static int Percent(double value, bool complete)
        {
            return complete ? 100 : Math.Max(0, Math.Min(99, (int)Math.Round(value, MidpointRounding.AwayFromZero)));
        }

        public int ExpectedProgress
        {
            get
            {
                DateTime start, end;
                return ReadDate(StartDate, out start) && ReadDate(EndDate, out end)
                    ? Estimate(start, end, DateTime.Today, workdays) : 0;
            }
        }

        internal void RefreshPlan(int mask, bool newDay)
        {
            if (workdays == mask && !newDay) return;
            workdays = mask;
            if (Scheduled) Notify("ExpectedProgress");
        }

        public double ActualProgress
        {
            get
            {
                if (!HasChildren) return Done ? 100 : ManualProgress ?? 0;
                return (double)CompletedShare(WorkloadShares(false));
            }
        }

        internal decimal CompletedShare(decimal[] shares)
        {
            decimal completed = 0;
            for (int i = 0; i < Children.Count; i++)
                if (Children[i].Done) completed += shares[i];
            return completed;
        }

        // Assign rounding remainders in display order so even splits always total 100.
        internal decimal[] WorkloadShares(bool even)
        {
            var values = Children.Select(c => even ? null : c.Weight).ToArray();
            int missing = values.Count(x => !x.HasValue);
            decimal remainder = 100 - values.Sum(x => x ?? 0);
            if (missing > 0)
            {
                // Older lists can contain both explicit and automatically shared values.
                int scale = remainder < missing || remainder != Math.Truncate(remainder) ? 100 : 1;
                int units = (int)(remainder * scale);
                int extra = units % missing;
                for (int i = 0; i < values.Length; i++)
                    if (!values[i].HasValue)
                        values[i] = (units / missing + (extra-- > 0 ? 1 : 0)) / (decimal)scale;
            }
            return values.Select(x => x.Value).ToArray();
        }

        internal void ApplyWorkload(decimal[] values)
        {
            bool even = values.SequenceEqual(WorkloadShares(true));
            Children = Children.Select((child, i) =>
            {
                var copy = child.Copy();
                copy.Weight = even ? null : (decimal?)values[i];
                return copy;
            }).ToList();
        }

        internal void RebalanceAfterRemoval()
        {
            if (!HasChildren || Children.Any(c => !c.Weight.HasValue)) return;
            var values = WorkloadShares(false);
            decimal total = values.Sum();
            if (total == 100) return;
            if (total == 0) { ApplyWorkload(WorkloadShares(true)); return; }
            // Keep the ratios of the surviving shares, rounding cumulative boundaries.
            decimal sum = 0, allocated = 0;
            for (int i = 0; i < values.Length; i++)
            {
                sum += values[i];
                decimal boundary = Math.Round(sum * 100 / total, 2);
                values[i] = boundary - allocated;
                allocated = boundary;
            }
            ApplyWorkload(values);
        }
    }
}
