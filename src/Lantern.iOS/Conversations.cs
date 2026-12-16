using L = Lantern.Core.UiText;
using CoreGraphics;
using Foundation;
using UIKit;
using System.Text.Json;
using static Lantern.iOS.Values;

namespace Lantern.iOS;

internal sealed class Conversations : NativeList
{
    private readonly Action<string>? select;
    private string search="",activeKey="";
    internal readonly UISearchTextField SearchBox=new(CGRect.Empty){Placeholder=L.T("搜索设备或消息"),ReturnKeyType=UIReturnKeyType.Search};
    private readonly UIView header=new(new CGRect(0,0,320,56));
    internal Conversations(LanternTabs app,Action<string>? select=null):base(app,L.T("设备聊天"),UITableViewStyle.Plain){this.select=select;}
    protected override bool UpdateButton=>select==null;
    protected override bool ShowDisclosure=>false;
    private const int CardInset=16;
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        TableView.SeparatorStyle=UITableViewCellSeparatorStyle.None;
        TableView.SectionHeaderTopPadding=0;
        SearchBox.AccessibilityLabel=L.T("搜索设备或消息");
        SearchBox.EditingChanged+=(_,_)=>{search=SearchBox.Text?.Trim()??"";Render();};
        SearchBox.ShouldReturn=_=>{SearchBox.ResignFirstResponder();return true;};
        header.AddSubview(SearchBox);
        TableView.TableHeaderView=header;
    }
    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        var w=header.Bounds.Width;
        if(w>2*CardInset)SearchBox.Frame=new CGRect(CardInset,6,w-2*CardInset,42);
    }
    protected override void ConfigureRow(Row row,UIListContentConfiguration content,UIBackgroundConfiguration background)
    {
        background.CornerRadius=19;
        background.BackgroundInsets=new NSDirectionalEdgeInsets(4,CardInset,4,CardInset);
        var padding=13*App.Scale+4;
        content.DirectionalLayoutMargins=new NSDirectionalEdgeInsets(padding,CardInset+14,padding,CardInset+14);
        content.TextProperties.Color=row.Highlighted?App.Accent:UIColor.Label;
    }
    internal void Highlight(string key){activeKey=key;if(IsViewLoaded)Render();}
    internal void Open(string key)
    {
        SearchBox.ResignFirstResponder();
        if(select!=null)select(key);
        else Push(new ChatView(App,key){HidesBottomBarWhenPushed=true});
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
            var name=d.B("trusted")?d.S("name"):last.S("peer")+L.T(" · 历史会话");
            if(search!=""&&!name.Contains(search,StringComparison.OrdinalIgnoreCase)&&!history.Any(t=>(t.S("chatText")+t.S("name")).Contains(search,StringComparison.OrdinalIgnoreCase)))continue;
            string preview=last.S("kind")=="text"?last.S("chatText"):last.S("name");
            preview=preview.Replace('\n',' ').Replace('\r',' ').Trim();
            if(preview.Length>50)preview=preview[..(char.IsHighSurrogate(preview[49])?49:50)]+"…";
            string status=d.B("trusted")?d.S("connectionLabel"):L.T("已解除配对");
            rows.Add(new(d.B("trusted")?d.Device():"archivebox",name,status+"   "+last.When()+(preview.Length>0?"\n"+preview:""),()=>Open(key),
                Color:d.B("online")?App.Accent:UIColor.SecondaryLabel,Highlighted:activeKey==key));
        }
        if(rows.Count==0)rows.Add(search!=""?new("magnifyingglass",L.T("没有匹配的会话")):new("bubble.left.and.bubble.right",L.T("与设备开始聊天"),L.T("先与同一网络下的设备配对。"),()=>App.Sheet(new PairPage(App,default))));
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
    internal Conversations? Sidebar=>sidebar;
    internal ChatLog Log=>log;
    private Conversations? sidebar;
    private UIView? divider;
    private bool wide;
    private readonly UILabel empty=new(){Text=L.T("选择左侧设备开始聊天"),Font=UIFont.PreferredHeadline,
        TextColor=UIColor.SecondaryLabel,TextAlignment=UITextAlignment.Center,Lines=0,TranslatesAutoresizingMaskIntoConstraints=false};
    private UIBarButtonItem[] actions=[];
    private UIBarButtonItem? updateItem;
    private NSLayoutConstraint? width,height,detailStart;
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
        updateItem=Button("arrow.down.circle",L.T("更新中心"),()=>NavigationController?.PushViewController(new UpdatePage(app),true));
        actions=[Button("ellipsis.circle",L.T("会话操作"),()=>log.Manage()),Button("magnifyingglass",L.T("搜索聊天"),()=>log.Search())];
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
            divider=new UIView{BackgroundColor=UIColor.Separator,TranslatesAutoresizingMaskIntoConstraints=false};
            root.AddSubview(divider);
            NSLayoutConstraint.ActivateConstraints([divider.LeadingAnchor.ConstraintEqualTo(rail.TrailingAnchor),
                divider.TopAnchor.ConstraintEqualTo(guide.TopAnchor),divider.BottomAnchor.ConstraintEqualTo(guide.BottomAnchor),
                divider.WidthAnchor.ConstraintEqualTo(.5f)]);
        }
        log=new ChatLog(app,UpdateComposer);
        var list=Embed(log);
        SetContentScrollView(log.TableView,NSDirectionalRectEdge.Top);
        input.BackgroundColor=UIColor.SecondarySystemGroupedBackground;
        input.AccessibilityLabel=L.T("输入消息");input.Layer.CornerRadius=18;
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
        Icon(send,"arrow.up.circle.fill",L.T("发送消息"));Icon(attach,"plus.circle",L.T("添加文件"));
        send.TouchUpInside+=(_,_)=>Send();
        attach.TouchUpInside+=(_,_)=>{if(Device.B("online"))_=SendPage.Pick(app,key);};
        composer.TranslatesAutoresizingMaskIntoConstraints=false;
        composer.AddArrangedSubview(attach);composer.AddArrangedSubview(input);composer.AddArrangedSubview(send);
        root.AddSubview(composer);
        height=input.HeightAnchor.ConstraintEqualTo(44);
        var leading=list.LeadingAnchor;
        detailStart=leading.ConstraintEqualTo(guide.LeadingAnchor);
        NSLayoutConstraint.ActivateConstraints([
            detailStart,list.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor),
            list.TopAnchor.ConstraintEqualTo(root.TopAnchor),list.BottomAnchor.ConstraintEqualTo(composer.TopAnchor,-6),
            composer.LeadingAnchor.ConstraintEqualTo(leading,8),composer.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor,-8),
            composer.BottomAnchor.ConstraintEqualTo(keyboard.TopAnchor,-6),height]);
        root.AddSubview(empty);
        NSLayoutConstraint.ActivateConstraints([empty.LeadingAnchor.ConstraintEqualTo(leading,20),
            empty.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor,-20),empty.CenterYAnchor.ConstraintEqualTo(guide.CenterYAnchor)]);
        Open(key);
    }
    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        if(sidebar!=null)
        {
            bool next=View!.Bounds.Width>=720;
            if(next!=wide){wide=next;Arrange();}
            AdjustRail();
        }
        Resize();
    }
    private void Resize()
    {
        if(height==null||input.Bounds.Width<=0)return;
        var size=input.SizeThatFits(new CGSize(input.Bounds.Width,1000));
        height.Constant=(System.Runtime.InteropServices.NFloat)Math.Clamp((double)size.Height,44,116);
    }
    private void AdjustRail()
    {
        if(width==null||sidebar==null)return;
        double w=View!.SafeAreaLayoutGuide.LayoutFrame.Width;
        var wanted=(System.Runtime.InteropServices.NFloat)(wide?Math.Clamp(w*.32,270,360):Math.Max(0,w));
        if(width.Constant!=wanted)width.Constant=wanted;
        if(detailStart!=null&&detailStart.Constant!=(wide?wanted:0))detailStart.Constant=wide?wanted:0;
    }
    private void Arrange()
    {
        bool reading=key!="";
        bool railOnly=!wide&&sidebar!=null&&!reading;
        if(sidebar!=null)
        {
            sidebar.View!.Hidden=!wide&&reading;
            divider!.Hidden=!wide;
            AdjustRail();
        }
        empty.Hidden=!wide||reading;
        composer.Hidden=!reading;
        log.View!.Hidden=!reading;
        NavigationItem.RightBarButtonItems=reading?actions:[updateItem!];
        NavigationItem.LeftBarButtonItem=sidebar!=null&&!wide&&reading?
            new UIBarButtonItem(UIImage.GetSystemImage("chevron.backward")!,UIBarButtonItemStyle.Plain,(_,_)=>Open("")){AccessibilityLabel=L.T("返回会话列表")}:null;
        SetContentScrollView(railOnly?sidebar!.TableView:log.TableView,NSDirectionalRectEdge.Top);
        UpdateComposer();
    }
    internal void Open(string next)
    {
        if(next==key&&log.IsViewLoaded&&next!=""&&log.ActiveKey==next)return;
        bool transition=View!.Window!=null&&key!=next;
        if(transition)input.ResignFirstResponder();
        key=next;input.Text=app.Drafts.GetValueOrDefault(key,"");
        sidebar?.Highlight(key);
        Arrange();
        log.Open(next);Resize();
        if(transition&&!UIAccessibility.IsReduceMotionEnabled)
        {
            var panel=key==""?sidebar!.View!:log.View!;
            panel.Alpha=.35f;
            UIView.Animate(.16,()=>panel.Alpha=1);
        }
    }
    private void UpdateComposer()
    {
        var peer=Device;
        bool online=peer.B("online");
        Title=key==""?L.T("设备聊天"):peer.B("trusted")?peer.S("name")+(online?"":" · "+peer.S("connectionLabel")):L.T("历史会话");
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

internal sealed class ChatLog(LanternTabs app,Action update):NativeList(app,L.T("消息"),UITableViewStyle.Plain)
{
    private string key="",query="",latest="";
    internal string ActiveKey=>key;
    private bool opening;
    internal int SendAnimations {get;private set;}
    private readonly HashSet<string> selected=[];
    private bool managing;
    internal void Open(string conversation)
    {
        opening=true;key=conversation;query="";managing=false;selected.Clear();latest="";Render();Latest();opening=false;
    }
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        TableView.SeparatorStyle=UITableViewCellSeparatorStyle.None;
        TableView.SectionHeaderTopPadding=0;
    }
    internal void Latest()
    {
        if(!IsViewLoaded||query!=""||managing)return;
        TableView.LayoutIfNeeded();
        int section=(int)TableView.NumberOfSections()-1;
        if(section<0)return;
        int count=(int)TableView.NumberOfRowsInSection(section);
        if(count>0)TableView.ScrollToRow(NSIndexPath.FromRowSection(count-1,section),UITableViewScrollPosition.Bottom,false);
        TableView.LayoutIfNeeded();
    }
    internal override void Render()
    {
        if(!IsViewLoaded)return;
        bool pinned=TableView.ContentSize.Height-TableView.ContentOffset.Y-TableView.Bounds.Height<80;
        string old=latest;
        base.Render();
        update();
        if(opening||latest==old||managing||query!="")return;
        if(old!=""&&!History().Any(t=>t.S("id")==old))return;
        var newest=History().FirstOrDefault();
        bool sent=newest.S("direction")=="send";
        if(pinned||sent)Latest();
        if(sent&&newest.S("state")!="failed"&&!UIAccessibility.IsReduceMotionEnabled&&TableView.Window!=null)
        {
            var bubble=TableView.VisibleCells.OfType<ChatBubbleCell>().FirstOrDefault(c=>c.Id==latest);
            if(bubble!=null){bubble.Send();SendAnimations++;}
        }
    }
    public override UITableViewCell GetCell(UITableView tableView,NSIndexPath path)
    {
        var item=RowAt(path);
        if(item.Sent==null)return base.GetCell(tableView,path);
        var cell=tableView.DequeueReusableCell("bubble") as ChatBubbleCell??new ChatBubbleCell();
        cell.Bind(App,item);
        if(item.FileId!=null)_=Thumbnail(cell,item,path);
        return cell;
    }
    protected override bool UpdateVisible(UITableViewCell? cell,Row previous,Row current)
    {
        if(cell is not ChatBubbleCell bubble||bubble.Id!=current.ThumbnailTask||
           (previous with{Tap=null,Detail=current.Detail,Failed=current.Failed,Selected=current.Selected})!=(current with{Tap=null}))return false;
        if(previous.Detail!=current.Detail||previous.Failed!=current.Failed||previous.Selected!=current.Selected)bubble.Status(current);
        return true;
    }
    // Capture a message ID, not its position. New arrivals may shift the table
    // while UIKit is previewing the bubble.
    internal Row[] MessageActions(string id)
    {
        var item=History().FirstOrDefault(t=>t.S("id")==id);
        if(item.S("id")=="")return [];
        var actions=new List<Row>();
        if(item.S("kind")=="text")
            actions.Add(new("doc.on.doc",L.T("复制消息"),"",()=>UIPasteboard.General.String=item.S("chatText")));
        foreach(var op in ProgressPage.Operations(App,item))
        {
            if(op.Tap==null)actions.Add(op with{Tap=()=>App.Message(op.Title,op.Detail)});
            else actions.Add(op);
        }
        var files=item.Items("files");
        int index=0;
        foreach(var op in ProgressPage.Files(App,item))
        {
            if(op.Symbol=="square.and.arrow.up")
            {
                if(files.Length==1)actions.Add(op);
                else actions.Add(op with {Title=op.Title+" · "+files[index-1].S("name")});
            }
            else
            {
                index++;
                if(op.Tap!=null)actions.Add(op with{Title=files.Length==1?L.T("打开文件"):op.Title});
            }
        }
        if(item.Done())actions.Add(new("checkmark.circle",L.T("选择记录"),"",()=>{managing=true;selected.Clear();selected.Add(id);Render();}));
        actions.AddRange(ProgressPage.Deletion(App,item,Render));
        return actions.ToArray();
    }
    private void Perform(string id,Row op)
    {
        if(ViewIfLoaded?.Window==null||!History().Any(t=>t.S("id")==id))return;
        op.Tap?.Invoke();
    }
    public override UIContextMenuConfiguration GetContextMenuConfiguration(UITableView tableView,NSIndexPath path,CGPoint point)
    {
        if(managing||tableView.CellAt(path) is not ChatBubbleCell {Id:{} id})return null!;
        return UIContextMenuConfiguration.Create(new NSString(id),null,_=>
            UIMenu.Create(MessageActions(id).Select(op=>{
                var action=UIAction.Create(op.Title,UIImage.GetSystemImage(op.Symbol),null,_=>Perform(id,op));
                if(op.Danger)action.Attributes=UIMenuElementAttributes.Destructive;
                return (UIMenuElement)action;
            }).ToArray()));
    }
    private void ShowActions(string id)
    {
        var anchor=TableView.VisibleCells.OfType<ChatBubbleCell>().FirstOrDefault(c=>c.Id==id)?.Bubble;
        if(anchor==null)return;
        var menu=UIAlertController.Create(null,null,UIAlertControllerStyle.ActionSheet);
        foreach(var op in MessageActions(id))
            menu.AddAction(UIAlertAction.Create(op.Title,op.Danger?UIAlertActionStyle.Destructive:UIAlertActionStyle.Default,async _=>{
                await Task.Delay(320);Perform(id,op);
            }));
        menu.AddAction(UIAlertAction.Create(L.T("取消"),UIAlertActionStyle.Cancel,null));
        if(menu.PopoverPresentationController is {} pop){pop.SourceView=anchor;pop.SourceRect=anchor.Bounds;}
        App.Presenter().PresentViewController(menu,true,null);
    }
    private JsonElement[] History()=>App.Tasks.Where(t=>t.S("conversationKey")==key).ToArray();
    internal void Manage()
    {
        var menu=UIAlertController.Create(L.T("会话操作"),null,UIAlertControllerStyle.Alert);
        menu.AddAction(UIAlertAction.Create(L.T("更新中心"),UIAlertActionStyle.Default,async _=>
        {
            await Task.Delay(350);if(ViewIfLoaded?.Window!=null)Push(new UpdatePage(App));
        }));
        menu.AddAction(UIAlertAction.Create(managing?L.T("结束多选"):L.T("选择记录"),UIAlertActionStyle.Default,_=>{managing=!managing;selected.Clear();Render();}));
        menu.AddAction(UIAlertAction.Create(L.T("清空本会话记录"),UIAlertActionStyle.Destructive,async _=>
        {
            string[] ids=History().Where(t=>t.Done()).Select(t=>t.S("id")).ToArray();
            await Task.Delay(400);
            ProgressPage.Delete(App,ids,()=>{managing=false;selected.Clear();Render();});
        }));
        menu.AddAction(UIAlertAction.Create(L.T("取消"),UIAlertActionStyle.Cancel,null));
        App.Presenter().PresentViewController(menu,true,null);
    }
    internal void Search()
    {
        var alert=UIAlertController.Create(L.T("查找聊天记录"),null,UIAlertControllerStyle.Alert);
        alert.AddTextField(f=>{f.Placeholder=L.T("消息或文件名");f.Text=query;});
        alert.AddAction(UIAlertAction.Create(L.T("取消"),UIAlertActionStyle.Cancel,null));
        alert.AddAction(UIAlertAction.Create(L.T("查找"),UIAlertActionStyle.Default,_=>{query=alert.TextFields![0].Text?.Trim()??"";Render();}));
        App.Presenter().PresentViewController(alert,true,null);
    }
    protected override IEnumerable<Group> Build()
    {
        if(key=="")yield break;
        var items=History();
        latest=items.FirstOrDefault().S("id");
        if(query!="")yield return new("",[new("xmark.circle",L.T("结束搜索"),query,()=>{query="";Render();Latest();})]);
        selected.IntersectWith(items.Where(t=>t.Done()).Select(t=>t.S("id")));
        if(managing)yield return new("",[selected.Count==0?new("",L.T("请选择已结束的记录")):
            new("trash",L.F($"删除选中的 {selected.Count} 条记录"),"",()=>ProgressPage.Delete(App,selected.ToArray(),()=>{managing=false;selected.Clear();Render();}),Danger:true)]);
        var rows=new List<Row>();
        foreach(var item in items.Reverse())
        {
            bool sent=item.S("direction")=="send",text=item.S("kind")=="text";
            string id=item.S("id");
            string title=text?item.S("chatText"):item.S("name");
            if(!title.Contains(query,StringComparison.OrdinalIgnoreCase))continue;
            string status=item.S("state") switch
            {
                "completed"=>sent?L.T("已送达"):"",
                "failed"=>L.T("发送失败"),
                "queued" or "connecting" or "transferring" when text=>L.T("发送中"),
                _=>item.Status()
            };
            if(!sent&&item.S("state")=="failed")status=L.T("接收失败");
            string detail=string.Join(" · ",new[]{text?"":Bytes(item.N("total")),item.When(),status}.Where(x=>x.Length>0));
            var first=item.Items("files").FirstOrDefault();
            rows.Add(new(text?"":ProgressPage.FileIcon(first),title,detail,()=>
            {
                if(!managing){ShowActions(id);return;}
                if(item.Done()&&!selected.Remove(id)&&selected.Count<500)selected.Add(id);
                Render();
            },Selected:selected.Contains(id),Sent:sent,ThumbnailTask:id,FileId:first.B("hasPreview")?first.S("id"):null,Failed:item.S("state")=="failed"));
        }
        if(rows.Count==0)rows.Add(new("bubble.left.and.bubble.right",query==""?L.T("开始对话"):L.T("没有搜索结果")));
        yield return new("",rows.ToArray());
    }
}
