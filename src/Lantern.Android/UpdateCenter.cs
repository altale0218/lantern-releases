using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Lantern.AppLogic;
using View=Android.Views.View;
using LP=Android.Widget.LinearLayout.LayoutParams;
using static Lantern.AndroidApp.ViewData;

namespace Lantern.AndroidApp;

internal sealed partial class NativeShell
{
    private bool updateAction;
    private string logVersion="",logBody="";
    private static string ChannelName(string channel)=>channel=="beta"?"测试版":"稳定版";
    private void ShowReleaseNotes(string version,string notes)
    {
        logVersion=version;logBody=notes;
        Open("release-notes");
    }
    private IEnumerable<Row> ReleaseNotes()
    {
        yield return new("","闪传 "+logVersion,Kind:"section");
        foreach(string line in UpdateDisplay.Lines(logBody,logVersion))
            yield return new("",line,Kind:"compact");
    }
    private async Task UpdateCommand(string type)
    {
        if(updateAction||disposed)return;
        updateAction=true;
        try{await Call(new{type});}
        finally{updateAction=false;if(!disposed&&page=="updates")Render();}
    }
    private IEnumerable<Row> UpdateCenter()
    {
        var o=state.Get("ota");
        var release=o.Get("release");
        if(release.S("sha256")!="")updateSeen.Add(release.S("sha256"));
        var u=UpdateDisplay.From(o);
        string source=settings.S("updateSource"),channel=settings.S("updateChannel");
        (string Label,string Command) main=u.Phase switch
        {
            "checking" or "verifying"=>("",""),
            "downloading"=>("取消下载","ota-cancel"),
            "ready"=>(state.B("canInstallUpdates")?"安装更新":"允许安装此来源的应用","ota-install"),
            "available"=>("下载更新","ota-download"),
            "failed"=>("重新检查","ota-check"),
            _=>("检查更新","ota-check")
        };
        yield return new("",main.Label,main.Command,Kind:"updatehero",Update:u,TaskId:source+channel);
        if(u.Newer)
        {
            yield return new("","新版内容",Kind:"section");
            yield return new("file","闪传 "+u.Version,UpdateDisplay.Lines(u.Notes,u.Version)[0],
                ()=>ShowReleaseNotes(u.Version,u.Notes),"link");
            if(u.Phase=="available")
                yield return new("refresh","重新检查","",()=>_=UpdateCommand("ota-check"),"compact");
        }
        if(u.Phase=="ready")
            yield return new("trash","删除安装包","只清理已下载的更新包",()=>Confirm("删除已下载的安装包？","接收的文件和传输记录不受影响。","删除",()=>_=UpdateCommand("ota-clear")),"danger");
        yield return new("","更新设置",Kind:"section");
        bool locked=u.Busy||u.Phase=="ready";
        yield return new("radio","更新源",UpdateDisplay.SourceName(source),locked?null:()=>Open("update-source"),"link");
        yield return new("settings","更新渠道",ChannelName(channel),locked?null:()=>Open("update-channel"),"link");
        if(locked)
            yield return new("",u.Phase=="ready"?"安装或删除更新包后，可更改更新设置。":"本次操作结束后，可更改更新设置。",Kind:"hint");
        yield return new("","关于版本",Kind:"section");
        yield return new("file","更新日志","当前版本 "+AppRelease.Version,()=>ShowReleaseNotes(AppRelease.Version,AppRelease.Notes),"link");
    }
    private IEnumerable<Row> UpdateOptions()
    {
        bool source=page=="update-source";
        string value=settings.S(source?"updateSource":"updateChannel");
        (string Id,string Name,string Hint)[] options=source?
            [("auto","自动选择","同时检查两个更新源，优先选择可用的新版本。"),
             ("gitee","国内 · Gitee","只从 Gitee 检查和下载。"),
             ("github","国际 · GitHub","只从 GitHub 检查和下载。")]:
            [("stable","稳定版","仅接收正式发布的版本。"),("beta","测试版","提前体验新功能，可能存在兼容性问题。")];
        foreach(var option in options)
        {
            bool current=option.Id==value;
            yield return new("",option.Name,option.Hint,current?null:()=>
                Confirm(source?"更改更新源？":"更改更新渠道？","切换到“"+option.Name+"”后会重新检查，不会自动下载。","切换",
                    ()=>_=ChangeUpdateOptions(source,option.Id)),"choice",Marked:current);
        }
    }
    private async Task ChangeUpdateOptions(bool source,string value)
    {
        if(updateAction)return;
        updateAction=true;
        string origin=page;
        try
        {
            var result=await Call(new{type="ota-options",source=source?value:settings.S("updateSource"),
                channel=source?settings.S("updateChannel"):value});
            if(!result.B("ok")||disposed)return;
            if(page==origin)Back();
            await Call(new{type="ota-check"});
        }
        finally{updateAction=false;if(!disposed&&page=="updates")Render();}
    }
    private View UpdateCard(Row row,UpdateDisplay u)
    {
        var card=Column();
        var wash=new GradientDrawable(GradientDrawable.Orientation.TlBr,
            [Mix(surface,accent,dark?.20f:.11f).ToArgb(),surface.ToArgb()]);
        wash.SetCornerRadius(Dp(26));wash.SetStroke(1,Mix(surface,accent,.22f));card.Background=wash;
        card.SetPadding(Gap(18),Gap(18),Gap(18),Gap(18));
        var title=Line();var copy=Column();
        var mark=new FrameLayout(owner){Background=Shape(accent,16)};
        if(u.Phase is "checking" or "verifying"&&canAnimate)
            mark.AddView(new ProgressBar(owner){IndeterminateTintList=Android.Content.Res.ColorStateList.ValueOf(onAccent)},
                new FrameLayout.LayoutParams(Dp(26),Dp(26),GravityFlags.Center));
        else
            mark.AddView(new Glyph(owner,u.Phase switch{"ready" or "current"=>"check","failed"=>"refresh",_=>"update"},onAccent),
                new FrameLayout.LayoutParams(Dp(26),Dp(26),GravityFlags.Center));
        title.AddView(mark,new LP(Dp(52),Dp(52)){RightMargin=Gap(12)});
        copy.AddView(Text(u.Title,20,ink,true));
        copy.AddView(Text(u.VersionLine,14,muted),new LP(-1,-2){TopMargin=Gap(4)});
        title.AddView(copy,new LP(0,-2,1));card.AddView(title);
        if(u.Newer&&u.Size>0)
            card.AddView(Text(UpdateDisplay.SourceName(u.Origin)+"  ·  "+Bytes(u.Size),14,accent,true),new LP(-1,-2){TopMargin=Gap(13)});
        if(u.HasProgress)
        {
            int pct=(int)(u.Ratio*100);
            var bar=new ProgressBar(owner,null,Android.Resource.Attribute.ProgressBarStyleHorizontal)
            {
                Max=1000,Progress=(int)(u.Ratio*1000),ContentDescription=$"下载进度 {pct}%",
                ProgressTintList=Android.Content.Res.ColorStateList.ValueOf(accent)
            };
            card.AddView(bar,new LP(-1,Dp(12)){TopMargin=Dp(12)});
            card.AddView(Text($"{pct}%   {Bytes(u.Completed)} / {Bytes(u.Size)}"+(u.Speed>0?"  ·  "+Bytes(u.Speed)+"/s":""),13,ink));
        }
        if(u.Detail!=""&&u.Phase!="current")card.AddView(Text(u.Detail,14,muted),new LP(-1,-2){TopMargin=Gap(12)});
        if(row.Title!="")
        {
            var action=Text(row.Title,16,u.Busy?accent:onAccent,true);
            action.Gravity=GravityFlags.Center;action.SetPadding(Dp(10),Dp(10),Dp(10),Dp(10));
            action.Background=Shape(u.Busy?soft:accent,17);action.SetMinimumHeight(Dp(50));
            Tappable(action,()=>_=UpdateCommand(row.Detail),row.Title);
            card.AddView(action,new LP(-1,-2){TopMargin=Gap(16)});
        }
        return card;
    }
}
