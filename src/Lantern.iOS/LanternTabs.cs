using L = Lantern.Core.UiText;
using CoreGraphics;
using Foundation;
using Lantern.AppLogic;
using System.Text.Json;
using UIKit;
using NFloat = System.Runtime.InteropServices.NFloat;

namespace Lantern.iOS;

internal static class Values
{
    public static JsonElement At(this JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) ? v : default;
    public static string S(this JsonElement o, string name) => o.At(name).ToString();
    public static bool B(this JsonElement o, string name) => o.At(name).ValueKind == JsonValueKind.True;
    public static double N(this JsonElement o, string name) => o.At(name) is { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : 0;
    public static JsonElement[] Items(this JsonElement o, string name) =>
        o.At(name) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().ToArray() : [];
    public static bool Done(this JsonElement t) => t.S("state") is "completed" or "failed" or "rejected" or "cancelled";
    public static string Bytes(double n) => n switch
    {
        >= 1073741824 => $"{n/1073741824:0.##} GB", >= 1048576 => $"{n/1048576:0.##} MB",
        >= 1024 => $"{n/1024:0.#} KB", _ => $"{n:0} B"
    };
    public static string Device(this JsonElement d) => d.S("platform") switch
    {
        "iPadOS" => "ipad", "iOS" => "iphone", "Android" => "smartphone", "Windows" => "desktopcomputer", _ => "laptopcomputer"
    };
    public static string When(this JsonElement t) => DateTime.TryParse(t.S("created"),out var date)
        ? date.ToString(date.Date == DateTime.Today ? "HH:mm" : "MM/dd HH:mm") : "";
    public static string Status(this JsonElement t) => t.S("state") switch
    {
        "completed" => L.T("已完成"), "failed" => L.T("失败"), "paused" => L.T("已暂停"), "saving" => L.T("正在保存"),
        "cancelled" => L.T("已取消"), "rejected" => L.T("已拒绝"), "transferring" => L.T("传输中"),
        "queued" => L.T("排队中"), "waiting" => L.T("等待确认"), _ => L.T("正在连接")
    };
}

internal sealed partial class LanternTabs : UITabBarController
{
    internal readonly AppleHost Host;
    private readonly AppController controller;
    private readonly BonjourDiscovery discovery;
    internal JsonElement State { get; private set; }
    internal JsonElement Settings => State.At("settings");
    internal JsonElement[] Peers => State.Items("devices");
    internal JsonElement[] Tasks => State.Items("tasks");
    internal readonly Dictionary<string,string> Drafts = new();
    private readonly UINavigationController[] stacks;
    private readonly List<WeakReference<NativeList>> pages = [];
    private Task? initializing;
    private NSTimer? timer;
    private string? signature, alertId, lastNotice;
    private bool ready, suspended, closing, polling, pendingRefresh;
    private UIAlertController? challenge;
    internal UIColor Accent { get; private set; } = UIColor.SystemTeal;
    private string? accentKey;
    private bool? lastDark;
    internal int ThemeTransitions {get;private set;}
    internal NFloat FontScale => Settings.N("fontScale") is >=90 and <=150 ? (NFloat)(Settings.N("fontScale")/100) : 1;
    internal NFloat Scale => Settings.N("uiScale") is >=90 and <=150 ? (NFloat)(Settings.N("uiScale")/100) : 1;
    internal static UIColor Color(string name, bool dark)
    {
        int value = name switch
        {
            "ocean" => dark ? 0x80caff : 0x1266b8, "iris" => dark ? 0xc3a5ff : 0x7043b7,
            "berry" => dark ? 0xff9cc9 : 0xb02d71, "amber" => dark ? 0xffc16b : 0x985100,
            "lime" => dark ? 0xd3fb83 : 0x526d18, _ => dark ? 0x78ebc9 : 0x00765c
        };
        return UIColor.FromRGB((byte)(value>>16),(byte)(value>>8),(byte)value);
    }

    public LanternTabs()
    {
        Host = new AppleHost(Presenter);
        L.ReadPreference(Host.DataDirectory);
        displayedLanguage=L.Code;
        controller = new AppController(Host);
        discovery = new BonjourDiscovery(controller);
        UIViewController chat=Host.Platform=="iPadOS"?new ChatView(this,""):new Conversations(this);
        var roots = new UIViewController[] { new HomePage(this),new ProgressPage(this),chat,new SettingsPage(this) };
        string[] labels = [L.T("传输"),L.T("进度"),L.T("聊天"),L.T("设置")];
        string[] symbols = ["arrow.left.arrow.right","chart.bar","bubble.left.and.bubble.right","gearshape"];
        using var config = UIImageSymbolConfiguration.Create(19, UIImageSymbolWeight.Medium, UIImageSymbolScale.Small);
        stacks = roots.Select((root,i) => new UINavigationController(root)
        {
            TabBarItem = new UITabBarItem(labels[i],UIImage.GetSystemImage(symbols[i],config),i)
        }).ToArray();
        if (OperatingSystem.IsIOSVersionAtLeast(18) && Host.Platform=="iPadOS")
        {
            Mode=UITabBarControllerMode.TabBar;
            SetTabs(stacks.Select((nav,i)=>new UITab(labels[i],nav.TabBarItem.Image!,"tab"+i,_=>nav)).ToArray(),false);
        }
        else SetViewControllers(stacks,false);
    }

