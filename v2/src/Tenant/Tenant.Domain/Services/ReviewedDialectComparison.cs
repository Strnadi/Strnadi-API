namespace Tenant.Domain.Services;

public sealed record ConfirmedInterval(int Id, DateTime Start, DateTime End, string Dialect);

public sealed record ReviewedPrediction(int FilteredPartId, string ConfirmedDialect, double Start, double End,
    int? SegmentIndex, string? ModelDialect, string Status, ClassificationElement[] Syllables);

public static class ReviewedDialectComparison
{
    // All output times are relative to the beginning of the audio part, as in the classifier response.
    public static ReviewedPrediction[] Compare(DateTime origin, ClassificationResult result, IReadOnlyList<ConfirmedInterval> intervals)
    {
        List<ReviewedPrediction> rows = [];
        var reviews = intervals.Select(r => (r.Id, r.Dialect, Start: (r.Start - origin).TotalSeconds,
            End: (r.End - origin).TotalSeconds)).ToArray();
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
                var accepted = agrees ? elements.Where(e => !reviews.Any(other =>
                    !string.Equals(other.Dialect, review.Dialect, StringComparison.OrdinalIgnoreCase) &&
                    other.Start < e.End && other.End > e.Start && other.End > other.Start)).ToArray() : [];
                var status = !agrees ? "dialect-conflict" : accepted.Length < elements.Length ? "ambiguous-overlap" : "agreement";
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
