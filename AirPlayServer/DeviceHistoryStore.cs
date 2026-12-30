using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AirPlayServer;

internal sealed class DeviceRecord
{
    public string DeviceKey { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string PairingFingerprint { get; set; } = "";
    public string OriginalName { get; set; } = "";
    public string Model { get; set; } = "";
    public string LastIpAddress { get; set; } = "";
    public string Nickname { get; set; } = "";
    public DateTimeOffset FirstConnectedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastConnectedUtc { get; set; } = DateTimeOffset.UtcNow;
    public int ConnectionCount { get; set; }
    public bool Blocked { get; set; }

    // 端末別上書き設定（null = グローバル設定に従う）
    public bool? AutoFullscreen { get; set; }
    public int? InitialRotation { get; set; }
    public int? InitialVolume { get; set; }
    public int? QualityPreset { get; set; }

    // 端末別カラー・反転上書き
    public bool UseCustomVideoAdjustments { get; set; }
    public bool FlipH { get; set; }
    public bool FlipV { get; set; }
    public double Brightness { get; set; }
    public double Contrast { get; set; } = 1.0;
    public double Saturation { get; set; } = 1.0;

    public string DisplayName => !string.IsNullOrWhiteSpace(Nickname)
        ? Nickname.Trim()
        : !string.IsNullOrWhiteSpace(OriginalName)
            ? OriginalName
            : "Apple デバイス";
}

internal sealed class DeviceHistoryStore
{
    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        AppBranding.SettingsFolderName,
        "devices.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly List<DeviceRecord> records = [];

    public static DeviceHistoryStore Load()
    {
        DeviceHistoryStore store = new();
        if (!File.Exists(StorePath))
        {
            return store;
        }
        try
        {
            string json = File.ReadAllText(StorePath);
            List<DeviceRecord>? loaded = JsonSerializer.Deserialize<List<DeviceRecord>>(json, JsonOptions);
            if (loaded != null)
            {
                store.records.AddRange(loaded.Where(r => !string.IsNullOrWhiteSpace(r.DeviceKey)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            App.LogError("devices", e);
        }
        return store;
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            string json = JsonSerializer.Serialize(records, JsonOptions);
            File.WriteAllText(StorePath, json);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            App.LogError("devices", e);
            return false;
        }
    }

    public static string ComputeKey(string? deviceId, string? fingerprint, string? name)
    {
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            return "id:" + deviceId.Trim().ToLowerInvariant();
        }
        if (!string.IsNullOrWhiteSpace(fingerprint))
        {
            return "fp:" + fingerprint.Trim().ToLowerInvariant();
        }
        string cleanName = (name ?? "").Trim().ToLowerInvariant();
        return cleanName.Length > 0 ? "name:" + cleanName : "name:unknown";
    }

    public DeviceRecord RecordConnection(string name, string deviceId, string model, string fingerprint, string remoteIp)
    {
        string key = ComputeKey(deviceId, fingerprint, name);
        DeviceRecord? existing = FindByIdentity(deviceId, fingerprint, name);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        if (existing == null)
        {
            existing = new DeviceRecord
            {
                DeviceKey = key,
                FirstConnectedUtc = now,
            };
            records.Add(existing);
        }

        if (!string.IsNullOrWhiteSpace(deviceId)) existing.DeviceId = deviceId.Trim();
        if (!string.IsNullOrWhiteSpace(fingerprint)) existing.PairingFingerprint = fingerprint.Trim();
        if (!string.IsNullOrWhiteSpace(name)) existing.OriginalName = name.Trim();
        if (!string.IsNullOrWhiteSpace(model)) existing.Model = model.Trim();
        if (!string.IsNullOrWhiteSpace(remoteIp)) existing.LastIpAddress = remoteIp.Trim();
        existing.LastConnectedUtc = now;
        existing.ConnectionCount++;
        Save();
        return existing;
    }

    public DeviceRecord? FindByKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }
        return records.FirstOrDefault(r => string.Equals(r.DeviceKey, key, StringComparison.OrdinalIgnoreCase));
    }

