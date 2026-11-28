using System.Net;

namespace fyserver.Services;

/// <summary>请求来源判断。后台鉴权需要区分本机与远程访问。</summary>
public static class ClientAddress
{
    // 带有任一代理头说明请求经过了代理，即使 TCP 来源是 127.0.0.1 也不算本机。
    // X-Original-For 由 ForwardedHeaders 中间件在改写来源地址后写入。
    private static readonly string[] ProxyHeaders = ["X-Forwarded-For", "X-Original-For", "X-Real-IP", "Forwarded"];

    /// <summary>是否为直连的 loopback（127.0.0.1 / ::1）请求。</summary>
    public static bool IsLoopback(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address) &&
        !ProxyHeaders.Any(context.Request.Headers.ContainsKey);
}
