namespace Tenant.Domain.Services;

public interface ISpectrogramRenderer
{
    Task<byte[]?> RenderPngAsync(byte[] audio, DialectWindow? window, CancellationToken cancellationToken);
}
