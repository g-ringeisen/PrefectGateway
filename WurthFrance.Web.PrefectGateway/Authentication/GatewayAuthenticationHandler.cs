using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Encodings.Web;
using WurthFrance.Web.PrefectGateway.Models;
using WurthFrance.Web.PrefectGateway.Services;

namespace WurthFrance.Web.PrefectGateway.Authentication;

public class GatewayAuthenticationHandler(
    IGatewayAccountService gatewayAccountService,
    IOptionsMonitor<AuthenticationSchemeOptions> options, 
    ILoggerFactory logger, 
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        IGatewayAccount? account = null;

        // 1. Lecture de l'authent depuis le header + récupération du compte de service
        if (Request.Headers.TryGetValue("Authorization", out var auth))
        {
            var authHeader = auth.ToString();
            if (authHeader.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string encodedCredentials = authHeader.Substring("Basic ".Length).Trim();
                    string[] decodedCredentials = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encodedCredentials)).Split(':');

                    account = gatewayAccountService.ResolveAccount(decodedCredentials[0], decodedCredentials[1]);
                }
                catch
                {
                    return AuthenticateResult.Fail("Invalid Authorization header");
                }

                if (account is null)
                    return AuthenticateResult.Fail("Invalid username or password");
            }
            else if (authHeader.StartsWith("ApiKey ", StringComparison.OrdinalIgnoreCase))
            {
                string apiKey = authHeader.Substring("ApiKey ".Length).Trim();
                account = gatewayAccountService.ResolveAccount(apiKey!);

                if (account is null)
                    return AuthenticateResult.Fail("Invalid API Key");
            }
        }
        
        if(account is null)
            return AuthenticateResult.NoResult();

        // 2. Construction du ClaimsPrincipal
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier,          account.Id.ToString()),
            new(ClaimTypes.Name,                    account.Name),
            new(ClaimTypes.AuthenticationMethod,    Scheme.Name),
        };
                
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);

        return AuthenticateResult.Success(ticket);
    }
}