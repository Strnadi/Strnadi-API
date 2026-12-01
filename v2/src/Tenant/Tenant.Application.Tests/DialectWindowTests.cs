using Tenant.Domain.Entities;
using Tenant.Domain.Services;

namespace Tenant.Application.Tests;

public class DialectWindowTests
{
    private static readonly DateTime Start = new(2025, 4, 17, 15, 31, 5, 979, DateTimeKind.Utc);
    private static readonly RecordingPart Source = new() { RecordingId = 104, StartDate = Start, EndDate = Start.AddSeconds(57) };

    [Theory]
    [InlineData(0, 57)]
    [InlineData(7, 11)]
    [InlineData(12.125, 12.625)]
    public void UsesOnlyTheRequestedFilteredInterval(double start, double end)
    {
        var filtered = new FilteredRecordingPart { RecordingId = 104, StartDate = Start.AddSeconds(start), EndDate = Start.AddSeconds(end) };
        Assert.Equal(new DialectWindow(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end)), DialectWindow.FromFilteredPart(filtered, Source));
    }

    [Theory]
    [InlineData(105, 7, 11)]
    [InlineData(104, -1, 2)]
    [InlineData(104, 55, 60)]
    [InlineData(104, 8, 8)]
    [InlineData(104, 9, 8)]
    public void RejectsUnattributableIntervals(int recordingId, int start, int end)
    {
        var filtered = new FilteredRecordingPart { RecordingId = recordingId, StartDate = Start.AddSeconds(start), EndDate = Start.AddSeconds(end) };
        Assert.Null(DialectWindow.FromFilteredPart(filtered, Source));
    }
}
