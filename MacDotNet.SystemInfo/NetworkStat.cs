namespace MacDotNet.SystemInfo;

using System.Buffers;
using System.Text;

using static MacDotNet.SystemInfo.NativeMethods;

public enum NetworkInterfaceType
{
    Unknown,
    Ethernet,
    WiFi,
    Bridge,
    Bond,
    Vlan,
    Ppp,
    Vpn
}

public sealed class NetworkStatEntry
{
    internal bool Live { get; set; }

    internal bool Target { get; set; }

    // Interface

    public string Name { get; }

    public string? DisplayName { get; private set; }

    public NetworkInterfaceType InterfaceType { get; private set; }

    // SC service metadata

    public bool IsRegistered { get; private set; }

    public bool IsHidden { get; private set; }

    public bool IsEnabled { get; internal set; }

    // Link

    public bool IsUp { get; internal set; }

    public bool IsLoopback { get; internal set; }

    public uint Mtu { get; internal set; }

    // bits/s (capped at UInt32.MaxValue by the kernel)
    public ulong Baudrate { get; internal set; }

    // Cumulative bytes

    public ulong RxBytes { get; internal set; }
    public ulong RxPackets { get; internal set; }
    public ulong RxErrors { get; internal set; }
    public ulong RxDrops { get; internal set; }
    public ulong RxMulticast { get; internal set; }

    public ulong TxBytes { get; internal set; }
    public ulong TxPackets { get; internal set; }
    public ulong TxErrors { get; internal set; }
    public ulong TxMulticast { get; internal set; }

    public ulong Collisions { get; internal set; }
    public ulong NoProto { get; internal set; }

    internal NetworkStatEntry(string name)
    {
        Name = name;
    }

    internal void ApplyService(NetworkService? service, bool includeAll)
    {
        DisplayName = service?.DisplayName;
        InterfaceType = service?.InterfaceType ?? NetworkInterfaceType.Unknown;
        IsRegistered = service is not null;
        IsHidden = service?.IsHidden ?? false;
        IsEnabled = false;
        Target = includeAll || (IsRegistered && !IsHidden);
    }
}

internal sealed class NetworkService(byte[] serviceId, string? bsdName, string? displayName, NetworkInterfaceType interfaceType, bool isHidden)
{
    public byte[] ServiceId { get; } = serviceId;

    public string? BsdName { get; } = bsdName;

    public string? DisplayName { get; } = displayName;

    public NetworkInterfaceType InterfaceType { get; } = interfaceType;

    public bool IsHidden { get; } = isHidden;

    public bool IsEnabled { get; set; }

    public bool Live { get; set; }
}

public sealed class NetworkStat : IDisposable
{
    private const int ServiceIdBufferSize = 256;

    private static readonly IntPtr PreferencesName = CFSTR("MacDotNet.SystemInfo");

    private readonly bool includeAll;

    private readonly List<NetworkStatEntry> interfaces = [];

    private readonly List<NetworkStatEntry> filteredInterfaces = [];

    private readonly List<NetworkService> networkServices = [];

    private byte[] preferencesSignature = [];

    private bool disposed;

    public DateTime UpdateAt { get; private set; }

    public IReadOnlyList<NetworkStatEntry> Interfaces => includeAll ? interfaces : filteredInterfaces;

    //--------------------------------------------------------------------------------
    // Constructor
    //--------------------------------------------------------------------------------

    private NetworkStat(bool includeAll)
    {
        this.includeAll = includeAll;
        Update();
    }

    internal static NetworkStat Create(bool includeAll = false) => new(includeAll);

    public void Dispose()
    {
        disposed = true;
    }

    //--------------------------------------------------------------------------------
    // Update
    //--------------------------------------------------------------------------------

