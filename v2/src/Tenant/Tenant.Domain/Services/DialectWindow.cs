using Tenant.Domain.Entities;

namespace Tenant.Domain.Services;

public readonly record struct DialectWindow(TimeSpan Start, TimeSpan End)
{
    public static DialectWindow? FromFilteredPart(FilteredRecordingPart filtered, RecordingPart source)
    {
        if (source.RecordingId != filtered.RecordingId || source.StartDate is not DateTime start ||
            source.EndDate is not DateTime end || filtered.StartDate < start || filtered.EndDate > end ||
            filtered.EndDate <= filtered.StartDate)
            return null;

        return new(filtered.StartDate - start, filtered.EndDate - start);
    }
}
