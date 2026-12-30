using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace AirPlayServer;

internal enum NetworkConnectionKind
{
    Disconnected,
    WiFi,
    Ethernet,
    Other,
}

internal enum NetworkProfileCategory
{
    Unknown,
    Public,
    Private,
    Domain,
}

internal sealed record NetworkSnapshot(
    NetworkConnectionKind ConnectionKind,
    string? WifiSsid,
    bool SsidRestrictedByLocationPrivacy,
    string? ProfileName,
    string? InterfaceName,
    int? InterfaceIndex,
    NetworkProfileCategory ProfileCategory,
    IReadOnlyList<string> ActiveVpnAdapters,
    string? LocalIpv4Address = null);

// Detects Wi-Fi SSID (via wlanapi.dll with NLM/WMI profile name fallback),
// wired/wireless kind, Public/Private/Domain profile (matched strictly by
// adapter GUID via INetworkListManager COM, falling back to InterfaceIndex via
// WMI MSFT_NetConnectionProfile), and active VPN adapters with real routing.
internal static unsafe partial class NetworkDetector
{
    private const int ErrorAccessDenied = 5;
    private const int ErrorInsufficientBuffer = 122;
    private const int WlanIntfOpcodeCurrentConnection = 7;
    private const int WlanInterfaceStateConnected = 1;
    private const int WlanInfoListItemsOffset = 8;
    private const int WlanInfoStride = 532;
    private const int WlanInfoStateOffset = 528;
    private const int WlanAttrProfileNameOffset = 8;
    private const int WlanAttrSsidLenOffset = 520;
    private const int WlanAttrSsidDataOffset = 524;

    private const int NlmCategoryPublic = 0;
    private const int NlmCategoryPrivate = 1;
    private const int NlmCategoryDomain = 2;

    private static readonly Guid NetworkListManagerClsid = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");

    private static readonly string[] VpnKeywords =
    [
        "vpn", "wireguard", "openvpn", "wintun", "tap-windows", "tailscale", "zerotier",
        "nordlynx", "anyconnect", "fortinet", "globalprotect", "softether",
        "proton", "mullvad", "cloudflare warp", "hamachi",
    ];

    private static readonly string[] ExcludedVirtualKeywords =
    [
        "teredo", "isatap", "6to4", "hyper-v", "wsl", "vethernet", "bluetooth", "npcap",
        "virtualbox", "vmware",
    ];

    [ComImport]
    [Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkListManager
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        object GetNetworks(int flags);

        [return: MarshalAs(UnmanagedType.Interface)]
        INetwork GetNetwork(Guid networkId);

        [return: MarshalAs(UnmanagedType.Interface)]
        IEnumNetworkConnections GetNetworkConnections();
    }

