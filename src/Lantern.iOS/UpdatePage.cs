using Foundation;
using Lantern.AppLogic;
using UIKit;
using static Lantern.iOS.Values;

namespace Lantern.iOS;

internal sealed class UpdatePage(LanternTabs app):NativeList(app,"更新中心")
{
    private bool started,running;
    private bool Selecting=>Settings.S("updateSource") is not ("github" or "gitee");

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if(started)return;
        started=true;
        if(State.At("ota").S("phase")=="idle"&&Selecting)_=Run("ota-check");
    }
    private async Task Run(string type,string? source=null)
    {
        if(running)return;
        running=true;
        try
        {
            var result=await App.Call(new{type,source});
            if(result.B("ok")&&ViewIfLoaded?.Window!=null&&type=="altstore-copy")
                App.Message("已复制","可在 AltStore 的来源页粘贴订阅链接。");
        }
        finally{running=false;if(ViewIfLoaded?.Window!=null)Render();}
    }
    public override UITableViewCell GetCell(UITableView tableView,NSIndexPath indexPath)
    {
        var row=RowAt(indexPath);
        if(row.Update is not {} u)return base.GetCell(tableView,indexPath);
        var cell=tableView.DequeueReusableCell("update-card") as UpdateCardCell??new UpdateCardCell();
        cell.Bind(App,u,row.Title,row.Detail,()=>_=Run(row.Detail));
        return cell;
    }
    protected override IEnumerable<Group> Build()
    {
        var ota=State.At("ota");
        var u=UpdateDisplay.From(ota,true,Selecting);
        (string label,string command)=u.Phase switch
        {
            "checking" or "verifying"=>("",""),
            "downloading"=>("取消下载","ota-cancel"),
            "available" when !Selecting=>("通过 AltStore 更新","altstore-install"),
            "choosing"=>("",""),
            _ when Selecting=>("重新检测","ota-check"),
            "failed"=>("重新检查","ota-check"),
            _=>("检查更新","ota-check")
        };
        yield return new("",[new("",label,command,Update:u)]);
        if(Selecting)
        {
            var choices=new List<Row>();
            foreach(var probe in ota.Items("sources").OrderByDescending(s=>s.B("recommended")))
            {
                var id=probe.S("id");
                bool valid=u.Phase=="choosing"&&probe.S("version")!="";
                var details=valid?$"闪传 {probe.S("version")}  ·  {probe.S("milliseconds")} ms  ·  {Bytes(probe.N("bytesPerSecond"))}/s":"暂不可用";
                if(valid&&probe.N("attempts")>0)details+=$"\n采样失败 {probe.S("failures")}/{probe.S("attempts")}"+
                    (probe.S("variation")==""?"":"  ·  波动 "+probe.S("variation")+"%");
                choices.Add(new("network",UpdateDisplay.SourceName(id)+(probe.B("recommended")?"  ·  推荐":""),details,
                    valid?()=>_=Run("altstore-choose",id):null,Color:valid?App.Accent:UIColor.SecondaryLabel));
            }
            if(u.Phase=="choosing")choices.Add(new("arrow.clockwise","重新检测","",()=>_=Run("ota-check"),Direct:true));
            choices.Add(new("info.circle","线路如何选择","优先比较版本、可用性和速度。每条线路试读 3 次，合计最多 1.5 MiB，无需定位。采样失败不代表网络丢包。"));
            yield return new("AltStore Classic",choices.ToArray(),"确认后会记住线路，可在备用方式里更换。");
        }
        else
        {
            if(u.Newer)
                yield return new("新版内容",[new("doc.text","闪传 "+u.Version,UpdateDisplay.Lines(u.Notes,u.Version)[0],
                    ()=>Push(new ReleaseNotesPage(App,u.Version,u.Notes)))]);
            var subscription=new List<Row>
            {
                new("plus.circle","在 AltStore 添加源",UpdateDisplay.SourceName(Settings.S("updateSource")),()=>_=Run("altstore-source"),Direct:true),
                new("doc.on.doc","复制订阅链接","",()=>_=Run("altstore-copy"),Direct:true)
            };
            if(u.Phase=="available")subscription.Add(new("arrow.clockwise","重新检查","",()=>_=Run("ota-check"),Direct:true));
            yield return new("AltStore Classic",subscription.ToArray(),"使用原 Apple 账户重签，保持 AltServer 可连接。");
        }
        var about=new List<Row>{new("doc.text","更新日志","当前版本 "+AppRelease.Version,
            ()=>Push(new ReleaseNotesPage(App,AppRelease.Version,AppRelease.Notes)))};
        if(!Selecting)about.Add(new("externaldrive","备用方式","切换更新源或手动保存 IPA",()=>Push(new BackupUpdatePage(App))));
        yield return new("版本与设置",about.ToArray());
    }
}

