using L = Lantern.Core.UiText;
using Foundation;
using Lantern.AppLogic;
using System.Text.Json;
using UIKit;
using static Lantern.iOS.Values;

namespace Lantern.iOS;

internal sealed class HomePage(LanternTabs app):NativeList(app,L.T("传输中心"))
{
    protected override bool UpdateButton=>true;
    protected override bool Refreshable=>true;
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        TableView.SeparatorStyle=UITableViewCellSeparatorStyle.None;
        TableView.SectionHeaderTopPadding=0;
    }
    private bool Devices(nint section)=>RowAt(NSIndexPath.FromRowSection(0,section)).HomePeer!=null;
    public override System.Runtime.InteropServices.NFloat GetHeightForFooter(UITableView tableView,nint section)=>1;
    public override System.Runtime.InteropServices.NFloat GetHeightForHeader(UITableView tableView,nint section)=>
        Devices(section)?54:section==0?12:string.IsNullOrEmpty(TitleForHeader(tableView,section))?9:42;
    public override UIView GetViewForHeader(UITableView tableView,nint section)
    {
        bool known=Devices(section);
        var title=known?L.T("我的设备"):TitleForHeader(tableView,section);
        if(string.IsNullOrEmpty(title))return new UIView();
        var label=new UILabel{Text=title,Font=UIFont.SystemFontOfSize(16*App.FontScale,UIFontWeight.Semibold),
            TextColor=UIColor.Label,AdjustsFontSizeToFitWidth=true,MinimumScaleFactor=.72f};
        var stack=new UIStackView{Axis=UILayoutConstraintAxis.Horizontal,Alignment=UIStackViewAlignment.Center,
            LayoutMarginsRelativeArrangement=true,LayoutMargins=new UIEdgeInsets(5,4,0,0),Spacing=6};
        stack.AddArrangedSubview(label);
        if(known)
        {
            var count=new UILabel{Text=App.Peers.Count(p=>p.B("trusted")&&p.B("online"))+" "+L.T("台在线"),
                Font=UIFont.SystemFontOfSize(13),TextColor=UIColor.SecondaryLabel,TextAlignment=UITextAlignment.Right};
            count.SetContentCompressionResistancePriority(800,UILayoutConstraintAxis.Horizontal);
            var refresh=new UIButton(UIButtonType.System){AccessibilityLabel=L.T("刷新设备")};
            refresh.SetImage(UIImage.GetSystemImage("arrow.clockwise"),UIControlState.Normal);
            refresh.WidthAnchor.ConstraintEqualTo(44).Active=refresh.HeightAnchor.ConstraintEqualTo(44).Active=true;
            refresh.TouchUpInside+=async (_,_)=>{
                refresh.Enabled=false;
                try{await App.Call(new{type="refresh-devices"});}finally{refresh.Enabled=true;}
            };
            stack.AddArrangedSubview(count);stack.AddArrangedSubview(refresh);
        }
        return stack;
    }
    public override UITableViewCell GetCell(UITableView tableView,NSIndexPath indexPath)
    {
        var row=RowAt(indexPath);
        if(row.Symbol=="send-receive")
        {
            var card=tableView.DequeueReusableCell("send-card") as SendCard??new SendCard(App,()=>Push(new ReceivedPage(App)));
            card.StyleCard(App,tableView.Bounds.Width);
            return card;
        }
        var cell=base.GetCell(tableView,indexPath);
        if(row.HomePeer is {} key)
        {
            var device=App.Peers.FirstOrDefault(p=>p.S("conversationKey")==key&&p.B("trusted"));
            cell.AccessoryView=new HomeActions(row.Title,device.B("online"),()=>App.Conversation(key),()=>
            {
                var peer=App.Peers.FirstOrDefault(p=>p.S("conversationKey")==key&&p.B("trusted"));
                if(!peer.B("trusted")){App.Message(L.T("设备已移除"),L.T("请重新配对。"));return;}
                if(peer.B("online"))_=SendPage.Pick(App,key);else PairPage.Reconnect(App,peer);
            });
        }
        return cell;
    }
    protected override void ConfigureRow(Row row,UIListContentConfiguration content,UIBackgroundConfiguration background)
    {
        content.TextProperties.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(16*App.FontScale,
            row.HomePeer==null?UIFontWeight.Regular:UIFontWeight.Medium));
        content.SecondaryTextProperties.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(13*App.FontScale));
        content.ImageProperties.MaximumSize=new CoreGraphics.CGSize(23,23);
        content.ImageProperties.ReservedLayoutSize=new CoreGraphics.CGSize(26,23);
        content.ImageToTextPadding=11;
        content.TextToSecondaryTextVerticalPadding=3;
        background.BackgroundInsets=new NSDirectionalEdgeInsets(4,0,4,0);
        background.CornerRadius=17;
        if(row.HomePeer!=null)
        {
            content.TextProperties.Color=UIColor.Label;
            content.TextProperties.NumberOfLines=2;
            content.TextProperties.LineBreakMode=UILineBreakMode.TailTruncation;
            content.DirectionalLayoutMargins=new NSDirectionalEdgeInsets(16*App.Scale,14,16*App.Scale,6);
        }
    }
    protected override void Buttons()
    {
        NavigationItem.LeftBarButtonItem=Button("info.circle",L.T("本机信息"),App.PresentDeviceInfo);
        NavigationItem.RightBarButtonItems=[Button("plus",L.T("配对新设备"),()=>Pair(default)),Updates()];
    }
    private void Pair(JsonElement device)=>App.Sheet(new PairPage(App,device));
    protected override IEnumerable<Group> Build()
    {
        var peers=App.Peers;
        var known=peers.Where(p=>p.B("trusted")).ToArray();
        var nearby=peers.Where(p=>!p.B("trusted")&&p.B("online")).ToArray();
        yield return new("",[new("send-receive",L.T("选择文件"))]);
        var jobs=App.Tasks.Where(t=>t.S("kind")!="text"&&!t.Done()).ToArray();
        if(jobs.Length!=0)
            yield return new("",[new("arrow.up.arrow.down.circle.fill",L.F($"{jobs.Length} 个传输任务"),
                $"{Bytes(jobs.Sum(t=>t.N("completed")))} / {Bytes(jobs.Sum(t=>t.N("total")))}   ·   {Bytes(jobs.Sum(t=>t.N("speed")))}/s",()=>App.Select(1))]);
        if(known.Length>0)
        {
            var rows=known.OrderByDescending(p=>p.B("online")).Select(p=>new Row(p.Device(),p.S("name"),p.S("platform")+" · "+p.S("connectionLabel"),
                ()=>Push(new PeerPage(App,p)),Color:p.B("online")?App.Accent:UIColor.SecondaryLabel,Direct:true,HomePeer:p.S("conversationKey"))).ToArray();
            yield return new(L.F($"我的设备   {known.Count(p=>p.B("online"))} 台在线"),rows);
        }
        var found=nearby.Select(p=>{
            var label=LocalServiceIdentity.NearbyLabel(p.S("name"),p.S("platform"),p.S("id"));
            return new Row(p.Device(),label.Title,label.Detail,()=>Pair(p));
        }).ToList();
        if(!Settings.B("discoverable"))
            found.Add(new("antenna.radiowaves.left.and.right.slash",L.T("设备发现已关闭"),L.T("前往设置开启局域网发现"),()=>App.Select(3)));
        if(known.Length==0)
        {
            found.Add(new("plus.circle",L.T("配对新设备"),nearby.Length==0&&Settings.B("discoverable")?
                L.T("在同一网络的另一台设备上打开闪传"):L.T("查看配对码或手动连接"),()=>Pair(default)));
            found.Add(new("questionmark.circle",L.T("连接帮助"),"",()=>App.Sheet(new WelcomePage(App,true,true))));
        }
        if(found.Count>0)yield return new(L.T("附近设备"),found.ToArray());
    }
}

