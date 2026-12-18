using System.Security.Claims;
using WurthFrance.Web.PrefectGateway.Models;

namespace WurthFrance.Web.PrefectGateway.Services
{
    public interface IGatewayAccountService
    {
        Task<IGatewayAccount?> GetAccountAsync(Guid accountId, CancellationToken cancellationToken);
        Task<IGatewayAccount?> ResolveAccountAsync(string apikeyOrIdentifier, CancellationToken cancellationToken);
        Task<IGatewayAccount?> ResolveAccountAsync(string username, string passord, CancellationToken cancellationToken);
    }

    public static class GatewayAccountServiceExtensions
    {
        public static Task<IGatewayAccount?> ResolveAccountAsync(this IGatewayAccountService service, HttpContext context, CancellationToken cancellationToken)
        {
            return service.ResolveAccountAsync(context.User, cancellationToken);
        }

        public static Task<IGatewayAccount?> ResolveAccountAsync(this IGatewayAccountService service, ClaimsPrincipal principal, CancellationToken cancellationToken)
        {
            bool isAuthenticated = principal.Identity?.IsAuthenticated ?? false;

            if (isAuthenticated)
            {
                string? authMethod = principal.Identity?.AuthenticationType;

                if ((authMethod == "ApiKey" || authMethod == "Basic"))
                {
                    if (Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out Guid accountId))
                    {
                        return Task.FromResult<IGatewayAccount?>(new GatewayAccount()
                        {
                            Id = accountId,
                            Name = principal.FindFirstValue(ClaimTypes.Name) ?? string.Empty
                        });
                    }
                }
                else
                {
                    string? userId = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                         ?? principal.FindFirstValue("sub");

                    if (!string.IsNullOrEmpty(userId))
                        return service.ResolveAccountAsync(userId, cancellationToken);
                }
            }

            return Task.FromResult<IGatewayAccount?>(null);
        }

        public static IGatewayAccount? GetAccount(this IGatewayAccountService service, Guid accountId)
        {
            return service.GetAccountAsync(accountId, CancellationToken.None).Result;
        }

        public static IGatewayAccount? ResolveAccount(this IGatewayAccountService service, string apikeyOrIdentifier)
        {
            return service.ResolveAccountAsync(apikeyOrIdentifier, CancellationToken.None).Result;
        }

        public static IGatewayAccount? ResolveAccount(this IGatewayAccountService service, string username, string password)
        {
            return service.ResolveAccountAsync(username, password, CancellationToken.None).Result;
        }

        public static IGatewayAccount? ResolveAccount(this IGatewayAccountService service, HttpContext context)
        {
            return service.ResolveAccountAsync(context, CancellationToken.None).Result;
        }

        public static IGatewayAccount? ResolveAccount(this IGatewayAccountService service, ClaimsPrincipal principal)
        {
            return service.ResolveAccountAsync(principal, CancellationToken.None).Result;
        }
    }
}
