using Foundation;
using Lantern.AppLogic;
using System.Text.Json;
using UIKit;
using static Lantern.iOS.Values;

namespace Lantern.iOS;

internal sealed class SettingsPage(LanternTabs app):NativeList(app,"设置")
{
    protected override bool UpdateButton=>true;
    private static readonly (string Key,string Label)[] themes=[("system","跟随系统"),("light","浅色"),("dark","深色")];
    private static readonly (string Key,string Label)[] colors=[("jade","翡翠"),("ocean","海洋"),("iris","鸢尾"),("berry","莓果"),("amber","琥珀"),("lime","青柠")];
    private Row Preference(string icon,string title,string key,(string Key,string Label)[] options,bool numeric=false)
    {
        string value=Settings.S(key);
        return new(icon,title,options.FirstOrDefault(o=>o.Key==value).Label??value,
            ()=>Push(new OptionsPage(App,title,key,options,numeric)));
    }
    protected override IEnumerable<Group> Build()
    {
        yield return new("接收与连接",[
            new("checkmark.shield","自动接收","仅限已验证密钥的配对设备",Toggle:"autoAccept"),
            new("antenna.radiowaves.left.and.right","局域网发现","允许附近的闪传设备找到我",Toggle:"discoverable"),
            new("folder","接收文件夹",App.Host.ReceiveLocation,()=>Push(new ReceivedPage(App))),
            new(App.Host.Platform=="iPadOS"?"ipad":"iphone","本机信息",App.Host.DeviceModel,App.PresentDeviceInfo)]);
        yield return new("软件更新",[new("arrow.down.circle","更新中心","当前版本 "+AppRelease.Version+" · AltStore Classic",()=>Push(new UpdatePage(App)))]);
        (string,string)[] sizes=[("90","90%"),("100","100%"),("110","110%"),("125","125%"),("150","150%")];
        yield return new("外观",[
            Preference("circle.lefthalf.filled","外观模式","theme",themes),
            Preference("paintpalette","主题色","accent",colors),
            Preference("textformat.size","字体大小","fontScale",sizes,true),
            Preference("rectangle.compress.vertical","界面间距","uiScale",sizes,true)]);
        yield return new("文件与记录",[
            new("photo","显示缩略图","仅在本机生成",Toggle:"thumbnails"),
            new("lock","保存聊天与传输记录","加密保存在本机",Toggle:"history"),
            Preference("speedometer","传输限速","limitMiB",[("0","不限速"),("10","10 MB/s"),("30","30 MB/s"),("60","60 MB/s")],true),
            Preference("square.stack","分块大小","chunkBytes",[("262144","256 KB"),("1048576","1 MB")],true)]);
        yield return new("闪传 Lantern",[
            new("sparkles","使用引导","",()=>App.Sheet(new WelcomePage(App,true,true))),
            new("lock.shield","安全与隐私","",()=>Push(new PrivacyPage(App))),
            new("stethoscope","传输诊断","",()=>Push(new DiagnosticsPage(App)))],
            "同一网络，文件轻松互传");
    }
}

internal sealed class OptionsPage(LanternTabs app,string title,string key,(string Key,string Label)[] options,bool numeric):NativeList(app,title)
{
    protected override bool ShowDisclosure=>false;
    private bool saving;
    protected override IEnumerable<Group> Build()
    {
        yield return new("",options.Select(o=>new Row("",o.Label,"",async ()=>
        {
            if(saving)return;
            saving=true;
            object value=numeric?int.Parse(o.Key):o.Key;
            await App.Call(new{type="setting",key,value});
            saving=false;
        },Selected:Settings.S(key)==o.Key,Color:key=="accent"?LanternTabs.Color(o.Key,TraitCollection.UserInterfaceStyle==UIUserInterfaceStyle.Dark):null)).ToArray());
    }
}

internal sealed class PrivacyPage(LanternTabs app):NativeList(app,"安全与隐私")
{
    protected override IEnumerable<Group> Build()
    {
        yield return new("",[
            new("key","配对认证","首次配对要核对验证码，后续连接使用设备密钥验证身份。设备名称、IP 和发现广播都不能代替认证。"),
            new("lock.shield","加密与校验","消息和附件在局域网内加密直传，接收完成后校验完整性。请只接受你信任的设备。"),
            new("folder","本机文件","收到的文件校验后会解密存入“文件”。清除聊天记录不会删除已保存的文件。"),
            new("network","网络访问","更新时会访问选定的发布服务。首次选择线路会向 GitHub 和 Gitee 请求订阅信息与少量下载样本。"),
            new("stethoscope","可选诊断","仅在你设置接收地址并主动上传或开启自动上传时发送诊断数据。")]);
    }
}

