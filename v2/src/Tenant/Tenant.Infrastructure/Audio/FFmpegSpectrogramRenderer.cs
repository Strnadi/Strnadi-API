using System.Diagnostics;
using Tenant.Domain.Services;

namespace Tenant.Infrastructure.Audio;

public sealed class FFmpegSpectrogramRenderer : ISpectrogramRenderer
{
    public async Task<byte[]> RenderPngAsync(byte[] audio, DialectWindow[]? windows, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Gate the original samples before resampling or spectral analysis so neither can pick up
        // audio outside a public interval. Silent gaps keep the time axis aligned with the API.
        var mask = windows is null ? "" : $"aeval=exprs='{Gate(windows)}':c=same,";
        var start = new ProcessStartInfo("ffmpeg")
        {
            ArgumentList =
            {
                "-hide_banner", "-loglevel", "error", "-nostdin",
                "-f", "wav", "-i", "pipe:0",
                "-filter_complex", $"[0:a:0]{mask}aresample=48000,showspectrumpic=s=1800x360:legend=disabled:scale=log:fscale=lin:color=intensity:stop=12000",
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
            using (var input = process.StandardInput.BaseStream)
                await input.WriteAsync(audio, cancellationToken);

            await Task.WhenAll(output, errors, process.WaitForExitAsync(cancellationToken));
            if (process.ExitCode != 0 || image.Length == 0)
                throw new InvalidDataException($"FFmpeg could not render the spectrogram. {await errors}");
            return image.ToArray();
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

    // The sorted, disjoint windows form a binary search tree evaluated per sample and channel.
    private static string Gate(ReadOnlySpan<DialectWindow> windows)
    {
        if (windows.IsEmpty) return "0";
        var mid = windows.Length / 2;
        var window = windows[mid];
        var before = Gate(windows[..mid]);
        var after = Gate(windows[(mid + 1)..]);
        return FormattableString.Invariant($"if(lt(t,{window.Start:R}),{before},if(lt(t,{window.End:R}),val(ch),{after}))");
    }
}
