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
    private bool MenuPage=>page is "settings" or "options" or "privacy" or "local-info" or "guide" or "updates"
        or "update-source" or "update-channel" or "release-notes" or "diagnostics";
    private int Gutter()
    {
        int width=owner.Resources!.Configuration!.ScreenWidthDp;
        return Dp(Math.Max(width<355?12:16,(width-730)/2));
    }
    private sealed record Row(string Icon,string Title,string Detail="",Action? Tap=null,string Kind="card",
        bool Marked=false,string? Toggle=null,double? Ratio=null,string? Preview=null,string? File=null,string? TaskId=null,
        ProgressSummary? Summary=null,ProgressItem? Transfer=null,bool Nested=false,bool Last=false,UpdateDisplay? Update=null,
        bool JoinedAbove=false,bool JoinedBelow=false,bool Failed=false,string? Moment=null,string? Presence=null);
    private sealed class Holder(NativeShell shell):FrameLayout(shell.owner)
    {
        internal Row? Item;
        internal View? Bubble;
        internal int Revision;
        internal Action<ProgressItem>? UpdateProgress;
        protected override void OnMeasure(int widthMeasureSpec,int heightMeasureSpec)
        {
            base.OnMeasure(widthMeasureSpec,heightMeasureSpec);
            if(Item is not {Nested:true,TaskId:{} id})return;
            float f=shell.movingDetails.Contains(id)?shell.detailFraction:1f;
            Alpha=Math.Clamp(f*1.4f-.12f,0,1);
            if(f<1)SetMeasuredDimension(MeasuredWidth,Math.Max(1,(int)Math.Round(MeasuredHeight*f)));
        }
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
            var box=convertView as Holder??new Holder(screen);
            var item=data[position];
            if(box.Item?.Transfer!=null&&box.Item.Transfer.Id!=item.Transfer?.Id||box.Item?.Nested==true||box.Item?.Kind=="outgoing"&&box.Item.TaskId!=item.TaskId)
            {
                box.Animate()?.Cancel();box.Alpha=box.ScaleX=box.ScaleY=1;box.TranslationY=0;
            }
            if(box.Revision==revision&&box.Item is {} current&&Same(current,item))return box;
            if(box.Revision==revision&&box.UpdateProgress!=null&&box.Item is {Transfer:{} prior} old&&
                item.Transfer is {State:"transferring"} update&&Same(old,item with{Transfer=prior})&&
                prior with{Amount=update.Amount,Ratio=update.Ratio,Note=update.Note}==update)
            {
                box.UpdateProgress(update);box.Item=item;
                return box;
            }
            box.UpdateProgress=null;box.Bubble=null;box.RemoveAllViews();box.Item=item;box.Revision=revision;
            bool dense=screen.MenuPage&&item.Kind!="section"||item.Kind is "message" or "outgoing" or "compact";
            int gutter=screen.Gutter();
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
        if(!Primary)header.AddView(Icon("back",L.T("返回"),()=>Back()));
        var title=Text(NavTitle,Primary?22:19,ink,true);
        title.SetMaxLines(1);title.Ellipsize=Android.Text.TextUtils.TruncateAt.End;
        title.SetAutoSizeTextTypeUniformWithConfiguration(14,(int)((Primary?22:19)*font),1,(int)Android.Util.ComplexUnitType.Sp);
        header.AddView(title,new LP(0,-2,1));
        if(page=="transfer")header.AddView(Icon("info",L.T("本机连接信息"),()=>Open("local-info")));
        if(page is "history" or "chat")header.AddView(Icon("search",L.T("搜索"),Search));
        if(page=="chat")header.AddView(Icon(editing?"check":"more",editing?L.T("结束多选"):L.T("管理记录"),Edit));
        if(page=="send")header.AddView(Icon("refresh",L.T("刷新设备"),RefreshPeers));
        if(page=="diagnostics")header.AddView(Icon("refresh",L.T("刷新诊断"),()=>_=LoadDiagnostics()));
        if(Primary)
        {
            var update=Icon("update",L.T("更新中心"),Updates);
            if(state.Get("ota").S("phase") is "available" or "ready")
                update.AddView(new View(owner){Background=Shape(accent)},new FrameLayout.LayoutParams(Dp(8),Dp(8),GravityFlags.Top|GravityFlags.Right){TopMargin=Dp(6),RightMargin=Dp(6)});
            header.AddView(update);
            if(page=="transfer")header.AddView(Icon("plus",L.T("配对新设备"),()=>Pair(),true,42),new LP(Dp(42),Dp(42)){LeftMargin=Dp(3)});
        }
    }
    private void Navigation(int active)
    {
        footer.RemoveAllViews();
        footer.Visibility=Primary&&!keyboard?ViewStates.Visible:ViewStates.Gone;
        if(!Primary)return;
        footer.SetBackgroundColor(Color.Transparent);
        bool shortScreen=owner.Resources!.Configuration!.ScreenHeightDp<440;
        foreach(var (route,glyph,title) in new[]{("transfer","transfer",L.T("传输")),("progress","progress",L.T("进度")),("history","chat",L.T("聊天")),("settings","settings",L.T("设置"))})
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
    private bool CompactActions()
    {
        var config=owner.Resources!.Configuration!;
        return config.ScreenWidthDp-2*Gutter()/density<Math.Max(300,276*font*config.FontScale);
    }
    private View Hero()
    {
        bool stack=CompactActions() || (L.Code is "en" or "ja" && owner.Resources!.Configuration!.ScreenWidthDp < 415*font);
        var group=stack?Column():Line();
        void Add(string title,string symbol,bool primary,Action tap)
        {
            var tile=Line();tile.SetGravity(GravityFlags.Center);tile.SetMinimumHeight(Dp(stack?50:58));
            tile.Background=Shape(primary?accent:soft,18);
            var color=primary?onAccent:accent;
            tile.AddView(new Glyph(owner,symbol,color),new LP(Dp(22),Dp(22)));
            tile.AddView(Text(title,16,color,true),new LP(-2,-2){LeftMargin=Dp(8)});
            Tappable(tile,tap,title);
            if(!primary)tile.TooltipText=host.ReceiveLocation;
            int space=primary?0:Dp(10);
            group.AddView(tile,stack?new LP(-1,-2){TopMargin=space}:new LP(0,-2,1){LeftMargin=space});
        }
        Add(L.T("选择文件"),"plane",true,()=>_=Pick());
        Add(L.T("接收文件"),"folder",false,ReceivedFiles);
        return group;
    }
    private View Content(Row r,Holder holder)
    {
        if(r.Kind=="hero")return Hero();
        if(r.Kind=="article")return ReleaseArticle(r.Title);
        if(r.Kind=="conversation")return ConversationRow(r);
        if(r.Update is {} update)return UpdateCard(update);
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
            band.SetPadding(MenuPage?Dp(12):Dp(3),0,Dp(3),Gap(3));
            band.AddView(Text(r.Title,page=="transfer"?16:17,ink,true),new LP(0,-2,1));
            if(r.Detail!="")band.AddView(Text(r.Detail,13,muted));
            if(r.Tap!=null)band.AddView(Icon(r.Icon,L.T("刷新设备"),r.Tap,false,40));
            return band;
        }
        if(r.Kind is "message" or "outgoing")return MessageBubble(r,holder);
        bool primary=r.Kind=="primary",destructive=r.Kind=="danger";
        bool menu=MenuPage;
        bool compact=menu||r.Kind=="compact"||page=="transfer";
        Color tone=destructive?danger:r.Marked&&r.Toggle==null?accent:ink;
        var card=Line();
        card.Background=Shape(primary?accent:r.Marked?soft:surface,21,!primary);
        if(r.Nested)card.Background=TaskSurface(false,r.Last);
        if(r.JoinedAbove||r.JoinedBelow)card.Background=TaskSurface(!r.JoinedAbove,!r.JoinedBelow);
        int y=Gap(menu?10:compact?11:15);
        int leading=menu||page=="transfer"?Dp(12):Gap(14),trailing=leading;
        int side=menu||page=="transfer"?Dp(36):Gap(compact?34:41);
        int spacing=menu||page=="transfer"?Dp(12):Gap(12);
        bool hasIcon=r.Icon!=""&&r.Kind!="choice";
        int textStart=leading+(hasIcon?side+spacing:0);
        card.SetPadding(leading,y,trailing,y);
        card.SetMinimumHeight(Dp(50));
        if(hasIcon)
        {
            var icon=new FrameLayout(owner){Background=Shape(destructive?Alpha(danger,25):primary?Alpha(onAccent,25):soft,menu?12:14)};
            icon.AddView(new Glyph(owner,r.Icon,destructive?danger:primary?onAccent:accent),new FrameLayout.LayoutParams(Dp(22),Dp(22),GravityFlags.Center));
            card.AddView(icon,new LP(side,side){RightMargin=spacing});
            if(r.Preview!=""&&r.Preview!=null||r.File!=null)_=Thumbnail(holder,r,icon);
        }
        var copy=Column();
        var heading=Text(r.Title,primary?17:15.5f,primary?onAccent:tone,page!="transfer"||r.Ratio!=null);
        copy.AddView(heading,new LP(-1,-2));
        if(r.Detail!="")
        {
            var detail=Text(r.Detail,13,primary?onAccent:muted);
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
            sw.SetMinHeight(Dp(44));sw.SetMinWidth(Dp(48));sw.CheckedChange+=(_,e)=>{if(!disposed&&e.IsChecked!=settings.B(toggle))ChangeToggle(sw,toggle,e.IsChecked);};
            card.AddView(sw,new LP(-2,-2){LeftMargin=Gap(8)});
            card.Click+=(_,_)=>{if(sw.Enabled)sw.Toggle();};
        }
        else if(r.Tap!=null&&!primary&&!r.Nested&&(r.Kind=="link"||page is "settings" or "history" || page=="send"&&r.Marked || page=="transfer"&&r.Icon is "phone" or "desktop" or "tablet"))
            card.AddView(new Glyph(owner,r.Marked?"check":"chevron",r.Marked?accent:muted),new LP(Dp(17),Dp(17)){LeftMargin=Gap(7),RightMargin=menu?Dp(6):0});
        if(r.JoinedBelow)
        {
            var group=Column();group.AddView(card,new LP(-1,-2));
            var line=new FrameLayout(owner);line.SetBackgroundColor(surface);
            line.AddView(new View(owner){Background=new ColorDrawable(stroke)},new FrameLayout.LayoutParams(-1,1){LeftMargin=textStart,RightMargin=trailing});
            group.AddView(line,new LP(-1,1));return group;
        }
        return card;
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