internal sealed class WelcomePage(LanternTabs app,bool intro,bool manual=false):UIViewController
{
    private bool finished;
    internal UIButton DoneButton {get;}=new(UIButtonType.System);
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Title=manual?"使用引导":intro?"欢迎使用闪传":"版本更新";
        NavigationItem.LeftBarButtonItem=new UIBarButtonItem(UIBarButtonSystemItem.Close,(_,_)=>Close()){AccessibilityLabel="关闭"};
        var root=View!;
        root.BackgroundColor=UIColor.SystemGroupedBackground;
        var guide=root.SafeAreaLayoutGuide;
        var body=new WelcomeBody(app,intro,manual);
        AddChildViewController(body);
        var list=body.View!;
        list.TranslatesAutoresizingMaskIntoConstraints=false;
        root.AddSubview(list);
        body.DidMoveToParentViewController(this);
        SetContentScrollView(body.TableView,NSDirectionalRectEdge.Top);
        var config=UIButtonConfiguration.FilledButtonConfiguration;
        config.Title=manual||!intro?"完成":"开始使用";
        config.BaseBackgroundColor=app.Accent;
        config.BaseForegroundColor=TraitCollection.UserInterfaceStyle==UIUserInterfaceStyle.Dark?UIColor.Black:UIColor.White;
        config.CornerStyle=UIButtonConfigurationCornerStyle.Large;
        DoneButton.Configuration=config;
        DoneButton.TranslatesAutoresizingMaskIntoConstraints=false;
        DoneButton.TouchUpInside+=(_,_)=>Close();
        root.AddSubview(DoneButton);
        NSLayoutConstraint.ActivateConstraints([
            list.TopAnchor.ConstraintEqualTo(root.TopAnchor),list.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            list.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),list.BottomAnchor.ConstraintEqualTo(DoneButton.TopAnchor,-12),
            DoneButton.LeadingAnchor.ConstraintEqualTo(guide.LeadingAnchor,20),
            DoneButton.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor,-20),
            DoneButton.HeightAnchor.ConstraintGreaterThanOrEqualTo(50),
            DoneButton.BottomAnchor.ConstraintEqualTo(guide.BottomAnchor,-12)]);
    }
    private void Close(){Finish();DismissViewController(true,null);}
    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        if(View?.Window==null)Finish();
    }
    private void Finish()
    {
        if(finished||manual)return;
        finished=true;
        NSUserDefaults.StandardUserDefaults.SetBool(true,"lantern.intro.done");
        _=app.Call(new{type="release-seen"});
    }
}

internal sealed class WelcomeBody(LanternTabs app,bool intro,bool manual):NativeList(app,"")
{
    protected override IEnumerable<Group> Build()
    {
        if(intro)
        {
            yield return new("",[new("bolt.fill","闪传 Lantern","同一网络，文件轻松互传",Hero:true)]);
            yield return new("快速开始",[
                new("wifi","发现设备","两台设备连接同一局域网，打开闪传并允许访问本地网络。"),
                new("key","确认配对","在一端查看匹配码，另一端输入，再核对两边的验证码。"),
                new("paperplane","发送与接收","选择文件和接收设备，确认发送。在“进度”查看任务，在“文件”查看接收内容。")]);
        }
        if(!manual)yield return new("闪传 "+AppRelease.Version,UpdateDisplay.Lines(AppRelease.Notes,AppRelease.Version).Select(line=>new Row("",line)).ToArray());
    }
}

internal sealed class DiagnosticsPage(LanternTabs app):NativeList(app,"传输诊断")
{
    private JsonElement data;
    public override void ViewDidAppear(bool animated){base.ViewDidAppear(animated);_=Load();}
    private async Task Load()
    {
        data=await App.Call(new{type="diagnostics-read"},false);Render();
    }
    private void Configure()
    {
        var a=UIAlertController.Create("诊断接收地址","仅填写你信任的 HTTPS 地址。选择自动上传会在失败时发送诊断信息。",UIAlertControllerStyle.Alert);
        a.AddTextField(f=>{f.Placeholder="https://";f.Text=data.S("endpoint");f.KeyboardType=UIKeyboardType.Url;f.AutocapitalizationType=UITextAutocapitalizationType.None;});
        void Option(string label,bool automatic)=>a.AddAction(UIAlertAction.Create(label,UIAlertActionStyle.Default,async _=>
        {
            var endpoint=a.TextFields![0].Text?.Trim()??"";
            await Task.Delay(400);
            await App.Call(new{type="diagnostics-settings",automatic,endpoint});await Load();
        }));
        Option("仅手动上传",false);Option("允许自动上传",true);
        a.AddAction(UIAlertAction.Create("取消",UIAlertActionStyle.Cancel,null));
        PresentViewController(a,true,null);
    }
    protected override IEnumerable<Group> Build()
    {
        string endpoint=data.S("endpoint");
        var entries=data.Items("entries");
        var options=new List<Row>{new("server.rack",endpoint==""?"配置诊断上传":data.B("automatic")?"自动上传已开启":"仅手动上传",
            endpoint==""?"可选。未配置时，错误记录只保存在本机。":endpoint,Configure)};
        if(entries.Length>0&&endpoint!="")
            options.Add(new("arrow.up.circle","上传诊断日志","",()=>App.Message("确认上传？","将以下错误记录发送至 "+endpoint,async ()=>
            {
                var r=await App.Call(new{type="diagnostics-upload"});
                if(r.B("ok"))App.Message("上传完成",r.S("message"));
            },"上传"),Direct:true));
        yield return new("",options.ToArray());
        if(entries.Length==0)yield return new("本地诊断",[new("stethoscope","暂无错误记录","传输失败时可在这里查看原因。")]);
        else yield return new("本地诊断",entries.Reverse().Select(e=>new Row("exclamationmark.circle",e.S("stage")+" · "+e.S("error"),
            e.S("time")+"   "+e.S("code")+"   "+Bytes(e.N("completed")))).ToArray());
    }
}
