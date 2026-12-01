using Tenant.Domain.Entities;

namespace Tenant.Domain.Services;

public readonly record struct DialectWindow(double Start, double End)
{
    public static DialectWindow[] FromDetections(ClassificationResult result, IEnumerable<Dialect> catalog)
    {
        var codes = catalog.Where(d => d.IsDialect).Select(d => d.DialectCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var windows = new List<DialectWindow>();
        foreach (var segment in result.Segments.Where(s => s?.Label != null && codes.Contains(s.Label) &&
                     s.Interval is [_, _]).OrderBy(s => s.Interval[0]))
        {
            var start = segment.Interval[0];
            var end = segment.Interval[1];
            if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start ||
                result.Duration is double duration && end > duration + 0.0001)
                continue;
            if (windows.Count > 0 && start <= windows[^1].End)
                windows[^1] = windows[^1] with { End = Math.Max(end, windows[^1].End) };
            else
                windows.Add(new(start, end));
        }
        return windows.ToArray();
    }
}
