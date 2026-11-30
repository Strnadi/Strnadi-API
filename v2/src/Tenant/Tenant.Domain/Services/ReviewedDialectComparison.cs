namespace Tenant.Domain.Services;

public sealed record ConfirmedInterval(int Id, DateTime Start, DateTime End, string Dialect, bool IsDialect = true);
public sealed record PartTimeWindow(DateTime Start, DateTime End);

public sealed record ReviewedPrediction(int FilteredPartId, string ConfirmedDialect, double Start, double End,
    int? SegmentIndex, string? ModelDialect, string Status, ClassificationElement[] Syllables);

public static class ReviewedDialectComparison
{
    // All output times are relative to the beginning of the audio part, as in the classifier response.
    public static ReviewedPrediction[] Compare(DateTime origin, ClassificationResult result, IReadOnlyList<ConfirmedInterval> intervals,
        IReadOnlyList<PartTimeWindow>? otherParts = null)
    {
        List<ReviewedPrediction> rows = [];
        var reviews = intervals.Select(r => (r.Id, r.Dialect, r.IsDialect, Start: (r.Start - origin).TotalSeconds,
            End: (r.End - origin).TotalSeconds)).ToArray();
        var ambiguousTimes = (otherParts ?? []).Select(p => (Start: (p.Start - origin).TotalSeconds,
            End: (p.End - origin).TotalSeconds)).ToArray();
        foreach (var review in reviews)
        {
            var before = rows.Count;
            var partial = false;
            for (int i = 0; i < result.Segments.Length; i++)
            {
                var song = result.Segments[i];
                var start = song.Interval[0];
                var end = song.Interval[1];
                var overlap = Math.Min(review.End, end) - Math.Max(review.Start, start);
                if (overlap <= 0) continue;
                if (overlap < (end - start) / 2)
                {
                    partial = true;
                    continue;
                }

                bool agrees = string.Equals(song.Label, review.Dialect, StringComparison.OrdinalIgnoreCase);
                // A competing human label on the same syllable makes attribution ambiguous.
                var elements = (song.Elements ?? []).Where(e => e.End > e.Start &&
                    e.Start >= Math.Max(start, review.Start) && e.End <= Math.Min(end, review.End)).ToArray();
                var contradictoryElements = song.ElementsAgree == false || song.LabelFromElements is { Length: > 0 } inferred &&
                    !string.Equals(inferred, song.Label, StringComparison.OrdinalIgnoreCase);
                var accepted = agrees && review.IsDialect && !contradictoryElements ? elements.Where(e =>
                    !ambiguousTimes.Any(t => t.Start < e.End && t.End > e.Start) && !reviews.Any(other =>
                    !string.Equals(other.Dialect, review.Dialect, StringComparison.OrdinalIgnoreCase) &&
                    other.Start < e.End && other.End > e.Start && other.End > other.Start)).ToArray() : [];
                var status = !agrees ? "dialect-conflict" :
                    !review.IsDialect ? "non-dialect" :
                    contradictoryElements ? "element-label-conflict" :
                    accepted.Length < elements.Length ? "ambiguous-overlap" : "agreement";
                rows.Add(new(review.Id, review.Dialect, review.Start, review.End, i, song.Label, status, accepted));
            }
            if (rows.Count == before)
            {
                var status = review.End <= review.Start ? "no-timed-interval" : partial ? "partial-overlap" : "no-detection";
                rows.Add(new(review.Id, review.Dialect, review.Start, review.End, null, null, status, []));
            }
        }
        return rows.ToArray();
    }
}
