using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

public sealed class MinutePoint
{
    public long Time { get; set; }
    public decimal Rate { get; set; }
}

internal sealed class RateChange
{
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
    internal static readonly int[] Periods = { -1, -5, -10, 1, 7, 30 };
    public bool Timed { get; private set; }
    public string DataLabel { get; set; }
    public DailyPoint Baseline { get; private set; }
    public List<DailyPoint> Points { get; private set; }
    public decimal Current { get; private set; }
    public decimal Amount { get { return Current - Baseline.Rate; } }
    public decimal Percent { get { return Amount * 100m / Baseline.Rate; } }

    public static string Period(int period)
    {
        if (period < 0) return (-period).ToString(Format) + "분";
        return period == 7 ? "7일" : period == 30 ? "한 달" : "전일";
    }

    public static string Day(Quote quote)
    {
        var stamp = quote == null ? null : quote.Published;
        if (string.IsNullOrEmpty(stamp))
            return null;
        if (stamp.StartsWith("조회 "))
            stamp = stamp.Substring(3);
        DateTime date;
        return stamp.Length >= 10 && DateTime.TryParseExact(stamp.Substring(0, 10), "yyyy-MM-dd",
            Format, DateTimeStyles.None, out date) ? date.ToString("yyyy-MM-dd", Format) : null;
    }

    public static List<DailyPoint> Record(List<DailyPoint> existing, Quote quote)
    {
        var day = Day(quote);
        if (day == null || quote.Rate <= 0)
            return existing;
        var points = (existing ?? new List<DailyPoint>()).Where(p => p != null && p.Day != day && p.Rate > 0).ToList();
        points.Add(new DailyPoint { Day = day, Rate = quote.Rate });
        return points.OrderByDescending(p => p.Day, StringComparer.Ordinal).Take(100).ToList();
    }

    public static RateChange Compute(Quote quote, IEnumerable<DailyPoint> history, int period)
    {
        var day = Day(quote);
        if (day == null || quote.Rate <= 0 || history == null)
            return null;
        var date = DateTime.ParseExact(day, "yyyy-MM-dd", Format);
        var target = (period == 30 ? date.AddMonths(-1) : date.AddDays(-period)).ToString("yyyy-MM-dd", Format);
        var past = history.Where(p => p != null && p.Rate > 0 && p.Day != null &&
            string.CompareOrdinal(p.Day, day) < 0).GroupBy(p => p.Day).Select(g => g.Last())
            .OrderBy(p => p.Day, StringComparer.Ordinal).ToList();
        var baseline = past.LastOrDefault(p => string.CompareOrdinal(p.Day, target) <= 0);
        if (baseline == null || (DateTime.ParseExact(target, "yyyy-MM-dd", Format) -
            DateTime.ParseExact(baseline.Day, "yyyy-MM-dd", Format)).TotalDays > 7)
            return null;
        var points = past.Where(p => string.CompareOrdinal(p.Day, baseline.Day) >= 0).ToList();
        points.Add(new DailyPoint { Day = day, Rate = quote.Rate });
        return new RateChange { Baseline = baseline, Points = points, Current = quote.Rate };
    }

    public static List<MinutePoint> RecordMinute(List<MinutePoint> existing, decimal rate, long now)
    {
        var hoursAgo = now - 7200;
        var points = (existing ?? new List<MinutePoint>())
            .Where(p => p != null && p.Time >= hoursAgo && p.Time / 60 < now / 60 && p.Rate > 0).ToList();
        points.Add(new MinutePoint { Time = now, Rate = rate });
        return points.Skip(Math.Max(0, points.Count - 240)).ToList();
    }

    public static RateChange ComputeMinute(IEnumerable<MinutePoint> history, MinutePoint latest, int minutes, string label)
    {
        if (latest == null || history == null)
            return null;
        var target = latest.Time - minutes * 60;
        var historyPoints = history.Where(p => p != null && p.Time < latest.Time && p.Rate > 0)
            .OrderBy(p => p.Time).ToList();
        var first = historyPoints.OrderBy(p => Math.Abs(p.Time - target)).FirstOrDefault();
        if (first == null || Math.Abs(first.Time - target) > Math.Min(60, minutes * 15))
            return null;

        var points = historyPoints.Where(p => p.Time >= first.Time).ToList();
        points.Add(latest);
        return TimedChange(points, label);
    }

    public static RateChange Observations(IEnumerable<MinutePoint> history)
    {
        if (history == null)
            return null;
        var points = history.Where(p => p != null && p.Rate > 0)
            .OrderBy(p => p.Time).ToList();
        if (points.Count == 0)
            return null;
        var cutoff = points.Last().Time - 3600;
        return TimedChange(points.Where(p => p.Time >= cutoff).ToList(), "위젯 관측");
    }

    private static RateChange TimedChange(List<MinutePoint> points, string label)
    {
        var samples = points.Select(p => new DailyPoint {
            Day = Kst.FromUnix(p.Time).ToString("yyyy-MM-dd HH:mm:ss", Format), Rate = p.Rate
        }).ToList();
        return new RateChange { Baseline = samples[0], Current = samples.Last().Rate,
            Points = samples, Timed = true, DataLabel = label };
    }

    public string Label(int period)
    {
        var direction = Amount > 0 ? "▲ " : Amount < 0 ? "▼ " : "";
        return Period(period) + " " + direction + Amount.ToString("+0.00;-0.00;0.00", Format) +
            "원 (" + Percent.ToString("+0.00;-0.00;0.00", Format) + "%)";
    }

    public void Draw(Canvas chart, TextBlock axis)
    {
        var min = Points.Min(p => p.Rate);
        var max = Points.Max(p => p.Rate);
        var spread = max - min;
        var ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
            Amount > 0 ? "#FFADAA" : Amount < 0 ? "#A9D2FF" : "#D8E6F3"));
        foreach (var y in new[] { 5.0, 30.0, 55.0 })
            chart.Children.Add(new Line { X1 = 3, X2 = 221, Y1 = y, Y2 = y, Stroke = new SolidColorBrush(Color.FromArgb(42, 226, 238, 255)) });
        var line = new Polyline { Stroke = ink, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        var inputFormat = Timed ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd";
        var start = DateTime.ParseExact(Points[0].Day, inputFormat, Format);
        var end = DateTime.ParseExact(Points.Last().Day, inputFormat, Format);
        foreach (var point in Points)
        {
            var elapsed = (DateTime.ParseExact(point.Day, inputFormat, Format) - start).TotalSeconds;
            var x = 3 + 218 * elapsed / Math.Max(1, (end - start).TotalSeconds);
            var y = spread == 0 ? 30 : 55 - 50 * (double)((point.Rate - min) / spread);
            line.Points.Add(new Point(x, y));
        }
        chart.Children.Add(line);
        var last = line.Points[line.Points.Count - 1];
        var dot = new Ellipse { Width = 5, Height = 5, Fill = ink };
        Canvas.SetLeft(dot, last.X - 2.5);
        Canvas.SetTop(dot, last.Y - 2.5);
        chart.Children.Add(dot);
        var displayFormat = Timed ? "HH:mm" : "MM.dd";
        axis.Text = Points.Count == 1 ? start.ToString(displayFormat, Format)
            : start.ToString(displayFormat, Format) + "  –  " + end.ToString(displayFormat, Format);
        chart.ToolTip = min.ToString("N2", Format) + "원 ~ " + max.ToString("N2", Format) + "원";
    }
}
