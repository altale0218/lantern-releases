using CoreGraphics;
using Foundation;
using UIKit;
using System.Text.Json;
using static Lantern.iOS.Values;

namespace Lantern.iOS;

internal sealed class Conversations : NativeList
{
    private readonly Action<string>? select;
    private string search="";
    internal Conversations(LanternTabs app,Action<string>? select=null):base(app,"设备聊天"){this.select=select;}
    protected override bool UpdateButton=>true;
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        var bar=new UISearchBar(new CGRect(0,0,320,52)){Placeholder="搜索设备或消息",SearchBarStyle=UISearchBarStyle.Minimal};
        bar.TextChanged+=(_,_)=>{search=bar.Text?.Trim()??"";Render();};
        bar.SearchButtonClicked+=(_,_)=>bar.ResignFirstResponder();
        TableView.TableHeaderView=bar;
    }
    internal void Open(string key)
    {
        if(select!=null)select(key);
        else Push(new ChatView(App,key));
    }
    protected override IEnumerable<Group> Build()
    {
        var devices=App.Peers.Where(p=>p.B("trusted")).ToDictionary(p=>p.S("conversationKey"));
        var byKey=App.Tasks.GroupBy(t=>t.S("conversationKey")).ToDictionary(g=>g.Key,g=>g.ToArray());
        var rows=new List<Row>();
        foreach(string key in byKey.Keys.Concat(devices.Keys).Distinct())
        {
            if(key=="")continue;
            var d=devices.GetValueOrDefault(key);
            var history=byKey.GetValueOrDefault(key,[]);
            var last=history.FirstOrDefault();
            var name=d.B("trusted")?d.S("name"):last.S("peer")+" · 历史会话";
            if(search!=""&&!name.Contains(search,StringComparison.OrdinalIgnoreCase)&&!history.Any(t=>(t.S("chatText")+t.S("name")).Contains(search,StringComparison.OrdinalIgnoreCase)))continue;
            string preview=last.S("kind")=="text"?last.S("chatText"):last.S("name");
            if(preview.Length>55)preview=preview[..55]+"…";
            string status=d.B("trusted")?d.S("connectionLabel"):"已解除配对";
            rows.Add(new(d.B("trusted")?d.Device():"archivebox",name,status+"   "+last.When()+(preview.Length>0?"\n"+preview:""),()=>Open(key),
                Color:d.B("online")?App.Accent:UIColor.SecondaryLabel));
        }
        if(rows.Count==0)rows.Add(search!=""?new("magnifyingglass","没有匹配的会话"):new("bubble.left.and.bubble.right","与设备开始聊天","先与同一网络下的设备配对。",()=>App.Sheet(new PairPage(App,default))));
        yield return new("",rows.ToArray());
    }
}

