using System;
using System.Security.Cryptography;
using System.Text;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Counter keys. Logins, e-mails and tokens are hashed, so neither memory nor Redis holds them in clear text.
/// </summary>
public static class CaptchaCounterKeys
{
    // The first 8 bytes of an IPv6 address are its /64 network
    private const int Ipv6NetworkBytes = 8;

    // Half of SHA-256 is enough to tell counters apart and keeps the keys short
    private const int KeyHashBytes = 16;

    public static string FailedSignInsPerAccount(string subject) => $"fail:acct:{Hash(subject)}";

    public static string FailedSignInsPerIp(string ip) => $"fail:ip:{NormalizeIp(ip)}";

    /// <summary>
    /// Failures to any account from any address.
    /// </summary>
    public const string FailedSignInsTotal = "fail:total";

    public static string RequestsPerIp(string ip) => $"req:ip:{NormalizeIp(ip)}";

    public static string MessagesPerAddress(string operation, string subject) => $"msg:{operation}:{Hash(subject)}";

    // One counter per operation: the caller names the store, so a key per store would let random store ids start fresh counters
    public static string RequestsPerOperation(string operation) => $"op:{operation}";

    public static string RequestsPerOperationFromIp(string operation, string ip) => $"op:{operation}:ip:{NormalizeIp(ip)}";

    public static string InvalidTokenFromIp(string ip) => $"invalid:ip:{NormalizeIp(ip)}";

    /// <summary>
    /// IPv4 as it is (an IPv4-mapped IPv6 address back to IPv4); IPv6 cut to its /64 network, which one subscriber usually holds whole,
    /// so a new address from the same network does not start fresh counters.
    /// </summary>
    public static string NormalizeIp(string ip)
    {
        if (!System.Net.IPAddress.TryParse(ip, out var address))
        {
            return ip;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        bytes.AsSpan(Ipv6NetworkBytes).Clear();
        return new System.Net.IPAddress(bytes) + "/64";
    }

    private const string UsedTokenPrefix = "token:";

    public static string UsedToken(string token) => UsedTokenPrefix + HashExact(token);

    public static bool IsUsedToken(string key) => key.StartsWith(UsedTokenPrefix, StringComparison.Ordinal);

    /// <summary>
    /// A login or e-mail: case and surrounding spaces do not make another account.
    /// </summary>
    public static string Hash(string value) => HashExact((value ?? string.Empty).Trim().ToLowerInvariant());

    private static string HashExact(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty));
        return Convert.ToHexString(bytes, 0, KeyHashBytes);
    }
}
