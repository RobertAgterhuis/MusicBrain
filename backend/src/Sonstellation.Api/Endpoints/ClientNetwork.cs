namespace Sonstellation.Api.Endpoints;

/// <summary>
/// The network a rate-limit window is counted for. One IPv6 subscriber gets a whole /64, so the window is the /64 (security review M1 of
/// slice 2.3a); IPv4 and IPv4-mapped addresses stay per address. D-57: this is all that is left of the anonymous AI bucket — no model is
/// called for an anonymous caller, so nothing about a client address reaches the AI usage ledger any more.
/// </summary>
internal static class ClientNetwork
{
    public static string Of(System.Net.IPAddress? ip)
    {
        if (ip is null) return "unknown";
        if (ip.IsIPv4MappedToIPv6) return ip.MapToIPv4().ToString();
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) return ip.ToString();
        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new System.Net.IPAddress(bytes) + "/64";
    }
}