internal sealed class PeerPage(LanternTabs app,JsonElement original):NativeList(app,original.S("name"))
{
    protected override bool Refreshable=>true;
    protected override IEnumerable<Group> Build()
    {
        var peer=App.Peers.FirstOrDefault(x=>x.S("conversationKey")==original.S("conversationKey"));
        if(!peer.B("trusted")){yield return new("",[new("lock.slash",L.T("此设备的配对关系已失效"))]);yield break;}
        string id=peer.S("id"),key=peer.S("conversationKey");
        bool online=peer.B("online");
        yield return new("",[new(peer.Device(),peer.S("name"),peer.S("platform")+"  ·  "+peer.S("connectionLabel"),Hero:true),
            new("bubble.left.and.bubble.right",L.T("聊天与记录"),"",()=>App.Conversation(key)),
            new("paperplane",L.T("发送文件"),online?"":L.T("当前离线"),online?()=>_=SendPage.Pick(App,key):null),
            new("speedometer",L.T("双向测速"),L.T("测试上传与下载速度"),online?()=>Push(new SpeedPage(App,peer)):null)]);
        yield return new(L.T("连接信息"),[new("wifi",L.T("局域网地址"),peer.S("address") is {Length:>0} addr?addr+" : "+peer.S("port"):L.T("等待设备上线")),
            new("checkmark.shield",L.T("配对时间"),peer.S("pairedAt")),
            new("link",L.T("手动重新连接"),"",()=>PairPage.Reconnect(App,peer))]);
        yield return new("",[new("person.crop.circle.badge.minus",L.T("取消配对"),"",()=>Confirm(L.T("取消配对？"),L.T("将中止与该设备的传输并撤销信任，聊天记录会保留。"),L.T("取消配对"),
            async ()=>{if((await App.Call(new{type="forget",id})).B("ok"))NavigationController?.PopViewController(true);}),Danger:true)]);
    }
}

