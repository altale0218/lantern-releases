using L = Lantern.Core.UiText;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Lantern.AppLogic;
using LP=Android.Widget.LinearLayout.LayoutParams;
using View=Android.Views.View;

namespace Lantern.AndroidApp;

internal sealed partial class NativeShell
{
    private ISharedPreferences UpdateReminders=>owner.GetSharedPreferences("lantern.update.reminders",FileCreationMode.Private)!;
    private bool Remind(string version)
    {
        if(string.IsNullOrEmpty(version)||updateSeen.Contains(version))return false;
        var prefs=UpdateReminders;
        long left=prefs.GetLong("until",0)-DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return (prefs.GetString("version","")!=version||left<=0||left>86400)&&updateSeen.Add(version);
    }
    private void Defer(string version)
    {
        UpdateReminders.Edit()!.PutString("version",version)!.PutLong("until",DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds())!.Apply();
    }
    private static string[] NoteText(string notes,string version)
    {
        var clean=UpdateDisplay.Lines(notes,version).Where(x=>!x.StartsWith("Android versionCode ",StringComparison.Ordinal)).ToArray();
        return clean.Length==0?[L.T("此版本未提供更新说明。")]:clean;
    }
    private View ReleaseArticle(string body)
    {
        var card=Column();card.Background=Shape(surface,22,true);
        card.SetPadding(Dp(18),Gap(17),Dp(18),Gap(18));
        var heading=Line();
        heading.AddView(new Glyph(owner,"file",accent),new LP(Dp(22),Dp(22)){RightMargin=Dp(9)});
        heading.AddView(Text(L.T("闪传 ")+logVersion,19,ink,true),new LP(0,-2,1));
        card.AddView(heading);
        var paragraph=Text(body,15.5f,ink);paragraph.SetLineSpacing(Dp(4),1.16f);
        card.AddView(paragraph,new LP(-1,-2){TopMargin=Gap(14)});
        return card;
    }
    private void ReleaseNotice(bool installed,UpdateDisplay? update=null)
    {
        bool ready=update?.Phase=="ready";
        string version=installed?AppRelease.Version:update!.Version;
        var lines=NoteText(installed?AppRelease.LocalNotes:update!.Notes,version);
        var layout=Column();
        layout.SetPadding(Dp(21),Dp(22),Dp(21),Dp(18));
        var topLine=Line();
        var badge=new FrameLayout(owner){Background=Shape(soft,16)};
        badge.AddView(new Glyph(owner,installed||ready?"check":"update",accent),
            new FrameLayout.LayoutParams(Dp(26),Dp(26),GravityFlags.Center));
        topLine.AddView(badge,new LP(Dp(48),Dp(48)){RightMargin=Dp(13)});
        var copy=Column();
        copy.AddView(Text(installed?L.T("更新完成"):ready?L.T("更新已就绪"):L.T("发现新版本"),20,ink,true));
        string meta=L.T("闪传 ")+version;
        if(update!=null&&update.Size>0)meta+="  ·  "+ViewData.Bytes(update.Size);
        copy.AddView(Text(meta,14,muted),new LP(-1,-2){TopMargin=Dp(5)});
        topLine.AddView(copy,new LP(0,-2,1));
        layout.AddView(topLine);
        var panel=Column();panel.Background=Shape(Mix(surface,accent,dark?.1f:.055f),16);
        panel.SetPadding(Dp(14),Dp(13),Dp(14),Dp(13));
        string source=update!=null&&update.Origin!=""?"  ·  "+UpdateDisplay.SourceName(update.Origin):"";
        panel.AddView(Text(installed?L.T("本次更新"):ready?L.T("安装包已校验")+source:L.T("新版内容")+source,13,accent,true));
        var summary=Text(string.Join(" ",lines.Take(2)),15,ink);
        summary.SetMaxLines(4);summary.Ellipsize=Android.Text.TextUtils.TruncateAt.End;
        summary.SetLineSpacing(Dp(3),1.1f);
        panel.AddView(summary,new LP(-1,-2){TopMargin=Dp(6)});
        layout.AddView(panel,new LP(-1,-2){TopMargin=Dp(17),BottomMargin=Dp(18)});
        var buttons=Line();buttons.BaselineAligned=false;
        using var builder=new AlertDialog.Builder(owner,Theme);
        var scroll=new ScrollView(builder.Context){VerticalScrollBarEnabled=false};
        scroll.AddView(layout);
        builder.SetView(scroll);
        var dialog=builder.Create()!;
        bool resolved=false;
        void Answer(bool more)
        {
            if(resolved||disposed)return;
            resolved=true;dialog.Dismiss();
            if(installed)
            {
                _=Call(new{type="release-seen"});
                if(more)ShowReleaseNotes(AppRelease.Version,AppRelease.LocalNotes);
            }
            else
            {
                Defer(version);
                if(more)Updates();
            }
        }
        dialog.CancelEvent+=(_,_)=>Answer(false);
        var later=Control(installed?L.T("查看日志"):L.T("稍后"),()=>Answer(installed));
        later.Background=Shape(soft,15);later.SetMinHeight(Dp(48));
        var primary=Control(installed?L.T("开始使用"):L.T("查看更新"),()=>Answer(!installed),true);
        primary.Background=Shape(accent,15);primary.SetMinHeight(Dp(48));
        buttons.AddView(later,new LP(0,-2,1){RightMargin=Dp(10)});
        buttons.AddView(primary,new LP(0,-2,1.45f));
        layout.AddView(buttons);
        Present(dialog);
        if(dialog.Window is {} window)
        {
            int available=Root.Width-left-right;
            if(available>Dp(280))window.SetLayout(Math.Min(available-Dp(36),Dp(460)),-2);
        }
    }
}