    public unsafe bool Update()
    {
        ObjectDisposedException.ThrowIf(disposed, this);

        using var pool = AutoreleasePool.Push();

        var mib = stackalloc int[6];
        mib[0] = CTL_NET;
        mib[1] = PF_LINK;
        mib[2] = NETLINK_GENERIC;
        mib[3] = IFMIB_IFALLDATA;
        mib[4] = 0;
        mib[5] = IFDATA_GENERAL;
        var size = IntPtr.Zero;
        if ((sysctl(mib, 6, null, ref size, IntPtr.Zero, IntPtr.Zero) != 0) || (size == IntPtr.Zero))
        {
            return false;
        }

        var buffer = ArrayPool<byte>.Shared.Rent((int)size);
        try
        {
            fixed (byte* ptr = buffer)
            {
                size = buffer.Length;
                if (sysctl(mib, 6, ptr, ref size, IntPtr.Zero, IntPtr.Zero) != 0)
                {
                    return false;
                }

                var changed = RefreshServices();
                foreach (var iface in interfaces)
                {
                    iface.Live = false;
                    if (changed)
                    {
                        iface.ApplyService(FindService(iface.Name), includeAll);
                    }
                }

                var added = false;

                Span<char> nameBuffer = stackalloc char[IFNAMSIZ];

                var count = (int)size / sizeof(ifmibdata);
                for (var i = 0; i < count; i++)
                {
                    var data = (ifmibdata*)ptr + i;
                    var name = DecodeInterfaceName(data->ifmd_name, nameBuffer);
                    // Interface not attached
                    if (name.IsEmpty)
                    {
                        continue;
                    }

                    var raw = &data->ifmd_data;

                    var iface = default(NetworkStatEntry);
                    foreach (var item in interfaces)
                    {
                        if (name.SequenceEqual(item.Name))
                        {
                            iface = item;
                            break;
                        }
                    }

                    if (iface is null)
                    {
                        iface = new NetworkStatEntry(name.ToString());
                        iface.ApplyService(FindService(iface.Name), includeAll);

                        interfaces.Add(iface);
                        added = true;
                    }

                    if (iface.Target)
                    {
                        iface.IsUp = (data->ifmd_flags & IFF_UP) != 0;
                        iface.IsLoopback = (data->ifmd_flags & IFF_LOOPBACK) != 0;
                        iface.Mtu = raw->ifi_mtu;
                        iface.Baudrate = raw->ifi_baudrate;
                        iface.RxBytes = raw->ifi_ibytes;
                        iface.RxPackets = raw->ifi_ipackets;
                        iface.RxErrors = raw->ifi_ierrors;
                        iface.RxDrops = raw->ifi_iqdrops;
                        iface.RxMulticast = raw->ifi_imcasts;
                        iface.TxBytes = raw->ifi_obytes;
                        iface.TxPackets = raw->ifi_opackets;
                        iface.TxErrors = raw->ifi_oerrors;
                        iface.TxMulticast = raw->ifi_omcasts;
                        iface.Collisions = raw->ifi_collisions;
                        iface.NoProto = raw->ifi_noproto;
                    }

                    iface.Live = true;
                }

                for (var i = interfaces.Count - 1; i >= 0; i--)
                {
                    if (!interfaces[i].Live)
                    {
                        interfaces.RemoveAt(i);
                        changed = true;
                    }
                }

                if (added)
                {
                    interfaces.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
                    changed = true;
                }

                if (changed && !includeAll)
                {
                    filteredInterfaces.Clear();
                    foreach (var iface in interfaces)
                    {
                        if (iface.Target)
                        {
                            filteredInterfaces.Add(iface);
                        }
                    }
                }

                ApplyEnabledState();

                UpdateAt = DateTime.Now;

                return true;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private unsafe bool RefreshServices()
    {
        using var prefs = new CFRef(SCPreferencesCreate(IntPtr.Zero, PreferencesName, IntPtr.Zero));
        if (!prefs.IsValid)
        {
            return false;
        }

        using var services = new CFRef(SCNetworkServiceCopyAll(prefs));
        if (!services.IsValid)
        {
            return false;
        }

        var changed = false;
        var signature = SCPreferencesGetSignature(prefs);
        if (signature != IntPtr.Zero)
        {
            var signatureBytes = new ReadOnlySpan<byte>((void*)CFDataGetBytePtr(signature), (int)CFDataGetLength(signature));
            if (!signatureBytes.SequenceEqual(preferencesSignature))
            {
                preferencesSignature = signatureBytes.ToArray();
                networkServices.Clear();
                changed = true;
            }
        }

        foreach (var item in networkServices)
        {
            item.Live = false;
        }

        var idBuffer = stackalloc byte[ServiceIdBufferSize];

        var count = CFArrayGetCount(services);
        for (var i = 0L; i < count; i++)
        {
            var service = CFArrayGetValueAtIndex(services, i);
            if (service == IntPtr.Zero)
            {
                continue;
            }

            var serviceId = SCNetworkServiceGetServiceID(service);
            if ((serviceId == IntPtr.Zero) || !CFStringGetCString(serviceId, idBuffer, ServiceIdBufferSize, kCFStringEncodingUTF8))
            {
                continue;
            }

            var id = new ReadOnlySpan<byte>(idBuffer, ServiceIdBufferSize);
            var length = id.IndexOf((byte)0);
            if (length < 0)
            {
                continue;
            }

            id = id[..length];

            var cached = default(NetworkService);
            foreach (var item in networkServices)
            {
                if (id.SequenceEqual(item.ServiceId))
                {
                    cached = item;
                    break;
                }
            }

            if (cached is null)
            {
                cached = CreateService(prefs, service, id.ToArray());
                networkServices.Add(cached);
                changed = true;
            }

            cached.Live = true;
            cached.IsEnabled = (cached.BsdName is not null) && SCNetworkServiceGetEnabled(service);
        }

        for (var i = networkServices.Count - 1; i >= 0; i--)
        {
            if (!networkServices[i].Live)
            {
                networkServices.RemoveAt(i);
                changed = true;
            }
        }

        return changed;
    }

    private NetworkService? FindService(string bsdName)
    {
        foreach (var service in networkServices)
        {
            if (service.BsdName == bsdName)
            {
                return service;
            }
        }

        return null;
    }

    private void ApplyEnabledState()
    {
        foreach (var service in networkServices)
        {
            foreach (var iface in interfaces)
            {
                if (iface.IsRegistered && !iface.IsHidden && (iface.Name == service.BsdName))
                {
                    iface.IsEnabled = service.IsEnabled;
                    break;
                }
            }
        }
    }

    //--------------------------------------------------------------------------------
    // Helper
    //--------------------------------------------------------------------------------

    private static NetworkService CreateService(IntPtr prefs, IntPtr service, byte[] serviceId)
    {
        var iface = SCNetworkServiceGetInterface(service);
        if (iface == IntPtr.Zero)
        {
            return new NetworkService(serviceId, null, null, NetworkInterfaceType.Unknown, false);
        }

        return new NetworkService(
            serviceId,
            ToManagedString(SCNetworkInterfaceGetBSDName(iface)),
            ToManagedString(SCNetworkServiceGetName(service)),
            ParseInterfaceType(ToManagedString(SCNetworkInterfaceGetInterfaceType(iface))),
            IsHiddenConfiguration(prefs, service));
    }

    private static bool IsHiddenConfiguration(IntPtr prefs, IntPtr service)
    {
        var serviceId = ToManagedString(SCNetworkServiceGetServiceID(service));
        if (serviceId is null)
        {
            return false;
        }

        using var pathRef = CFRef.CreateString($"/NetworkServices/{serviceId}/Interface");
        var ifaceDict = SCPreferencesPathGetValue(prefs, pathRef);
        if (ifaceDict == IntPtr.Zero)
        {
            return false;
        }

        using var hiddenKeyRef = CFRef.CreateString("HiddenConfiguration");
        var hiddenRef = CFDictionaryGetValue(ifaceDict, hiddenKeyRef);
        return (hiddenRef != IntPtr.Zero) && CFBooleanGetValue(hiddenRef);
    }

    private static NetworkInterfaceType ParseInterfaceType(string? interfaceType) =>
        interfaceType switch
        {
            "Ethernet" => NetworkInterfaceType.Ethernet,
            "IEEE80211" => NetworkInterfaceType.WiFi,
            "Bridge" => NetworkInterfaceType.Bridge,
            "Bond" => NetworkInterfaceType.Bond,
            "VLAN" => NetworkInterfaceType.Vlan,
            "PPP" => NetworkInterfaceType.Ppp,
            "VPN" => NetworkInterfaceType.Vpn,
            _ => NetworkInterfaceType.Unknown
        };

#if NET11_0_OR_GREATER
    private static ReadOnlySpan<char> DecodeInterfaceName(byte* name, Span<char> buffer)
#else
    private static unsafe ReadOnlySpan<char> DecodeInterfaceName(byte* name, Span<char> buffer)
#endif
    {
        var bytes = new ReadOnlySpan<byte>(name, IFNAMSIZ);
        var length = bytes.IndexOf((byte)0);
        if (length >= 0)
        {
            bytes = bytes[..length];
        }

        return buffer[..Encoding.UTF8.GetChars(bytes, buffer)];
    }
}
