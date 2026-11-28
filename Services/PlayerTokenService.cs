using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace fyserver.Services;

/// <summary>
/// 玩家会话令牌与客户端密码哈希。令牌格式 fy1.{过期时间}.{HMAC}.{用户名}，
/// 外层仍由 CodecService 编码，客户端只需原样回传。密钥保存在 data/player-token.key。
/// </summary>
public sealed class PlayerTokenService
{
    private const string KeyPath = "./data/player-token.key";
    private const string Prefix = "fy1.";
    private const int Iterations = 10_000;
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private readonly byte[] _key = LoadOrCreateKey();

    public string Create(string userName)
    {
        var expires = DateTimeOffset.UtcNow.Add(Lifetime).ToUnixTimeSeconds();
        return $"{Prefix}{expires}.{Sign(expires, userName)}.{userName}";
    }

    public static bool IsSignedFormat(string plaintext) => plaintext.StartsWith(Prefix, StringComparison.Ordinal);

    public bool TryRead(string plaintext, [NotNullWhen(true)] out string? userName)
    {
        userName = null;
        var parts = plaintext.Split('.', 4); // 用户名可能包含 '.'
        if (parts.Length != 4 || !IsSignedFormat(plaintext) || !long.TryParse(parts[1], out var expires) ||
            expires < DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return false;
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Sign(expires, parts[3])), Encoding.UTF8.GetBytes(parts[2]))) return false;
        userName = parts[3];
        return true;
    }

    public static string HashSecret(string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return $"{Convert.ToBase64String(salt)}.{Convert.ToBase64String(Derive(secret, salt))}";
    }

    public static bool VerifySecret(string? secret, string stored)
    {
        var parts = stored.Split('.');
        if (string.IsNullOrEmpty(secret) || parts.Length != 2) return false;
        return CryptographicOperations.FixedTimeEquals(
            Derive(secret, Convert.FromBase64String(parts[0])), Convert.FromBase64String(parts[1]));
    }

    private static byte[] Derive(string secret, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(secret, salt, Iterations, HashAlgorithmName.SHA256, 32);

    private string Sign(long expires, string userName) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{expires}.{userName}")));

    private static byte[] LoadOrCreateKey()
    {
        if (File.Exists(KeyPath))
        {
            var existing = File.ReadAllBytes(KeyPath);
            return existing.Length >= 32 ? existing : throw new InvalidDataException($"{KeyPath} 无效，删除后会重新生成");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(KeyPath)!);
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(KeyPath, key);
        return key;
    }
}
