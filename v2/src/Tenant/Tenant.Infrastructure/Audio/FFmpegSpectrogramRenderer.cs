using System.Diagnostics;
using Tenant.Domain.Services;

namespace Tenant.Infrastructure.Audio;

public sealed class FFmpegSpectrogramRenderer : ISpectrogramRenderer
{
    public async Task<byte[]?> RenderPngAsync(byte[] audio, DialectWindow? window, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var trim = window is { } clip
            ? FormattableString.Invariant($"atrim=start={clip.Start.TotalSeconds:F7}:end={clip.End.TotalSeconds:F7},asetpts=PTS-STARTPTS,")
            : "";
        var start = new ProcessStartInfo("ffmpeg")
        {
            ArgumentList =
            {
                "-hide_banner", "-loglevel", "error", "-nostdin",
                "-f", "wav", "-i", "pipe:0",
                "-filter_complex", $"[0:a:0]{trim}aresample=48000,showspectrumpic=s=1800x360:legend=disabled:scale=log:fscale=lin:color=intensity:stop=12000",
                "-frames:v", "1", "-threads", "1", "-c:v", "png", "-f", "image2pipe", "pipe:1"
            },
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start FFmpeg.");
        using var image = new MemoryStream();
        var output = process.StandardOutput.BaseStream.CopyToAsync(image, cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            try
            {
                using var input = process.StandardInput.BaseStream;
                await input.WriteAsync(audio, cancellationToken);
            }
            catch (IOException)
            {
                // FFmpeg can close its input as soon as the requested interval is complete.
                // Its exit status and output below determine whether rendering succeeded.
            }

            await Task.WhenAll(output, errors, process.WaitForExitAsync(cancellationToken));
            if (process.ExitCode != 0)
                throw new InvalidDataException($"FFmpeg could not render the spectrogram. {await errors}");
            return image.Length == 0 ? null : image.ToArray();
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }
}
