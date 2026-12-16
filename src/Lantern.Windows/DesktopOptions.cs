using L = Lantern.Core.UiText;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Lantern.Core.UiText;

namespace Lantern.Windows;
internal sealed partial class DesktopView
{
    Action? onDismiss;
    string popup="";
    string offered="";
    void Sheet(string title,FrameworkElement content,FrameworkElement actions,Action? cancel=null,string token="")
    {
        if(!shell.IsEnabled)return;
        CloseChoices(true);popup=token;onDismiss=cancel;
        var close=IconButton(T("关闭"),"\uE711",Dismiss);
        var top=Line(null,Txt(title,18,ink,true),close);
        var panel=new DockPanel();
        DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        actions.HorizontalAlignment=HorizontalAlignment.Right;
        DockPanel.SetDock(actions,Dock.Bottom);panel.Children.Add(MarginOf(actions,top:15));
        panel.Children.Add(Scroller(MarginOf(content,top:13)));
        var box=Box(panel,padding:22,radius:20);
        box.VerticalAlignment=VerticalAlignment.Center;box.MaxWidth=600;box.Margin=new Thickness(26);
        overlay.Children.Clear();overlay.Children.Add(box);
        shell.IsEnabled=false;overlay.Visibility=Visibility.Visible;
        close.Focus();Enter(box,12);
    }
    void Hide()
    {
        onDismiss=null;popup="";overlay.Visibility=Visibility.Collapsed;overlay.Children.Clear();shell.IsEnabled=true;
    }
    void Dismiss(){var cancel=onDismiss;Hide();cancel?.Invoke();}
    void Info(string title,string text)=>Sheet(title,Txt(text),Btn(T("确定"),Dismiss,primary:true));
    void Confirm(string title,string detail,string label,Func<Task> yes)
    {
        Sheet(title,Txt(detail),Flow(Btn(T("取消"),Dismiss),Btn(label,async ()=>{
            Hide();
            try{await yes();}
            catch(Exception e){Toast(L.Error(e.Message));}
        },danger:true)));
    }
    void Prompts()
    {
        var challenge=state.Items("pairingRequests").FirstOrDefault(e=>!e.B("answered"));
        var incoming=state.Items("pending").FirstOrDefault();
        string pair=challenge.S("id"),file=incoming.S("id");
        if(pendingPrompt!=""&&pair!=pendingPrompt&&file!=pendingPrompt)pendingPrompt="";
        if(popup!=""&&popup!=pair&&popup!=file)Hide();
        if(!shell.IsEnabled)return;
        if(pair!=""||file!="")
        {
            bool pairing=pair!="";
            string id=pairing?pair:file;
            if(pendingPrompt==id)return;
            void Decide(bool accept)
            {
                pendingPrompt=id;Hide();
                Do(new{type=pairing?"pair-decision":"decision",id,accept});
            }
            var body=pairing?Col(Copy(challenge.At("peer").S("name"),T("请确认双方显示的核对码相同。")),
                    MarginOf(Txt(challenge.S("verificationCode"),25,accent,true),top:15)):
                Col(Copy(incoming.S("peer"),incoming.S("count")+"  ·  "+Bytes(incoming.N("total"))),MarginOf(Txt(state.S("inbox"),13,muted),top:9));
            Sheet(pairing?T("确认配对"):T("接收文件？"),body,
                Flow(Btn(T("拒绝"),()=>Decide(false)),Btn(pairing?T("确认配对"):T("接收"),()=>Decide(true),primary:true)),
                ()=>Decide(false),id);return;
        }
        var success=state.At("pairSuccess");
        if(success.S("id") is {Length:>0} value&&value!=lastPair)
        {
            lastPair=value;
            if(route=="pair")Go("transfer");
            Info(T("双方已确认配对"),success.S("name"));return;
        }
        if(state.S("pairInvitation") is {Length:>0} token&&invitation!=token&&route!="pair"&&route!="send")
        {invitation=token;Pair(default,token);return;}
        if(state.S("notice") is {Length:>0} note&&note!=lastNotice)
        {
            lastNotice=note;
            if(state.S("noticeKind")!="paired")Toast(note);
        }
        var release=state.At("releaseNotes");
        if(release.B("showOnStartup")&&offered=="")
        {
            offered=release.S("version");Info(T("更新日志"),release.S("notes"));Do(new{type="release-seen"});return;
        }
        var ota=state.At("ota");
        if(ota.S("phase")=="available"&&route!="updates"&&ota.At("release").S("version") is {Length:>0} version&&version!=offered)
        {
            offered=version;var data=ota.At("release");
            Sheet(T("发现新版本"),Copy("Lantern "+version+"   ·   "+Bytes(data.N("size"))+"   ·   "+UpdateDisplay.SourceName(data.S("source")),data.S("notes")),
                Flow(Btn(T("稍后"),Dismiss),Btn(T("查看更新"),()=>{Dismiss();Go("updates");},primary:true)));
        }
    }
    FrameworkElement Setting(string title,FrameworkElement action,string detail="")
    {
        var label=Copy(title,detail,14);
        bool stack=narrow&&action is WrapPanel||contentWidth<390*font&&action.MinWidth>100;
        if(stack)action.HorizontalAlignment=HorizontalAlignment.Left;
        return Box(stack?Col(label,MarginOf(action,top:8)):Line(null,MarginOf(label,right:15),action),padding:14,radius:13);
    }
    void Toggle(string name,string title,string detail="")
    {
        bool enabled=Settings.B(name);
        Part("switch:"+name,enabled,()=>{
            var puck=new Border{Background=enabled?onAccent:muted,Width=16,Height=16,CornerRadius=new CornerRadius(8),
                HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
            var slide=new TranslateTransform(enabled?19:0,0);puck.RenderTransform=slide;
            var track=Box(puck,enabled?accent:edge,4,14,false);track.Width=43;track.Height=24;
            var sw=Btn(title,()=>{},plain:true);sw.Padding=new Thickness(4);sw.Content=track;sw.ToolTip=title;
            System.Windows.Automation.AutomationProperties.SetName(sw,title+" · "+(enabled?T("已启用"):T("关闭")));
            sw.Click+=async (_,_)=>{
                if(name=="history"&&enabled)
                {
                    Confirm(T("关闭记录保存？"),T("将移除已结束任务的记录。已接收的文件仍保留在接收目录。"),T("关闭并删除"),
                        ()=>Run(new{type="setting",key=name,value=false}));return;
                }
                sw.IsEnabled=false;
                slide.X=enabled?0:19;
                Tween(slide,TranslateTransform.XProperty,enabled?19:0,slide.X,160);
                if(Motion)await Task.Delay(150);
                if(!(await Run(new{type="setting",key=name,value=!enabled})).B("ok"))slide.X=enabled?19:0;
                sw.IsEnabled=true;
            };
            return Setting(title,sw,detail);
        });
    }
    void Option(string key,string label,(string Key,string Label)[] options,bool number=false)
    {
        Part("option:"+key,Settings.S(key),()=>Setting(label,Options(label,Settings.S(key),options,async next=>{
            object value=number?int.Parse(next):next;
            if(!(await Run(new{type="setting",key,value})).B("ok")){revision++;Paint();}
        })));
    }
    void Preferences()
    {
        Section("connect",T("接收与连接"));
        Toggle("autoAccept",T("自动接收"),T("仅限通过密钥认证的已配对设备"));
        Toggle("discoverable",T("局域网发现"),T("关闭后附近设备无法自动发现本机"));
        Toggle("allowFileDrop",T("拖入文件"),T("拖入窗口任意位置，再选择一个或多个发送对象。"));
        Part("location",state.S("inbox"),()=>Setting(T("接收位置"),Flow(
            Btn(T("更改位置"),()=>Do(new{type="choose-receive-folder"})),Btn(T("恢复下载文件夹"),()=>Do(new{type="reset-receive-folder"}),plain:true)),state.S("inbox")));
        Section("updates",T("软件更新"));
        Part("up",state.At("ota").S("phase"),()=>Setting("Lantern "+AppRelease.Version,Btn(T("更新中心"),()=>Go("updates"),"\uE896"),UpdateDisplay.From(state.At("ota")).Title));
        Section("appearance",T("外观"));
        Option("language",T("语言"),L.Options());
        Option("theme",T("外观模式"),[("system",T("跟随系统")),("light",T("浅色")),("dark",T("深色"))]);
        Option("accent",T("主题色"),[("jade",T("翡翠")),("ocean",T("海蓝")),("iris",T("紫藤")),("berry",T("莓红")),("amber",T("琥珀")),("lime",T("青柠"))]);
        var sizes=new[]{90,100,110,125,150}.Select(v=>(v.ToString(),v+"%")).ToArray();
        Option("fontScale",T("字体大小"),sizes,true);Option("uiScale",T("界面间距"),sizes,true);
        Section("files",T("文件与记录"));
        Toggle("thumbnails",T("图片和视频缩略图"),T("只在本机生成预览"));
        Toggle("history",T("保存聊天与传输记录"),T("加密存储在本机"));
        Option("limitMiB",T("传输限速"),[("0",T("不限速")),("10","10 MB/s"),("30","30 MB/s"),("60","60 MB/s")],true);
        Option("chunkBytes",T("分块大小"),[("262144","256 KB"),("1048576","1 MB")],true);
        Section("notifications",T("通知"));
        Toggle("windowsTaskbarProgress","任务栏进度");Toggle("windowsNotifications","Windows "+T("通知"));
        Toggle("transferNotifications",T("传输通知"));Toggle("notifications",T("传输完成"));
        Toggle("notificationDetails","显示文件名",T("关闭以保护隐私"));
        Part("notification",true,()=>Flow(Btn("测试通知",()=>Do(new{type="test-windows-notification"}))));
        Section("about",T("关于闪传"));
        Toggle("showDeviceSecurityHint",T("配对认证"));
        Toggle("showSidebarSecurityHint",T("安全与隐私"));
        Part("links",true,()=>Flow(Btn(T("使用引导"),()=>Go("guide")),Btn(T("安全与隐私"),()=>Go("privacy")),
            Btn(T("传输诊断"),()=>_=ReadDiagnostics())));
    }
    void Updates()
    {
        var data=state.At("ota");var u=UpdateDisplay.From(data);
        Part("update",data.ToString(),()=>{
            var panel=Col(Txt(u.Title,18,accent,true),MarginOf(Txt(u.VersionLine,15,ink,true),top:8),MarginOf(Txt(u.Detail,14,muted),top:7));
            if(u.Size>0)panel.Children.Add(MarginOf(Txt(UpdateDisplay.SourceName(u.Origin)+"   ·   "+Bytes(u.Size),14),top:8));
            if(u.HasProgress)
            {
                var track=Box(new Grid(),edge,0,4,false);track.Height=7;
                var fill=Box(new Grid(),accent,0,4,false);
                fill.RenderTransform=new ScaleTransform(Math.Clamp(u.Ratio,0,1),1);
                var meter=new Grid();meter.Children.Add(track);meter.Children.Add(fill);
                panel.Children.Add(MarginOf(meter,top:12,bottom:5));
                panel.Children.Add(Txt(Bytes(u.Completed)+" / "+Bytes(u.Size)+"    "+Bytes(u.Speed)+"/s",13,muted));
            }
            var commands=Flow();
            if(u.Busy)commands.Children.Add(Btn(T("取消"),()=>Do(new{type="ota-cancel"})));
            else
            {
                if(u.Phase=="available")commands.Children.Add(Btn(T("下载更新"),()=>Do(new{type="ota-download"}),"\uE896",true));
                if(u.Phase=="ready")
                {
                    commands.Children.Add(Btn(T("安装更新"),()=>Do(new{type="ota-install"}),primary:true));
                    commands.Children.Add(Btn(T("删除安装包"),()=>Confirm(T("删除已下载的安装包？"),u.Version,T("删除"),()=>Run(new{type="ota-clear"})),danger:true));
                }
                else commands.Children.Add(Btn(T("检查更新"),()=>Do(new{type="ota-check"}),"\uE72C",u.Phase!="available"));
            }
            panel.Children.Add(MarginOf(commands,top:13));return Box(panel);
        });
        Part("sources",(u.Busy,u.Phase,Settings.S("updateChannel"),Settings.S("updateSource")),()=>{
            string channel=Settings.S("updateChannel"),source=Settings.S("updateSource");
            async void ChooseRoute(string ch,string origin)
            {
                if((await Run(new{type="ota-options",channel=ch,source=origin})).B("ok"))Do(new{type="ota-check"});
            }
            var pane=Col(Setting(T("更新源"),Options(T("更新源"),source,[("auto",T("自动选择")),("github","GitHub"),("gitee","Gitee")],id=>ChooseRoute(channel,id))),
                MarginOf(Setting(T("更新渠道"),Options(T("更新渠道"),channel,[("stable",T("稳定版")),("beta",T("测试版"))],id=>ChooseRoute(id,source))),top:9));
            pane.IsEnabled=!u.Busy&&u.Phase!="ready";return pane;
        });
        Part("notes",(u.Notes,u.Version),()=>{
            var log=Col(Copy(T("更新日志"),u.Newer?u.Version:AppRelease.Version,16));
            foreach(var line in UpdateDisplay.Lines(u.Newer?u.Notes:AppRelease.LocalNotes,u.Newer?u.Version:AppRelease.Version))
                log.Children.Add(MarginOf(Txt(line),top:10));
            return Box(log);
        });
    }
    JsonElement diagnostics;
    async Task ReadDiagnostics()
    {
        var result=await Run(new{type="diagnostics-read"});
        if(!result.B("ok"))return;
        diagnostics=result;if(route=="diagnostics")Paint();else Go("diagnostics");
    }
    void Diagnostics()
    {
        Part("config",diagnostics.ToString(),()=>{
            var input=Input(T("HTTPS 接收地址"),diagnostics.S("endpoint"));
            var auto=CheckControl(T("允许自动上传"),diagnostics.B("automatic"));
            var mark=(FrameworkElement)auto.Content;auto.Content=null;
            auto.Content=Line(mark,MarginOf(Txt(T("允许自动上传")),left:10));
            async Task Save(bool upload)
            {
                if(!(await Run(new{type="diagnostics-settings",endpoint=input.Text.Trim(),automatic=auto.IsChecked==true})).B("ok"))return;
                if(upload)await Run(new{type="diagnostics-upload"});
                await ReadDiagnostics();
            }
            return Box(Col(Copy(T("HTTPS 接收地址"),T("仅在配置接收地址后，手动上传或开启自动上传时发送诊断信息。")),
                MarginOf(input,top:12,bottom:12),auto,MarginOf(Flow(Btn(T("保存"),()=>_=Save(false)),Btn(T("上传"),()=>_=Save(true)),
                Btn(T("刷新诊断"),()=>_=ReadDiagnostics())),top:12)));
        });
        int index=0;
        foreach(var e in diagnostics.Items("entries").Reverse())
            Part("log"+index++,e.ToString(),()=>Box(Copy(e.S("stage")+"   ·   "+e.S("error"),e.S("time")+"   "+e.S("code"))));
    }
    void Help()
    {
        var items=route=="privacy"?new[]{("配对认证","请在两台设备上核对验证码。下次连接会验证设备密钥，设备名称和 IP 不能代替认证。"),
            ("加密与校验","消息和文件在局域网内加密传输，接收后校验完整性。"),("接收文件","校验后文件会解密到接收位置。删除传输记录会保留文件。"),
            ("软件更新","检查更新时会访问所选发布服务器。"),("传输诊断","仅在配置接收地址后，手动上传或开启自动上传时发送诊断信息。")}:
            new[]{("发现设备","打开两台设备的闪传，允许访问局域网。"),("确认配对","点选附近设备，输入八位配对码，再在两端核对验证码。"),
            ("发送文件","拖入窗口任意位置，再选择一个或多个发送对象。"),("接收文件","校验后文件会解密到接收位置。删除传输记录会保留文件。")};
        foreach(var (label,desc) in items)Part(label,0,()=>Box(Copy(T(label),T(desc),16)));
    }
}
