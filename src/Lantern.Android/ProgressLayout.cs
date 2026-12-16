using L = Lantern.Core.UiText;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Lantern.AppLogic;
using System.Text.Json;
using View=Android.Views.View;
using LP=Android.Widget.LinearLayout.LayoutParams;
using static Lantern.AndroidApp.ViewData;

namespace Lantern.AndroidApp;

internal sealed partial class NativeShell
{
    private GradientDrawable TaskSurface(bool first,bool last)
    {
        var fill=Shape(surface);
        float a=first?Dp(20):0,b=last?Dp(20):0;
        fill.SetCornerRadii([a,a,a,a,b,b,b,b]);
        return fill;
    }

    private TextView Control(string title,Action action,bool active=false)
    {
        var button=Text(title,14,active?onAccent:accent,true);
        button.Gravity=GravityFlags.Center;
        button.SetSingleLine(true);
        button.SetMinHeight(Dp(42));
        button.SetAutoSizeTextTypeUniformWithConfiguration(10,Math.Max(13,(int)(14*font)),1,(int)Android.Util.ComplexUnitType.Sp);
        button.SetPadding(Dp(9),0,Dp(9),0);
        if(active)button.Background=Shape(accent,13);
        Tappable(button,action,title);
        return button;
    }
    private View Stats(ProgressSummary summary)
    {
        var grid=Column();
        var metrics=summary.Metrics(Bytes);
        int columns=owner.Resources!.Configuration!.ScreenWidthDp>=740?4:2;
        for(int offset=0;offset<4;offset+=columns)
        {
            var band=Line();
            band.BaselineAligned=false;
            grid.AddView(band,new LP(-1,-2){TopMargin=offset==0?0:Dp(10)});
            for(int i=offset;i<offset+columns;i++)
            {
                var metric=metrics[i];
                var tile=Column();tile.Background=Shape(surface,18,true);
                tile.SetPadding(Gap(12),Gap(10),Gap(12),Gap(10));
                var label=Text(metric.Label,13,muted);
                var value=Text(metric.Value,18,i==2&&summary.Speed>0?accent:ink,true);
                var hint=Text(metric.Hint,12,muted);
                void Add(TextView text,int min,int max,int height)
                {
                    text.SetSingleLine(true);
                    text.Gravity=GravityFlags.CenterVertical;
                    text.SetAutoSizeTextTypeUniformWithConfiguration(min,Math.Max(min+1,(int)(max*font)),1,(int)Android.Util.ComplexUnitType.Sp);
                    tile.AddView(text,new LP(-1,Gap(height)));
                }
                Add(label,10,13,19);Add(value,11,19,31);Add(hint,9,12,19);
                band.AddView(tile,new LP(0,-2,1){LeftMargin=i==offset?0:Dp(9)});
            }
        }
        return grid;
    }
    private View TaskTools(Row row)
    {
        var stack=Column();
        var heading=Line();
        var title=Text(L.T("传输任务  ")+row.Title,16,ink,true);
        title.SetSingleLine(true);
        title.SetAutoSizeTextTypeUniformWithConfiguration(11,Math.Max(14,(int)(16*font)),1,(int)Android.Util.ComplexUnitType.Sp);
        heading.AddView(title,new LP(0,Dp(42),1));
        title.Gravity=GravityFlags.CenterVertical;
        if(!editing)heading.AddView(Icon("info",L.T("统计说明"),()=>Dialog(L.T("统计说明"),ProgressSummary.Explanation),false,40));
        if(!editing&&row.Title!="0")
        {
            var label=int.Parse(row.Title)>progressLimit
                ?(row.Marked?L.T("合并已显示"):L.T("展开已显示"))
                :(row.Marked?L.T("全部合并"):L.T("全部展开"));
            heading.AddView(Control(label,ExpandTasks),new LP(Dp(92),-2));
        }
        stack.AddView(heading,new LP(-1,-2));
        var bar=Line();
        var manage=Control(editing?L.T("完成"):L.T("批量管理"),Edit);manage.Background=Shape(soft,14);
        bar.AddView(manage,new LP(Dp(89),Dp(44)){RightMargin=Dp(10)});
        var rail=new FrameLayout(owner){Background=Shape(Mix(surface,muted,dark?.20f:.1f),15)};
        var track=Line();track.SetPadding(Dp(3),Dp(3),Dp(3),Dp(3));
        var choices=Line();
        string? previous=slideFrom;slideFrom=null;
        static int Index(string value)=>value=="send"?1:value=="receive"?2:0;
        choices.SetPadding(Dp(3),Dp(3),Dp(3),Dp(3));
        foreach(var (id,label) in new[]{("",L.T("全部")),("send",L.SendFilter),("receive",L.ReceiveFilter)})
        {
            var option=Control(label,()=>FilterProgress(id));
            option.SetPadding(0,0,0,0);option.Selected=filter==id;
            option.SetTextColor(option.Selected?accent:muted);
            var tile=new View(owner);
            track.AddView(tile,new LP(0,Dp(38),1));
            if(option.Selected)
            {
                tile.Background=Shape(surface,12);
                if(previous!=null&&canAnimate)
                {
                    int delta=Index(previous)-Index(id);
                    tile.LayoutChange+=(_,_)=>{
                        if(delta==0||disposed||tile.Width<=0)return;
                        tile.TranslationX=delta*tile.Width;delta=0;
                        tile.Animate()!.TranslationX(0).SetDuration(210)!
                            .SetInterpolator(new Android.Views.Animations.PathInterpolator(.2f,.85f,.25f,1))!.Start();
                    };
                }
            }
            choices.AddView(option,new LP(0,Dp(38),1));
        }
        rail.AddView(track,new FrameLayout.LayoutParams(-1,-2));
        rail.AddView(choices,new FrameLayout.LayoutParams(-1,-2));
        bar.AddView(rail,new LP(0,-2,1));
        stack.AddView(bar,new LP(-1,-2){TopMargin=Dp(2),BottomMargin=Dp(4)});
        return stack;
    }
    private View TaskCard(Row row,Holder holder)
    {
        var job=row.Transfer!;
        bool open=row.Detail=="open",multi=row.Title=="select";
        bool stopped=job.State is "cancelled" or "rejected";
        Color status=job.Failed?danger:stopped?muted:accent;
        var card=Column();card.Background=TaskSurface(true,!open);
        card.SetPadding(Gap(14),Gap(14),Gap(14),Gap(9));
        var head=Line();
        var icon=new FrameLayout(owner){Background=Shape(soft,12)};
        icon.AddView(new Glyph(owner,job.Sent?"upload":"update",accent),new FrameLayout.LayoutParams(Dp(20),Dp(20),GravityFlags.Center));
        head.AddView(icon,new LP(Dp(35),Dp(35)){RightMargin=Dp(10)});
        var name=Text(job.Name,15,ink,true);
        if(!open){name.SetSingleLine(true);name.Ellipsize=Android.Text.TextUtils.TruncateAt.Middle;}
        head.AddView(name,new LP(0,-2,1));
        var badge=Text(job.Status,12,status,true);badge.Gravity=GravityFlags.Center;
        badge.Background=Shape(Mix(surface,status,.105f),8);badge.SetPadding(Dp(7),Dp(5),Dp(7),Dp(5));
        head.AddView(badge,new LP(-2,-2){LeftMargin=Dp(7)});
        card.AddView(head,new LP(-1,-2));
        var byline=Line();byline.BaselineAligned=false;
        var peer=Text(job.Caption,13,muted);peer.SetSingleLine(true);peer.Ellipsize=Android.Text.TextUtils.TruncateAt.End;
        byline.AddView(peer,new LP(0,-2,1));
        byline.AddView(Text(job.Spec,12,muted),new LP(-2,-2){LeftMargin=Dp(8)});
        card.AddView(byline,new LP(-1,-2){TopMargin=Gap(8)});
        var track=new ProgressBar(owner,null,Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max=1000,ProgressTintList=Android.Content.Res.ColorStateList.ValueOf(status),
            ProgressBackgroundTintList=Android.Content.Res.ColorStateList.ValueOf(Mix(surface,muted,.17f)),
            Progress=(int)(1000*job.Ratio),ContentDescription=L.F($"传输进度 {job.Ratio*100:0}%")
        };
        card.AddView(track,new LP(-1,Dp(10)){TopMargin=Gap(8)});
        var caption=Line();
        var amount=Text(job.Amount,13,muted);
        amount.SetSingleLine(true);amount.SetAutoSizeTextTypeUniformWithConfiguration(10,Math.Max(12,(int)(13*font)),1,(int)Android.Util.ComplexUnitType.Sp);
        caption.AddView(amount,new LP(0,Gap(23),1));
        var percentage=Text($"{job.Ratio*100:0}%",13,status,true);
        caption.AddView(percentage);
        card.AddView(caption,new LP(-1,-2));
        if(job.Note!=""||job.State=="transferring")
        {
            var note=Text(job.Note,12,job.Failed?danger:muted);
            if(!open){note.SetMaxLines(2);note.Ellipsize=Android.Text.TextUtils.TruncateAt.End;}
            card.AddView(note,new LP(-1,-2){TopMargin=Dp(3)});
            note.Visibility=job.Note==""?ViewStates.Gone:ViewStates.Visible;
            if(job.State=="transferring")holder.UpdateProgress=update=>
            {
                int next=(int)(1000*update.Ratio);
                track.SetProgress(next,canAnimate&&next>track.Progress&&track.IsShown);
                track.ContentDescription=L.F($"传输进度 {update.Ratio*100:0}%");
                percentage.Text=$"{update.Ratio*100:0}%";
                amount.Text=update.Amount;note.Text=update.Note;
                note.Visibility=update.Note==""?ViewStates.Gone:ViewStates.Visible;
            };
        }
        var actions=Line();actions.BaselineAligned=false;
        void Add(string label,Action run)
        {
            var button=Control(label,run);
            actions.AddView(button,new LP(0,Dp(42),1));
        }
        if(multi)
        {
            if(row.Tap==null)
            {
                card.AddView(Text(L.T("任务结束后可选择"),12,muted),new LP(-1,-2){TopMargin=Gap(5)});
                return card;
            }
            if(row.Marked)card.Background=Shape(soft,20);
            Add(row.Marked?L.T("取消选择"):L.T("选择记录"),row.Tap);
        }
        else
        {
            var task=tasks.FirstOrDefault(t=>t.S("id")==job.Id);
            if(task.ValueKind!=System.Text.Json.JsonValueKind.Object)return card;
            foreach(var action in Operations(task))Add(action.Title,action.Tap!);
            if(!open&&job.State=="completed"&&!job.Sent&&task.S("folder")!="")
                Add(task.S("folder").StartsWith("lantern-public:")?L.T("保存目录"):L.T("查看文件"),()=>_=Call(new{type="open-folder",id=job.Id}));
            Add(open?L.T("收起详情"):L.T("文件详情"),row.Tap!);
        }
        card.AddView(actions,new LP(-1,-2){TopMargin=Dp(3)});
        // Child controls are focusable. Route the rest of the surface to the same toggle.
        card.Click+=(_,_)=>Act(row.Tap);
        return card;
    }
}