    internal void Track(NativeList list) => pages.Add(new(list));
    internal JsonElement SelectedFiles(IReadOnlyList<PickedFile> files) =>
        JsonSerializer.SerializeToElement(controller.SelectNativeFiles(files),AppController.Json);
    internal async Task CallPreview(string path)
    {
        try { await Host.OpenLocalFileAsync(path,false,false); }
        catch (IOException) { Message(L.T("无法预览"),L.T("文件已移动或删除。")); }
    }
    internal void Select(int index)
    {
        if(OperatingSystem.IsIOSVersionAtLeast(18) && Host.Platform=="iPadOS") SelectedTab=GetTab("tab"+index);
        else SelectedIndex=index;
        stacks[index].PopToRootViewController(false);
    }
    internal void Conversation(string key)
    {
        Select(2);
        var root=stacks[2].ViewControllers![0];
        if(root is ChatView workspace){workspace.LoadViewIfNeeded();workspace.Open(key);}
        else ((Conversations)root).Open(key);
    }
    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if(initializing!=null)return;
        View!.BackgroundColor=UIColor.SystemGroupedBackground;
        initializing=StartAsync();
    }
    private async Task StartAsync()
    {
        try
        {
            await Task.Run(async ()=>{ Host.PrepareDataDirectory(); await controller.InitializeAsync(); });
            if(closing)return;
            ready=true;
            if(!suspended)Resume();
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            if(!closing) Message(L.T("闪传启动失败"),L.T("请检查设备存储和局域网连接后重新打开。"));
        }
    }
    public void Resume()
    {
        OnResume();
        bool returning=suspended;
        suspended=false;
        if(!ready||closing)return;
        if(returning)controller.ResumeListening();
        discovery.Refresh(restart:true);
        timer??=NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromMilliseconds(600),timer=>{ _ = RefreshAsync(); });
        _ = RefreshAsync(true);
    }
    public void Suspend()
    {
        OnSuspend();
        suspended=true;
        timer?.Invalidate();timer?.Dispose();timer=null;
        discovery.Stop();
    }
    public async Task CloseAsync()
    {
        if(closing)return;
        closing=true;
        Suspend();
        if(initializing!=null)await initializing;
        await controller.DisposeAsync();
    }

    private async Task RefreshAsync(bool force=false)
    {
        if(!ready||suspended||closing)return;
        if(polling){pendingRefresh|=force;return;}
        polling=true;
        try
        {
            discovery.Refresh();
            Host.SystemTheme = View?.Window?.WindowScene?.TraitCollection.UserInterfaceStyle == UIUserInterfaceStyle.Dark ? "dark":"light";
            string json=JsonSerializer.Serialize(await controller.GetStateAsync(false),AppController.Json);
            if(suspended||closing)return;
            if(force||json!=signature)
            {
                State=JsonSerializer.Deserialize<JsonElement>(json);
                signature=json;
                ApplyAppearance();
            }
            Prompts();
            ObserveNativePages();
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){System.Diagnostics.Trace.TraceWarning(ex.GetType().Name);}
        finally
        {
            polling=false;
            if(pendingRefresh){pendingRefresh=false;_ = RefreshAsync(true);}
        }
    }
    private string displayedLanguage;
    private void ApplyAppearance()
    {
        if(displayedLanguage!=L.Code)
        {
            displayedLanguage=L.Code;
            string[] labels=[L.T("传输"),L.T("进度"),L.T("聊天"),L.T("设置")];
            UIViewController chat=Host.Platform=="iPadOS"?new ChatView(this,""):new Conversations(this);
            UIViewController[] roots=[new HomePage(this),new ProgressPage(this),chat,new SettingsPage(this)];
            for(int i=0;i<stacks.Length;i++)
            {
                stacks[i].SetViewControllers([roots[i]],false);
                stacks[i].TabBarItem.Title=labels[i];
                // The floating iPad tab bar owns UITab objects independently of the navigation items.
                if(OperatingSystem.IsIOSVersionAtLeast(18)&&Host.Platform=="iPadOS"&&GetTab("tab"+i) is {} tab)
                    tab.Title=labels[i];
            }
            Select(3);
        }
        var mode=Settings.S("theme") switch
        {
            "dark"=>UIUserInterfaceStyle.Dark,"light"=>UIUserInterfaceStyle.Light,_=>UIUserInterfaceStyle.Unspecified
        };
        bool nextDark=mode==UIUserInterfaceStyle.Dark||mode==UIUserInterfaceStyle.Unspecified&&Host.SystemTheme=="dark";
        bool animate=lastDark.HasValue&&lastDark!=nextDark&&View!.Window!=null&&
            !UIAccessibility.IsReduceMotionEnabled&&!UIAccessibility.IsReduceTransparencyEnabled&&UIView.AnimationsEnabled;
        lastDark=nextDark;
        var key=Settings.S("accent");
        if(accentKey!=key)
        {
            accentKey=key;
            Accent=UIColor.FromDynamicProvider(traits=>Color(key,traits.UserInterfaceStyle==UIUserInterfaceStyle.Dark));
        }
        void Apply()
        {
            if(OverrideUserInterfaceStyle!=mode)
            {
                OverrideUserInterfaceStyle=mode;
                SetNeedsStatusBarAppearanceUpdate();
            }
            View!.TintColor=TabBar.TintColor=Accent;
            for(var modal=PresentedViewController;modal is UINavigationController nav&&nav.TopViewController is NativeList or SendConfirmation or WelcomePage or PairSuccessPage or DeviceInfoController;modal=nav.PresentedViewController)
            {
                nav.OverrideUserInterfaceStyle=mode;
                nav.View!.TintColor=Accent;
            }
            int active=Tasks.Count(t=>t.S("kind")!="text"&&!t.Done());
            stacks[1].TabBarItem.BadgeValue=active>0?active.ToString():null;
            pages.RemoveAll(p=>!p.TryGetTarget(out _));
            foreach(var weak in pages.ToArray())
                if(weak.TryGetTarget(out var p)&&p.IsViewLoaded&&p.View?.Window!=null)p.Render();
            if(animate)View.LayoutIfNeeded();
        }
        if(animate)
        {
            ThemeTransitions++;
            UIView.Transition(View!,0.18,UIViewAnimationOptions.TransitionCrossDissolve|
                UIViewAnimationOptions.BeginFromCurrentState|UIViewAnimationOptions.AllowUserInteraction,Apply,()=>{});
        }
        else Apply();
    }
    internal async Task<JsonElement> Call(object command, bool refresh=true)
    {
        if(!ready||closing)return default;
        try
        {
            var input=JsonSerializer.SerializeToElement(command,AppController.Json);
            var result=JsonSerializer.SerializeToElement(await controller.DispatchAsync(input),AppController.Json);
            if(!result.B("ok")&&result.S("message").Length>0) Message(L.T("操作未完成"),result.S("message"));
            if(refresh)await RefreshAsync(true);
            return result;
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if(!closing) Message(L.T("操作未完成"),L.T("请稍后再试。"));
            return default;
        }
    }
    internal UIViewController Presenter()
    {
        UIViewController current=this;
        while(current.PresentedViewController is {} next)current=next;
        return current;
    }
    internal void Sheet(UIViewController page)
    {
        var owner=Presenter();
        if(owner is UIAlertController||owner.IsBeingDismissed||owner.View?.Window==null)return;
        var nav=new UINavigationController(page)
        {
            ModalPresentationStyle=UIModalPresentationStyle.FormSheet,
            PreferredContentSize=new CGSize(520,620),OverrideUserInterfaceStyle=OverrideUserInterfaceStyle
        };
        nav.View!.TintColor=Accent;
        if(nav.SheetPresentationController is {} sheet)
        {
            sheet.PrefersGrabberVisible=true;
            if(page is PairPage {Known:true})
            {
                nav.PreferredContentSize=new CGSize(470,365);
                if(TraitCollection.HorizontalSizeClass==UIUserInterfaceSizeClass.Compact)
                    sheet.Detents=[UISheetPresentationControllerDetent.CreateMediumDetent(),UISheetPresentationControllerDetent.CreateLargeDetent()];
            }
        }
        owner.PresentViewController(nav,true,null);
    }
    internal void PresentDeviceInfo()
    {
        if(!ready||PresentedViewController!=null)return;
        var info=new DeviceInfoController(Host,controller.LocalAddress,controller.ListeningPort);
        var panel=new UINavigationController(info)
        {
            ModalPresentationStyle=UIModalPresentationStyle.FormSheet,
            PreferredContentSize=new CGSize(480,460),OverrideUserInterfaceStyle=OverrideUserInterfaceStyle
        };
        panel.View!.TintColor=Accent;
        if(TraitCollection.HorizontalSizeClass==UIUserInterfaceSizeClass.Compact && panel.SheetPresentationController is {} sheet)
        {
            sheet.Detents=[UISheetPresentationControllerDetent.CreateMediumDetent(),UISheetPresentationControllerDetent.CreateLargeDetent()];
            sheet.PrefersGrabberVisible=true;
        }
        PresentViewController(panel,true,null);
    }
    internal void Message(string title,string body,Action? ok=null,string action="确定",bool destructive=false)
    {
        var owner=Presenter();
        if(owner is UIAlertController||owner.IsBeingDismissed||owner.View?.Window==null)return;
        var alert=UIAlertController.Create(title,body,UIAlertControllerStyle.Alert);
        if(ok!=null)alert.AddAction(UIAlertAction.Create(L.T("取消"),UIAlertActionStyle.Cancel,null));
        alert.AddAction(UIAlertAction.Create(L.T(action),destructive?UIAlertActionStyle.Destructive:UIAlertActionStyle.Default,_=>ok?.Invoke()));
        owner.PresentViewController(alert,true,null);
    }

    private string completedPair="",shownInvite="";
    private void Prompts()
    {
        var pair=State.Items("pairingRequests").FirstOrDefault(x=>!x.B("answered"));
        var offer=State.Items("pending").FirstOrDefault();
        bool pairing=pair.S("id")!="";
        var item=pairing?pair:offer;
        string id=item.S("id");
        if(challenge!=null)
        {
            if(id!=alertId&&challenge.PresentingViewController!=null)challenge.DismissViewController(true,null);
            if(challenge.PresentingViewController==null){challenge=null;alertId=null;}
            return;
        }
        var owner=Presenter();
        if(owner.IsBeingDismissed||owner.IsBeingPresented||owner.View?.Window==null||owner is UIAlertController or UIDocumentPickerViewController)return;
        if(id!="")
        {
            string body=pairing ? L.F($"{pair.At("peer").S("name")} · {pair.At("peer").S("platform")}\n\n{pair.S("verificationCode")}\n\n请核对两台设备上的验证码，确认一致后再配对。")
                : L.F($"{offer.S("peer")} · {offer.N("count")} 个文件\n{Values.Bytes(offer.N("total"))}");
            var alert=UIAlertController.Create(pairing?L.T("确认配对"):L.T("接收文件？"),body,UIAlertControllerStyle.Alert);
            void Answer(bool accept) => _=Call(new {type=pairing?"pair-decision":"decision",id,accept});
            alert.AddAction(UIAlertAction.Create(L.T("拒绝"),UIAlertActionStyle.Cancel,_=>Answer(false)));
            alert.AddAction(UIAlertAction.Create(pairing?L.T("确认配对"):L.T("接收"),UIAlertActionStyle.Default,_=>Answer(true)));
            challenge=alert;alertId=id;
            owner.PresentViewController(alert,true,null);
            return;
        }
        var result=State.At("pairSuccess");
        if(result.S("id") is {Length:>0} eventId&&eventId!=completedPair)
        {
            if(owner!=this&&owner is not UINavigationController {TopViewController:PairPage})return;
            var success=new PairSuccessPage(result.S("name"),Accent);
            if(owner is UINavigationController {TopViewController:PairPage form} nav)
            {
                form.Finish();
                nav.SetViewControllers([success],true);
                nav.PreferredContentSize=new CGSize(420,330);
            }
            else Sheet(success);
            completedPair=eventId;
            return;
        }
        if(owner!=this)return;
        if(State.S("pairInvitation") is {Length:>0} token&&token!=shownInvite&&UIApplication.SharedApplication.ApplicationState==UIApplicationState.Active)
        {
            shownInvite=token;
            Sheet(new PairPage(this,default,token));
            return;
        }
        if(State.At("releaseNotes").B("showOnStartup")&&!welcomed)
        {
            welcomed=true;
            Sheet(new WelcomePage(this,!NSUserDefaults.StandardUserDefaults.BoolForKey("lantern.intro.done")));
            return;
        }
        if(State.S("notice") is {Length:>0} note && lastNotice!=note)
        {
            lastNotice=note;
            if(State.S("noticeKind") is "pair-failed" or "pair-declined" or "pair-canceled")Message(L.T("配对"),note);
        }
    }
    private bool welcomed;
    partial void OnResume();
    partial void OnSuspend();
    partial void ObserveNativePages();
}