    [ComImport]
    [Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IEnumNetworkConnections
    {
        [DispId(-4)]
        [return: MarshalAs(UnmanagedType.Interface)]
        object GetNewEnum();

        [PreserveSig]
        int Next(uint celt, [MarshalAs(UnmanagedType.Interface)] out INetworkConnection? rgelt, out uint pceltFetched);
    }

    [ComImport]
    [Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkConnection
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        INetwork GetNetwork();

        bool IsConnectedToInternet { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
        bool IsConnected { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
        int GetDomainType();
    }

    [ComImport]
    [Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)]
        string GetName();

        void SetName([MarshalAs(UnmanagedType.BStr)] string name);

        [return: MarshalAs(UnmanagedType.BStr)]
        string GetDescription();

        void SetDescription([MarshalAs(UnmanagedType.BStr)] string description);

        Guid GetNetworkId();
        int GetDomainType();

        [return: MarshalAs(UnmanagedType.Interface)]
        IEnumNetworkConnections GetNetworkConnections();

        void GetTimeCreatedAndConnected(
            out uint lowCreated, out uint highCreated, out uint lowConnected, out uint highConnected);

        bool IsConnectedToInternet { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
        bool IsConnected { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
        int GetConnectivity();
        int GetCategory();
        void SetCategory(int newCategory);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibIpForwardRow
    {
        public uint Dest;
        public uint Mask;
        public uint Policy;
        public uint NextHop;
        public uint IfIndex;
        public uint Type;
        public uint Proto;
        public uint Age;
        public uint NextHopAs;
        public uint Metric1;
        public uint Metric2;
        public uint Metric3;
        public uint Metric4;
        public uint Metric5;
    }

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanOpenHandle(
        uint clientVersion, nint reserved, out uint negotiatedVersion, out nint clientHandle);

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanCloseHandle(nint clientHandle, nint reserved);

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanEnumInterfaces(
        nint clientHandle, nint reserved, out nint interfaceList);

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanQueryInterface(
        nint clientHandle, in Guid interfaceGuid, int opCode, nint reserved,
        out uint dataSize, out nint data, nint opcodeValueType);

    [LibraryImport("wlanapi.dll")]
    private static partial void WlanFreeMemory(nint memory);

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetIpForwardTable(
        nint table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order);

    public static NetworkSnapshot Detect()
    {
        (string? wifiSsid, string? wlanProfileName, bool ssidRestricted, Guid? wlanGuid) = QueryWifi();

        NetworkInterface[] allInterfaces;
        try
        {
            allInterfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException e)
        {
            App.LogError("network-nics", e);
            allInterfaces = [];
        }

        List<MibIpForwardRow> routes = QueryIpv4Routes();
        List<string> vpnAdapters = [];
        NetworkInterface? primaryWifi = null;
        NetworkInterface? primaryEthernet = null;
        NetworkInterface? primaryOther = null;

        foreach (NetworkInterface nic in allInterfaces)
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            int? ifIndex = TryGetIpv4InterfaceIndex(nic);

            if (IsLikelyVpnCandidate(nic))
            {
                if (HasValidNonApipaIpv4(nic) && HasVpnLikeRouting(nic, ifIndex, routes))
                {
                    string label = string.IsNullOrWhiteSpace(nic.Name) ? nic.Description : nic.Name;
                    if (!ContainsOrdinalIgnoreCase(vpnAdapters, label))
                    {
                        vpnAdapters.Add(label);
                    }
                }
                continue;
            }

            if (!HasValidIpv4OrIpv6Gateway(nic))
            {
                continue;
            }

            if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            {
                primaryWifi ??= nic;
            }
            else if (nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet or
                     NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or
                     NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit)
            {
                if (!ContainsAny(nic.Description, ExcludedVirtualKeywords) &&
                    !ContainsAny(nic.Name, ExcludedVirtualKeywords))
                {
                    primaryEthernet ??= nic;
                }
            }
            else if (!ContainsAny(nic.Description, ExcludedVirtualKeywords) &&
                     !ContainsAny(nic.Name, ExcludedVirtualKeywords))
            {
                primaryOther ??= nic;
            }
        }

        NetworkConnectionKind kind;
        NetworkInterface? primary;
        if (primaryWifi != null && (wifiSsid != null || wlanGuid != null || primaryEthernet == null))
        {
            kind = NetworkConnectionKind.WiFi;
            primary = primaryWifi;
        }
        else if (primaryEthernet != null)
        {
            kind = NetworkConnectionKind.Ethernet;
            primary = primaryEthernet;
        }
        else if (wifiSsid != null)
        {
            kind = NetworkConnectionKind.WiFi;
            primary = primaryWifi;
        }
        else if (primaryOther != null)
        {
            kind = NetworkConnectionKind.Other;
            primary = primaryOther;
        }
        else
        {
            kind = NetworkConnectionKind.Disconnected;
            primary = null;
        }

        int? interfaceIndex = null;
        Guid? primaryGuid = wlanGuid;
        string? interfaceName = primary?.Name;
        string? localIpv4 = null;
        if (primary != null)
        {
            if (Guid.TryParse(primary.Id, out Guid parsed))
            {
                primaryGuid = parsed;
            }
            interfaceIndex = TryGetIpv4InterfaceIndex(primary);
            localIpv4 = TryGetPrimaryIpv4(primary);
        }

        (NetworkProfileCategory category, string? profileNameFromOs) =
            QueryNetworkProfileViaNlm(primaryGuid);
        if (category == NetworkProfileCategory.Unknown && interfaceIndex.HasValue)
        {
            (NetworkProfileCategory wmiCategory, string? wmiName) =
                QueryNetworkProfileViaWmi(interfaceIndex.Value);
            if (wmiCategory != NetworkProfileCategory.Unknown)
            {
                category = wmiCategory;
                profileNameFromOs ??= wmiName;
            }
        }

        string? profileName = !string.IsNullOrWhiteSpace(profileNameFromOs)
            ? profileNameFromOs : wlanProfileName;

        return new NetworkSnapshot(
            kind,
            wifiSsid,
            ssidRestricted && string.IsNullOrWhiteSpace(wifiSsid),
            profileName,
            interfaceName,
            interfaceIndex,
            category,
            vpnAdapters,
            localIpv4);
    }

    internal static bool IsLikelyVpnCandidate(NetworkInterface nic)
    {
        string text = $"{nic.Name} {nic.Description}";
        if (ContainsAny(text, ExcludedVirtualKeywords))
        {
            return false;
        }
        if (ContainsAny(text, VpnKeywords))
        {
            return true;
        }
        return nic.NetworkInterfaceType is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel;
    }

    private static bool HasValidNonApipaIpv4(NetworkInterface nic)
    {
        try
        {
            foreach (UnicastIPAddressInformation addr in nic.GetIPProperties().UnicastAddresses)
            {
                if (addr.Address.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }
                byte[] bytes = addr.Address.GetAddressBytes();
                if (bytes[0] == 0 || bytes[0] == 127 || (bytes[0] == 169 && bytes[1] == 254))
                {
                    continue;
                }
                return true;
            }
        }
        catch (NetworkInformationException e)
        {
            App.LogError("network-ip", e);
        }
        return false;
    }

    private static bool HasVpnLikeRouting(
        NetworkInterface nic, int? ifIndex, List<MibIpForwardRow> routes)
    {
        try
        {
            foreach (GatewayIPAddressInformation gw in nic.GetIPProperties().GatewayAddresses)
            {
                if (gw.Address != null &&
                    gw.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !gw.Address.Equals(IPAddress.Any))
                {
                    return true;
                }
            }
        }
        catch (NetworkInformationException e)
        {
            App.LogError("network-gw", e);
        }

        if (ifIndex is not int idx)
        {
            return false;
        }

        foreach (MibIpForwardRow row in routes)
        {
            if ((int)row.IfIndex != idx)
            {
                continue;
            }
            // Skip multicast (224.0.0.0/4), broadcast (255.255.255.255), loopback (127.0.0.0/8), APIPA (169.254.0.0/16).
            // IPv4 bytes in DWORD are little-endian on Windows: byte0 = row.Dest & 0xFF.
            if ((row.Dest & 0xF0u) == 0xE0u ||
                row.Dest == 0xFFFFFFFFu ||
                (row.Dest & 0xFFu) == 127u ||
                (row.Dest & 0xFFFFu) == 0xFEA9u)
            {
                continue;
            }

            int prefixLen = BitOperations.PopCount(row.Mask);
            if (prefixLen == 0 || prefixLen == 1)
            {
                return true;
            }
            if (prefixLen < 32 && ((prefixLen <= 24 && row.NextHop != 0) || prefixLen <= 16))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasValidIpv4OrIpv6Gateway(NetworkInterface nic)
    {
        try
        {
            foreach (GatewayIPAddressInformation gw in nic.GetIPProperties().GatewayAddresses)
            {
                if (gw.Address != null &&
                    !gw.Address.Equals(IPAddress.Any) &&
                    !gw.Address.Equals(IPAddress.IPv6Any))
                {
                    return true;
                }
            }
        }
        catch (NetworkInformationException)
        {
        }
        return false;
    }

    private static string? TryGetPrimaryIpv4(NetworkInterface nic)
    {
        try
        {
            foreach (UnicastIPAddressInformation addr in nic.GetIPProperties().UnicastAddresses)
            {
                if (addr.Address.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }
                byte[] bytes = addr.Address.GetAddressBytes();
                if (bytes[0] == 0 || bytes[0] == 127 || (bytes[0] == 169 && bytes[1] == 254))
                {
                    continue;
                }
                return addr.Address.ToString();
            }
        }
        catch (NetworkInformationException)
        {
        }
        return null;
    }

    private static int? TryGetIpv4InterfaceIndex(NetworkInterface nic)
    {
        try
        {
            return nic.GetIPProperties().GetIPv4Properties()?.Index;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    private static List<MibIpForwardRow> QueryIpv4Routes()
    {
        List<MibIpForwardRow> result = [];
        int size = 0;
        uint status = GetIpForwardTable(0, ref size, false);
        if (status != ErrorInsufficientBuffer || size <= 0)
        {
            return result;
        }

        nint buffer = Marshal.AllocHGlobal(size);
        try
        {
            status = GetIpForwardTable(buffer, ref size, false);
            if (status != 0)
            {
                return result;
            }
            int count = Marshal.ReadInt32(buffer, 0);
            int rowSize = sizeof(MibIpForwardRow);
            nint rowPtr = buffer + sizeof(uint);
            if (sizeof(uint) + (long)count * rowSize > size)
            {
                return result;
            }
            for (int i = 0; i < count; i++)
            {
                result.Add(Marshal.PtrToStructure<MibIpForwardRow>(rowPtr + i * rowSize));
            }
        }
        catch (Exception e)
        {
            App.LogError("network-routes", e);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return result;
    }

    private static bool ContainsOrdinalIgnoreCase(List<string> list, string value)
    {
        foreach (string item in list)
        {
            if (string.Equals(item, value, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool ContainsAny(string text, string[] keywords)
    {
        foreach (string keyword in keywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static (string? Ssid, string? ProfileName, bool AccessDenied, Guid? AdapterGuid) QueryWifi()
    {
        nint client = 0;
        nint listPtr = 0;
        try
        {
            if (WlanOpenHandle(2, 0, out _, out client) != 0 || client == 0)
            {
                return (null, null, false, null);
            }
            if (WlanEnumInterfaces(client, 0, out listPtr) != 0 || listPtr == 0)
            {
                return (null, null, false, null);
            }

            int count = Marshal.ReadInt32(listPtr, 0);
            bool anyDenied = false;
            for (int i = 0; i < count; i++)
            {
                nint item = listPtr + WlanInfoListItemsOffset + i * WlanInfoStride;
                int state = Marshal.ReadInt32(item, WlanInfoStateOffset);
                if (state != WlanInterfaceStateConnected)
                {
                    continue;
                }

                Guid guid = Marshal.PtrToStructure<Guid>(item);
                nint dataPtr = 0;
                try
                {
                    int result = WlanQueryInterface(
                        client, in guid, WlanIntfOpcodeCurrentConnection, 0, out _, out dataPtr, 0);
                    if (result == ErrorAccessDenied)
                    {
                        anyDenied = true;
                        continue;
                    }
                    if (result != 0 || dataPtr == 0)
                    {
                        continue;
                    }

                    string? profileName = Marshal.PtrToStringUni(dataPtr + WlanAttrProfileNameOffset);
                    int ssidLength = Marshal.ReadInt32(dataPtr, WlanAttrSsidLenOffset);
                    string? ssid = null;
                    if (ssidLength is > 0 and <= 32)
                    {
                        ssid = Encoding.UTF8.GetString(
                            new ReadOnlySpan<byte>((byte*)dataPtr + WlanAttrSsidDataOffset, ssidLength));
                    }
                    return (string.IsNullOrWhiteSpace(ssid) ? null : ssid,
                        string.IsNullOrWhiteSpace(profileName) ? null : profileName,
                        false,
                        guid);
                }
                finally
                {
                    if (dataPtr != 0)
                    {
                        WlanFreeMemory(dataPtr);
                    }
                }
            }
            return (null, null, anyDenied, null);
        }
        catch (Exception e)
        {
            App.LogError("network-wlan", e);
            return (null, null, false, null);
        }
        finally
        {
            if (listPtr != 0)
            {
                WlanFreeMemory(listPtr);
            }
            if (client != 0)
            {
                _ = WlanCloseHandle(client, 0);
            }
        }
    }

    private static (NetworkProfileCategory Category, string? Name) QueryNetworkProfileViaNlm(Guid? targetAdapterId)
    {
        if (targetAdapterId is not Guid wanted)
        {
            return (NetworkProfileCategory.Unknown, null);
        }

        object? rawManager = null;
        IEnumNetworkConnections? connections = null;
        try
        {
            Type? nlmType = Type.GetTypeFromCLSID(NetworkListManagerClsid);
            if (nlmType == null)
            {
                return (NetworkProfileCategory.Unknown, null);
            }
            rawManager = Activator.CreateInstance(nlmType);
            if (rawManager is not INetworkListManager manager)
            {
                return (NetworkProfileCategory.Unknown, null);
            }

            connections = manager.GetNetworkConnections();
            while (connections.Next(1, out INetworkConnection? conn, out uint fetched) == 0 &&
                   fetched == 1 && conn != null)
            {
                try
                {
                    if (conn.GetAdapterId() != wanted)
                    {
                        continue;
                    }
                    INetwork network = conn.GetNetwork();
                    try
                    {
                        return (MapCategory(network.GetCategory()), network.GetName());
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(network);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(conn);
                }
            }
            return (NetworkProfileCategory.Unknown, null);
        }
        catch (Exception e)
        {
            App.LogError("network-nlm", e);
            return (NetworkProfileCategory.Unknown, null);
        }
        finally
        {
            if (connections != null)
            {
                Marshal.ReleaseComObject(connections);
            }
            if (rawManager != null)
            {
                Marshal.ReleaseComObject(rawManager);
            }
        }
    }

    private static (NetworkProfileCategory Category, string? Name) QueryNetworkProfileViaWmi(int targetInterfaceIndex)
    {
        try
        {
            Type? locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType == null)
            {
                return (NetworkProfileCategory.Unknown, null);
            }
            dynamic locator = Activator.CreateInstance(locatorType)!;
            dynamic service = locator.ConnectServer(".", @"root\StandardCimv2");
            dynamic results = service.ExecQuery(
                "SELECT Name, InterfaceIndex, NetworkCategory FROM MSFT_NetConnectionProfile");
            foreach (dynamic item in results)
            {
                object? rawIndex = item.Properties_.Item("InterfaceIndex").Value;
                if (rawIndex == null || Convert.ToInt32(rawIndex) != targetInterfaceIndex)
                {
                    continue;
                }
                object? rawCategory = item.Properties_.Item("NetworkCategory").Value;
                object? rawName = item.Properties_.Item("Name").Value;
                NetworkProfileCategory category = rawCategory != null
                    ? MapCategory(Convert.ToInt32(rawCategory))
                    : NetworkProfileCategory.Unknown;
                return (category, rawName as string);
            }
            return (NetworkProfileCategory.Unknown, null);
        }
        catch (Exception e)
        {
            App.LogError("network-wmi", e);
            return (NetworkProfileCategory.Unknown, null);
        }
    }

    private static NetworkProfileCategory MapCategory(int rawCategory) => rawCategory switch
    {
        NlmCategoryPrivate => NetworkProfileCategory.Private,
        NlmCategoryDomain => NetworkProfileCategory.Domain,
        NlmCategoryPublic => NetworkProfileCategory.Public,
        _ => NetworkProfileCategory.Unknown,
    };
}