internal sealed class ReleaseNotesPage(LanternTabs app,string version,string text):NativeList(app,"更新日志")
{
    protected override IEnumerable<Group> Build()
    {
        yield return new("闪传 "+version,UpdateDisplay.Lines(text,version).Select(line=>new Row("",line)).ToArray());
    }
}

internal sealed class BackupUpdatePage(LanternTabs app):NativeList(app,"备用方式")
{
    private bool changing;
    private async void SwitchSource(string other)
    {
        if(changing)return;
        changing=true;
        try
        {
            var changed=await App.Call(new{type="altstore-change",source=other});
            if(changed.B("ok")&&ViewIfLoaded?.Window!=null)
                App.Message("已切换至"+UpdateDisplay.SourceName(other),"请在 AltStore 中添加新订阅源，并管理原有订阅。");
        }
        finally{changing=false;}
    }
    protected override IEnumerable<Group> Build()
    {
        var u=UpdateDisplay.From(State.At("ota"),true);
        string source=Settings.S("updateSource"),other=source=="github"?"gitee":"github";
        yield return new("当前更新源",[new("network",UpdateDisplay.SourceName(source)),
            new("arrow.triangle.2.circlepath","切换更新源",u.Busy?"请等待当前操作完成":"改用"+UpdateDisplay.SourceName(other),
                u.Busy?null:()=>SwitchSource(other),Direct:true)],"切换闪传的检查线路不会自动更改 AltStore 里的订阅。");
        bool allowed=u.Version!=""&&u.Phase is "available" or "current";
        var rows=new List<Row>();
        if(u.HasProgress)
        {
            rows.Add(new("arrow.down",u.Title,Bytes(u.Completed)+" / "+Bytes(u.Size),Progress:u.Ratio));
            if(u.Phase=="downloading")rows.Add(new("stop.circle","取消下载","",()=>_=App.Call(new{type="ota-cancel"}),Direct:true));
        }
        else if(allowed)
            rows.Add(new("folder.badge.plus","下载 IPA 到“文件”","闪传 "+u.Version+"  ·  "+Bytes(u.Size),()=>
                App.Message("下载备用 IPA？","校验通过后保存到闪传的 Updates 文件夹，覆盖同名版本。",()=>_=App.Call(new{type="apple-save-ipa",version=u.Version,confirmed=true}),"下载"),Direct:true));
        else rows.Add(new("info.circle","暂无可保存的版本",u.Busy?u.Title:"请返回更新中心重新检查。"));
        yield return new("手动安装",rows.ToArray(),allowed&&(u.Detail.StartsWith("IPA ")||u.Detail.Contains("失败")||u.Detail.Contains("取消"))?
            u.Detail:"仅在确认下载后保存文件，日常更新请使用 AltStore。");
    }
}