internal sealed class PairPage(LanternTabs app,JsonElement device,string? invitation=null):NativeList(app,device.S("address")==""?L.T("配对设备"):L.T("配对请求"))
{
    internal bool Known=>device.S("address")!="";
    private bool started,expired,closing,consumed,manual,details,performed;
    private PairEntryCell? entry;
    private bool Waiting=>State.B("pairingBusy")||State.Items("pairingRequests").Length>0;
    private async void Submit(string address,int port,string code)
    {
        if(closing||Waiting)return;
        if(Known&&device.S("id")==""){entry?.Reset();App.Message(L.T("设备已失效"),L.T("请刷新后重新选择设备。"));return;}
        performed=true;
        var result=await App.Call(new{type="pair",address,port,code,expectedId=device.S("id")});
        if(!result.B("ok"))performed=false;
        if(!closing)entry?.Reset();
    }
    private async void Switch(bool entering)
    {
        if(Waiting||closing)return;
        View?.EndEditing(true);
        entry?.Reset();entry=null;
        manual=entering;
        performed=details=false;
        if(entering)await App.Call(new{type="close-pairing"});
        else await NewCode();
        if(closing)return;
        Title=entering?L.T("手动配对"):L.T("配对设备");
        Render();TableView.LayoutIfNeeded();
        if(entering)entry?.Focus();
    }
    internal void Finish()=>closing=true;
    protected override bool ShowDisclosure=>false;
    public override UITableViewCell GetCell(UITableView tableView,NSIndexPath indexPath)
    {
        if(RowAt(indexPath).Symbol=="pair-entry")
            return entry??=new PairEntryCell(App,LocalServiceIdentity.NearbyLabel(device.S("name"),device.S("platform"),device.S("id")).Title,device.S("address"),(int)device.N("port"),Submit);
        var pair=State.At("pairCode");
        string code=pair.S("code");
        if(RowAt(indexPath).Symbol=="key.fill"&&code.Length==8&&!State.B("pairingBusy")&&State.Items("pairingRequests").Length==0)
        {
            var cell=tableView.DequeueReusableCell("digits") as PairCodeCell??new PairCodeCell();
            cell.Display(App,code,DateTimeOffset.TryParse(pair.S("expires"),out var end)?L.F($"有效至 {end.ToLocalTime():HH:mm:ss}"):L.T("仅本次有效"));
            return cell;
        }
        return base.GetCell(tableView,indexPath);
    }
    protected override bool ShowClose=>true;
    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        if(started||!string.IsNullOrEmpty(device.S("address")))return;
        started=true;
        _=NewCode();
    }
    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if(started)return;
        started=true;
        if(device.S("id")!="")_=App.Call(new{type="invite-pairing",id=device.S("id")},false);
        TableView.LayoutIfNeeded();entry?.Focus();
    }
    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        if(!closing&&(NavigationController?.IsBeingDismissed==true||View?.Window==null&&PresentedViewController==null))Cancel();
    }
    private void Cancel()
    {
        closing=true;
        _=App.Call(new{type="close-pairing"});
    }
    protected override void Close(){Cancel();base.Close();}
    private async Task NewCode()
    {
        expired=false;
        var token=consumed?null:invitation;
        consumed=true;
        var result=await App.Call(new{type="open-pairing",invitation=token});
        if(!closing&&result.B("ok"))Render();
    }
    internal static void Reconnect(LanternTabs app,JsonElement peer)
    {
        var owner=app.Presenter();
        if(owner is UIAlertController)return;
        var prompt=UIAlertController.Create(L.T("重新连接"),
            peer.S("name") is {Length:>0} name?name:L.T("填写另一台设备上显示的局域网地址和端口。"),UIAlertControllerStyle.Alert);
        prompt.AddTextField(f=>{f.Placeholder=L.T("局域网地址");f.Text=peer.S("address");f.KeyboardType=UIKeyboardType.NumbersAndPunctuation;});
        prompt.AddTextField(f=>{f.Placeholder=L.T("端口");f.Text=peer.N("port")>0?peer.S("port"):"53319";f.KeyboardType=UIKeyboardType.NumberPad;});
        prompt.AddAction(UIAlertAction.Create(L.T("取消"),UIAlertActionStyle.Cancel,null));
        prompt.AddAction(UIAlertAction.Create(L.T("连接"),UIAlertActionStyle.Default,async _=>
        {
            var fields=prompt.TextFields!;
            string address=fields[0].Text?.Trim()??"";
            int.TryParse(fields[1].Text,out int port);
            await Task.Delay(400);
            await app.Call(new{type="reconnect-device",id=peer.S("id"),address,port});
        }));
        owner.PresentViewController(prompt,true,null);
    }
    protected override IEnumerable<Group> Build()
    {
        var pair=State.At("pairCode");
        string code=pair.S("code");
        if(Waiting)
        {
            entry?.Reset();
            yield return new("",[new("lock.shield",L.T("正在验证设备"),L.T("请在两台设备上核对并确认验证码。"),Hero:true)]);
            yield break;
        }
        if(Known||manual)
        {
            string message=performed&&State.S("noticeKind")=="pair-failed"?L.T("未能配对，请核对对方的新配对码后重试。"):"";
            yield return new("",[new("pair-entry","")],message);
            if(manual)yield return new("",[new("qrcode",L.T("显示本机配对码"),"",()=>Switch(false))]);
            yield break;
        }
        if(code.Length==8)
        {
            expired=true;
            yield return new(L.T("本机配对码"),[new("key.fill",code,"",Hero:true)]);
        }
        var actions=new List<Row>();
        if(invitation==null)actions.Add(new("keyboard",L.T("手动连接"),"",()=>Switch(true)));
        actions.Add(new("arrow.clockwise",L.T("重新生成配对码"),expired&&code==""?L.T("之前的配对码已失效"):"",()=>_=NewCode()));
        if(invitation==null)actions.Add(new("wifi",details?L.T("收起连接信息"):L.T("本机连接信息"),details?State.S("address")+"  ·  "+State.S("port"):"",()=>{details=!details;Render();}));
        yield return new("",actions.ToArray(),L.T("仅向可信设备提供配对码，随后请在两端确认。"));
    }
}

