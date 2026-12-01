using Tenant.Domain.Entities;

namespace Tenant.Domain.Persistence.Repositories;

public interface IRecordingPartsRepository
{
    Task<RecordingPart?> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    Task<RecordingPart?> GetByIdAsync(int id, bool includeRecording, CancellationToken cancellationToken = default);

    Task<RecordingPartAnalysis?> GetAnalysisAsync(int partId, CancellationToken cancellationToken);
    Task SaveClassificationAsync(RecordingPart part, Tenant.Domain.Services.ClassificationResult result, CancellationToken cancellationToken);

    Task<Tenant.Domain.Services.ConfirmedInterval[]> GetConfirmedIntervalsAsync(int recordingId, DateTime start,
        DateTime end, CancellationToken cancellationToken);

    Task<Tenant.Domain.Services.PartTimeWindow[]> GetOverlappingPartWindowsAsync(int recordingId, int partId, DateTime start,
        DateTime end, CancellationToken cancellationToken);
    Task<RecordingPart[]> GetOverlappingPartsAsync(int recordingId, DateTime start, DateTime end,
        CancellationToken cancellationToken);
    void Add(RecordingPart recordingPart);
}