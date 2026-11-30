namespace Tenant.Domain.Configuration;

public interface IClassificationSettings
{
    string BaseUrl { get; }
    bool IncludeTags { get; }
}