internal sealed class SendPage(LanternTabs app,JsonElement result,string preferred)
    :NativeList(app,L.T("确认发送"))
{
    private readonly HashSet<string> selected=preferred.Length==0?[]:[preferred];
    private bool busy;
    protected override bool ShowDisclosure=>false;
    protected override bool Refreshable=>true;
    protected override bool ShowClose=>true;
    private static bool picking;
    internal static async Task Pick(LanternTabs app,string key="",string retry="")
    {
        if(picking||app.State.ValueKind!=JsonValueKind.Object)return;
        if(retry==""&&!app.Peers.Any(p=>p.B("trusted")))
        {
            app.Sheet(new PairPage(app,default));
            return;
        }
        picking=true;
        try
        {
            IReadOnlyList<PickedFile>? files=null;
            JsonElement result;
            if(retry!="")result=await app.Call(new{type="prepare-retry",id=retry});
            else
            {
                files=await app.Host.PickAsync();
                if(files.Count==0)return;
                result=app.SelectedFiles(files);
            }
            if(result.Items("selection").Length==0)return;
            for(int i=0;i<25&&app.Presenter() is UIDocumentPickerViewController;i++)await Task.Delay(80);
            app.Sheet(new SendConfirmation(app,result,key,files));
            await app.Call(new{type="refresh-devices"});
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){app.Message(L.T("无法选择文件"),L.T("请检查文件是否已下载到本机，或重新选择。"));}
        finally{picking=false;}
    }
    protected override void Buttons()
    {
        var nav=ParentViewController!.NavigationItem;
        nav.LeftBarButtonItem=new UIBarButtonItem(UIBarButtonSystemItem.Close,(_,_)=>Close()){AccessibilityLabel=L.T("关闭")};
        nav.RightBarButtonItem=new UIBarButtonItem(L.T("发送"),UIBarButtonItemStyle.Done,(_,_)=>Send());
    }
    private async void Send()
    {
        if(busy)return;
        string[] ids=Recipients();
        if(ids.Length==0||ids.Length!=selected.Count){App.Message(L.T("请选择在线设备"),L.T("部分设备已离线或配对关系已更改，请重新确认。"));return;}
        busy=true;Render();
        var sent=await App.Call(new{type="send",peerIds=ids,selectionId=result.S("selectionId")});
        busy=false;
        if(sent.B("ok"))DismissViewController(true,()=>
        {
            if(preferred!=""&&selected.Count==1&&selected.Contains(preferred)&&App.SelectedViewController is UINavigationController {TopViewController:ChatView chat}
                &&chat.Log.ActiveKey==preferred)chat.Log.Latest();
            else App.Select(1);
        });
        else Render();
    }
    private string[] Recipients()=>App.Peers.Where(p=>p.B("trusted")&&p.B("online")&&selected.Contains(p.S("conversationKey"))).Select(p=>p.S("id")).ToArray();
    protected override IEnumerable<Group> Build()
    {
        var peers=App.Peers.Where(p=>p.B("trusted")).ToArray();
        selected.RemoveWhere(k=>!peers.Any(p=>p.S("conversationKey")==k));
        bool stale=selected.Count!=Recipients().Length;
        if(ParentViewController is not SendConfirmation form)yield break;
        var nav=form.NavigationItem;
        nav.RightBarButtonItem!.Enabled=!busy&&selected.Count>0&&!stale;
        nav.RightBarButtonItem.Title=busy?L.T("发送中…"):selected.Count>0?L.F($"发送 ({selected.Count})"):L.T("发送");
        nav.LeftBarButtonItem!.Enabled=!busy;
        form.Files.Enabled=!busy;
        form.ModalInPresentation=busy;
        var targets=peers.Select(p=>
        {
            var key=p.S("conversationKey");
            bool online=p.B("online");
            bool picked=selected.Contains(key);
            return new Row(p.Device(),p.S("name"),p.S("platform")+" · "+p.S("connectionLabel"),!online&&!picked?null:()=>
            {
                if(busy)return;
                if(!selected.Remove(key)&&online)
                {
                    if(selected.Count>=App.State.N("sendTargetLimit")){App.Message(L.T("已达选择上限"),L.T("请减少接收设备后再试。"));return;}
                    selected.Add(key);
                }
                Render();
            },Selected:picked,Color:online?null:UIColor.SecondaryLabel);
        }).ToList();
        targets.Insert(0,new("arrow.clockwise",L.T("刷新设备"),"",busy?null:RefreshPeers,Color:App.Accent,Direct:true));
        if(peers.Length==0)targets.Add(new("",L.T("没有已配对的设备"),L.T("请返回传输中心配对后再发送。")));
        yield return new(L.T("选择接收设备"),targets.ToArray(),stale?L.T("已选设备暂不可用，请取消勾选或等待重新连接。"):L.T("可选择多台在线设备。"));
    }
}

