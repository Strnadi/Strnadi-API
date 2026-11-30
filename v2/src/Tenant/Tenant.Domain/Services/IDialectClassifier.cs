using System.Text.Json.Serialization;

namespace Tenant.Domain.Services;

/// <summary>Times are seconds from the beginning of the uploaded part. ONNX scores are probabilities in [0,1].</summary>
public sealed record ClassificationResult(
    [property: JsonRequired] ClassificationSegment[] Segments, int? RepresentantId, double? Duration,
    ClassificationModel? Model, ClassificationScan? Scan, ClassificationElement[]? Elements, ClassificationTags? Tags)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReviewedPrediction[]? AdminReviews { get; init; }
}

public sealed record ClassificationModel(string[] Labels, string[] Outputs, string[]? Tags, double? FrameSeconds, int? EmbeddingSize);
public sealed record ClassificationScan(int Windows, int Classified);
public sealed record ClassificationTags(double FrameSeconds, string[] Names, double[][] Probabilities);
public sealed record ClassificationElement(string Name, double Start, double End, double Confidence);
public sealed record ClassificationSegment(
    double[] Interval, string? Label, bool? IsRepresentant, double? Confidence, Dictionary<string, double>? FullPredictions,
    string? IntervalSource, double? Ending, ClassificationElement[]? Elements, string? ElementSequence,
    string? LabelFromElements, bool? ElementsAgree, double[]? Embedding, double[]? MapPosition);

public interface IDialectClassifier
{
    Task<ClassificationResult> ClassifyAsync(byte[] normalizedAudio, string fileName, CancellationToken cancellationToken = default);
}
