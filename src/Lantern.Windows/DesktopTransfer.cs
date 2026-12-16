using L = Lantern.Core.UiText;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using static Lantern.Core.UiText;

namespace Lantern.Windows;
internal sealed partial class DesktopView
{
    readonly HashSet<string> targets=new();
    bool picking,sending,openingCode,manual;
    string code="",address="",port="",pairName="",lastPair="",invitation="";
    JsonElement Peer(string id)=>peers.FirstOrDefault(p=>p.S("id")==id);
    void Home()
    {
        var known=peers.Where(p=>p.B("trusted")).OrderByDescending(p=>p.B("online")).ToArray();
        var nearby=peers.Where(p=>!p.B("trusted")&&p.B("online")).ToArray();
        if(state.At("connection").B("needsConnection"))
            Part("wifi",true,()=>Box(Copy(T("请连接局域网"),T("打开 Wi-Fi 或连接热点")),tint));
        Part("choose",Settings.B("allowFileDrop"),()=>{
            var choose=Btn(T("选择文件"),()=>_=Choose(),"\uE710",true);
            var inbox=Btn(T("接收文件"),()=>_=OpenInbox(),"\uE8B7");
            choose.MinHeight=inbox.MinHeight=46;
            var label=Copy(T("发送文件"),Settings.B("allowFileDrop")?T("拖入窗口任意位置，再选择一个或多个发送对象。"):T("同一网络，文件轻松互传"),18);
            var top=Line(Avatar("\uE724"),label);
            var actions=Tiles(narrow&&font>1.15?1:2,choose,inbox);
            return Box(Col(top,MarginOf(actions,top:17)),tint,20,19,false);
        });
        var active=tasks.Where(t=>t.S("kind")!="text"&&!t.Done()).ToArray();
        if(active.Length>0)Part("live",(active.Length,active.Sum(t=>t.N("completed")),active.Sum(t=>t.N("total"))),()=>Box(Line(null,Copy(T("传输进度")+"  ·  "+active.Length,
            Bytes(active.Sum(t=>t.N("completed")))+" / "+Bytes(active.Sum(t=>t.N("total")))),Btn(T("查看进度"),OpenProgress,plain:true))));
        if(known.Length>0)
        {
            Section("known",F($"我的设备   {known.Count(p=>p.B("online"))} 台在线"),IconButton(T("刷新设备"),"\uE72C",RefreshDevices));
            foreach(var p in known)DeviceCard(p);
        }
        if(known.Length>0&&Settings.B("showDeviceSecurityHint"))
            Part("identity",true,()=>MarginOf(Txt(T("设备名称、IP 和设备标识用于寻找设备。每次传输仍须验证已保存的设备密钥，发现设备不等于通过认证。"),13,muted),left:4));
        if(nearby.Length>0||known.Length==0)
        {
            Section("near",T("附近设备"),Btn(T("配对新设备"),()=>Pair(default),"\uE710",plain:true));
            if(nearby.Length==0)Part("empty",true,()=>Box(Col(
                Copy(Settings.B("discoverable")?T("在同一网络的另一台设备上打开闪传"):T("设备发现已关闭")),
                MarginOf(Flow(Btn(T("刷新设备"),RefreshDevices,"\uE72C"),Btn(T("连接帮助"),()=>Go("guide"),plain:true)),top:9))));
            foreach(var p in nearby)DeviceCard(p);
        }
    }
    async Task OpenInbox()
    {
        string inbox=state.S("inbox");
        if(!Directory.Exists(inbox)){Toast(T("接收文件夹不存在"));return;}
        try{await Task.Run(()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){ArgumentList={inbox},UseShellExecute=false}));}
        catch(Exception e){Toast(L.Error(e.Message));}
    }
    void DeviceCard(JsonElement p)
    {
        string id=p.S("id"),conversation=p.S("conversationKey");
        Part("device-"+id,p.GetRawText(),()=>{
            bool trusted=p.B("trusted"),online=p.B("online");
            var info=Line(Avatar(DeviceIcon(p.S("platform")),online?accent:muted),
                Copy(p.S("name"),p.S("platform")+"   ·   "+p.S("connectionLabel")));
            var actions=trusted?Flow(
                IconButton(T("设备详情"),"\uE946",()=>Go("device",id)),
                IconButton(T("聊天"),"\uE8BD",()=>Go("chat",conversation)),
                online?Btn(T("发送"),()=>_=Choose(null,conversation),"\uE724"):
                    IconButton(T("重新连接"),"\uE72C",()=>Reconnect(p))):
                Flow(Btn(T("配对"),()=>Pair(p),"\uE72E"));
            return Box(narrow?Col(info,MarginOf(actions,top:8)):Line(null,info,actions),padding:14);
        });
    }
    void Device()
    {
        var p=Peer(key);
        if(!p.B("trusted")){Part("removed",true,()=>Txt(T("设备已移除")));return;}
        string id=p.S("id");
        Part("info",p.GetRawText(),()=>{
            var speed=Btn(T("双向测速"),()=>{Go("speed",id);Do(new{type="speed-test-start",peerId=id});},"\uE9D9");
            speed.IsEnabled=p.B("online");
            return Box(Col(Line(Avatar(DeviceIcon(p.S("platform"))),Copy(p.S("name"),p.S("platform")+"   ·   "+p.S("connectionLabel"))),
                MarginOf(Txt(T("设备标识")+"   "+p.S("fingerprint")+"\n"+T("配对日期")+"   "+p.S("pairedAt")+"\n"+"IP"+"   "+p.S("address"),13,muted),top:15),
                MarginOf(Flow(speed,Btn(T("重新连接"),()=>Reconnect(p)),Btn(T("聊天"),()=>Go("chat",p.S("conversationKey")))),top:14)));
        });
        Part("forget",id,()=>Flow(Btn(T("移除信任"),()=>Confirm(T("移除设备信任？"),T("将中止传输，下次连接需重新配对。"),T("移除信任"),
            async ()=>{if((await Run(new{type="forget",id})).B("ok"))Return();}),danger:true)));
    }
    void Reconnect(JsonElement p)
    {
        var ip=Input("IPv4",p.S("address"));var tcp=Input(T("传输端口"),p.S("port"));
        Sheet(T("重新连接"),Col(Copy(p.S("name"),T("使用已保存的设备密钥验证身份")),MarginOf(ip,top:13),MarginOf(tcp,top:8)),
            Btn(T("连接"),()=>{
                if(!int.TryParse(tcp.Text,out int number)||number is <1 or >65535){Toast(T("传输端口"));return;}
                Dismiss();Do(new{type="reconnect-device",id=p.S("id"),address=ip.Text.Trim(),port=number});
            },primary:true));
    }
    void Self()=>Sheet(T("本机信息"),Col(Copy(state.At("self").S("name"),state.S("address")+"   ·   "+state.S("port")),
        MarginOf(Copy(T("接收位置"),state.S("inbox")),top:14)),Btn(T("确定"),Dismiss,primary:true));
    void Pair(JsonElement peer,string? invite=null)
    {
        address=peer.S("address");port=peer.S("port");if(port=="")port="53319";
        pairName=peer.S("name");code="";manual=address!="";
        Go("pair",peer.S("id"));
        if(manual)Do(new{type="invite-pairing",id=key});else _=OpenCode(invite);
    }
    async Task OpenCode(string? invite=null)
    {
        if(openingCode)return;
        openingCode=true;
        try
        {
            var result=await Run(new{type="open-pairing",invitation=invite},false);
            if(route=="pair"&&!manual){code=result.S("code");Paint();}
        }
        finally{openingCode=false;}
    }
    void PairPage()
    {
        Part("pair",(code,manual,state.B("pairingBusy"),state.S("noticeKind")),()=>{
            var p=Col(Txt(pairName==""?state.At("self").S("name"):pairName,18,ink,true));
            if(state.B("pairingBusy"))p.Children.Add(MarginOf(Txt(T("正在验证匹配码，随后请在两端确认设备"),14,accent),top:12));
            else if(manual)
            {
                var ip=Input("IPv4",address);var tcp=Input(T("传输端口"),port);
                if(key=="")p.Children.Add(MarginOf(Tiles(2,Col(Txt(T("对方局域网地址"),13,muted),ip),Col(Txt(T("传输端口"),13,muted),tcp)),top:16));
                var pin=Input(T("8 位配对码"));pin.MaxLength=8;pin.FontSize=24;pin.FontFamily=new FontFamily("Consolas");
                pin.HorizontalContentAlignment=HorizontalAlignment.Center;pin.Loaded+=(_,_)=>{if(key!="")pin.Focus();};
                p.Children.Add(MarginOf(Txt(T("输入对方匹配码"),14,muted),top:18,bottom:8));p.Children.Add(pin);
                void Submit()
                {
                    if(pin.Text.Length!=8||!pin.Text.All(char.IsAsciiDigit)){Toast(T("8 位配对码"));return;}
                    if(!int.TryParse(tcp.Text,out int number)||number is <1 or >65535){Toast(T("传输端口"));return;}
                    Do(new{type="pair",address=ip.Text.Trim(),port=number,code=pin.Text,expectedId=key==""?null:key});
                }
                pin.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)Submit();};
                p.Children.Add(MarginOf(Btn(T("验证并配对"),Submit,primary:true),top:14));
                if(key=="")p.Children.Add(Btn(T("显示本机匹配码"),()=>{manual=false;Paint();_=OpenCode();},plain:true));
            }
            else
            {
                var digits=Tiles(8,(code.Length==8?code:"––––––––").Select(c=>{
                    var text=Txt(c.ToString(),20,accent,true);text.TextAlignment=TextAlignment.Center;
                    return (FrameworkElement)Box(text,tint,3,8,false);
                }).ToArray());
                p.Children.Add(MarginOf(Txt(T("本机匹配码"),14,muted),top:16,bottom:8));p.Children.Add(digits);
                p.Children.Add(MarginOf(Txt(state.S("address")+"  ·  "+state.S("port"),14,muted),top:12));
                p.Children.Add(MarginOf(Flow(Btn(T("重新生成匹配码"),()=>_=OpenCode(),"\uE72C"),
                    Btn(T("输入对方匹配码"),()=>{manual=true;code="";Do(new{type="close-pairing"});Paint();},plain:true)),top:14));
            }
            p.Children.Add(MarginOf(Txt(T("请确认双方显示的核对码相同。"),13,muted),top:9));
            var card=Box(p);card.MaxWidth=540;return card;
        });
    }
    async Task Choose(string[]? paths=null,string preferred="",bool append=false)
    {
        if(picking||sending||!shell.IsEnabled)return;
        if(!peers.Any(p=>p.B("trusted"))){Pair(default);return;}
        picking=true;
        try
        {
            var result=await files(paths,append);
            if(!result.B("ok")||result.Items("selection").Length==0)return;
            if(!shell.IsEnabled){Toast(T("请重新选择文件"));return;}
            if(!append)targets.Clear();
            var target=peers.FirstOrDefault(p=>p.B("trusted")&&p.S("conversationKey")==preferred);
            if(preferred!=""&&target.B("online"))targets.Add(target.S("id"));
            selection=result;
            if(route=="send")Paint();else Go("send");
            _=Run(new{type="refresh-devices"},false);
        }
        catch(Exception ex){Toast(L.Error(ex.Message));}
        finally{picking=false;}
    }
    async Task Retry(string id)
    {
        if(picking)return;picking=true;
        try
        {
            var result=await Run(new{type="prepare-retry",id});
            if(!result.B("ok")||!shell.IsEnabled)return;
            selection=result;targets.Clear();if(Peer(result.S("peerId")).B("online"))targets.Add(result.S("peerId"));Go("send");
        }
        finally{picking=false;}
    }
    Button? sendButton;
    void SendPage()
    {
        targets.RemoveWhere(id=>!Peer(id).B("online")||!Peer(id).B("trusted"));
        var items=selection.Items("selection");
        Section("targets",T("选择接收设备"),Btn(T("刷新设备"),RefreshDevices,"\uE72C",plain:true));
        foreach(var p in peers.Where(p=>p.B("trusted")).OrderByDescending(p=>p.B("online")))
        {
            string id=p.S("id");
            Part("target"+id,(p.GetRawText(),targets.Contains(id)),()=>{
                var check=CheckControl(p.S("name"),targets.Contains(id));
                check.IsEnabled=p.B("online");check.Opacity=check.IsEnabled?1:.7;
                var mark=(FrameworkElement)check.Content;check.Content=null;
                check.Content=Line(mark,MarginOf(
                    Line(Avatar(DeviceIcon(p.S("platform"))),Copy(p.S("name"),p.S("connectionLabel"))),left:12));
                check.Click+=(_,_)=>{
                    if(check.IsChecked==true&&targets.Count<16)targets.Add(id);else{targets.Remove(id);check.IsChecked=false;}
                    UpdateSend();
                };
                return Box(check);
            });
        }
        if(!peers.Any(p=>p.B("trusted")&&p.B("online")))Part("offline",true,()=>Txt(T("请选择在线且已配对的设备"),14,muted));
        Section("batch",T("待发送文件")+"  ·  "+items.Length+"  ·  "+Bytes(items.Sum(f=>f.N("size"))),Btn(T("添加文件"),()=>_=Choose(null,"",true),"\uE710",plain:true));
        foreach(var f in items.Take(limit))Part("pick"+f.S("id"),selection.S("selectionId"),()=>FileRow(default,f,true));
        More(items.Length);UpdateSend();
    }
    void UpdateSend()
    {
        if(sendButton==null)return;
        sendButton.Content=Txt(T("确认发送")+"   ·   "+targets.Count,14,onAccent,true);
        sendButton.IsEnabled=!sending&&targets.Count>0;
    }
    async Task Send()
    {
        if(sending||picking||targets.Count==0)return;
        sending=true;UpdateSend();
        var request=new{type="send",selectionId=selection.S("selectionId"),peerIds=targets.ToArray()};
        try{if((await Run(request)).B("ok")&&route=="send")Go("progress");}
        finally{sending=false;UpdateSend();}
    }
    void Speed()
    {
        var data=state.At("speedTest");
        Part("test",data.ToString(),()=>{
            var actions=Flow();
            if(data.S("phase") is "connecting" or "negotiating" or "upload" or "download")
                actions.Children.Add(Btn(T("停止"),()=>Do(new{type="speed-test-cancel",id=data.S("id")})));
            else actions.Children.Add(Btn(T("重新测试"),()=>Do(new{type="speed-test-start",peerId=key}),primary:true));
            FrameworkElement Rate(string label,string id)=>Box(Copy(label,Bytes(data.At(id).N("bytesPerSecond") is >0?data.At(id).N("bytesPerSecond"):data.S("phase")==id?data.N("currentSpeed"):0)+"/s"),tint);
            return Box(Col(Copy(data.S("peerName"),data.S("message"),18),MarginOf(Tiles(narrow?1:2,Rate(T("本机发送到对方"),"upload"),Rate(T("对方发送到本机"),"download")),top:16,bottom:16),actions));
        });
    }
}
