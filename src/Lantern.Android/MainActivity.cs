using L = Lantern.Core.UiText;
using Android.App;
using Android.OS;
using Android.Content;
using Android.Net.Wifi;
using Config = Android.Content.PM.ConfigChanges;
using Lantern.AppLogic;
using System.Text.Json;
namespace Lantern.AndroidApp;

[Activity(Name="com.lantern.transfer.MainActivity",Label="@string/app_name",MainLauncher=false,Exported=false,LaunchMode=Android.Content.PM.LaunchMode.SingleTask,
    ConfigurationChanges=Config.Orientation|Config.ScreenSize|Config.UiMode|Config.FontScale|Config.Density|
        Config.SmallestScreenSize|Config.ScreenLayout|Config.Keyboard|Config.KeyboardHidden)]
public sealed class MainActivity : Activity
{
    private NativeShell? screen;
    // A recreated activity must not bind the listener or write the profile while
    // the previous instance is still flushing history and releasing its socket.
    private static readonly SemaphoreSlim ServiceOwner=new(1,1);
    private bool ownsService;
    private Android.Widget.FrameLayout root = null!;
    private int safeLeft,safeTop,safeRight,safeBottom;
    private bool keyboardVisible;
    private bool? appliedDark;
    private AppController controller = null!;
    private AndroidHost host = null!;
    private readonly CancellationTokenSource stopped = new();
    private WifiManager.MulticastLock? multicast;
    private AndroidServiceDiscovery? localDiscovery;

    private bool ready;
    private volatile bool activityStarted;
    private BrandSplash? splash;
    private bool destroyed;
    private Task? polling;
    private Task? initialization;
    private TransferNotifications? transferNotifications;
    private bool showProgress;
    private BackCallback? backCallback;