internal sealed class UpdateCardCell:UITableViewCell
{
    private readonly UILabel title=Text(),version=Text(),detail=Text(),size=Text();
    private readonly UIImageView mark=new(){ContentMode=UIViewContentMode.ScaleAspectFit};
    private readonly UIProgressView meter=new(UIProgressViewStyle.Default);
    private readonly UIActivityIndicatorView wheel=new(UIActivityIndicatorViewStyle.Large);
    private readonly UIButton button=new(UIButtonType.System);
    private Action? perform;
    private static UILabel Text()=>new(){Lines=0,TextColor=UIColor.SecondaryLabel};
    internal UpdateCardCell():base(UITableViewCellStyle.Default,"update-card")
    {
        SelectionStyle=UITableViewCellSelectionStyle.None;
        var identity=new UIStackView([title,version]){Axis=UILayoutConstraintAxis.Vertical,Spacing=4};
        var heading=new UIStackView([mark,wheel,identity]){Axis=UILayoutConstraintAxis.Horizontal,Alignment=UIStackViewAlignment.Center,Spacing=14};
        var body=new UIStackView([heading,size,meter,detail,button])
        {Axis=UILayoutConstraintAxis.Vertical,Spacing=14,TranslatesAutoresizingMaskIntoConstraints=false};
        ContentView.AddSubview(body);
        NSLayoutConstraint.ActivateConstraints([body.LeadingAnchor.ConstraintEqualTo(ContentView.LeadingAnchor,20),
            body.TrailingAnchor.ConstraintEqualTo(ContentView.TrailingAnchor,-20),body.TopAnchor.ConstraintEqualTo(ContentView.TopAnchor,20),
            body.BottomAnchor.ConstraintEqualTo(ContentView.BottomAnchor,-20),mark.HeightAnchor.ConstraintEqualTo(46)]);
        var height=button.HeightAnchor.ConstraintGreaterThanOrEqualTo(48);height.Priority=999;height.Active=true;
        var width=mark.WidthAnchor.ConstraintEqualTo(46);width.Priority=999;width.Active=true;
        button.TouchUpInside+=(_,_)=>perform?.Invoke();
    }
    internal void Bind(LanternTabs app,UpdateDisplay u,string label,string command,Action action)
    {
        var background=UIBackgroundConfiguration.ListGroupedCellConfiguration;
        background.BackgroundColor=app.Accent.ColorWithAlpha(.095f);
        BackgroundConfiguration=background;
        title.Text=u.Title;title.TextColor=UIColor.Label;
        title.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.BoldSystemFontOfSize(21*app.FontScale));
        version.Font=detail.Font=size.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(14*app.FontScale));
        version.Text=u.VersionLine;
        bool waiting=u.Phase is "checking" or "verifying"&&!UIAccessibility.IsReduceMotionEnabled;
        mark.Hidden=waiting;wheel.Color=app.Accent;
        if(waiting)wheel.StartAnimating();else wheel.StopAnimating();
        wheel.Hidden=!waiting;
        mark.TintColor=app.Accent;
        mark.PreferredSymbolConfiguration=UIImageSymbolConfiguration.Create(39,UIImageSymbolWeight.Medium);
        mark.Image=UIImage.GetSystemImage(u.Phase switch
        {
            "current"=>"checkmark.circle.fill","failed"=>"exclamationmark.circle","choosing"=>"network",
            _=>"arrow.down.circle.fill"
        });
        size.Hidden=!u.Newer&&!u.HasProgress;
        size.TextColor=app.Accent;
        size.Text=u.HasProgress?$"{u.Ratio:P0}   {Bytes(u.Completed)} / {Bytes(u.Size)}"+(u.Speed>0?"  ·  "+Bytes(u.Speed)+"/s":""):
            UpdateDisplay.SourceName(u.Origin)+"  ·  "+Bytes(u.Size);
        meter.Hidden=!u.HasProgress;meter.ProgressTintColor=app.Accent;meter.Progress=(float)u.Ratio;
        detail.Text=u.Detail;detail.Hidden=u.Detail=="";
        perform=label==""?null:action;
        button.Hidden=perform==null;
        var config=UIButtonConfiguration.FilledButtonConfiguration;
        config.Title=label;config.CornerStyle=UIButtonConfigurationCornerStyle.Large;
        config.BaseBackgroundColor=app.Accent;
        config.BaseForegroundColor=TraitCollection.UserInterfaceStyle==UIUserInterfaceStyle.Dark?UIColor.Black:UIColor.White;
        button.Configuration=config;
        button.AccessibilityIdentifier=command;
    }
}
