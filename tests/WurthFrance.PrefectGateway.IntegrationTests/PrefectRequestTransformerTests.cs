using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Host.Proxy;

namespace WurthFrance.PrefectGateway.IntegrationTests;

public class PrefectRequestTransformerTests
{
    private static readonly PrefectWorkspace Workspace =
        new("prod", "Prod", new Uri("http://prefect:4200/api/"), "admin:secret");

    private static async Task<HttpRequestMessage> TransformAsync(Action<HttpRequest> configure, string encodedPath = "admin/version")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/workspaces/prod/whatever";
        configure(context.Request);

        var proxyRequest = new HttpRequestMessage();
        var transformer = new PrefectRequestTransformer(Workspace, encodedPath, NullLogger.Instance);
        await transformer.TransformRequestAsync(context, proxyRequest, Workspace.ApiBaseUrl.AbsoluteUri, CancellationToken.None);
        return proxyRequest;
    }

    [Fact]
    public async Task User_credentials_and_unknown_headers_are_never_forwarded()
    {
        var request = await TransformAsync(r =>
        {
            r.Headers.Authorization = "Bearer pgw_user_key";
            r.Headers.Cookie = ".PrefectGateway.Auth=abc";
            r.Headers["X-Forwarded-For"] = "1.2.3.4";
            r.Headers["X-Custom"] = "x";
            r.Headers.Accept = "application/json";
            r.Headers["X-Prefect-Api-Version"] = "0.8.4";
        });

        Assert.Equal("Basic", request.Headers.Authorization!.Scheme);
        Assert.Equal(Convert.ToBase64String("admin:secret"u8.ToArray()), request.Headers.Authorization.Parameter);
        Assert.False(request.Headers.Contains("Cookie"));
        Assert.False(request.Headers.Contains("X-Forwarded-For"));
        Assert.False(request.Headers.Contains("X-Custom"));
        Assert.True(request.Headers.Contains("Accept"));
        Assert.True(request.Headers.Contains("X-Prefect-Api-Version"));
    }

    [Fact]
    public async Task Url_is_built_from_the_validated_path_and_query()
    {
        var request = await TransformAsync(r => r.QueryString = new QueryString("?client=abc"), "csrf-token");

        Assert.Equal("http://prefect:4200/api/csrf-token?client=abc", request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Segment_looking_like_a_scheme_stays_relative()
    {
        var request = await TransformAsync(_ => { }, "deployments/name/http%3Aevil.com/x");

        Assert.Equal("prefect", request.RequestUri!.Host);
        Assert.StartsWith("http://prefect:4200/api/deployments/name/", request.RequestUri.AbsoluteUri);
    }
}
