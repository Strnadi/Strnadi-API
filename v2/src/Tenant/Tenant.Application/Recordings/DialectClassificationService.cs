using Microsoft.Extensions.Logging;
using Platform.Shared.Kernel.Services;
using Tenant.Domain.Entities;
using Tenant.Domain.Persistence.Repositories;
using Tenant.Domain.Services;

namespace Tenant.Application.Recordings;

// Combines what used to be split across RecordingsController.ClassifyAudioAsync and
// RecordingsRepository.ProcessPredictionAsync in the old backend.
public class DialectClassificationService(
    IRecordingPartsRepository recordingParts,
    IFileStorage fileStorage,
    IDialectClassifier classifier,
    ILogger<DialectClassificationService> logger)
{
    public async Task ClassifyPartAsync(int recordingPartId, CancellationToken cancellationToken = default)
    {
        var part = await recordingParts.GetByIdAsync(recordingPartId, cancellationToken);
        if (part?.FilePath is null || part.RecordingId is null || part.StartDate is null)
        {
            logger.LogWarning("Skipping classification for part {PartId}: part missing or not fully uploaded", recordingPartId);
            return;
        }

        if ((await recordingParts.GetAnalysisAsync(part.Id, cancellationToken))?.Projected == true)
            return;

        var path = await RecordingPartAudio.ResolveAsync(part, fileStorage);
        var audio = path is null ? null : await fileStorage.ReadAsync(path, cancellationToken);
        if (audio is null)
        {
            logger.LogWarning("Skipping classification for part {PartId}: audio file not found at {FilePath}", recordingPartId, part.FilePath);
            return;
        }

        var result = await classifier.ClassifyAsync(audio, part.FilePath, cancellationToken);
        await recordingParts.SaveClassificationAsync(part, result, cancellationToken);
        logger.LogInformation("Classified part {PartId} with {Count} segments", part.Id, result.Segments.Length);
    }
}