    public DeviceRecord? FindByIdentity(string? deviceId, string? fingerprint, string? name)
    {
        string normId = (deviceId ?? "").Trim();
        if (normId.Length > 0)
        {
            DeviceRecord? byId = records.FirstOrDefault(r =>
                string.Equals(r.DeviceId, normId, StringComparison.OrdinalIgnoreCase));
            if (byId != null) return byId;
        }
        string normFp = (fingerprint ?? "").Trim();
        if (normFp.Length > 0)
        {
            DeviceRecord? byFp = records.FirstOrDefault(r =>
                string.Equals(r.PairingFingerprint, normFp, StringComparison.OrdinalIgnoreCase));
            if (byFp != null) return byFp;
        }
        string normName = (name ?? "").Trim();
        if (normName.Length > 0)
        {
            return records.FirstOrDefault(r =>
                r.DeviceId.Length == 0 && r.PairingFingerprint.Length == 0 &&
                string.Equals(r.OriginalName, normName, StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    public IReadOnlyList<DeviceRecord> GetAllSortedByRecent()
    {
        return records.OrderByDescending(r => r.LastConnectedUtc).ToList();
    }

    public int TotalCount => records.Count;

    public bool Remove(string deviceKey)
    {
        int removed = records.RemoveAll(r => string.Equals(r.DeviceKey, deviceKey, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            Save();
            return true;
        }
        return false;
    }

    public void ClearHistory(bool keepBlocked)
    {
        if (keepBlocked)
        {
            records.RemoveAll(r => !r.Blocked);
        }
        else
        {
            records.Clear();
        }
        Save();
    }

    // ネイティブ層（approvePairingRequest および requestPinApproval）へ渡すブロックリスト。
    public string BuildNativeBlockListPayload()
    {
        HashSet<string> allowedIps = new(
            records.Where(r => !r.Blocked && !string.IsNullOrWhiteSpace(r.LastIpAddress))
                   .Select(r => r.LastIpAddress.Trim()),
            StringComparer.OrdinalIgnoreCase);

        HashSet<string> lines = new(StringComparer.OrdinalIgnoreCase);
        foreach (DeviceRecord r in records.Where(x => x.Blocked))
        {
            if (!string.IsNullOrWhiteSpace(r.DeviceId))
            {
                lines.Add(r.DeviceId.Trim());
            }
            if (!string.IsNullOrWhiteSpace(r.PairingFingerprint))
            {
                lines.Add(r.PairingFingerprint.Trim());
            }
            if (string.IsNullOrWhiteSpace(r.DeviceId) &&
                string.IsNullOrWhiteSpace(r.PairingFingerprint) &&
                !string.IsNullOrWhiteSpace(r.OriginalName))
            {
                lines.Add("name:" + r.OriginalName.Trim());
            }
            // 他に許可済み端末が同じ IP を使っていない場合のみ、オンデマンド PIN 抑止用に IP を登録。
            if (!string.IsNullOrWhiteSpace(r.LastIpAddress) && !allowedIps.Contains(r.LastIpAddress.Trim()))
            {
                lines.Add("ip:" + r.LastIpAddress.Trim());
            }
        }
        return string.Join("\n", lines);
    }

    public IEnumerable<string?> GetSensitiveTokens()
    {
        foreach (DeviceRecord r in records)
        {
            yield return r.DeviceId;
            yield return r.PairingFingerprint;
            yield return r.LastIpAddress;
            yield return r.OriginalName;
            yield return r.Nickname;
        }
    }

    public static string FormatFriendlyModel(string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return "Apple デバイス";
        }
        string m = model.Trim();
        if (m.StartsWith("iPhone", StringComparison.OrdinalIgnoreCase)) return $"iPhone ({m})";
        if (m.StartsWith("iPad", StringComparison.OrdinalIgnoreCase)) return $"iPad ({m})";
        if (m.StartsWith("Mac", StringComparison.OrdinalIgnoreCase)) return $"Mac ({m})";
        return m;
    }

    public static string GetDeviceGlyph(string? model)
    {
        if (!string.IsNullOrWhiteSpace(model))
        {
            if (model.StartsWith("iPad", StringComparison.OrdinalIgnoreCase)) return "\uE70A";
            if (model.StartsWith("Mac", StringComparison.OrdinalIgnoreCase)) return "\uE7F8";
        }
        return "\uE8EA";
    }
}
