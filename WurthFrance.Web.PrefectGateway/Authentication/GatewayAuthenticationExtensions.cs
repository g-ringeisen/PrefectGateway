using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using WurthFrance.Web.PrefectGateway.Models;

namespace WurthFrance.Web.PrefectGateway.Authentication
{
    public static class GatewayAuthenticationExtensions
    {
        public static AuthenticationBuilder AddGatewayAuthentication(this IServiceCollection services)
        {
            AuthenticationBuilder builder = services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "GatewayMultiScheme";
                options.DefaultChallengeScheme = "GatewayMultiScheme";
            });

            builder.AddScheme<AuthenticationSchemeOptions, GatewayAuthenticationHandler>("ApiKey", _ => { })
            .AddScheme<AuthenticationSchemeOptions, GatewayAuthenticationHandler>("Basic", _ => { })
            .AddPolicyScheme("MultiScheme", "Basic, Bearer or ApiKey", options =>
            {
                // Routing automatique selon le header présent
                options.ForwardDefaultSelector = context =>
                {
                    if (context.Request.Headers.TryGetValue("Authorization", out var auth))
                    {
                        var authHeader = auth.ToString();
                        if (authHeader.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
                            return "Basic";
                        else if (authHeader.StartsWith("ApiKey ", StringComparison.OrdinalIgnoreCase))
                            return "ApiKey";
                        else if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                            return JwtBearerDefaults.AuthenticationScheme;
                    }

                    return "Basic";
                };
            });
            return builder;
        }
    }
}
