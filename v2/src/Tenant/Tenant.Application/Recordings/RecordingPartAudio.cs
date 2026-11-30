using Platform.Shared.Kernel.Services;
using Tenant.Domain.Entities;

namespace Tenant.Application.Recordings;

public static class RecordingPartAudio
{
    public static async Task<string?> ResolveAsync(RecordingPart part, IFileStorage storage)
    {
        if (part.RecordingId is not int recordingId)
            return null;
        var stem = $"{recordingId}/{recordingId}_{part.Id}";
        if (part.FilePath is { Length: > 0 } path)
        {
            if (path == $"/app/recordings/{stem}.wav" || path == $"/app/recordings/{stem}.normalized.wav")
            {
                var imported = "Strnadi-rec/" + path["/app/recordings/".Length..];
                if (await storage.ExistsAsync(imported)) return imported;
            }
            if (await storage.ExistsAsync(path)) return path;
        }

        // Some historical rows lost their path while the file still has both original IDs.
        foreach (var suffix in new[] { ".normalized.wav", ".wav", ".original.wav" })
        {
            foreach (var directory in new[] { "recordings", "Strnadi-rec" })
            {
                var candidate = $"{directory}/{stem}{suffix}";
                if (await storage.ExistsAsync(candidate)) return candidate;
            }
        }
        return null;
    }
}
