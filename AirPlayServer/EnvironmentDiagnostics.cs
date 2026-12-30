using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AirPlayServer;

internal sealed record DiagnosticSnapshot(
    int BonjourStatus,
    uint BonjourError,
    FirewallStatus FirewallStatus,
    NetworkSnapshot Network)
{
    public bool BonjourOk => BonjourStatus == 0;

    public bool NetworkProfileOk =>
        Network.ProfileCategory is NetworkProfileCategory.Private or NetworkProfileCategory.Domain;

    public bool NetworkIsPublic => Network.ProfileCategory == NetworkProfileCategory.Public;

    public bool FirewallOk => FirewallStatus is FirewallStatus.Allowed or FirewallStatus.Unknown;

    // ファイアウォールで受信許可済みかつパブリック設定のときは穏やかな参考情報として扱う。
    public bool IsPublicInfoOnly => NetworkIsPublic && FirewallStatus == FirewallStatus.Allowed;

    public bool VpnDetected => Network.ActiveVpnAdapters.Count > 0;

    public bool HasCriticalIssue => !BonjourOk;

    public bool HasUrgentIssue =>
        !BonjourOk || !FirewallOk || VpnDetected || (NetworkIsPublic && !IsPublicInfoOnly);

    public bool HasAnyIssue => !BonjourOk || !FirewallOk || NetworkIsPublic || VpnDetected;

    public int PassedCount
    {
        get
        {
            int passed = 0;
            if (BonjourOk) passed++;
            if (NetworkProfileOk) passed++;
            if (FirewallOk) passed++;
            if (!VpnDetected) passed++;
            return passed;
        }
    }
}

internal static class EnvironmentDiagnostics
{
    public static Task<DiagnosticSnapshot> RunAsync(
        string? programPath, IReadOnlyCollection<string>? ignoredVpnAdapters = null)
    {
        // Snapshot the ignore list so background execution never races with UI edits.
        string[] ignoredCopy = ignoredVpnAdapters is { Count: > 0 }
            ? ignoredVpnAdapters.ToArray()
            : [];
        return Task.Run(() => Run(programPath, ignoredCopy));
    }

    public static unsafe DiagnosticSnapshot Run(
        string? programPath, IReadOnlyCollection<string>? ignoredVpnAdapters = null)
    {
        uint bonjourError = 0;
        int bonjourStatus = Native.CheckBonjour(&bonjourError);
        NetworkSnapshot network = NetworkDetector.Detect();
        if (ignoredVpnAdapters is { Count: > 0 } && network.ActiveVpnAdapters.Count > 0)
        {
            HashSet<string> ignored = new(ignoredVpnAdapters, StringComparer.OrdinalIgnoreCase);
            List<string> filtered = network.ActiveVpnAdapters
                .Where(name => !ignored.Contains(name))
                .ToList();
            if (filtered.Count != network.ActiveVpnAdapters.Count)
            {
                network = network with { ActiveVpnAdapters = filtered };
            }
        }
        FirewallStatus firewall = !string.IsNullOrEmpty(programPath)
            ? Firewall.Check(programPath)
            : FirewallStatus.Unknown;
        return new DiagnosticSnapshot(bonjourStatus, bonjourError, firewall, network);
    }
}
