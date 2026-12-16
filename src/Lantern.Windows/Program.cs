global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.IO;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Text.Json;
global using Lantern.AppLogic;

using System.Runtime.InteropServices;
using System.Windows;

namespace Lantern.Windows;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        using var instance = new Mutex(true,SingleInstance.Name,out bool first);
        if(!first){SingleInstance.ActivateExisting();return;}
        try{new Application().Run(new MainWindow());}
        finally{instance.ReleaseMutex();}
    }
}
internal static class SingleInstance
{
    private static readonly string profile = Path.GetFullPath(Environment.GetEnvironmentVariable("LANTERN_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lantern")).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
    public static readonly string Name = "Local\\Lantern-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(profile)));
    public static readonly uint Message = RegisterWindowMessage(Name + "-Activate");
    public static void ActivateExisting()
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            PostMessage(new IntPtr(0xffff), Message, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(100);
        }
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