    private const string SavedMenu="lantern.menu";
    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if(ready&&!destroyed&&screen!=null)outState.PutString(SavedMenu,screen.MenuRoute());
    }
    private string startupStage = L.T("创建页面");
    protected override async void OnCreate(Bundle? savedInstanceState)
    {
        SetStartupStage(L.T("进入 .NET MainActivity.OnCreate，准备调用系统生命周期"));
        base.OnCreate(savedInstanceState);
        if(FilesDir?.AbsolutePath is {} prefsPath)L.ReadPreference(prefsPath);
        try
        {
        string? previousMenu=savedInstanceState?.GetString(SavedMenu);
        bool initialDark=ReadStartupDark();
        var loading = new BrandSplash(this,initialDark);
        bool startupDark=initialDark;
        var startupBackground=startupDark?Android.Graphics.Color.Rgb(13,16,22):Android.Graphics.Color.Rgb(245,247,250);
        
        loading.SetBackgroundColor(startupBackground);
        SetContentView(loading);
        Window?.SetStatusBarColor(Android.Graphics.Color.Transparent);
        Window?.SetNavigationBarColor(Android.Graphics.Color.Transparent);
        // Transfers are foreground-only in this release; keep screen awake while app is open.
        Window?.AddFlags(Android.Views.WindowManagerFlags.KeepScreenOn);
        Window?.SetSoftInputMode(Android.Views.SoftInput.AdjustResize);
        SetStartupStage(L.T("初始化原生窗口"));
        if(OperatingSystem.IsAndroidVersionAtLeast(30))Window?.SetDecorFitsSystemWindows(false);
        else if(Window?.DecorView is {} decor)decor.SystemUiFlags|=Android.Views.SystemUiFlags.LayoutStable|Android.Views.SystemUiFlags.LayoutFullscreen|Android.Views.SystemUiFlags.LayoutHideNavigation;
        if(OperatingSystem.IsAndroidVersionAtLeast(28)&&Window?.Attributes is {} attributes)
        {attributes.LayoutInDisplayCutoutMode=Android.Views.LayoutInDisplayCutoutMode.ShortEdges;Window.Attributes=attributes;}
        root=new Android.Widget.FrameLayout(this);
        splash=new(this,startupDark);
        root.AddView(splash,new Android.Widget.FrameLayout.LayoutParams(-1,-1));
        SetContentView(root);
        root.SetOnApplyWindowInsetsListener(new InsetsListener(this));root.RequestApplyInsets();
        if(OperatingSystem.IsAndroidVersionAtLeast(33))
        {backCallback=new BackCallback(this);OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0,backCallback);}
        if(OperatingSystem.IsAndroidVersionAtLeast(29)&&Window is {} window){window.NavigationBarContrastEnforced=false;window.StatusBarContrastEnforced=false;}
        root.SetBackgroundColor(startupBackground);
        SetStartupStage(L.T("初始化安全密钥库"));
        await ServiceOwner.WaitAsync(stopped.Token);
        if(destroyed){ServiceOwner.Release();return;}
        ownsService=true;
        host=new AndroidHost(this); controller=new AppController(host);

        SetStartupStage(L.T("启动局域网服务"));
            try
            {
                var wifi=(WifiManager?)ApplicationContext?.GetSystemService(WifiService);
                multicast=wifi?.CreateMulticastLock("Lantern.Discovery"); multicast?.SetReferenceCounted(false); multicast?.Acquire();
            }
            catch(Exception ex) { System.Diagnostics.Debug.WriteLine("Multicast lock: "+ex.Message); }
            initialization=controller.InitializeAsync();
            await initialization;
            if(destroyed)return;
            ApplyTheme();
            showProgress=Intent?.Action=="com.lantern.transfer.SHOW_PROGRESS";
            transferNotifications=new(this);
            _=RefreshNotificationStatusAsync();
            SetStartupStage(L.T("加载应用界面"));
            screen=new NativeShell(this,controller,host,transferNotifications);
            root.AddView(screen.Root,0,new Android.Widget.FrameLayout.LayoutParams(-1,-1));
            PublishInsets();
            var initialState=JsonSerializer.SerializeToElement(await controller.GetStateAsync(false),AppController.Json);
            if(destroyed)return;
            screen.Update(initialState,showProgress);
            if(!showProgress)screen.RestoreMenu(previousMenu);
            ready=true;showProgress=false;
            root.PostOnAnimation(new Java.Lang.Runnable(()=>
            {
                if(destroyed||splash is null)return;
                root.RemoveView(splash);
                splash.Dispose();splash=null;
            }));
            polling=PollAsync(stopped.Token);
        }
        catch(System.OperationCanceledException) when(destroyed){}
        catch(Exception ex){ShowStartupFailure(ex);}
    }
    private void SetStartupStage(string stage)
    {
        startupStage=stage;
        try{if(FilesDir?.AbsolutePath is {} folder)File.WriteAllText(System.IO.Path.Combine(folder,"startup-stage.txt"),stage);}
        catch(Exception ex){Android.Util.Log.Warn("Lantern.Diagnostics",ex.Message);}
    }
    private void ShowStartupFailure(Exception ex)
    {
        Android.Util.Log.Error("Lantern.Startup", startupStage+": "+ex);
        if(destroyed||IsFinishing)return;
        string diagnostic=L.F($"Lantern 0.7.50\n阶段：{startupStage}\n设备：{Android.OS.Build.Manufacturer} {Android.OS.Build.Model}\nAndroid：{Android.OS.Build.VERSION.Release} / API {(int)Android.OS.Build.VERSION.SdkInt}\n错误：{ex}");
        var panel=new Android.Widget.LinearLayout(this){Orientation=Android.Widget.Orientation.Vertical};
        panel.SetPadding(32,64,32,32);
        var text=new Android.Widget.TextView(this){Text=L.T("启动未完成，请复制下面的诊断信息。\n\n")+diagnostic};
        panel.AddView(text);
        var copy=new Android.Widget.Button(this){Text=L.T("复制诊断信息")};
        copy.Click+=(_,_)=>((ClipboardManager)GetSystemService(ClipboardService)!).PrimaryClip=ClipData.NewPlainText(L.T("Lantern 启动诊断"),diagnostic);
        panel.AddView(copy);
        var close=new Android.Widget.Button(this){Text=L.T("关闭应用后重新打开")};close.Click+=(_,_)=>FinishAndRemoveTask();panel.AddView(close);
        var scroll=new Android.Widget.ScrollView(this);scroll.AddView(panel);SetContentView(scroll);
    }
    private async Task PollAsync(CancellationToken token)
    {
        while(!token.IsCancellationRequested)
        {
            try
            {
                if(transferNotifications is not null)
                {
                    transferNotifications.Update(controller.GetTransferNotificationSnapshot());
                    host.TransferNotificationStatus=transferNotifications.Status;
                }
                if(ready)(localDiscovery??=new AndroidServiceDiscovery(this,controller)).Refresh();
                if(ready&&activityStarted)
                {
                    await screen!.Refresh();
                }
                await Task.Delay(600,token);
            }
            catch(System.OperationCanceledException) when(token.IsCancellationRequested){break;}
            catch(Exception ex) when(ex is not OutOfMemoryException)
            {
                Android.Util.Log.Warn("Lantern.State",ex.GetType().Name);
                await Task.Delay(1000);
            }
        }
    }
    private bool ReadStartupDark()
    {
        bool system=(Resources?.Configuration?.UiMode & Android.Content.Res.UiMode.NightMask)==Android.Content.Res.UiMode.NightYes;
        try{var path=System.IO.Path.Combine(FilesDir!.AbsolutePath,"settings.json");if(new FileInfo(path).Length>32768)return system;using var settings=JsonDocument.Parse(File.ReadAllText(path));string? theme=settings.RootElement.GetProperty("theme").GetString();return theme=="dark"||(theme!="light"&&system);}catch{return system;}
    }
    internal void ApplyTheme()
    {
        bool dark=(controller.ThemePreference=="system"?host.SystemTheme:controller.ThemePreference)!="light";
        if(appliedDark==dark)return;appliedDark=dark;
        var background=dark?Android.Graphics.Color.Rgb(13,16,22):Android.Graphics.Color.Rgb(245,247,250);
        root.SetBackgroundColor(background);
        if(OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            const int lightBars=8|16;
            Window?.InsetsController?.SetSystemBarsAppearance(dark?0:lightBars,lightBars);
        }
        else if(Window?.DecorView is {} decor)
        {
            var flags=decor.SystemUiFlags;
            const Android.Views.SystemUiFlags lightBars=Android.Views.SystemUiFlags.LightStatusBar|Android.Views.SystemUiFlags.LightNavigationBar;
            decor.SystemUiFlags=dark?flags&~lightBars:flags|lightBars;
        }
    }
    protected override void OnStart()
    {
        base.OnStart();
        activityStarted=true;
    }
    protected override void OnStop()
    {
        activityStarted=false;
        base.OnStop();
    }
    protected override void OnResume()
    {
        base.OnResume();
        if(transferNotifications is not null)_=RefreshNotificationStatusAsync();
    }
    [Obsolete("Pre-Android 13 fallback; newer versions use OnBackInvokedDispatcher.")]
    public override void OnBackPressed()=>NavigateBack();
    private void NavigateBack()
    {
        if(!destroyed&&(!ready||screen?.Back()!=true))MoveTaskToBack(true);
    }
    public sealed class BackCallback(MainActivity activity):Java.Lang.Object,Android.Window.IOnBackInvokedCallback
    {public void OnBackInvoked()=>activity.NavigateBack();}

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if(intent?.Action!="com.lantern.transfer.SHOW_PROGRESS")return;
        showProgress=true;
        if(ready&&!destroyed){showProgress=false;screen?.ShowProgress();}
    }
    public override void OnRequestPermissionsResult(int requestCode,string[] permissions,[Android.Runtime.GeneratedEnum] Android.Content.PM.Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode,permissions,grantResults);
        if(requestCode==7331)_=RefreshNotificationStatusAsync();
    }
    private async Task RefreshNotificationStatusAsync()
    {
        try
        {
            if(transferNotifications is null)return;
            await transferNotifications.RefreshStatusAsync();
            if(!destroyed&&host is not null)host.TransferNotificationStatus=transferNotifications.Status;
        }
        catch(Exception ex){Android.Util.Log.Warn("Lantern.Island",ex.ToString());}
    }
    protected override void OnActivityResult(int requestCode,Result resultCode,Intent? data)
    { base.OnActivityResult(requestCode,resultCode,data); host?.CompletePick(requestCode,resultCode,data); }
    protected override void OnDestroy()
    {
        // Android requires the base lifecycle callback before this method returns.
        // Never await network or history cleanup inside an async-void OnDestroy.
        destroyed=true;
        try
        {
            localDiscovery?.Dispose();
            stopped.Cancel();host?.CancelPick();
            if(OperatingSystem.IsAndroidVersionAtLeast(33)&&backCallback is not null)
            {OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(backCallback);backCallback.Dispose();backCallback=null;}
            transferNotifications?.Close();
            screen?.Dispose();
            try { if(multicast?.IsHeld==true)multicast.Release(); } catch(Exception ex){Android.Util.Log.Warn("Lantern.Cleanup",ex.Message);}
        }
        finally { base.OnDestroy(); }
        _=CleanupAsync();
    }
    private async Task CleanupAsync()
    {
        try
        {
            if(polling is not null)await polling;
            if(initialization is not null)try{await initialization;}catch{}
            if(controller is not null)await controller.DisposeAsync();
        }
        catch(Exception ex){Android.Util.Log.Warn("Lantern.Cleanup",ex.ToString());}
        finally
        {
            if(ownsService){ownsService=false;ServiceOwner.Release();}
            multicast?.Dispose();stopped.Dispose();
        }
    }
    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        if(ready&&!destroyed){screen?.Resize();root.RequestApplyInsets();}
    }
    public sealed class InsetsListener(MainActivity activity) : Java.Lang.Object, Android.Views.View.IOnApplyWindowInsetsListener
    {
        public Android.Views.WindowInsets OnApplyWindowInsets(Android.Views.View view,Android.Views.WindowInsets insets)
        {
            if(OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                int types=Android.Views.WindowInsets.Type.SystemBars()|Android.Views.WindowInsets.Type.DisplayCutout();
                // Hidden navigation bars must not leave their stable height behind.
                var bars=insets.GetInsets(types);
                var gestures=insets.GetInsets(Android.Views.WindowInsets.Type.MandatorySystemGestures());
                var ime=insets.GetInsets(Android.Views.WindowInsets.Type.Ime());
                int safe=Math.Max(bars.Bottom,gestures.Bottom);
                activity.UpdateInsets(bars.Left,bars.Top,bars.Right,Math.Max(safe,ime.Bottom),ime.Bottom>safe);
                // Native surfaces extend to the screen edges, controls stay clear of system bars.
                view.SetPadding(0,0,0,0);
                return new Android.Views.WindowInsets.Builder(insets).SetInsets(types,Android.Graphics.Insets.None!).SetInsetsIgnoringVisibility(types,Android.Graphics.Insets.None!).Build();
            }
            int left=insets.SystemWindowInsetLeft,top=insets.SystemWindowInsetTop,right=insets.SystemWindowInsetRight,bottom=insets.SystemWindowInsetBottom;
            if(OperatingSystem.IsAndroidVersionAtLeast(28)&&insets.DisplayCutout is {} cutout)
            {left=Math.Max(left,cutout.SafeInsetLeft);top=Math.Max(top,cutout.SafeInsetTop);right=Math.Max(right,cutout.SafeInsetRight);bottom=Math.Max(bottom,cutout.SafeInsetBottom);}
            bool keyboard=bottom>insets.StableInsetBottom+100*(activity.Resources?.DisplayMetrics?.Density??1);
            if(OperatingSystem.IsAndroidVersionAtLeast(29))
                bottom=Math.Max(bottom,insets.MandatorySystemGestureInsets.Bottom);
            // Before API 30 AdjustResize already removes the keyboard from the window.
            activity.UpdateInsets(left,top,right,keyboard?0:bottom,keyboard);view.SetPadding(0,0,0,0);
            return insets.ReplaceSystemWindowInsets(0,0,0,0);
        }
    }
    private void UpdateInsets(int left,int top,int right,int bottom,bool keyboard=false)
    {
        if(safeLeft==left&&safeTop==top&&safeRight==right&&safeBottom==bottom&&keyboardVisible==keyboard)return;
        safeLeft=left;safeTop=top;safeRight=right;safeBottom=bottom;keyboardVisible=keyboard;PublishInsets();
    }
    private void PublishInsets()=>screen?.Insets(safeLeft,safeTop,safeRight,safeBottom,keyboardVisible);
}
