using Tenant.Domain.Entities;

namespace Tenant.Application.Articles;

public record ArticleSummaryResponse(int Id, string Name, string? Description, ArticleTranslation[] Translations);

public record ArticleCategoryResponse(int Id, string? Label, string Name, int? Order, ArticleSummaryResponse[]? Articles, ArticleCategoryTranslation[] Translations);
