using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Shared.Kernel.Services;
using Tenant.Application.Recordings;
using Tenant.Domain.Entities;
using Tenant.Domain.Enums;
using Tenant.Domain.Services;
using Tenant.Infrastructure.Persistence;

namespace Tenant.Infrastructure.Ai;

public class ClassificationBackfill(TenantDbContext db, IFileStorage storage, IDialectClassifier classifier,
    ILogger<ClassificationBackfill> log)
{
    private IQueryable<RecordingPart> Candidates() => db.RecordingParts.AsNoTracking().Where(p =>
        p.Recording != null && p.Recording.Deleted != true &&
        !p.Recording.FilteredRecordingParts.Any(f =>
            f.State == null || (f.State != (short)FilteredRecordingPartState.AwaitingProcession &&
                                f.State != (short)FilteredRecordingPartState.DetectedByAi) ||
            (f.DetectedDialect != null && f.DetectedDialect.ConfirmedDialectId != null)) &&
        !db.RecordingPartAnalyses.Any(a => a.RecordingPartId == p.Id && a.HasModelMetadata));

    public async Task<int> RunAsync(bool apply, int? partId, CancellationToken ct)
    {
        var query = Candidates();
        if (partId.HasValue) query = query.Where(p => p.Id == partId);
        var parts = await query.OrderBy(p => p.Id).ToListAsync(ct);
        int readable = 0, saved = 0, failed = 0;
        foreach (var part in parts)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                var path = await RecordingPartAudio.ResolveAsync(part, storage);
                if (path == null || !await storage.ExistsAsync(path)) continue;
                readable++;
                if (!apply)
                {
                    log.LogInformation("Eligible part {PartId} of recording {RecordingId}", part.Id, part.RecordingId);
                    continue;
                }
                var audio = await storage.ReadAsync(path, ct) ?? throw new IOException("Audio disappeared");
                var result = await classifier.ClassifyAsync(audio, path, ct);
                if (result.Model == null) throw new InvalidDataException("Backfill requires an ONNX response with model metadata.");

                // Inference takes place outside the transaction. Serialize competing deliveries for this part,
                // then recheck eligibility for the entire recording, including a review made during inference.
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM recording_parts WHERE id={part.Id} FOR UPDATE", ct);
                if (!await Candidates().AnyAsync(p => p.Id == part.Id && p.RecordingId == part.RecordingId && p.FilePath == part.FilePath, ct)) continue;
                var analysis = await db.RecordingPartAnalyses.FindAsync([part.Id], ct);
                if (analysis is null)
                {
                    analysis = new RecordingPartAnalysis { RecordingPartId = part.Id };
                    db.RecordingPartAnalyses.Add(analysis);
                }
                analysis.SetResult(result);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                saved++;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                failed++;
                log.LogError(ex, "Could not backfill part {PartId}", part.Id);
            }
            finally { db.ChangeTracker.Clear(); }
        }

        log.LogInformation("Candidates {Candidates}, readable {Readable}, missing audio {Missing}, saved {Saved}, failures {Failed}",
            parts.Count, readable, parts.Count - readable, saved, failed);
        return failed == 0 ? 0 : 1;
    }
}
