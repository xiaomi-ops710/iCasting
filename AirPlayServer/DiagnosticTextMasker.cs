using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AirPlayServer;

// 診断レポートに含める前に、個人情報・ネットワーク識別子・端末固有 ID・PIN を確実にマスクする純粋ヘルパー。
internal static partial class DiagnosticTextMasker
{
    public static string Mask(string text, IEnumerable<string?> sensitiveTokens)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        string result = text;

        // 既知のトークン（SSID・プロファイル名・ホスト名・ユーザー名・端末名・deviceID 等）を長い順に置換。
        foreach (string token in sensitiveTokens
            .Where(t => !string.IsNullOrWhiteSpace(t) && t.Trim().Length >= 2)
            .Select(t => t!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(t => t.Length))
        {
            result = result.Replace(token, "<MASKED>", StringComparison.OrdinalIgnoreCase);
        }

        // パス中のユーザー名をマスク（Windows の C:\Users\<name>\...）。
        result = UserProfilePathRegex().Replace(result, @"${prefix}<USER>");

        // 64 桁 hex の pairingFingerprint をマスク。
        result = FingerprintHexRegex().Replace(result, "<FINGERPRINT>");

        // MAC / AirPlay deviceID（XX:XX:XX:XX:XX:XX / XX-XX-XX-XX-XX-XX）をマスク。
        result = DeviceIdMacRegex().Replace(result, "<DEVICE_ID>");

        // PIN コード表記（pin: 1234 / pin=1234）をマスク。
        result = PinValueRegex().Replace(result, "${prefix}****");

        // IPv4 / IPv6 アドレスをマスク。
        result = Ipv4Regex().Replace(result, "<IPv4>");
        result = Ipv6Regex().Replace(result, "<IPv6>");

        return result;
    }

    public static string MaskIpv4Structured(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip))
        {
            return "(未取得)";
        }
        string[] parts = ip.Trim().Split('.');
        if (parts.Length == 4 &&
            int.TryParse(parts[0], out int a) &&
            int.TryParse(parts[1], out int b))
        {
            if (a == 192 && b == 168) return "192.168.*.*";
            if (a == 10) return "10.*.*.*";
            if (a == 172 && b >= 16 && b <= 31) return $"172.{b}.*.*";
        }
        return "[マスク済み]";
    }

    [GeneratedRegex(@"(?<prefix>[A-Za-z]:\\Users\\)[^\\/\r\n""]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserProfilePathRegex();

    [GeneratedRegex(@"\b[0-9A-Fa-f]{64}\b")]
    private static partial Regex FingerprintHexRegex();

    [GeneratedRegex(@"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b")]
    private static partial Regex DeviceIdMacRegex();

    [GeneratedRegex(@"(?<prefix>\bpin\s*[:=]\s*)\d{4}\b", RegexOptions.IgnoreCase)]
    private static partial Regex PinValueRegex();

    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b")]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(@"\b(?:[0-9A-Fa-f]{1,4}:){2,7}[0-9A-Fa-f]{0,4}\b")]
    private static partial Regex Ipv6Regex();
}