internal sealed class SendConfirmation(LanternTabs app,JsonElement result,string preferred,IReadOnlyList<PickedFile>? originals):UIViewController
{
    internal readonly UIButton Files=new(UIButtonType.System){TranslatesAutoresizingMaskIntoConstraints=false};
    internal readonly SendPage Targets=new(app,result,preferred);
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Title=L.T("确认发送");
        NavigationItem.BackButtonDisplayMode=UINavigationItemBackButtonDisplayMode.Minimal;
        var root=View!;
        root.BackgroundColor=UIColor.SystemGroupedBackground;
        AddChildViewController(Targets);
        var list=Targets.View!;
        list.TranslatesAutoresizingMaskIntoConstraints=false;
        root.AddSubview(list);
        Targets.DidMoveToParentViewController(this);
        SetContentScrollView(Targets.TableView,NSDirectionalRectEdge.Top);
        var files=result.Items("selection");
        var config=UIButtonConfiguration.TintedButtonConfiguration;
        config.Title=L.F($"待发送  ·  {files.Length} 个文件  ·  {Bytes(files.Sum(f=>f.N("size")))}");
        config.Subtitle=files.FirstOrDefault().S("name")+(files.Length>1?L.T(" 等"):"");
        config.TitleLineBreakMode=UILineBreakMode.TailTruncation;
        config.SubtitleLineBreakMode=UILineBreakMode.MiddleTruncation;
        config.Image=UIImage.GetSystemImage("chevron.forward");
        config.ImagePlacement=NSDirectionalRectEdge.Trailing;
        config.ImagePadding=10;config.TitlePadding=4;
        config.TitleAlignment=UIButtonConfigurationTitleAlignment.Leading;
        config.CornerStyle=UIButtonConfigurationCornerStyle.Large;
        config.ContentInsets=new NSDirectionalEdgeInsets(12,16,12,16);
        Files.Configuration=config;
        Files.HorizontalAlignment=UIControlContentHorizontalAlignment.Fill;
        Files.AccessibilityHint=L.T("查看待发送文件");
        Files.TouchUpInside+=(_,_)=>NavigationController?.PushViewController(new PendingFiles(app,result,originals),true);
        root.AddSubview(Files);
        var safe=root.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints([list.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            list.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),list.TopAnchor.ConstraintEqualTo(root.TopAnchor),
            list.BottomAnchor.ConstraintEqualTo(Files.TopAnchor,-8),
            Files.LeadingAnchor.ConstraintEqualTo(safe.LeadingAnchor,20),Files.TrailingAnchor.ConstraintEqualTo(safe.TrailingAnchor,-20),
            Files.BottomAnchor.ConstraintEqualTo(safe.BottomAnchor,-12),Files.HeightAnchor.ConstraintGreaterThanOrEqualTo(60)]);
    }
}

