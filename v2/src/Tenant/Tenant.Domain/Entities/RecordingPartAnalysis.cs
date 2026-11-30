using System.Text.Json;
using Tenant.Domain.Services;

namespace Tenant.Domain.Entities;

public class RecordingPartAnalysis
{
    public int RecordingPartId { get; set; }
    // An upload has written its legacy filtered rows (possibly zero). Backfill only adds detail.
    public bool Projected { get; set; }
    public bool HasModelMetadata { get; set; }
    public string ResultJson { get; set; } = null!;

    public void SetResult(ClassificationResult result)
    {
        HasModelMetadata = result.Model is not null;
        ResultJson = JsonSerializer.Serialize(result, JsonSerializerOptions.Web);
    }

    public ClassificationResult ReadResult() =>
        JsonSerializer.Deserialize<ClassificationResult>(ResultJson, JsonSerializerOptions.Web)!;
}
