using Amber.Domain.Common;
using Asp.Versioning.ApiExplorer;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Amber.WebApi.Configurations;

public class ConfigureSwaggerOptions(IApiVersionDescriptionProvider provider)
    : IConfigureOptions<SwaggerGenOptions>
{
    public void Configure(SwaggerGenOptions options)
    {
        foreach (var description in provider.ApiVersionDescriptions)
        {
            options.SwaggerDoc(
                description.GroupName,
                new OpenApiInfo { Title = "Amber API", Version = description.GroupName }
            );
        }

        // An id goes over the wire as its bare value (see EntityIdJsonConverter), not as the
        // { value } object Swagger would otherwise infer from the struct.
        var guidIdTypes = typeof(IEntityId<,>)
            .Assembly.GetTypes()
            .Where(t =>
                t.GetInterfaces()
                    .Any(i =>
                        i.IsGenericType
                        && i.GetGenericTypeDefinition() == typeof(IEntityId<,>)
                        && i.GetGenericArguments()[1] == typeof(Guid)
                    )
            );
        foreach (var idType in guidIdTypes)
        {
            options.MapType(idType, () =>
                new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" }
            );
        }
    }
}
