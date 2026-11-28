using fyserver.Models;

namespace fyserver.Services;

/// <summary>
/// 基于 Authorization: JWT &lt;令牌&gt; 头（服务端签名后经 codec 编码）的身份解析。
/// 替代原 http 类的静态 GetPlayerIdFromAuthAsync / GetUserFromAuthAsync。
/// </summary>
public class AuthService
{
    private readonly UserStoreService _users;
    private readonly CodecService _codec;
    private readonly PlayerTokenService _tokens;
    private readonly ServerOptions _options;
    private const string SchemePrefix = "JWT ";

    public AuthService(UserStoreService users, CodecService codec, PlayerTokenService tokens, ServerOptions options)
    {
        _users = users;
        _codec = codec;
        _tokens = tokens;
        _options = options;
    }

    /// <summary>
    /// 从编码令牌（不含 "JWT " 前缀）取出用户名。签名无效或过期返回 null；
    /// 关闭 strictPlayerAuth 时兼容旧版仅编码用户名的令牌。
    /// </summary>
    public string? ResolveUserName(string encoded)
    {
        string plaintext;
        try { plaintext = _codec.Decode(encoded, out _); }
        catch (Exception ex)
        {
            Console.WriteLine($"认证解码失败: {ex.Message}");
            return null;
        }
        if (_tokens.TryRead(plaintext, out var userName)) return userName;
        return _options.strictPlayerAuth || PlayerTokenService.IsSignedFormat(plaintext) ? null : plaintext;
    }

    /// <summary>要求请求来自指定玩家本人；通过返回 null。关闭 strictPlayerAuth 时不校验。</summary>
    public async Task<IResult?> RequirePlayerAsync(HttpContext context, int playerId)
    {
        if (!_options.strictPlayerAuth) return null;
        var authenticated = await GetPlayerIdFromAuthAsync(context);
        if (authenticated <= 0) return Results.Unauthorized();
        return authenticated == playerId ? null : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    public async Task<int> GetPlayerIdFromAuthAsync(HttpContext context)
    {
        var user = await GetUserFromAuthAsync(context);
        return user?.Id ?? 0;
    }

    public async Task<User?> GetUserFromAuthAsync(HttpContext context)
    {
        var authHeader = context.Request.Headers.Authorization.FirstOrDefault();
        if (string.IsNullOrEmpty(authHeader) || !authHeader.StartsWith(SchemePrefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var encoded = authHeader[SchemePrefix.Length..].Trim();
        if (string.IsNullOrEmpty(encoded))
            return null;

        var userName = ResolveUserName(encoded);

        if (string.IsNullOrWhiteSpace(userName))
            return null;

        var user = await _users.GetByUserNameAsync(userName);
        if (user?.Banned == true)
        {
            if (user.IsBanActive(DateTime.UtcNow)) return null;
            user.Banned = false;
            user.BanReason = "";
            user.BanExpiresAt = null;
            await _users.SaveUserAsync(user);
        }
        if (user != null)
            Console.WriteLine($"Authorization header found: {userName} (id={user.Id})");

        return user;
    }
}
