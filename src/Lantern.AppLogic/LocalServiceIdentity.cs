using L = Lantern.Core.UiText;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Lantern.Core;

namespace Lantern.AppLogic;

// Bonjour instance names advertise an anonymous candidate, never a trusted identity.
public static class LocalServiceIdentity
{
    public const string Type = "_lantern._tcp";
    public const string Domain = "local.";
    public const string QualifiedType = Type + ".local";
    public const string ModelKey = "model";

    public static string? CleanModel(string? value)
    {
        value = value?.Trim();
        if (value is not { Length: > 0 and <= 60 } || Encoding.UTF8.GetByteCount(value) > 160) return null;
        return value.All(c => char.IsLetterOrDigit(c) || " .,+-()/_".Contains(c)) ? value : null;
    }

    public static DeviceIdentity WithModel(DeviceIdentity candidate, string? model)
    {
        if(candidate.Platform=="Android" && CleanModel(model) is "2509FPN0BC" or "Xiaomi 2509FPN0BC")
            model="Xiaomi 17 Pro Max";
        string label = CleanModel(model) ?? candidate.Platform switch
        {
            "iOS" => "iPhone", "iPadOS" => "iPad", "Android" => "Android", "Windows" => "Windows", _ => L.T("设备")
        };
        return candidate with { Name = label + " · " + candidate.Id[^4..].ToUpperInvariant() };
    }

    public static (string Title,string Detail) NearbyLabel(string name,string platform,string id)
    {
        if (!Guid.TryParseExact(id,"N",out _)) return (name,platform);
        string number=id[^4..].ToUpperInvariant();
        string suffix=" · "+number;
        string model=name.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)?name[..^suffix.Length]:name;
        if (platform=="Android" && (model==""||model.Equals("Android",StringComparison.OrdinalIgnoreCase)))
            return (L.T("Android 设备"),L.T("未收到型号  ·  编号 ")+number);
        return (model,platform+L.T("  ·  编号 ")+number);
    }

    public static byte[] ModelRecord(string? model)
    {
        if (CleanModel(model) is not { } label) return [0];
        byte[] item = Encoding.UTF8.GetBytes(ModelKey + "=" + label);
        return [(byte)item.Length, ..item];
    }

    public static string? ReadModel(ReadOnlySpan<byte> record)
    {
        while (!record.IsEmpty)
        {
            int length = record[0];
            if (length >= record.Length) return null;
            var item = record.Slice(1, length);
            if (item.Length>=6 && Encoding.ASCII.GetString(item[..6]).Equals("model=",StringComparison.OrdinalIgnoreCase))
                return CleanModel(Encoding.UTF8.GetString(item[6..]));
            record = record[(length + 1)..];
        }
        return null;
    }

    public static string InstanceName(DeviceIdentity identity) => identity.Platform switch
    {
        "iOS" => "iphone-" + identity.Id,
        "iPadOS" => "ipad-" + identity.Id,
        "Android" => "android-" + identity.Id,
        "Windows" => "windows-" + identity.Id,
        _ => throw new ArgumentException("Unsupported discovery platform", nameof(identity))
    };

    public static DeviceIdentity? Parse(string name)
    {
        int separator = name.IndexOf('-');
        if (separator is < 0 or > 7 || name.Length - separator != 33 ||
            !Guid.TryParseExact(name.AsSpan(separator + 1), "N", out var id) || id == Guid.Empty) return null;
        string normalized = id.ToString("N");
        string? platform = name[..separator].ToLowerInvariant() switch
        {
            "iphone" => "iOS",
            "ipad" => "iPadOS",
            "android" => "Android",
            "windows" => "Windows",
            _ => null
        };
        return platform is null ? null : WithModel(new(normalized, "", platform), null);
    }

    public static bool IsEndpoint(IPAddress address, int port) => port is >= 1024 and <= 65535 &&
        address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address) && LocalNetwork.IsPrivate(address);
}
