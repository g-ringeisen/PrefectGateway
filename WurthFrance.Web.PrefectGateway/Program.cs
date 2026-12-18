using Microsoft.IdentityModel.Tokens;
using System.Text;
using WurthFrance.Web.PrefectGateway.Services;
using WurthFrance.Web.PrefectGateway.Authentication;
using WurthFrance.Web.PrefectGateway.Services.Impl;


var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();

var issuer = builder.Configuration["Oauth:Issuer"]!;
var signingKey = builder.Configuration["Oauth:SigningKey"]!;

builder.Services
    .AddGatewayAuthentication()
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = issuer,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ValidateIssuer = true,
            ValidateAudience = false,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true
        };
    });
    
builder.Services.AddHttpClient("PrefectApiGateway")
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false
    });

builder.Services.AddSingleton<InMemoryRbacService>();
builder.Services.AddSingleton<IPrefectWorkspaceService>(serviceProvider => serviceProvider.GetRequiredService<InMemoryRbacService>());
builder.Services.AddSingleton<IGatewayAccountService>(serviceProvider => serviceProvider.GetRequiredService<InMemoryRbacService>());
builder.Services.AddSingleton<IPrefectApiPermissionService>(serviceProvider => serviceProvider.GetRequiredService<InMemoryRbacService>());

builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    //app.MapOpenApi();
}

app.UseWebSockets();
app.UseRouting();

app.Use(async (context, next) =>
{
    var authHeader = context.Request.Headers.Authorization.ToString();
    app.Logger.LogWarning(
        "Requête entrante {Method} {Path} — Authorization: '{Auth}' — IsWebSocketRequest: {IsWs}",
        context.Request.Method,
        context.Request.Path,
        string.IsNullOrEmpty(authHeader) ? "(absent)" : authHeader,
        context.WebSockets.IsWebSocketRequest);
    await next();
});

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapGet("/.well-known/oauth-protected-resource", () => Results.Json(new
{
    resource = $"{issuer}/mcp",
    authorization_servers = new[] { issuer }
}));

app.Run();
