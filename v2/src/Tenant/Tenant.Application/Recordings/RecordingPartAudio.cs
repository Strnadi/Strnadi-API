using Platform.Shared.Kernel.Services;
using Tenant.Domain.Entities;

namespace Tenant.Application.Recordings;

public static class RecordingPartAudio
{
    public static async Task<string?> ResolveAsync(RecordingPart part, IFileStorage storage)
    {
        if (part.FilePath is not { Length: > 0 } path) return null;
        var stem = $"{part.RecordingId}/{part.RecordingId}_{part.Id}";
        if (path == $"/app/recordings/{stem}.wav" || path == $"/app/recordings/{stem}.normalized.wav")
        {
            var imported = "Strnadi-rec/" + path["/app/recordings/".Length..];
            if (await storage.ExistsAsync(imported)) return imported;
        }
        return path;
    }
}