internal sealed class ChatView(LanternTabs app,string initial):UIViewController
{
    private string key=initial;
    private readonly UITextView input=new();
    private readonly UIButton send=new(UIButtonType.System),attach=new(UIButtonType.System);
    private readonly UIStackView composer=new(){Axis=UILayoutConstraintAxis.Horizontal,Spacing=6,Alignment=UIStackViewAlignment.Center};
    private ChatLog log=null!;
    private Conversations? sidebar;
    private NSLayoutConstraint? width,height;
    private bool sending;
    private JsonElement Device=>app.Peers.FirstOrDefault(p=>p.S("conversationKey")==key&&p.B("trusted"));
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        var root=View!;
        root.BackgroundColor=UIColor.SystemGroupedBackground;
        var guide=root.SafeAreaLayoutGuide;
        var keyboard=root.KeyboardLayoutGuide;
        UIBarButtonItem Button(string icon,string label,Action action)=>
            new(UIImage.GetSystemImage(icon)!,UIBarButtonItemStyle.Plain,(_,_)=>action()){AccessibilityLabel=label};
        NavigationItem.RightBarButtonItems=[
            Button("ellipsis.circle","管理记录",()=>log.Manage()),
            Button("magnifyingglass","搜索聊天",()=>log.Search()),
            Button("arrow.down.circle","更新中心",()=>NavigationController?.PushViewController(new UpdatePage(app),true))];
        UIView Embed(UIViewController child)
        {
            AddChildViewController(child);
            var v=child.View!;v.TranslatesAutoresizingMaskIntoConstraints=false;
            root.AddSubview(v);child.DidMoveToParentViewController(this);
            return v;
        }
        if(app.Host.Platform=="iPadOS")
        {
            sidebar=new Conversations(app,Open);
            var rail=Embed(sidebar);
            width=rail.WidthAnchor.ConstraintEqualTo(0);
            NSLayoutConstraint.ActivateConstraints([rail.LeadingAnchor.ConstraintEqualTo(guide.LeadingAnchor),
                rail.TopAnchor.ConstraintEqualTo(root.TopAnchor),rail.BottomAnchor.ConstraintEqualTo(root.BottomAnchor),width]);
        }
        log=new ChatLog(app,UpdateComposer);
        var list=Embed(log);
        SetContentScrollView(log.TableView,NSDirectionalRectEdge.Top);
        input.BackgroundColor=UIColor.SecondarySystemGroupedBackground;
        input.AccessibilityLabel="输入消息";input.Layer.CornerRadius=18;
        input.TextContainerInset=new UIEdgeInsets(10,10,10,10);
        input.AdjustsFontForContentSizeCategory=true;
        input.Changed+=(_,_)=>{app.Drafts[key]=input.Text??"";Resize();send.Enabled=Device.B("online")&&!sending&&!string.IsNullOrWhiteSpace(input.Text);};
        void Icon(UIButton button,string symbol,string label)
        {
            button.SetImage(UIImage.GetSystemImage(symbol),UIControlState.Normal);
            button.AccessibilityLabel=label;
            button.WidthAnchor.ConstraintEqualTo(44).Active=true;
            button.HeightAnchor.ConstraintEqualTo(44).Active=true;
        }
        Icon(send,"arrow.up.circle.fill","发送消息");Icon(attach,"plus.circle","添加文件");
        send.TouchUpInside+=(_,_)=>Send();
        attach.TouchUpInside+=(_,_)=>{if(Device.B("online"))_=SendPage.Pick(app,key);};
        composer.TranslatesAutoresizingMaskIntoConstraints=false;
        composer.AddArrangedSubview(attach);composer.AddArrangedSubview(input);composer.AddArrangedSubview(send);
        root.AddSubview(composer);
        height=input.HeightAnchor.ConstraintEqualTo(44);
        var leading=sidebar?.View?.TrailingAnchor??guide.LeadingAnchor;
        NSLayoutConstraint.ActivateConstraints([
            list.LeadingAnchor.ConstraintEqualTo(leading),list.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor),
            list.TopAnchor.ConstraintEqualTo(root.TopAnchor),list.BottomAnchor.ConstraintEqualTo(composer.TopAnchor,-6),
            composer.LeadingAnchor.ConstraintEqualTo(leading,8),composer.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor,-8),
            composer.BottomAnchor.ConstraintEqualTo(keyboard.TopAnchor,-6),height]);
        Open(key);
    }
    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        if(width!=null&&sidebar!=null)
        {
            bool wide=View!.Bounds.Width>=760;
            width.Constant=wide?(System.Runtime.InteropServices.NFloat)Math.Min(340,(double)View.Bounds.Width*.34):0;
            sidebar.View!.Hidden=!wide;
        }
        Resize();
    }
    private void Resize()
    {
        if(height==null||input.Bounds.Width<=0)return;
        var size=input.SizeThatFits(new CGSize(input.Bounds.Width,1000));
        height.Constant=(System.Runtime.InteropServices.NFloat)Math.Clamp((double)size.Height,44,116);
    }
    private void Open(string next)
    {
        key=next;input.Text=app.Drafts.GetValueOrDefault(key,"");
        log.Open(next);Resize();
    }
    private void UpdateComposer()
    {
        var peer=Device;
        bool online=peer.B("online");
        Title=peer.B("trusted")?peer.S("name")+(online?"":" · "+peer.S("connectionLabel")):"历史会话";
        attach.Enabled=online&&!sending;send.Enabled=online&&!sending&&!string.IsNullOrWhiteSpace(input.Text);
        input.Editable=peer.B("trusted");
        input.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(16*app.FontScale));
    }
    private async void Send()
    {
        var text=input.Text?.Trim();
        var target=Device;
        if(sending||string.IsNullOrEmpty(text)||!target.B("online"))return;
        string original=key;
        sending=true;UpdateComposer();
        var result=await app.Call(new{type="chat-send",peerId=target.S("id"),text});
        sending=false;
        if(result.B("ok")&&app.Drafts.GetValueOrDefault(original)?.Trim()==text)
        {
            app.Drafts.Remove(original);
            if(original==key){input.Text="";Resize();log.Latest();}
        }
        UpdateComposer();
    }
}

