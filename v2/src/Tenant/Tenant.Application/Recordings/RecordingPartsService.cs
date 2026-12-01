using Microsoft.Extensions.Logging;
using Platform.Shared.Kernel.Exceptions;
using Platform.Shared.Kernel.Services;
using Tenant.Domain.Entities;
using Tenant.Domain.Persistence;
using Tenant.Domain.Persistence.Repositories;
using Tenant.Domain.Services;

namespace Tenant.Application.Recordings;

public class RecordingPartsService(
    IRecordingPartsRepository recordingParts,
    IFilteredRecordingPartsRepository filteredParts,
    IDialectsRepository dialects,
    IFileStorage fileStorage,
    IAudioNormalizer audioNormalizer,
    ISpectrogramRenderer spectrogramRenderer,
    IClassificationQueue classificationQueue,
    IUnitOfWork unitOfWork,
    ILogger<RecordingPartsService> logger)
{
    public async Task<byte[]> GetSoundAsync(int partId, Guid callerId, bool canDownloadOthers, CancellationToken cancellationToken = default)
    {
        var part = await GetAccessiblePartAsync(partId, callerId, canDownloadOthers, cancellationToken);

        return await ReadAudioAsync(part, cancellationToken);
    }

    public async Task<byte[]> GetSpectrogramAsync(int partId, CancellationToken cancellationToken)
    {
        var part = await GetVisiblePartAsync(partId, cancellationToken);
        var audio = await ReadAudioAsync(part, cancellationToken);
        return await spectrogramRenderer.RenderPngAsync(audio, null, cancellationToken)
            ?? throw new NotFoundException("Spectrogram", partId);
    }

    public async Task<byte[]> GetFilteredSpectrogramAsync(int fpId, CancellationToken cancellationToken)
    {
        var part = await filteredParts.GetByIdAsync(fpId, cancellationToken);
        if (part?.Recording is null || part.Recording.Deleted == true || part.EndDate <= part.StartDate)
            throw new NotFoundException("Filtered spectrogram", fpId);

        var detection = part.DetectedDialect;
        var dialectId = detection?.ConfirmedDialectId ?? detection?.PredictedDialectId;
        if (dialectId is null || !(await dialects.GetAllAsync(cancellationToken)).Any(d => d.Id == dialectId && d.IsDialect))
            throw new NotFoundException("Filtered spectrogram", fpId);

        var sources = await recordingParts.GetOverlappingPartsAsync(part.RecordingId, part.StartDate, part.EndDate, cancellationToken);
        if (sources is not [var source] || DialectWindow.FromFilteredPart(part, source) is not { } window)
            throw new NotFoundException("Filtered spectrogram", fpId);

        var audio = await ReadAudioAsync(source, cancellationToken);
        return await spectrogramRenderer.RenderPngAsync(audio, window, cancellationToken)
            ?? throw new NotFoundException("Filtered spectrogram", fpId);
    }

    private async Task<byte[]> ReadAudioAsync(RecordingPart part, CancellationToken cancellationToken)
    {
        var bytes = await RecordingPartAudio.ResolveAsync(part, fileStorage) is { } path
            ? await fileStorage.ReadAsync(path, cancellationToken)
            : null;

        return bytes ?? throw new NotFoundException(nameof(RecordingPart), part.Id);
    }

    public async Task<ClassificationResult?> GetAnalysisAsync(int partId, CancellationToken cancellationToken)
    {
        var part = await GetVisiblePartAsync(partId, cancellationToken);
        var result = (await recordingParts.GetAnalysisAsync(partId, cancellationToken))?.ReadResult();
        if (result?.Duration is not double duration || part.StartDate is not DateTime start || part.RecordingId is not int recordingId)
            return result;

        var end = start.AddSeconds(duration);
        var reviews = await recordingParts.GetConfirmedIntervalsAsync(recordingId, start, end, cancellationToken);
        var otherParts = reviews.Length == 0 ? [] :
            await recordingParts.GetOverlappingPartWindowsAsync(recordingId, partId, start, end, cancellationToken);
        return result with { AdminReviews = ReviewedDialectComparison.Compare(start, result, reviews, otherParts) };
    }

    private async Task<RecordingPart> GetVisiblePartAsync(int partId, CancellationToken cancellationToken)
    {
        var part = await recordingParts.GetByIdAsync(partId, includeRecording: true, cancellationToken);
        if (part?.Recording is null || part.Recording.Deleted == true)
            throw new NotFoundException(nameof(RecordingPart), partId);
        return part;
    }

    private async Task<RecordingPart> GetAccessiblePartAsync(int partId, Guid callerId, bool canDownloadOthers, CancellationToken cancellationToken)
    {
        var part = await recordingParts.GetByIdAsync(partId, includeRecording: true, cancellationToken)
            ?? throw new NotFoundException(nameof(RecordingPart), partId);

        if (!canDownloadOthers && part.Recording?.UserId != callerId)
            throw new ForbiddenException("You are not the owner of this recording");

        return part;
    }

    public async Task<int> UploadPartAsync(RecordingPartUploadRequest request, CancellationToken cancellationToken = default)
    {
        var part = BuildPart(request);
        recordingParts.Add(part);
        await unitOfWork.SaveChangesAsync(cancellationToken); // need the generated Id for the file path

        if (request.DataBase64 is not null)
        {
            await SaveAudioAsync(part, Convert.FromBase64String(request.DataBase64), cancellationToken);
            await classificationQueue.EnqueueAsync(part.Id, cancellationToken);
        }

        return part.Id;
    }

    public async Task<int> UploadPartWithFileAsync(RecordingPartUploadRequest request, byte[] fileContent, CancellationToken cancellationToken = default)
    {
        var part = BuildPart(request);
        recordingParts.Add(part);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await SaveAudioAsync(part, fileContent, cancellationToken);

        await classificationQueue.EnqueueAsync(part.Id, cancellationToken);
        logger.LogInformation("Recording part {PartId} uploaded for recording {RecordingId} and queued for classification", part.Id, part.RecordingId);

        return part.Id;
    }

    private async Task SaveAudioAsync(RecordingPart part, byte[] content, CancellationToken cancellationToken)
    {
        // Keep the original bytes exactly as uploaded (needed later to verify the upload-completion
        // hash, which is computed by the client from the pre-normalization audio) alongside a
        // normalized copy used for playback and AI classification.
        var originalPath = BuildOriginalPath(part.RecordingId!.Value, part.Id);
        await fileStorage.SaveAsync(originalPath, content, cancellationToken);

        var normalizedContent = await audioNormalizer.NormalizeAsync(content, cancellationToken);
        var normalizedPath = BuildNormalizedPath(part.RecordingId!.Value, part.Id);
        await fileStorage.SaveAsync(normalizedPath, normalizedContent, cancellationToken);

        part.FilePath = normalizedPath;
        part.Length = normalizedContent.Length;
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static RecordingPart BuildPart(RecordingPartUploadRequest request) => new()
    {
        RecordingId = request.RecordingId,
        StartDate = request.StartDate,
        EndDate = request.EndDate,
        GpsLatitudeStart = request.GpsLatitudeStart,
        GpsLongitudeStart = request.GpsLongitudeStart,
        GpsLatitudeEnd = request.GpsLatitudeEnd,
        GpsLongitudeEnd = request.GpsLongitudeEnd,
    };

    internal static string BuildOriginalPath(int recordingId, int partId) => $"recordings/{recordingId}/{recordingId}_{partId}.original.wav";

    private static string BuildNormalizedPath(int recordingId, int partId) => $"recordings/{recordingId}/{recordingId}_{partId}.normalized.wav";
}
