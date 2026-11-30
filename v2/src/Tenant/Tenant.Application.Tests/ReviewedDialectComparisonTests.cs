using Tenant.Domain.Services;

namespace Tenant.Application.Tests;

public class ReviewedDialectComparisonTests
{
    private static readonly DateTime Start = new(2025, 1, 1);
    private static ConfirmedInterval Review(int id, string label, double a, double b) =>
        new(id, Start.AddSeconds(a), Start.AddSeconds(b), label);
    private static readonly ClassificationResult Result = new([
        new([1, 3], "BC", true, 0.9, null, null, null, [new("B", 1.1, 1.4, 0.8), new("C", 2.2, 2.7, 0.9)],
            "BC", null, null, null, null)], 0, 4, null, null, null, null);

    [Fact]
    public void AddsOnlyCompleteAgreedSyllablesAndReportsConflictingDialect()
    {
        var rows = ReviewedDialectComparison.Compare(Start, Result, [Review(1, "BC", 1, 3), Review(2, "BE", 2, 3)]);
        Assert.Equal("ambiguous-overlap", rows[0].Status);
        Assert.Equal("B", Assert.Single(rows[0].Syllables).Name);
        Assert.Equal("dialect-conflict", rows[1].Status);
        Assert.Empty(rows[1].Syllables);
        Assert.Equal(2, Result.Segments[0].Elements!.Length);
    }

    [Fact]
    public void WithholdsSyllablesForUnsupportedOrContradictoryClassificationsAndAmbiguousSource()
    {
        var review = Review(1, "BC", 0, 3);
        var notDialect = Assert.Single(ReviewedDialectComparison.Compare(Start, Result, [review with { IsDialect = false }]));
        Assert.Equal("non-dialect", notDialect.Status);
        Assert.Empty(notDialect.Syllables);
        var inconsistent = Result with { Segments = [Result.Segments[0] with { LabelFromElements = "BE", ElementsAgree = false }] };
        var uncertain = Assert.Single(ReviewedDialectComparison.Compare(Start, inconsistent, [review]));
        Assert.Equal("element-label-conflict", uncertain.Status);
        Assert.Empty(uncertain.Syllables);
        var shared = Assert.Single(ReviewedDialectComparison.Compare(Start, Result, [review],
            [new(Start.AddSeconds(1), Start.AddSeconds(2))]));
        Assert.Equal("ambiguous-overlap", shared.Status);
        Assert.Equal("C", Assert.Single(shared.Syllables).Name);
    }

    [Fact]
    public void SeparatesAgreementMissingDetectionShortOverlapAndUntimedReview()
    {
        var rows = ReviewedDialectComparison.Compare(Start, Result,
            [Review(1, "BC", 0, 3), Review(2, "BE", 3, 4), Review(3, "BC", 0, 1.2), Review(4, "BC", 2, 2)]);
        Assert.Equal(new[] { "agreement", "no-detection", "partial-overlap", "no-timed-interval" }, rows.Select(r => r.Status));
        Assert.Equal(2, rows[0].Syllables.Length);
        Assert.All(rows.Skip(1), r => Assert.Empty(r.Syllables));
    }
}