internal sealed class ChatLog(LanternTabs app,Action update):NativeList(app,"消息")
{
    private string key="",query="",latest="";
    private readonly HashSet<string> selected=[];
    private bool managing;
    internal void Open(string conversation)
    {
        key=conversation;query="";managing=false;selected.Clear();latest="";Render();Latest();
    }
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        TableView.SeparatorStyle=UITableViewCellSeparatorStyle.None;
    }
    internal void Latest()
    {
        if(!IsViewLoaded||query!=""||managing)return;
        TableView.LayoutIfNeeded();
        int section=(int)TableView.NumberOfSections()-1;
        if(section<0)return;
        int count=(int)TableView.NumberOfRowsInSection(section);
        if(count>0)TableView.ScrollToRow(NSIndexPath.FromRowSection(count-1,section),UITableViewScrollPosition.Bottom,false);
    }
    internal override void Render()
    {
        if(!IsViewLoaded)return;
        bool pinned=TableView.ContentSize.Height-TableView.ContentOffset.Y-TableView.Bounds.Height<80;
        string old=latest;
        base.Render();
        update();
        if(latest!=old&&pinned)Latest();
    }
    private JsonElement[] History()=>App.Tasks.Where(t=>t.S("conversationKey")==key).ToArray();
    internal void Manage()
    {
        var menu=UIAlertController.Create("会话记录",null,UIAlertControllerStyle.Alert);
        menu.AddAction(UIAlertAction.Create(managing?"结束多选":"选择记录",UIAlertActionStyle.Default,_=>{managing=!managing;selected.Clear();Render();}));
        menu.AddAction(UIAlertAction.Create("清空本会话记录",UIAlertActionStyle.Destructive,async _=>
        {
            string[] ids=History().Where(t=>t.Done()).Select(t=>t.S("id")).ToArray();
            await Task.Delay(400);
            ProgressPage.Delete(App,ids,()=>{managing=false;selected.Clear();Render();});
        }));
        menu.AddAction(UIAlertAction.Create("取消",UIAlertActionStyle.Cancel,null));
        App.Presenter().PresentViewController(menu,true,null);
    }
    internal void Search()
    {
        var alert=UIAlertController.Create("查找聊天记录",null,UIAlertControllerStyle.Alert);
        alert.AddTextField(f=>{f.Placeholder="消息或文件名";f.Text=query;});
        alert.AddAction(UIAlertAction.Create("取消",UIAlertActionStyle.Cancel,null));
        alert.AddAction(UIAlertAction.Create("查找",UIAlertActionStyle.Default,_=>{query=alert.TextFields![0].Text?.Trim()??"";Render();}));
        App.Presenter().PresentViewController(alert,true,null);
    }
    protected override IEnumerable<Group> Build()
    {
        var items=History();
        latest=items.FirstOrDefault().S("id");
        if(query!="")yield return new("",[new("xmark.circle","结束搜索",query,()=>{query="";Render();Latest();})]);
        selected.IntersectWith(items.Where(t=>t.Done()).Select(t=>t.S("id")));
        if(managing)yield return new("",[selected.Count==0?new("","请选择已结束的记录"):
            new("trash",$"删除选中的 {selected.Count} 条记录","",()=>ProgressPage.Delete(App,selected.ToArray(),()=>{managing=false;selected.Clear();Render();}),Danger:true)]);
        var rows=new List<Row>();
        foreach(var item in items.Reverse())
        {
            bool sent=item.S("direction")=="send",text=item.S("kind")=="text";
            string id=item.S("id");
            string title=text?item.S("chatText"):item.S("name");
            if(!title.Contains(query,StringComparison.OrdinalIgnoreCase))continue;
            string detail=(sent?"我":"对方")+"  ·  "+item.When()+"  ·  "+item.Status();
            if(!text)detail+="  ·  "+Bytes(item.N("total"));
            var first=item.Items("files").FirstOrDefault();
            rows.Add(new(text?"":ProgressPage.FileIcon(first),title,detail,()=>
            {
                if(!managing){Push(new RecordPage(App,id));return;}
                if(item.Done()&&!selected.Remove(id)&&selected.Count<500)selected.Add(id);
                Render();
            },Selected:selected.Contains(id),Sent:sent,ThumbnailTask:id,FileId:first.B("hasPreview")?first.S("id"):null));
        }
        if(rows.Count==0)rows.Add(new("bubble.left.and.bubble.right",query==""?"开始对话":"没有搜索结果"));
        yield return new("",rows.ToArray());
    }
}
