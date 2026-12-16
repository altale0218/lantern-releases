using L = Lantern.Core.UiText;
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
    private static string ChannelName(string channel)=>channel=="beta"?L.T("测试版"):L.T("稳定版");
    private void ShowReleaseNotes(string version,string notes)
    {
        logVersion=version;logBody=notes;
        Open("release-notes");
    }
    private IEnumerable<Row> ReleaseNotes()
    {
        var paragraphs=NoteText(logBody,logVersion);
        yield return new("",string.Join("\n\n",paragraphs),logVersion,Kind:"article");
    }
    private async Task UpdateCommand(string type)
    {
        if(updateAction||disposed)return;
        updateAction=true;
        try{await Call(new{type});}
        finally{updateAction=false;if(!disposed&&page=="updates")Render();}
    }
    private string UpdateDockLabel=>page=="updates"?UpdateAction().Label:"";
    private (string Label,string Command) UpdateAction()=>state.Get("ota").S("phase") switch
    {
        "checking"=>(L.T("检查中…"),""),
        "verifying"=>(L.T("校验中…"),""),
        "downloading"=>(L.T("取消下载"),"ota-cancel"),
        "ready"=>(state.B("canInstallUpdates")?L.T("安装更新"):L.T("允许安装此来源的应用"),"ota-install"),
        "available"=>(L.T("下载更新"),"ota-download"),
        "failed"=>(L.T("重新检查"),"ota-check"),
        _=>(L.T("检查更新"),"ota-check")
    };
    private IEnumerable<Row> UpdateCenter()
    {
        var o=state.Get("ota");
        var release=o.Get("release");
        if(release.S("sha256")!="")updateSeen.Add(release.S("version"));
        var u=UpdateDisplay.From(o);
        string source=settings.S("updateSource"),channel=settings.S("updateChannel");
        yield return new("","",Kind:"updatehero",Update:u,TaskId:source+channel);
        if(u.Newer)
        {
            yield return new("file",L.T("新版更新日志"),NoteText(u.Notes,u.Version)[0],
                ()=>ShowReleaseNotes(u.Version,u.Notes),"link");
            if(u.Phase=="available")
                yield return new("refresh",L.T("重新检查"),"",()=>_=UpdateCommand("ota-check"),"compact");
        }
        if(u.Phase=="ready")
            yield return new("trash",L.T("删除安装包"),L.T("只清理已下载的更新包"),()=>Confirm(L.T("删除已下载的安装包？"),L.T("接收的文件和传输记录不受影响。"),L.T("删除"),()=>_=UpdateCommand("ota-clear")),"danger");
        yield return new("",L.T("更新设置"),Kind:"section");
        bool locked=u.Busy||u.Phase=="ready";
        yield return new("radio",L.T("更新源"),UpdateDisplay.SourceName(source),locked?null:()=>Open("update-source"),"link");
        yield return new("settings",L.T("更新渠道"),ChannelName(channel),locked?null:()=>Open("update-channel"),"link");
        if(locked)
            yield return new("",u.Phase=="ready"?L.T("安装或删除更新包后，可更改更新设置。"):L.T("本次操作结束后，可更改更新设置。"),Kind:"hint");
        yield return new("",L.T("关于版本"),Kind:"section");
        yield return new("file",L.T("更新日志"),L.T("当前版本 ")+AppRelease.Version,()=>ShowReleaseNotes(AppRelease.Version,AppRelease.LocalNotes),"link");
    }
    private IEnumerable<Row> UpdateOptions()
    {
        bool source=page=="update-source";
        string value=settings.S(source?"updateSource":"updateChannel");
        (string Id,string Name,string Hint)[] options=source?
            [("auto",L.T("自动选择"),L.T("同时检查两个更新源，优先选择可用的新版本。")),
             ("gitee",L.T("国内 · Gitee"),L.T("只从 Gitee 检查和下载。")),
             ("github",L.T("国际 · GitHub"),L.T("只从 GitHub 检查和下载。"))]:
            [("stable",L.T("稳定版"),L.T("仅接收正式发布的版本。")),("beta",L.T("测试版"),L.T("提前体验新功能，可能存在兼容性问题。"))];
        foreach(var option in options)
        {
            bool current=option.Id==value;
            yield return new("",option.Name,option.Hint,current?null:()=>
                Confirm(source?L.T("更改更新源？"):L.T("更改更新渠道？"),L.T("切换到“")+option.Name+L.T("”后会重新检查，不会自动下载。"),L.T("切换"),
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
    private View UpdateCard(UpdateDisplay u)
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
                Max=1000,Progress=(int)(u.Ratio*1000),ContentDescription=L.F($"下载进度 {pct}%"),
                ProgressTintList=Android.Content.Res.ColorStateList.ValueOf(accent)
            };
            card.AddView(bar,new LP(-1,Dp(12)){TopMargin=Dp(12)});
            card.AddView(Text($"{pct}%   {Bytes(u.Completed)} / {Bytes(u.Size)}"+(u.Speed>0?"  ·  "+Bytes(u.Speed)+"/s":""),13,ink));
        }
        if(u.Detail!=""&&u.Phase!="current")card.AddView(Text(u.Detail,14,muted),new LP(-1,-2){TopMargin=Gap(12)});
        return card;
    }
}
