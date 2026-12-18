using System.Diagnostics;
using System.Net;

namespace WurthFrance.PrefectGateway.Host.Proxy;

/// <summary>Client HTTP partagé vers les serveurs Prefect (réglages recommandés par YARP).</summary>
public sealed class PrefectHttpInvoker() : HttpMessageInvoker(new SocketsHttpHandler
{
    UseProxy = false,
    AllowAutoRedirect = false,
    AutomaticDecompression = DecompressionMethods.None,
    UseCookies = false,
    EnableMultipleHttp2Connections = true,
    ActivityHeadersPropagator = new Yarp.ReverseProxy.Forwarder.ReverseProxyPropagator(DistributedContextPropagator.Current),
    ConnectTimeout = TimeSpan.FromSeconds(15),
});
