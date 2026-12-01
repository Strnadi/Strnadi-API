using Tenant.Domain.Entities;
using Tenant.Domain.Services;

namespace Tenant.Application.Tests;

public class DialectWindowTests
{
    [Fact]
    public void ExposesOnlyKnownDialectIntervalsAndPreservesGaps()
    {
        Dialect[] catalog = [new() { DialectCode = "BC" }, new() { DialectCode = "BE" },
            new() { DialectCode = "Unfinished", IsDialect = false }];
        ClassificationSegment Segment(string? label, params double[] interval) =>
            new(interval, label, null, null, null, null, null, null, null, null, null, null, null);
        var result = new ClassificationResult([
            Segment("bc", 5, 6), Segment("Unfinished", 0, 7), Segment("BE", 1, 2),
            Segment("BC", 1.5, 3), Segment("BC", 3, 4), Segment("unlisted", 4, 5),
            Segment(null, 0, 7), Segment("BC", 0), Segment("BC", -1, 2), Segment("BC", 6, 8),
            Segment("BC", double.NaN, 1)
        ], null, 7, null, null, null, null);

        Assert.Equal([new DialectWindow(1, 4), new DialectWindow(5, 6)], DialectWindow.FromDetections(result, catalog));
        Assert.Empty(DialectWindow.FromDetections(result, []));
    }
}