internal sealed class PendingFiles(LanternTabs app,JsonElement result,IReadOnlyList<PickedFile>? originals):NativeList(app,L.T("待发送文件"))
{
    protected override IEnumerable<Group> Build()
    {
        var files=result.Items("selection");
        yield return new(L.F($"{files.Length} 个文件   ·   {Bytes(files.Sum(f=>f.N("size")))}"),files.Select((f,i)=>
        {
            string? path=originals!=null&&i<originals.Count?originals[i].LocalPath:null;
            return new Row(ProgressPage.FileIcon(f),f.S("name"),Bytes(f.N("size")),path==null?null:()=>_=App.CallPreview(path),
                Thumbnail:Settings.B("thumbnails")?f.S("preview"):null);
        }).ToArray());
    }
}

internal sealed class SpeedPage(LanternTabs app,JsonElement peer):NativeList(app,L.T("双向测速"))
{
    private bool started,starting,left;
    private string session="";
    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if(!started){started=true;Start();}
    }
    private async void Start()
    {
        if(starting||left)return;
        starting=true;
        var result=await App.Call(new{type="speed-test-start",peerId=peer.S("id")});
        starting=false;
        if(result.B("ok"))session=result.S("id");
        if(left)Stop();else Render();
    }
    private void Stop()
    {
        if(session!=""&&State.At("speedTest").S("id")==session&&
            State.At("speedTest").S("phase") is "upload" or "download" or "connecting" or "negotiating")
            _=App.Call(new{type="speed-test-cancel",id=session});
    }
    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        if(IsMovingFromParentViewController||NavigationController==null){left=true;Stop();}
    }
    protected override IEnumerable<Group> Build()
    {
        var s=State.At("speedTest");
        if(s.S("peerId")!=peer.S("id"))s=default;
        bool active=s.S("phase") is "upload" or "download" or "negotiating" or "connecting";
        string Rate(string key)=>s.At(key).B("verified")?Bytes(s.At(key).N("bytesPerSecond"))+"/s":"—";
        yield return new("",[new("speedometer",peer.S("name"),s.S("message"),Hero:true),
            new("arrow.up.circle",L.T("本机 → 对方"),Rate("upload")),new("arrow.down.circle",L.T("对方 → 本机"),Rate("download"))]);
        if(active)yield return new("",[new("waveform",Bytes(s.N("currentSpeed"))+"/s",Bytes(s.N("currentBytes")),Progress:s.N("progress")),
            new("stop.circle",L.T("停止测速"),"",()=>_=App.Call(new{type="speed-test-cancel",id=s.S("id")}))]);
        else if(!starting)yield return new("",[new("arrow.clockwise",L.T("重新测速"),"",Start,Direct:true)]);
    }
}
