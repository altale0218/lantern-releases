using L = Lantern.Core.UiText;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lantern.Windows;

public sealed class MainWindow : Window, System.Windows.Forms.IWin32Window
{
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(450)};
    readonly WindowsHost host;
    readonly AppController controller;
    readonly WindowsServiceDiscovery discovery;
    readonly TaskbarProgress taskbar=new();
    readonly DesktopView desktop;
    readonly WindowsTransferNotifications notifications;
    readonly System.Drawing.Icon appIcon;
    readonly uint created=RegisterWindowMessage("TaskbarButtonCreated");
    Task? initialization;
    bool polling,again,closing,finished,ready;
    string? previous;
    public IntPtr Handle=>new WindowInteropHelper(this).Handle;

    public MainWindow()
    {
        host=new WindowsHost(this);
        L.ReadPreference(host.DataDirectory);
        controller=new AppController(host);
        discovery=new(controller);
        Title=L.T("闪传 Lantern");
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        MinWidth=660;MinHeight=480;Width=Math.Min(SystemParameters.WorkArea.Width,1180);
        Height=Math.Min(SystemParameters.WorkArea.Height,830);
        Background=WindowsHost.CurrentSystemTheme()=="dark"?Brushes.Black:Brushes.White;
        appIcon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Application;
        Icon=Imaging.CreateBitmapSourceFromHIcon(appIcon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
        desktop=new(Dispatch,Files,Caption);
        notifications=new(appIcon,()=>Dispatcher.InvokeAsync(()=>{Front();desktop.OpenProgress();}));
        Content=desktop;
        SourceInitialized+=(_,_)=>HwndSource.FromHwnd(Handle)?.AddHook(Messages);
        StateChanged+=(_,_)=>{if(WindowState!=WindowState.Minimized)_=Refresh();};
        timer.Tick+=async (_,_)=>await Refresh();
        Loaded+=async (_,_)=>{
            if(initialization!=null)return;
            try
            {
                initialization=Task.Run(()=>controller.InitializeAsync());
                await initialization;
                if(closing)return;
                ready=true;await Refresh();timer.Start();
            }
            catch(Exception e)
            {
                if(closing)return;
                MessageBox.Show(this,L.Error(e.Message),Title,MessageBoxButton.OK,MessageBoxImage.Error);
                Close();
            }
        };
        Closing+=async (_,args)=>{
            if(finished)return;
            args.Cancel=true;if(closing)return;
            closing=true;timer.Stop();desktop.IsEnabled=false;
            discovery.Dispose();notifications.Dispose();taskbar.Dispose();
            try
            {
                if(initialization!=null)try{await initialization;}catch{}
                await controller.DisposeAsync();
            }
            finally{appIcon.Dispose();finished=true;_ = Dispatcher.InvokeAsync(Close);}
        };
    }
    void Caption(bool dark,Color surface)
    {
        Title=L.T("闪传 Lantern");
        Background=new SolidColorBrush(surface);
        int immersive=dark?1:0,caption=surface.R|(surface.G<<8)|(surface.B<<16),text=dark?0xf7f1ed:0x362920;
        DwmSetWindowAttribute(Handle,20,ref immersive,4);
        DwmSetWindowAttribute(Handle,35,ref caption,4);
        DwmSetWindowAttribute(Handle,36,ref text,4);
        DwmSetWindowAttribute(Handle,34,ref caption,4);
    }
    static JsonElement Element(object result)=>JsonSerializer.SerializeToElement(result,AppController.Json);
    async Task<JsonElement> Files(string[]? paths,bool append)
    {
        if(!ready||closing)return default;
        if(paths!=null&&!controller.AllowFileDrop)throw new IOException(L.T("拖拽发送已关闭，可在设置中开启"));
        var files=paths==null?await host.PickAsync():await host.PrepareFilesAsync(paths);
        if(files.Count==0||closing)return default;
        return Element(controller.SelectNativeFiles(files,append));
    }
    async Task<JsonElement> Dispatch(object action)
    {
        if(!ready||closing)return default;
        var command=Element(action);
        if(command.S("type")=="test-windows-notification")
        {
            notifications.Test();
            return Element(new{ok=true,message=L.T("已请求 Windows 显示测试通知；请检查系统通知与勿扰设置。")});
        }
        var result=Element(await controller.DispatchAsync(command));
        if(command.S("type") is not ("preview-thumbnails" or "preview-document" or "preview-selection"))await Refresh();
        return result;
    }
    async Task Refresh()
    {
        if(!ready||closing)return;
        if(polling){again=true;return;}
        polling=true;
        try
        {
            discovery.Refresh();
            var snapshot=controller.GetTransferNotificationSnapshot();
            notifications.Update(snapshot,controller.WindowsNotifications);
            taskbar.Update(Handle,snapshot,controller.WindowsTaskbarProgress);
            if(WindowState==WindowState.Minimized)return;
            var model=await controller.GetStateAsync(false);
            var snapshotJson=await Task.Run(()=>{
                var json=JsonSerializer.Serialize(model,AppController.Json);
                return (json,view:json==previous?default:JsonSerializer.Deserialize<JsonElement>(json));
            });
            if(snapshotJson.view.ValueKind==JsonValueKind.Undefined||closing)return;
            desktop.Update(snapshotJson.view);
            previous=snapshotJson.json;
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            System.Diagnostics.Trace.TraceError(e.GetType().Name);
            if(!closing)desktop.Toast(L.Error(e.Message));
        }
        finally
        {
            polling=false;
            if(again){again=false;_ = Dispatcher.InvokeAsync(()=>_=Refresh(),DispatcherPriority.Background);}
        }
    }
    void Front(){if(closing)return;if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();}
    IntPtr Messages(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if((uint)msg==SingleInstance.Message)Front();
        if((uint)msg==created&&!closing)taskbar.ButtonCreated();
        return IntPtr.Zero;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern uint RegisterWindowMessage(string name);
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
}

internal static class DesktopData
{
    internal static JsonElement At(this JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(key,out var value)?value:default;
    internal static string S(this JsonElement e,string key)=>e.At(key).ToString();
    internal static bool B(this JsonElement e,string key)=>e.At(key).ValueKind==JsonValueKind.True;
    internal static double N(this JsonElement e,string key)=>e.At(key) is {ValueKind:JsonValueKind.Number} v&&v.TryGetDouble(out var n)?n:0;
    internal static JsonElement[] Items(this JsonElement e,string key)=>e.At(key) is {ValueKind:JsonValueKind.Array} v?v.EnumerateArray().ToArray():[];
    internal static bool Done(this JsonElement e)=>e.S("state") is "completed" or "failed" or "cancelled" or "rejected";
}
