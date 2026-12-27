using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Echolot.Core.Crew.Net;

/// <summary>
/// The pass with which a player shows a relay on the internet that they have an account. The login service seals it (server/login), and
/// the relay checks it with the same secret, without asking anybody. It contains nothing about the player.
/// </summary>
/// <remarks>"v1.{seconds since 1970 when it ends}.{16 random bytes}.{HMAC-SHA256 of "echolot-pass." and all before the last dot}", bytes in base64url without =.</remarks>
internal static partial class RelayPass
{
    public const string Header = "X-Echolot-Pass";

    [GeneratedRegex(@"^(v1\.([1-9][0-9]{0,11})\.[A-Za-z0-9_-]{22})\.([A-Za-z0-9_-]{43})\z")] private static partial Regex Form { get; }

    /// <param name="now">Seconds since 1970.</param>
    public static bool Holds(string? pass, byte[] secret, long now)
    {
        if (pass is null || Form.Match(pass) is not { Success: true } m) return false;
        var seal = HMACSHA256.HashData(secret, Encoding.ASCII.GetBytes("echolot-pass." + m.Groups[1].Value));
        // As text, because several texts stand for the same bytes. In constant time, or the answer would tell how much of a forged one is right.
        var right = Convert.ToBase64String(seal).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var same = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(right), Encoding.ASCII.GetBytes(m.Groups[3].Value));
        return same && now < long.Parse(m.Groups[2].Value);
    }
}
