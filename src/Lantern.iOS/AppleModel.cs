using System.Runtime.InteropServices;
using System.Text;
using UIKit;

namespace Lantern.iOS;

internal static class AppleModel
{
    [DllImport(ObjCRuntime.Constants.libSystemLibrary)]
    private static extern int sysctlbyname(string name, [Out] byte[] output, ref nuint length, IntPtr input, nuint inputLength);

    public static string Read()
    {
        string? model = Environment.GetEnvironmentVariable("SIMULATOR_MODEL_IDENTIFIER");
        if (string.IsNullOrEmpty(model))
        {
            byte[] bytes = new byte[64];
            nuint length = (nuint)bytes.Length;
            if (sysctlbyname("hw.machine", bytes, ref length, IntPtr.Zero, 0) == 0 && length is > 1 and <= 64)
                model = Encoding.ASCII.GetString(bytes, 0, (int)length - 1);
        }
        return model switch
        {
            "iPhone12,1" => "iPhone 11", "iPhone12,3" => "iPhone 11 Pro", "iPhone12,5" => "iPhone 11 Pro Max",
            "iPhone12,8" => "iPhone SE 2", "iPhone14,6" => "iPhone SE 3",
            "iPhone13,1" => "iPhone 12 mini", "iPhone13,2" => "iPhone 12",
            "iPhone13,3" => "iPhone 12 Pro", "iPhone13,4" => "iPhone 12 Pro Max",
            "iPhone14,2" => "iPhone 13 Pro", "iPhone14,3" => "iPhone 13 Pro Max",
            "iPhone14,4" => "iPhone 13 mini", "iPhone14,5" => "iPhone 13",
            "iPhone14,7" => "iPhone 14", "iPhone14,8" => "iPhone 14 Plus",
            "iPhone15,2" => "iPhone 14 Pro", "iPhone15,3" => "iPhone 14 Pro Max",
            "iPhone15,4" => "iPhone 15", "iPhone15,5" => "iPhone 15 Plus",
            "iPhone16,1" => "iPhone 15 Pro", "iPhone16,2" => "iPhone 15 Pro Max",
            "iPhone17,1" => "iPhone 16 Pro", "iPhone17,2" => "iPhone 16 Pro Max",
            "iPhone17,3" => "iPhone 16", "iPhone17,4" => "iPhone 16 Plus", "iPhone17,5" => "iPhone 16e",
            "iPhone18,1" => "iPhone 17 Pro", "iPhone18,2" => "iPhone 17 Pro Max",
            "iPhone18,3" => "iPhone 17", "iPhone18,4" => "iPhone Air", "iPhone18,5" => "iPhone 17e",
            "iPhone19,2" => "iPhone 18 Pro", "iPhone19,3" or "iPhone19,7" => "iPhone 18 Pro Max",
            "iPad13,1" or "iPad13,2" => "iPad Air 4",
            "iPad13,4" or "iPad13,5" or "iPad13,6" or "iPad13,7" => "iPad Pro 11 (M1)",
            "iPad13,8" or "iPad13,9" or "iPad13,10" or "iPad13,11" => "iPad Pro 12.9 (M1)",
            "iPad13,16" or "iPad13,17" => "iPad Air 5",
            "iPad13,18" or "iPad13,19" => "iPad 10",
            "iPad14,1" or "iPad14,2" => "iPad mini 6",
            "iPad14,3" or "iPad14,4" => "iPad Pro 11 (M2)",
            "iPad14,5" or "iPad14,6" => "iPad Pro 12.9 (M2)",
            "iPad14,8" or "iPad14,9" => "iPad Air 11 (M2)",
            "iPad14,10" or "iPad14,11" => "iPad Air 13 (M2)",
            "iPad15,3" or "iPad15,4" => "iPad Air 11 (M3)",
            "iPad15,5" or "iPad15,6" => "iPad Air 13 (M3)",
            "iPad15,7" or "iPad15,8" => "iPad (A16)",
            "iPad16,1" or "iPad16,2" => "iPad mini (A17 Pro)",
            "iPad16,3" or "iPad16,4" => "iPad Pro 11 (M4)",
            "iPad16,5" or "iPad16,6" => "iPad Pro 13 (M4)",
            "iPad16,8" or "iPad16,9" => "iPad Air 11 (M4)",
            "iPad16,10" or "iPad16,11" => "iPad Air 13 (M4)",
            "iPad17,1" or "iPad17,2" => "iPad Pro 11 (M5)",
            "iPad17,3" or "iPad17,4" => "iPad Pro 13 (M5)",
            { } id when id.StartsWith("iPhone", StringComparison.Ordinal) || id.StartsWith("iPad", StringComparison.Ordinal) => id,
            _ => UIDevice.CurrentDevice.Model
        };
    }
}
