using L = Lantern.Core.UiText;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Lantern.AppLogic;
using System.Text.Json;
using View=Android.Views.View;
using LP=Android.Widget.LinearLayout.LayoutParams;
using static Lantern.AndroidApp.ViewData;

namespace Lantern.AndroidApp;

internal static class ViewData
{
    public static JsonElement Get(this JsonElement v,string key)=>v.ValueKind==JsonValueKind.Object&&v.TryGetProperty(key,out var p)?p:default;
    public static string S(this JsonElement v,string key)=>v.Get(key).ToString();
    public static double N(this JsonElement v,string key)=>v.Get(key) is {ValueKind:JsonValueKind.Number} n?n.GetDouble():0;
    public static bool B(this JsonElement v,string key)=>v.Get(key).ValueKind==JsonValueKind.True;
    public static JsonElement[] Items(this JsonElement v,string key)=>v.Get(key) is {ValueKind:JsonValueKind.Array} a?a.EnumerateArray().ToArray():[];
    public static string Icon(this JsonElement p)=>p.S("platform") switch{"Windows"=>"desktop","iPadOS"=>"tablet",_=>"phone"};
    public static string Bytes(double n)=>n>=1073741824?$"{n/1073741824:0.##} GB":n>=1048576?$"{n/1048576:0.##} MB":n>=1024?$"{n/1024:0.#} KB":$"{n:0} B";
    public static string Time(this JsonElement t)=>DateTime.TryParse(t.S("created"),out var date)?date.ToString(date.Date==DateTime.Today?"HH:mm":"MM/dd HH:mm"):"";
    public static bool Done(this JsonElement t)=>t.S("state") is "completed" or "failed" or "cancelled" or "rejected";
    public static string Status(this JsonElement t)=>t.S("state") switch
    {
        "completed"=>L.T("已完成"),"failed"=>L.T("传输失败"),"rejected"=>L.T("已拒绝"),"paused"=>L.T("已暂停"),"queued"=>L.T("排队中"),
        "waiting"=>L.T("等待确认"),"cancelled"=>L.T("已取消"),"transferring"=>L.T("传输中"),"saving"=>L.T("保存中"),_=>L.T("连接中")
    };
}

internal sealed partial class NativeShell:IDisposable
{
    private readonly MainActivity owner;
    private readonly AppController controller;
    private readonly AndroidHost host;
    private readonly TransferNotifications notifications;
    private readonly NativePanels panels;
    private readonly LinearLayout header,footer,dock;
    private readonly ListView list;
    private readonly Feed adapter;
    private readonly FrostedEdge upper,lower;
    internal EdgeLayout Root {get;}
    private readonly Stack<(string Page,string Key,int Top,int Offset,string Search)> history=new();
    private readonly Dictionary<string,string> drafts=new();
    private readonly HashSet<string> expanded=[],chosen=[],targets=[];
    private readonly HashSet<string> updateSeen=[];
    private readonly HashSet<string> changing=[];
    private JsonElement state,selection,diagnostics;
    private JsonElement settings=>state.Get("settings");
    private JsonElement[] peers=[],tasks=[];
    private string page="transfer",key="",filter="",query="",style="",chrome="",lastNotice="";
    private bool editing,picking,sending,disposed,dark,canAnimate,started;
    private int left,top,right,bottom,themeRevision;
    private bool keyboard;
    private float density,ui=1,font=1;
    private Color accent,ink,muted,surface,background,onAccent,soft,stroke,danger;
    private int Dp(float v)=>(int)Math.Round(density*v);
    private int Gap(float v)=>Dp(v*ui);
    private int Theme=>dark?Android.Resource.Style.ThemeMaterialDialogAlert:Android.Resource.Style.ThemeMaterialLightDialogAlert;
    private int Tint=>accent.ToArgb()&0xffffff;
    private static Color Alpha(Color color,int a)=>Color.Argb(a,color.R,color.G,color.B);
    private Color Mix(Color a,Color b,float amount)=>Color.Rgb((int)(a.R+(b.R-a.R)*amount),(int)(a.G+(b.G-a.G)*amount),(int)(a.B+(b.B-a.B)*amount));
    private static Color Hex(int rgb)=>new(unchecked((int)0xff000000)|rgb);
    private string NavTitle=>page switch
    {
        "transfer"=>L.T("传输中心"),"progress"=>L.T("传输进度"),"history"=>L.T("设备聊天"),"settings"=>L.T("设置"),
        "send"=>L.T("确认发送"),"outbox"=>L.T("待发送文件"),"chat"=>Peer(key).S("name") is {Length:>0} name?name:L.T("历史会话"),"speed"=>L.T("双向测速"),
        "device"=>L.T("设备详情"),"diagnostics"=>L.T("传输诊断"),"guide"=>L.T("使用引导"),
        "updates"=>L.T("更新中心"),"release-notes"=>L.T("更新日志"),"update-source"=>L.T("更新源"),"update-channel"=>L.T("更新渠道"),
        "privacy"=>L.T("安全与隐私"),"local-info"=>L.T("本机信息"),"options"=>optionTitle,"pair"=>L.T("配对设备"),_=>L.T("闪传")
    };
    private bool Primary=>page is "transfer" or "progress" or "history" or "settings";
    private JsonElement Peer(string id)=>peers.FirstOrDefault(p=>p.B("trusted")&&p.S("conversationKey")==id);

