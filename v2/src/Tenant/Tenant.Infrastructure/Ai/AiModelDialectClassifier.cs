using System.Net.Http.Headers;
using System.Net.Http.Json;
using Tenant.Domain.Configuration;
using Tenant.Domain.Services;

namespace Tenant.Infrastructure.Ai;

public class AiModelDialectClassifier(HttpClient httpClient, IClassificationSettings settings) : IDialectClassifier
{
    public async Task<ClassificationResult> ClassifyAsync(byte[] normalizedAudio, string fileName, CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent();
        using var audio = new ByteArrayContent(normalizedAudio);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "file", Path.GetFileName(fileName));
        using var response = await httpClient.PostAsync(settings.IncludeTags ? "classify?tags=true" : "classify", form, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ClassificationResult>(cancellationToken)
            ?? throw new InvalidDataException("Missing classifier response.");
        Validate(result);
        return result;
    }

    internal static void Validate(ClassificationResult result)
    {
        if (result.Segments is null || result.Duration is double duration && (!double.IsFinite(duration) || duration < 0) ||
            result.Segments.Any(s => s?.Interval is not [var start, var end] || start < 0 || end <= start ||
                !double.IsFinite(start) || !double.IsFinite(end) || end > result.Duration + 0.0001))
            throw new InvalidDataException("Invalid classifier segment or duration.");
        if (result.Model is not null && (result.Duration is null || result.RepresentantId is null or < -1 ||
            result.RepresentantId >= result.Segments.Length || result.Segments.Any(s =>
                s.Confidence is not double confidence || !IsProbability(confidence) || s.FullPredictions is null || s.FullPredictions.Values.Any(p => !IsProbability(p)))))
            throw new InvalidDataException("Invalid ONNX representative or probability.");
    }

    private static bool IsProbability(double value) => double.IsFinite(value) && value is >= 0 and <= 1;
}
