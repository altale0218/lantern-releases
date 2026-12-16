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
    private sealed record Row(string Icon,string Title,string Detail="",Action? Tap=null,string Kind="card",
        bool Marked=false,string? Toggle=null,double? Ratio=null,string? Preview=null,string? File=null,string? TaskId=null,
        ProgressSummary? Summary=null,ProgressItem? Transfer=null,bool Nested=false,bool Last=false,UpdateDisplay? Update=null,
        bool JoinedAbove=false,bool JoinedBelow=false);
    private sealed class Holder(Context c):FrameLayout(c)
    {
        internal Row? Item;
        internal int Revision;
        internal Action<ProgressItem>? UpdateProgress;
    }
    private sealed class Feed(NativeShell screen):BaseAdapter<Row>
    {
        private Row[] data=[];
        private int revision;
        public override Row this[int position]=>data[position];
        public override int Count=>data.Length;
        public override long GetItemId(int position)=>position;
        public override bool AreAllItemsEnabled()=>false;
        public override bool IsEnabled(int position)=>data[position].Tap!=null;
        internal void Submit(Row[] next,int theme)
        {
            bool refresh=theme!=revision||next.Length!=data.Length;
            for(int i=0;i<next.Length&&!refresh;i++)
                refresh=!Same(next[i],data[i]);
            data=next;revision=theme;
            if(refresh)NotifyDataSetChanged();
        }
        private static bool Same(Row a,Row b)=>(a with{Tap=null})==(b with{Tap=null})&&(a.Tap==null)==(b.Tap==null);
        public override View GetView(int position,View? convertView,ViewGroup? parent)
        {
            var box=convertView as Holder??new Holder(screen.owner);
            var item=data[position];
            if(box.Revision==revision&&box.Item is {} current&&Same(current,item))return box;
            if(box.Revision==revision&&box.UpdateProgress!=null&&box.Item is {Transfer:{} prior} old&&
                item.Transfer is {State:"transferring"} update&&Same(old,item with{Transfer=prior})&&
                prior with{Amount=update.Amount,Ratio=update.Ratio,Note=update.Note}==update)
            {
                box.UpdateProgress(update);box.Item=item;
                return box;
            }
            box.UpdateProgress=null;box.RemoveAllViews();box.Item=item;box.Revision=revision;
            bool dense=item.Kind is "message" or "outgoing" or "compact";
            var width=screen.owner.Resources!.Configuration!.ScreenWidthDp;
            int gutter=screen.Dp(Math.Max(width<355?12:16,(width-730)/2));
            int space=screen.Gap(dense?3:5);
            box.SetPadding(gutter,item.Nested||item.JoinedAbove?0:item.Kind=="section"?screen.Gap(14):space,gutter,
                item.JoinedBelow||item.Nested&&!item.Last||item.Transfer!=null&&item.Detail=="open"?0:space);
            var content=screen.Content(item,box);
            box.AddView(content,new FrameLayout.LayoutParams(-1,-2));
            return box;
        }
    }
    private LinearLayout Column()=>new(owner){Orientation=Orientation.Vertical};
    private LinearLayout Line()
    {
        var row=new LinearLayout(owner){Orientation=Orientation.Horizontal};
        row.SetGravity(GravityFlags.CenterVertical);
        return row;
    }
    private GradientDrawable Shape(Color color,float radius=20,bool border=false)
    {
        var bg=new GradientDrawable();bg.SetColor(color);bg.SetCornerRadius(Dp(radius));
        if(border)bg.SetStroke(Math.Max(1,Dp(.65f)),stroke);
        return bg;
    }
    private TextView Text(string label,float size,Color color,bool bold=false)
    {
        var v=new TextView(owner){Text=label,TextSize=size*font};
        v.SetTextColor(color);
        v.SetIncludeFontPadding(false);v.SetLineSpacing(Dp(1),1.08f);
        if(bold)v.SetTypeface(Typeface.Create("sans-serif-medium",TypefaceStyle.Normal),TypefaceStyle.Normal);
        return v;
    }
    private void Tappable(View view,Action action,string label,bool scale=true)
    {
        view.ContentDescription=label;view.Focusable=true;view.Clickable=true;
        view.Click+=(_,_)=>{
            if(canAnimate&&scale)
            {
                view.Animate()?.Cancel();view.ScaleX=view.ScaleY=.94f;
                view.Animate()!.ScaleX(1)!.ScaleY(1)!.SetDuration(175)!.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator())!.Start();
            }
            Act(action);
        };
    }
    private FrameLayout Icon(string symbol,string label,Action action,bool fill=false,int size=44)
    {
        var item=new FrameLayout(owner);
        if(fill)item.Background=Shape(accent,16);
        item.AddView(new Glyph(owner,symbol,fill?onAccent:ink),new FrameLayout.LayoutParams(Dp(23),Dp(23),GravityFlags.Center));
        Tappable(item,action,label);
        item.LayoutParameters=new LP(Dp(size),Dp(size));
        return item;
    }
    private void Header()
    {
        header.RemoveAllViews();header.SetPadding(Dp(Primary?18:4),Dp(5),Dp(10),Dp(5));
        if(!Primary)header.AddView(Icon("back","返回",()=>Back()));
        var title=Text(NavTitle,Primary?22:19,ink,true);
        title.SetMaxLines(1);title.Ellipsize=Android.Text.TextUtils.TruncateAt.End;
        title.SetAutoSizeTextTypeUniformWithConfiguration(14,(int)((Primary?22:19)*font),1,(int)Android.Util.ComplexUnitType.Sp);
        header.AddView(title,new LP(0,-2,1));
        if(page=="transfer")header.AddView(Icon("info","本机连接信息",()=>Open("local-info")));
        if(page is "history" or "chat")header.AddView(Icon("search","搜索",Search));
        if(page=="chat")header.AddView(Icon(editing?"check":"more",editing?"结束多选":"管理记录",Edit));
        if(page=="send")header.AddView(Icon("refresh","刷新设备",RefreshPeers));
        if(page=="diagnostics")header.AddView(Icon("refresh","刷新诊断",()=>_=LoadDiagnostics()));
        if(Primary)
        {
            var update=Icon("update","更新中心",Updates);
            if(state.Get("ota").S("phase") is "available" or "ready")
                update.AddView(new View(owner){Background=Shape(accent)},new FrameLayout.LayoutParams(Dp(8),Dp(8),GravityFlags.Top|GravityFlags.Right){TopMargin=Dp(6),RightMargin=Dp(6)});
            header.AddView(update);
            if(page=="transfer")header.AddView(Icon("plus","配对新设备",()=>Pair(),true,42),new LP(Dp(42),Dp(42)){LeftMargin=Dp(3)});
        }
    }
    private void Navigation(int active)
    {
        footer.RemoveAllViews();
        footer.Visibility=Primary&&!keyboard?ViewStates.Visible:ViewStates.Gone;
        if(!Primary)return;
        footer.SetBackgroundColor(Color.Transparent);
        bool shortScreen=owner.Resources!.Configuration!.ScreenHeightDp<440;
        foreach(var (route,glyph,title) in new[]{("transfer","transfer","传输"),("progress","progress","进度"),("history","chat","聊天"),("settings","settings","设置")})
        {
            bool current=route==page;
            var item=shortScreen?Line():Column();item.SetGravity(GravityFlags.Center);
            item.SetMinimumHeight(Dp(shortScreen?44:52));
            item.Selected=current;
            var pill=new FrameLayout(owner);
            if(current)pill.Background=Shape(soft,18);
            pill.AddView(new Glyph(owner,glyph,current?accent:muted),new FrameLayout.LayoutParams(Dp(23),Dp(23),GravityFlags.Center));
            if(route=="progress"&&active>0)pill.AddView(new View(owner){Background=Shape(accent)},new FrameLayout.LayoutParams(Dp(7),Dp(7),GravityFlags.Top|GravityFlags.Right){TopMargin=Dp(3),RightMargin=Dp(6)});
            item.AddView(pill,new LP(Dp(shortScreen?40:60),Dp(32)));
            var caption=Text(title,12,current?accent:muted,current);caption.SetPadding(0,Dp(3),0,0);
            caption.Gravity=GravityFlags.Center;caption.SetSingleLine(true);
            caption.SetAutoSizeTextTypeUniformWithConfiguration(10,Math.Clamp((int)(12*font),11,15),1,(int)Android.Util.ComplexUnitType.Sp);
            item.AddView(caption,new LP(-2,-2));
            Tappable(item,()=>{if(page==route)list.SmoothScrollToPosition(0);else Tab(route);},title,false);
            footer.AddView(item,new LP(0,-2,1));
            if(current&&canAnimate&&lastPage!=page)
            {
                pill.ScaleX=.68f;pill.ScaleY=.91f;
                pill.Animate()!.ScaleX(1)!.ScaleY(1)!.SetDuration(200)!.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator())!.Start();
            }
        }
        lastPage=page;
    }
    private string lastPage="";
    private View Hero()
    {
        var card=Column();
        var bg=new GradientDrawable(GradientDrawable.Orientation.TlBr,new[]{Mix(surface,accent,dark?.22f:.16f).ToArgb(),Mix(surface,accent,.045f).ToArgb()});
        bg.SetCornerRadius(Dp(28));bg.SetStroke(1,Mix(surface,accent,.23f));card.Background=bg;
        card.SetPadding(Gap(18),Gap(14),Gap(18),Gap(16));
        var head=Line();var words=Column();
        words.AddView(Text("发送文件",23,ink,true));
        var desc=Text("同一网络，文件轻松互传",13,muted);
        desc.SetPadding(0,Gap(5),0,0);words.AddView(desc);
        head.AddView(words,new LP(0,-2,1));
        if(font*ui<1.8f||owner.Resources!.Configuration!.ScreenWidthDp>420)
            head.AddView(new FlightArt(owner,accent),new LP(Dp(owner.Resources!.Configuration!.ScreenWidthDp<355?72:96),Dp(76)));
        card.AddView(head,new LP(-1,-2));
        var button=Line();button.SetGravity(GravityFlags.Center);button.SetMinimumHeight(Gap(52));
        button.Background=Shape(accent,18);button.AddView(new Glyph(owner,"plus",onAccent),new LP(Dp(22),Dp(22)));
        button.AddView(Text("选择文件",17,onAccent,true),new LP(-2,-2){LeftMargin=Dp(7)});
        Tappable(button,()=>_=Pick(),"选择文件");
        card.AddView(button,new LP(-1,-2){TopMargin=Gap(13)});
        var status=Line();status.SetGravity(GravityFlags.Center);
        status.AddView(new Glyph(owner,"lock",muted),new LP(Dp(14),Dp(14)));
        status.AddView(Text("加密直传  ·  支持多选",12,muted),new LP(-2,-2){LeftMargin=Dp(5)});
        card.AddView(status,new LP(-1,-2){TopMargin=Gap(11)});
        return card;
    }
    private View Content(Row r,Holder holder)
    {
        if(r.Kind=="hero")return Hero();
        if(r.Update is {} update)return UpdateCard(r,update);
        if(r.Kind=="hint")
        {
            var hint=Text(r.Title,13,muted);
            hint.SetPadding(Dp(10),0,Dp(10),Dp(4));return hint;
        }
        if(r.Summary!=null)return Stats(r.Summary);
        if(r.Kind=="filters")return TaskTools(r);
        if(r.Transfer!=null)return TaskCard(r,holder);
        if(r.Kind=="peer")return PeerCard(r);
        if(r.Kind=="section")
        {
            var band=Line();
            band.SetPadding(Dp(3),0,Dp(3),Gap(3));
            band.AddView(Text(r.Title,17,ink,true),new LP(0,-2,1));
            if(r.Detail!="")band.AddView(Text(r.Detail,13,muted));
            if(r.Tap!=null)band.AddView(Icon(r.Icon,"刷新设备",r.Tap,false,40));
            return band;
        }
        bool bubble=r.Kind is "message" or "outgoing",sent=r.Kind=="outgoing",primary=r.Kind=="primary",destructive=r.Kind=="danger";
        bool compact=r.Kind=="compact";
        Color tone=destructive?danger:r.Marked?accent:ink;
        var card=Line();
        card.Background=Shape(primary?accent:r.Marked||sent?soft:surface,bubble?19:21,!bubble&&!primary);
        if(r.Nested)card.Background=TaskSurface(false,r.Last);
        if(r.JoinedAbove||r.JoinedBelow)card.Background=TaskSurface(!r.JoinedAbove,!r.JoinedBelow);
        int y=Gap(bubble?10:compact?11:15);
        card.SetPadding(Gap(14),y,Gap(14),y);
        card.SetMinimumHeight(Dp(50));
        if(!bubble&&r.Icon!=""&&r.Kind!="choice")
        {
            var icon=new FrameLayout(owner){Background=Shape(destructive?Alpha(danger,25):primary?Alpha(onAccent,25):soft,14)};
            icon.AddView(new Glyph(owner,r.Icon,destructive?danger:primary?onAccent:accent),new FrameLayout.LayoutParams(Dp(22),Dp(22),GravityFlags.Center));
            int side=Gap(compact?34:41);
            card.AddView(icon,new LP(side,side){RightMargin=Gap(12)});
            if(r.Preview!=""&&r.Preview!=null||r.File!=null)_=Thumbnail(holder,r,icon);
        }
        var copy=Column();
        var heading=Text(r.Title,primary?17:bubble?16:15.5f,primary?onAccent:tone,!bubble);
        if(r.Kind=="conversation"){heading.SetMaxLines(2);heading.Ellipsize=Android.Text.TextUtils.TruncateAt.End;}
        copy.AddView(heading,new LP(-1,-2));
        if(r.Detail!="")
        {
            var detail=Text(r.Detail,bubble?12:13,primary?onAccent:muted);
            if(r.Kind=="conversation"){detail.SetMaxLines(2);detail.Ellipsize=Android.Text.TextUtils.TruncateAt.End;}
            detail.SetPadding(0,Dp(5),0,0);copy.AddView(detail,new LP(-1,-2));
        }
        if(r.Ratio is double fraction)
        {
            var meter=new ProgressBar(owner,null,Android.Resource.Attribute.ProgressBarStyleHorizontal)
            {
                Max=1000,ProgressTintList=Android.Content.Res.ColorStateList.ValueOf(accent),
                Progress=(int)Math.Clamp(1000*fraction,0,1000)
            };
            copy.AddView(meter,new LP(-1,Dp(9)){TopMargin=Gap(7)});
        }
        card.AddView(copy,new LP(0,-2,1));
        if(r.Kind=="choice")
        {
            card.Selected=r.Marked;
            if(r.Marked)card.AddView(new Glyph(owner,"check",accent),new LP(Dp(21),Dp(21)){LeftMargin=Gap(10)});
        }
        else if(r.Toggle is {} toggle)
        {
            int[][] states=[[Android.Resource.Attribute.StateChecked],[]];
            var sw=new Switch(owner)
            {
                Checked=r.Marked,ShowText=false,ContentDescription=r.Title,
                ThumbTintList=new Android.Content.Res.ColorStateList(states,[accent.ToArgb(),muted.ToArgb()]),
                TrackTintList=new Android.Content.Res.ColorStateList(states,[Alpha(accent,100).ToArgb(),Alpha(muted,75).ToArgb()])
            };
            sw.SetMinHeight(Dp(44));sw.CheckedChange+=(_,e)=>{if(!disposed&&e.IsChecked!=settings.B(toggle))ChangeToggle(sw,toggle,e.IsChecked);};
            card.AddView(sw,new LP(-2,-2){LeftMargin=Gap(8)});
            card.Click+=(_,_)=>{if(sw.Enabled)sw.Toggle();};
        }
        else if(r.Tap!=null&&!bubble&&!primary&&!r.Nested&&(r.Kind=="link"||page is "settings" or "history" || page=="send"&&r.Marked || page=="transfer"&&r.Icon is "phone" or "desktop" or "tablet"))
            card.AddView(new Glyph(owner,r.Marked?"check":"chevron",r.Marked?accent:muted),new LP(Dp(17),Dp(17)){LeftMargin=Gap(7)});
        if(r.JoinedBelow)
        {
            var group=Column();group.AddView(card,new LP(-1,-2));
            var line=new FrameLayout(owner);line.SetBackgroundColor(surface);
            line.AddView(new View(owner){Background=new ColorDrawable(stroke)},new FrameLayout.LayoutParams(-1,1){LeftMargin=Gap(r.Icon==""?15:60),RightMargin=Gap(14)});
            group.AddView(line,new LP(-1,1));return group;
        }
        if(!bubble)return card;
        var wrap=Line();
        wrap.SetPadding(sent?Dp(42):0,0,sent?0:Dp(42),0);
        wrap.AddView(card,new LP(-1,-2));
        return wrap;
    }
    private async Task Thumbnail(Holder holder,Row r,FrameLayout icon)
    {
        try
        {
            string? data=r.Preview;
            if(data==null)
            {
                var result=await Call(new{type="preview-thumbnails",items=new[]{new{taskId=r.TaskId,fileId=r.File}}},false);
                data=result.Items("thumbnails").FirstOrDefault().S("source");
            }
            if(data==null||!data.StartsWith("data:image/")||data.Length>180000)return;
            byte[] bytes=Convert.FromBase64String(data[(data.IndexOf(',')+1)..]);
            using var bitmap=await BitmapFactory.DecodeByteArrayAsync(bytes,0,bytes.Length);
            if(bitmap==null||disposed||holder.Item!=r||icon.Handle==IntPtr.Zero)return;
            var image=new ImageView(owner);
            image.SetScaleType(ImageView.ScaleType.CenterCrop);image.SetImageBitmap(bitmap);
            icon.ClipToOutline=true;icon.RemoveAllViews();icon.AddView(image,new FrameLayout.LayoutParams(-1,-1));
        }
        catch(Exception ex)when(ex is not OutOfMemoryException){/* A thumbnail is optional. */}
    }
}
