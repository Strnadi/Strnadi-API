using Microsoft.Extensions.Configuration;
using Tenant.Domain.Configuration;

namespace Tenant.Infrastructure.Configuration;

public class ClassificationSettings(IConfiguration configuration) : IClassificationSettings
{
    public bool IncludeTags => bool.TryParse(configuration["Classification:IncludeTags"], out var include) && include;

    public string BaseUrl => configuration["Classification:BaseUrl"]
        ?? throw new InvalidOperationException("Classification:BaseUrl is not configured");
}