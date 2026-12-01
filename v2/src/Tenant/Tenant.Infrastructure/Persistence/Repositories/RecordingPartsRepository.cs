using Microsoft.EntityFrameworkCore;
using Tenant.Domain.Entities;
using Tenant.Domain.Persistence.Repositories;

namespace Tenant.Infrastructure.Persistence.Repositories;

public class RecordingPartsRepository(TenantDbContext db) : IRecordingPartsRepository
{
    public Task<RecordingPart?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        db.RecordingParts.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<RecordingPart?> GetByIdAsync(int id, bool includeRecording, CancellationToken cancellationToken = default)
    {
        var query = db.RecordingParts.AsQueryable();
        if (includeRecording)
            query = query.Include(p => p.Recording);

        return query.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
    }

    public Task<RecordingPartAnalysis?> GetAnalysisAsync(int partId, CancellationToken cancellationToken) =>
        db.RecordingPartAnalyses.AsNoTracking().SingleOrDefaultAsync(a => a.RecordingPartId == partId, cancellationToken);

    public Task<Tenant.Domain.Services.ConfirmedInterval[]> GetConfirmedIntervalsAsync(int recordingId, DateTime start,
        DateTime end, CancellationToken cancellationToken) =>
        db.FilteredRecordingParts.AsNoTracking()
            .Where(f => f.RecordingId == recordingId && f.DetectedDialect != null && f.DetectedDialect.ConfirmedDialect != null
                && f.StartDate < end && (f.EndDate > start || f.StartDate == f.EndDate && f.StartDate >= start))
            .OrderBy(f => f.StartDate).ThenBy(f => f.Id)
            .Select(f => new Tenant.Domain.Services.ConfirmedInterval(f.Id, f.StartDate, f.EndDate,
                f.DetectedDialect!.ConfirmedDialect!.DialectCode, f.DetectedDialect.ConfirmedDialect.IsDialect)).ToArrayAsync(cancellationToken);

    public Task<Tenant.Domain.Services.PartTimeWindow[]> GetOverlappingPartWindowsAsync(int recordingId, int partId,
        DateTime start, DateTime end, CancellationToken cancellationToken) =>
        db.RecordingParts.AsNoTracking().Where(p => p.RecordingId == recordingId && p.Id != partId &&
            p.StartDate < end && p.EndDate > start && p.EndDate > p.StartDate)
            .Select(p => new Tenant.Domain.Services.PartTimeWindow(p.StartDate!.Value, p.EndDate!.Value))
            .ToArrayAsync(cancellationToken);

    // Filtered rows identify the recording and absolute interval, but have no source part FK.
    public Task<RecordingPart[]> GetOverlappingPartsAsync(int recordingId, DateTime start, DateTime end,
        CancellationToken cancellationToken) =>
        db.RecordingParts.AsNoTracking().Where(p => p.RecordingId == recordingId && p.Recording!.Deleted != true &&
            p.StartDate < end && p.EndDate > start && p.EndDate > p.StartDate)
            .Take(2).ToArrayAsync(cancellationToken);

    public async Task SaveClassificationAsync(RecordingPart part, Tenant.Domain.Services.ClassificationResult result, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM recording_parts WHERE id={part.Id} FOR UPDATE", cancellationToken);
        var analysis = await db.RecordingPartAnalyses.FindAsync([part.Id], cancellationToken);
        if (analysis?.Projected == true) return;
        if (analysis is null)
        {
            analysis = new RecordingPartAnalysis { RecordingPartId = part.Id };
            db.RecordingPartAnalyses.Add(analysis);
        }
        if (analysis.HasModelMetadata) result = analysis.ReadResult();
        analysis.SetResult(result);
        analysis.Projected = true;
        var codes = result.Segments.Select(s => s.Label).Where(s => s != null).Distinct().ToArray();
        var dialectIds = await db.Dialects.Where(d => codes.Contains(d.DialectCode))
            .ToDictionaryAsync(d => d.DialectCode, d => d.Id, cancellationToken);
        for (int i = 0; i < result.Segments.Length; i++)
        {
            var segment = result.Segments[i];
            var filtered = new FilteredRecordingPart
            {
                RecordingId = part.RecordingId!.Value,
                StartDate = part.StartDate!.Value.AddSeconds(segment.Interval[0]),
                EndDate = part.StartDate.Value.AddSeconds(segment.Interval[1]),
                State = (short)Tenant.Domain.Enums.FilteredRecordingPartState.DetectedByAi,
                RepresentantFlag = segment.IsRepresentant ?? (result.RepresentantId == i)
            };
            if (segment.Label is not null && dialectIds.TryGetValue(segment.Label, out int id))
                filtered.DetectedDialect = new DetectedDialect { PredictedDialectId = id };
            db.FilteredRecordingParts.Add(filtered);
        }
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    public void Add(RecordingPart recordingPart) => db.RecordingParts.Add(recordingPart);
}
