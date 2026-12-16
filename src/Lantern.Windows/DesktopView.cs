using L = Lantern.Core.UiText;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static Lantern.Core.UiText;

namespace Lantern.Windows;

internal sealed partial class DesktopView : Grid
{
    readonly Func<object,Task<JsonElement>> dispatch;
    readonly Func<string[]?,bool,Task<JsonElement>> files;
    readonly Action<bool,Color> caption;
    JsonElement state,selection;
    JsonElement Settings=>state.At("settings");
    JsonElement[] tasks=[],peers=[];
    readonly Grid shell=new(),overlay=new();
    readonly Border toast=new(),header=new(),rail=new(),dock=new();
    readonly StackPanel body=new();
    readonly ScrollViewer scroller;
    readonly Stack<(string Route,string Id,double Offset)> back=new();
    readonly Dictionary<string,Border> slots=new();
    readonly HashSet<string> seen=new();
    int position,toastEpoch,revision;
    readonly HashSet<Border> leaving=new();
    bool animate,painting,loaded;
    string route="transfer",key="",style="",heading="",lastNotice="",pendingPrompt="",query="";
    double contentWidth=>Math.Max(280,ActualWidth/scale-(compact?128:275));
    bool narrow=>contentWidth<610*font;
    bool primary=>route is "transfer" or "progress" or "history" or "settings";
    internal DesktopView(Func<object,Task<JsonElement>> invoke,Func<string[]?,bool,Task<JsonElement>> pick,Action<bool,Color> setCaption)
    {
        dispatch=invoke;files=pick;caption=setCaption;
        UseLayoutRounding=true;SnapsToDevicePixels=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        TextElement.SetFontFamily(this,new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"));
        scroller=Scroller(body);
        shell.ColumnDefinitions.Add(new(){Width=GridLength.Auto});shell.ColumnDefinitions.Add(new());
        shell.RowDefinitions.Add(new(){Height=GridLength.Auto});shell.RowDefinitions.Add(new());
        shell.RowDefinitions.Add(new(){Height=GridLength.Auto});
        SetRowSpan(rail,3);shell.Children.Add(rail);
        void Add(UIElement e,int row){SetRow(e,row);SetColumn(e,1);shell.Children.Add(e);}
        Add(header,0);Add(scroller,1);Add(dock,2);
        Children.Add(shell);
        overlay.Visibility=toast.Visibility=Visibility.Collapsed;
        overlay.Background=Brush("#69070C14");
        KeyboardNavigation.SetTabNavigation(overlay,KeyboardNavigationMode.Cycle);
        SetupMenus();Children.Add(overlay);
        toast.HorizontalAlignment=HorizontalAlignment.Center;toast.VerticalAlignment=VerticalAlignment.Bottom;
        toast.Margin=new Thickness(20);toast.CornerRadius=new(12);toast.Padding=Pad(17,12);
        toast.IsHitTestVisible=false;Children.Add(toast);
        SizeChanged+=(_,_)=>{if(loaded)RefreshLayout();};
        PreviewKeyDown+=Keys;
        AllowDrop=true;PreviewDragOver+=Over;PreviewDragEnter+=Over;
        PreviewDrop+=(_,e)=>{
            e.Handled=true;
            if(CanDrop(e)&&e.Data.GetData(DataFormats.FileDrop) is string[] paths&&paths.Length>0)
                _=Choose(paths,route=="chat"?key:"",route=="send");
        };
    }
    bool CanDrop(DragEventArgs e)=>loaded&&flyout.Visibility!=Visibility.Visible&&Settings.B("allowFileDrop")&&overlay.Visibility!=Visibility.Visible&&
        e.Data.GetDataPresent(DataFormats.FileDrop,false)&&!picking;
    void Over(object sender,DragEventArgs e){e.Effects=CanDrop(e)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}
    void Keys(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape)
        {
            if(flyout.Visibility==Visibility.Visible)CloseChoices();
            else if(overlay.Visibility==Visibility.Visible)Dismiss();
            else if(editing){editing=false;chosen.Clear();Paint();}
            else if(!primary)Return();
            e.Handled=true;
        }
        if(!loaded||!shell.IsEnabled||flyout.Visibility==Visibility.Visible)return;
        if(e.Key==Key.F5){RefreshDevices();e.Handled=true;}
        if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.O){_=Choose(null,route=="chat"?key:"",route=="send");e.Handled=true;}
    }
    internal void Update(JsonElement next)
    {
        state=next;tasks=next.Items("tasks");peers=next.Items("devices");
        var stamp=string.Join("/",Settings.S("theme"),Settings.S("accent"),Settings.S("language"),
            Settings.S("fontScale"),Settings.S("uiScale"),Settings.S("thumbnails"),state.S("systemTheme"));
        if(style!=stamp){style=stamp;Palette();loaded=true;RefreshLayout(true);}
        else Paint();
        if(route=="pair"&&state.At("pairCode").S("code")==""&&code!=""&&!openingCode){code="";Paint();}
        Prompts();
    }
    string layoutKey="";
    bool shortRail=>ActualHeight/scale<405;
    void RefreshLayout(bool force=false)
    {
        compact=ActualWidth/scale<880||font>1.25;
        var size=$"{compact}/{shortRail}/{narrow}/{contentWidth<760*font}";
        if(!force&&layoutKey==size)return;
        CloseChoices(true);
        layoutKey=size;heading="";revision++;
        shell.LayoutTransform=new ScaleTransform(scale,scale);
        rail.Width=compact?66:210;rail.Background=surface;rail.BorderBrush=edge;
        rail.BorderThickness=new Thickness(0,0,1,0);
        double margin=compact?16:27;
        header.Padding=new Thickness(margin,17,margin,12);dock.Padding=new Thickness(margin,0,margin,0);
        body.Margin=new Thickness(margin,5,margin,26);body.MaxWidth=1190;
        scroller.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        Paint();
    }
    internal void OpenProgress(){if(loaded&&shell.IsEnabled)Go("progress");}
    void Go(string page,string id="",bool returning=false,double offset=0)
    {
        if(!loaded||!shell.IsEnabled)return;
        CloseChoices(true);
        if(page==route&&key==id&&!returning){scroller.ScrollToTop();return;}
        if(route=="speed"&&state.At("speedTest").B("initiatedHere")&&state.At("speedTest").S("phase") is "connecting" or "negotiating" or "upload" or "download")
            Do(new{type="speed-test-cancel",id=state.At("speedTest").S("id")});
        if(route=="pair"&&page!="pair"){code="";_=Run(new{type="close-pairing"},false);}
        if(route=="send"&&page!="send"){selection=default;targets.Clear();}
        if(page is "transfer" or "history" or "settings" or "progress")back.Clear();
        else if(!returning&&route!="send")back.Push((route,key,scroller.VerticalOffset));
        route=page;key=id;heading="";editing=false;chosen.Clear();query="";limit=40;
        body.Children.Clear();leaving.Clear();slots.Clear();dock.Child=null;composer=null;lastMessage="";revision++;
        Paint();
        if(route=="chat")scroller.ScrollToEnd();else scroller.ScrollToVerticalOffset(offset);
        Enter(body,6);
    }
    void Return()
    {
        if(back.TryPop(out var place))Go(place.Route,place.Id,true,place.Offset);
        else Go("transfer");
    }
    internal void Toast(string message)
    {
        if(string.IsNullOrWhiteSpace(message)||!loaded)return;
        toast.Child=Txt(message,14,surface);toast.Background=ink;toast.MaxWidth=Math.Max(300,ActualWidth-70);
        toast.Visibility=Visibility.Visible;Enter(toast);
        int id=++toastEpoch;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3.5)};
        timer.Tick+=(_,_)=>{timer.Stop();if(id==toastEpoch)toast.Visibility=Visibility.Collapsed;};timer.Start();
    }
    async Task<JsonElement> Run(object command,bool feedback=true)
    {
        try
        {
            var result=await dispatch(command);
            if(feedback||!result.B("ok"))Toast(result.S("message"));
            return result;
        }
        catch(Exception e)when(e is not OutOfMemoryException){Toast(L.Error(e.Message));return default;}
    }
    void Do(object command)=>_=Run(command);
    void RefreshDevices()=>Do(new{type="refresh-devices"});
    void Chrome()
    {
        string selected=route switch{"pair" or "send" or "device" or "speed"=>"transfer","chat"=>"history",
            "updates" or "diagnostics" or "guide" or "privacy"=>"settings",_=>route};
        var title=route switch{
            "transfer"=>T("传输中心"),"progress"=>T("传输进度"),"history"=>T("设备聊天"),"settings"=>T("设置"),
            "chat"=>ChatName(key),"send"=>T("确认发送"),"pair"=>T("配对设备"),"device"=>T("设备详情"),
            "speed"=>T("双向测速"),"updates"=>T("更新中心"),"diagnostics"=>T("传输诊断"),
            "privacy"=>T("安全与隐私"),_=>T("使用引导")};
        string stamp=$"{route}/{title}/{revision}/{state.At("self").S("name")}/{state.At("ota").S("phase")}/{Settings.B("showSidebarSecurityHint")}/{peers.Any(p=>p.B("trusted"))}/{tasks.Count(t=>!t.Done()&&t.S("kind")!="text")}";
        if(heading==stamp)return;heading=stamp;
        var nav=Col();
        var mark=Box(Symbol("\uE945",21,onAccent),accent,8,12,false);
        mark.Width=mark.Height=38;
        nav.Children.Add(MarginOf(compact?(FrameworkElement)mark:Line(MarginOf(mark,right:11),Txt("Lantern",19,ink,true)),top:shortRail?0:10,bottom:shortRail?8:24));
        foreach(var (page,label,glyph) in new[]{("transfer","传输中心","\uE8AB"),("progress","传输进度","\uE9D9"),("history","设备聊天","\uE8BD"),("settings","设置","\uE713")})
        {
            var active=selected==page;
            var b=Btn(T(label),()=>Go(page),plain:true);
            b.ToolTip=T(label);b.Background=active?tint:Brushes.Transparent;
            b.MinHeight=shortRail?38:45;b.Padding=Pad(compact?5:13,shortRail?6:10);
            var icon=Symbol(glyph,18,active?accent:muted);
            int count=page=="progress"?tasks.Count(t=>!t.Done()&&t.S("kind")!="text"):0;
            b.Content=compact?icon:Line(MarginOf(icon,right:12),Txt(T(label),14,active?accent:ink,active),
                count>0?Box(Txt(count.ToString(),12,onAccent,true),accent,4,8,false):null);
            b.HorizontalContentAlignment=compact?HorizontalAlignment.Center:HorizontalAlignment.Stretch;
            b.MouseEnter+=(_,_)=>{if(!active)b.Background=hover;};b.MouseLeave+=(_,_)=>{if(!active)b.Background=Brushes.Transparent;};
            nav.Children.Add(MarginOf(b,bottom:5));
        }
        if(!compact&&Settings.B("showSidebarSecurityHint")&&ActualHeight/scale>595)
            nav.Children.Add(MarginOf(Box(Copy(T("只在你的设备之间"),T("密码认证配对 · 端到端加密"),13),tint,12,12,false),top:19));
        var left=new DockPanel{Margin=Pad(compact?9:14,shortRail?5:14)};
        var me=Btn("",Self,"\uE946",plain:true);
        me.ToolTip=T("本机信息");System.Windows.Automation.AutomationProperties.SetName(me,T("本机信息"));
        if(!compact)
        {
            me.Content=Line(Avatar("\uE7F4"),Copy(state.At("self").S("name"),"Windows",14));
            me.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            me.Padding=new Thickness(2);
        }
        DockPanel.SetDock(me,Dock.Bottom);left.Children.Add(me);left.Children.Add(nav);rail.Child=left;
        var actions=Flow();
        if(route=="transfer"&&peers.All(p=>!p.B("trusted")))actions.Children.Add(IconButton(T("刷新设备"),"\uE72C",RefreshDevices));
        if(route!="updates")
        {
            var update=IconButton(T("更新中心"),"\uE896",()=>Go("updates"));
            if(state.At("ota").S("phase") is "available" or "ready")update.Background=tint;
            actions.Children.Add(update);
        }
        if(route=="transfer")actions.Children.Add(narrow?IconButton(T("配对新设备"),"\uE710",()=>Pair(default)):
            Btn(T("配对新设备"),()=>Pair(default),"\uE710"));
        header.Child=Line(primary?null:MarginOf(IconButton(T("返回"),"\uE72B",Return),right:7),Txt(title,19,ink,true),actions);
        if(route!="chat"||composer==null||composer.Tag?.ToString()!=$"{key}/{revision}")BuildDock();
    }
    void Paint(bool motion=false)
    {
        if(!loaded||painting)return;
        painting=true;
        try
        {
            var follow=route=="chat"&&scroller.ScrollableHeight-scroller.VerticalOffset<44;
            Chrome();animate=motion&&Motion;position=0;seen.Clear();
            switch(route)
            {
                case "transfer": Home();break;
                case "progress": Progress();break;
                case "send": SendPage();break;
                case "pair": PairPage();break;
                case "device": Device();break;
                case "speed": Speed();break;
                case "history": History();break;
                case "chat": Chat();break;
                case "settings": Preferences();break;
                case "updates": Updates();break;
                case "diagnostics": Diagnostics();break;
                default:Help();break;
            }
            foreach(var id in slots.Keys.Where(k=>!seen.Contains(k)).ToArray())
            {
                var box=slots[id];slots.Remove(id);box.IsHitTestVisible=false;box.IsEnabled=false;
                if(!animate||box.ActualHeight<1){body.Children.Remove(box);continue;}
                double h=box.ActualHeight;
                leaving.Add(box);box.MaxHeight=0;box.ClipToBounds=true;box.Opacity=0;
                Tween(box,OpacityProperty,1,0,135);
                Tween(box,MaxHeightProperty,h,0,195,()=>{leaving.Remove(box);body.Children.Remove(box);});
            }
            if(follow&&query=="")scroller.ScrollToEnd();
        }
        finally{painting=false;}
    }
    void Part(string id,object? version,Func<FrameworkElement> build)
    {
        while(position<body.Children.Count&&body.Children[position] is Border ghost&&leaving.Contains(ghost))position++;
        seen.Add(id);
        var signature=(revision,version);
        if(!slots.TryGetValue(id,out var box))
        {
            box=new Border{Padding=new Thickness(0,0,0,route=="settings"?7:11)};
            slots[id]=box;
            body.Children.Insert(Math.Min(position,body.Children.Count),box);
            if(animate)
            {
                box.Child=build();box.Tag=signature;
                box.Measure(new Size(Math.Max(200,body.ActualWidth),double.PositiveInfinity));
                box.ClipToBounds=true;
                Tween(box,MaxHeightProperty,0,box.DesiredSize.Height,255);
                Enter(box);
            }
        }
        else if(!animate&&leaving.Count==0&&(position>=body.Children.Count||body.Children[position]!=box))
        {
            body.Children.Remove(box);body.Children.Insert(position,box);
        }
        // A collapsing row keeps its space until its animation completes.
        // Advance past it so surviving tasks retain their original Y positions.
        position=animate?body.Children.IndexOf(box)+1:position+1;
        if(!Equals(box.Tag,signature)){box.Child=build();box.Tag=signature;}
    }
    void Section(string id,string title,FrameworkElement? action=null)=>Part("section:"+id,title,()=>
        MarginOf(Line(null,Txt(title,16,ink,true),action),top:6));
}
