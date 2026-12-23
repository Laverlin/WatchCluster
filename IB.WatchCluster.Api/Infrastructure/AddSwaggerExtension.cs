using Microsoft.OpenApi.Models;

namespace IB.WatchCluster.Api.Infrastructure
{
    public static class AddSwaggerExtension
    {
        public static IServiceCollection AddSwagger(this IServiceCollection services)
        {
            return services
                .AddEndpointsApiExplorer()
                .AddSwaggerGen(option =>
                {
                    option.SwaggerDoc("v1", new OpenApiInfo { Title = "Watch Cluster API", Version = "v1" });
                });
        }
    }
}