    internal NativeShell(MainActivity activity,AppController controller,AndroidHost host,TransferNotifications notifications)
    {
        owner=activity;this.controller=controller;this.host=host;this.notifications=notifications;
        panels=new(owner,controller,()=>{if(page=="pair")Back();});
        density=owner.Resources!.DisplayMetrics!.Density;
        Root=new(owner);header=Line();footer=Line();dock=Line();
        upper=new(owner,true);lower=new(owner,false);
        adapter=new Feed(this);
        list=new ListView(owner)
        {
            Divider=null,DividerHeight=0,VerticalScrollBarEnabled=false,Adapter=adapter,
            CacheColorHint=Color.Transparent,ChoiceMode=ChoiceMode.None,Selector=new ColorDrawable(Color.Transparent)
        };
        list.SetClipToPadding(false);
        list.Scroll+=(_,_)=>RefreshEdges();
        panels.Surface.ScrollChange+=(_,_)=>{upper.Invalidate();lower.Invalidate();};
        list.ItemLongClick+=(_,e)=>{
            if(page!="chat"||editing||e.Position<0||e.Position>=adapter.Count)return;
            if(adapter[e.Position] is {Kind:"message" or "outgoing",TaskId:{} id})
            {e.Handled=true;MessageMenu(id);}
        };
        list.ItemClick+=(_,e)=>{if(e.Position>=0&&e.Position<adapter.Count)Act(adapter[e.Position].Tap);};
        header.Clickable=footer.Clickable=dock.Clickable=true;
        Root.AddView(list,new FrameLayout.LayoutParams(-1,-1));
        Root.AddView(panels.Surface,new FrameLayout.LayoutParams(-1,-1));
        Root.AddView(upper,new FrameLayout.LayoutParams(-1,0,GravityFlags.Top));
        Root.AddView(lower,new FrameLayout.LayoutParams(-1,0,GravityFlags.Bottom));
        Root.AddView(header,new FrameLayout.LayoutParams(-1,-2,GravityFlags.Top));
        Root.AddView(dock,new FrameLayout.LayoutParams(-1,-2,GravityFlags.Bottom));
        Root.AddView(footer,new FrameLayout.LayoutParams(-1,-2,GravityFlags.Bottom));
        Root.FitContent=FitContent;
    }
    private void RefreshEdges(){upper.Invalidate();lower.Invalidate();}
    private bool FitContent()
    {
        int above=header.MeasuredHeight;
        // The visible bar already includes the navigation inset. Plain pages
        // have no bar and reserve just the actual system area for the last row.
        int below=footer.Visibility==ViewStates.Visible?footer.MeasuredHeight:
            dock.Visibility==ViewStates.Visible?dock.MeasuredHeight:keyboard?0:bottom;
        bool changed=false;
        void Size(FrostedEdge edge,int height)
        {
            var lp=edge.LayoutParameters!;
            int target=height>0?height+edge.Feather:0;
            if(lp.Height!=target){lp.Height=target;changed=true;}
        }
        Size(upper,above);Size(lower,below);
        int padTop=above+Gap(7),padBottom=below+Dp(7);
        if(list.PaddingTop!=padTop||list.PaddingBottom!=padBottom)
        {
            list.SetPadding(0,padTop,0,padBottom);
            changed=true;
        }
        if(panels.Open)changed|=panels.Resize(above,below);
        return changed;
    }
    internal void Insets(int l,int t,int r,int b,bool ime)
    {
        bool pin=page=="chat"&&AtChatEnd();
        left=l;top=t;right=r;bottom=b;keyboard=ime;
        LayoutBars();
        if(pin&&keyboard)ScrollEnd();
    }
    private void LayoutBars()
    {
        bool visible=Primary&&!keyboard&&!editing;
        footer.Visibility=visible?ViewStates.Visible:ViewStates.Gone;
        int safe=keyboard?0:bottom;
        // The navigation surface continues behind the home indicator. Only its
        // interactive contents move, so neither the bar nor the IME is counted twice.
        Root.SetPadding(left,0,right,keyboard?bottom:0);
        header.SetPadding(header.PaddingLeft,top+Dp(5),header.PaddingRight,Dp(5));
        upper.Source=page=="pair"?panels.Surface:list;
        lower.Source=upper.Source;
        footer.SetPadding(Dp(6),Dp(7),Dp(6),safe+Dp(6));
        int side=page=="chat"?Dp(10):Gutter();
        dock.SetPadding(side,Dp(7),side,safe+Dp(8));
        Root.RequestLayout();
        RefreshEdges();
    }
    internal void Resize()
    {
        density=owner.Resources!.DisplayMetrics!.Density;
        style="";dockId="";
        if(started)Update(state);
    }
    private int refreshId;
    internal async Task Refresh()
    {
        int revision=++refreshId;
        var model=await controller.GetStateAsync(false);
        var bytes=await Task.Run(()=>JsonSerializer.SerializeToUtf8Bytes(model,AppController.Json));
        if(disposed||revision!=refreshId||owner.IsFinishing)return;
        if(previous==null||!bytes.AsSpan().SequenceEqual(previous))
        {
            Update(JsonSerializer.Deserialize<JsonElement>(bytes));
            previous=bytes;
        }
        else if(panels.Open)panels.Update(state);
        Prompt();
    }
    private byte[]? previous;
    internal void Update(JsonElement value,bool showProgress=false)
    {
        if(disposed)return;
        state=value;peers=value.Items("devices");tasks=value.Items("tasks");
        if(showProgress)page="progress";
        var scheme=settings.S("theme");
        bool wasDark=dark;
        Color oldBackground=background;
        dark=(scheme=="system"?host.SystemTheme:scheme)=="dark";
        if(page=="options"&&key=="language"){optionTitle=L.T("语言");choices=L.Options();}
        var next=$"{L.Code}/{dark}/{settings.S("accent")}/{settings.N("fontScale")}/{settings.N("uiScale")}/{owner.Resources!.Configuration!.Orientation}";
        if(style!=next)
        {
            style=next;themeRevision++;chrome="";
            font=Math.Clamp((float)settings.N("fontScale")/100,.9f,1.5f);
            ui=Math.Clamp((float)settings.N("uiScale")/100,.9f,1.5f);
            accent=Hex(settings.S("accent") switch
            {
                "ocean"=>dark?0x85baff:0x1162bb,"iris"=>dark?0xbea3ff:0x7042bd,"berry"=>dark?0xff99c1:0xb02d63,
                "amber"=>dark?0xffbc62:0x995000,"lime"=>dark?0xc3e990:0x507217,_=>dark?0x61dfb9:0x00765c
            });
            background=Hex(dark?0x0d1016:0xf5f7fa);surface=Hex(dark?0x191f29:0xffffff);
            ink=Hex(dark?0xf1f4fa:0x172234);muted=Hex(dark?0xb4bfce:0x56657a);
            stroke=Hex(dark?0x303946:0xe3e9ef);danger=Hex(dark?0xff9a92:0xb42f36);
            onAccent=dark?Hex(0x101820):Color.White;soft=Mix(surface,accent,dark?.17f:.105f);
            owner.ApplyTheme();
            canAnimate=Android.Animation.ValueAnimator.AreAnimatorsEnabled();
            if(started&&wasDark!=dark&&canAnimate&&Root.IsShown)
            {
                // Animate only the painted surface, never capture chat or pairing contents.
                var transition=new TransitionDrawable([new ColorDrawable(oldBackground),new ColorDrawable(background)]);
                Root.Background=transition;
                transition.StartTransition(175);
                Root.Animate()?.Cancel();
                Root.Alpha=.82f;
                Root.Animate()!.Alpha(1)!.SetDuration(175)!.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator())!.Start();
            }
            else {Root.Animate()?.Cancel();Root.Alpha=1;Root.SetBackgroundColor(background);}
            upper.Style(background,dark);lower.Style(background,dark);
        }
        panels.Update(state,dark,accent);
        bool stick=page=="chat"&&AtChatEnd();
        int previousCount=adapter.Count;
        Render();
        if(stick&&adapter.Count>previousCount)ScrollEnd();
        started=true;
    }
    private void Act(Action? action)
    {
        if(disposed||owner.IsFinishing||action==null)return;
        try{action();}
        catch(Exception ex) when(ex is not OutOfMemoryException){Notify(L.T("当前操作未完成，请稍后重试"));}
    }
    private void Notify(string text)
    {
        if(!disposed&&text!="")Toast.MakeText(owner,text,ToastLength.Short)?.Show();
    }
    private async Task<JsonElement> Call(object cmd,bool refresh=true)
    {
        if(disposed)return default;
        try
        {
            var result=JsonSerializer.SerializeToElement(await controller.DispatchAsync(JsonSerializer.SerializeToElement(cmd,AppController.Json)),AppController.Json);
            if(disposed)return default;
            if(result.S("message")!="")Notify(result.S("message"));
            if(refresh)await Refresh();
            return result;
        }
        catch(Exception ex)when(ex is not OutOfMemoryException){Notify(L.T("操作暂时无法完成，请重试"));return default;}
    }
    private void HideKeyboard()
    {
        if(owner.GetSystemService(Context.InputMethodService) is Android.Views.InputMethods.InputMethodManager manager)
            manager.HideSoftInputFromWindow(Root.WindowToken,Android.Views.InputMethods.HideSoftInputFlags.None);
        owner.CurrentFocus?.ClearFocus();
    }
    private bool AtChatEnd()=>adapter.Count==0||list.ChildCount==0||
        list.LastVisiblePosition==adapter.Count-1&&list.GetChildAt(list.ChildCount-1)!.Bottom<=list.Height-list.PaddingBottom+Dp(24);
    private void ScrollEnd()
    {
        if(disposed||page!="chat"||adapter.Count==0)return;
        if(adapter.Count==1){list.SetSelectionFromTop(0,0);return;}
        // ListView backfills the available space above the last row. With
        // StackFromBottom disabled a short thread keeps its normal top inset.
        list.SetSelection(adapter.Count-1);
    }
    internal bool Back()
    {
        if(editing){Edit();return true;}
        if(query!=""){query="";Render();return true;}
        if(history.TryPop(out var p)){Navigate(p.Page,p.Key,true,p.Top,p.Offset,p.Search);return true;}
        if(page!="transfer"){Tab("transfer");return true;}
        return false;
    }
    // Save only static routes. Never persist peer IDs, editor contents, selections or pairing state.
    internal string MenuRoute()
    {
        if(page is "settings" or "progress" or "history")return page;
        if(page is "updates" or "update-source" or "update-channel")
        {
            var origin=history.Select(x=>x.Page).FirstOrDefault(p=>p is "settings" or "history" or "progress")??"transfer";
            return origin+"/"+page;
        }
        return page is "local-info" or "privacy" or "guide" or "diagnostics" or "options"?"settings":"";
    }
    internal void RestoreMenu(string? route)
    {
        if(string.IsNullOrEmpty(route)||disposed||page!="transfer")return;
        var path=route.Split('/');
        if(path.Length>2||path[0] is not ("settings" or "progress" or "history" or "transfer"))return;
        if(path[0]!="transfer")Tab(path[0]);
        if(path.Length!=2||path[1] is not ("updates" or "update-source" or "update-channel"))return;
        Updates();
        if(path[1]!="updates")Open(path[1]);
    }
    internal void ShowProgress()=>Tab("progress");
    private void Tab(string target)
    {
        history.Clear();Navigate(target);
    }
    private void Open(string target,string id="")
    {
        if(target==page&&id==key)return;
        history.Push((page,key,list.FirstVisiblePosition,list.GetChildAt(0)?.Top-list.PaddingTop??0,query));
        Navigate(target,id);
    }
    private void Navigate(string target,string id="",bool returning=false,int first=0,int offset=0,string search="")
    {
        StopFilter();FinishDetails();
        actionMenu?.Dismiss();
        if(page is "chat" or "pair")HideKeyboard();
        if(page=="speed")LeaveSpeed();
        if(page=="pair")panels.Close();
        if((page is "send" or "outbox")&&target is not ("send" or "outbox")){targets.Clear();selection=default;}
        page=target;key=id;editing=false;chosen.Clear();query=search;chrome="";
        list.Visibility=page=="pair"?ViewStates.Gone:ViewStates.Visible;
        list.StackFromBottom=false;
        Render();
        if(page=="chat"&&!returning)ScrollEnd();else list.SetSelectionFromTop(Math.Max(0,first),offset);
        View moving=page=="pair"?panels.Surface:list;
        moving.Animate()?.Cancel();
        moving.Alpha=1;moving.TranslationX=moving.TranslationY=0;
        if(canAnimate&&!keyboard)
        {
            moving.Alpha=.68f;
            moving.TranslationY=Primary?Dp(8):0;
            moving.TranslationX=Primary?0:Dp(returning?-16:16);
            moving.Animate()!.Alpha(1)!.TranslationY(0)!.TranslationX(0)!.SetDuration(Primary?155:210)!
                .SetInterpolator(new Android.Views.Animations.DecelerateInterpolator())!.Start();
        }
    }
    private void Render()
    {
        if(disposed)return;
        var active=tasks.Count(t=>!t.Done()&&t.S("kind")!="text");
        string next=$"{page}/{key}/{NavTitle}/{editing}/{active}/{state.Get("ota").S("phase") is "available" or "ready"}/{UpdateDockLabel}";
        if(chrome!=next){chrome=next;Header();Navigation(active);Dock();LayoutBars();}
        if(page=="pair")return;
        var rows=page switch
        {
            "transfer"=>Home(),"progress"=>Progress(),"history"=>Conversations(),"chat"=>Messages(),
            "send"=>Sending(),"outbox"=>selection.Items("selection").Select(f=>FileRow(f,default,true)),"device"=>Device(),"speed"=>Speed(),
            "diagnostics"=>Diagnostics(),"guide"=>Guide(),"local-info"=>LocalInfo(),"privacy"=>Privacy(),
            "options"=>PreferenceOptions(),"updates"=>UpdateCenter(),"release-notes"=>ReleaseNotes(),
            "update-source" or "update-channel"=>UpdateOptions(),_=>Settings()
        };
        var items=rows.ToArray();
        if(MenuPage)
        {
            bool Join(int i)=>i>=0&&i<items.Length&&items[i].Kind is "compact" or "choice" or "link" or "card";
            for(int i=0;i<items.Length;i++)
                if(Join(i))items[i]=items[i] with{JoinedAbove=Join(i-1),JoinedBelow=Join(i+1)};
        }
        adapter.Submit(items,themeRevision);
        RefreshEdges();
        UpdateDock();
    }
    private void Edit(){StopFilter();FinishDetails();editing=!editing;chosen.Clear();Render();}
    private void Pair(JsonElement p=default,string? invitation=null)=>_=ShowPanel(new{type="native-pair",id=p.S("id"),name=LocalServiceIdentity.NearbyLabel(p.S("name"),p.S("platform"),p.S("id")).Title,invitation,
        lastSuccess=state.Get("pairSuccess").S("id"),input=p.S("address")!="",address=p.S("address"),port=p.N("port")>0?(int)p.N("port"):53319,tint=Tint});
    private void Updates()
    {
        updateSeen.Add(state.Get("ota").Get("release").S("version"));
        Open("updates");
    }
    private async Task ShowPanel(object request)
    {
        if(panels.Open||sending||disposed)return;
        Open("pair");
        try{await panels.OpenAsync(JsonSerializer.SerializeToElement(request),dark);}
        catch(Exception e)when(e is not OutOfMemoryException)
        {
            if(!disposed&&page=="pair")Back();
            Notify(L.T("暂时无法打开，请重试"));
        }
    }
    public void Dispose()
    {
        disposed=true;refreshId++;StopFilter();FinishDetails();
        Root.Animate()?.Cancel();Root.FitContent=null;upper.Release();lower.Release();
        actionMenu?.Dismiss();prompt?.Dismiss();panels.Dispose();
        list.Adapter=null;adapter.Dispose();drafts.Clear();previous=null;
    }
}
