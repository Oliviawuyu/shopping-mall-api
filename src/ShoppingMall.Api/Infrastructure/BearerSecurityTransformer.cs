using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ShoppingMall.Api.Infrastructure;

/// <summary>在 OpenAPI 文件加上 Bearer 驗證，Swagger UI 會出現 Authorize 按鈕，可貼上登入取得的 accessToken。</summary>
public sealed class BearerSecurityTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken ct)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "先呼叫 POST /api/auth/login 取得 accessToken，貼在這裡（不需加 Bearer 前綴）",
        };
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
        });
        return Task.CompletedTask;
    }
}
