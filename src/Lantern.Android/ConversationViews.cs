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
    private EditText? input;
    private View? submit;
    private TextView? sendLabel;
    private string dockId="";
    private void Dock()
    {
        string id=page+key+editing+themeRevision+UpdateDockLabel;
        if(id==dockId)return;
        dockId=id;
        bool restore=page=="chat"&&input?.HasFocus==true;
        int selectionStart=input?.SelectionStart??0,selectionEnd=input?.SelectionEnd??0;
        dock.RemoveAllViews();input=null;submit=null;sendLabel=null;
        dock.Visibility=ViewStates.Gone;
        if(page is not ("chat" or "send" or "guide")&&!editing&&UpdateDockLabel=="")return;
        dock.Visibility=ViewStates.Visible;
        dock.SetBackgroundColor(Color.Transparent);
        if(page=="updates")
        {
            var (label,command)=UpdateAction();
            var button=Control(label,()=>
            {
                if(command!=""&&page=="updates"&&UpdateAction().Command==command)_=UpdateCommand(command);
            },true);
            button.Enabled=command!="";
            button.Alpha=button.Enabled?1f:.64f;
            button.SetMinHeight(Dp(50));
            button.Background=Shape(accent,17);
            dock.AddView(button,new LP(-1,-2));
            return;
        }
        if(page=="guide")
        {
            var done=Control(L.T("完成"),()=>Back(),true);
            dock.AddView(done,new LP(-1,Dp(50)));
            return;
        }
        if(editing||page=="send")
        {
            var button=Line();button.SetGravity(GravityFlags.Center);
            button.Background=Shape(editing?danger:accent,17);button.SetMinimumHeight(Dp(50));
            sendLabel=Text("",16,editing?(dark?Color.Black:Color.White):onAccent,true);
            button.AddView(sendLabel);
            Tappable(button,()=>{if(editing)Delete(chosen.ToArray());else _=Send();},editing?L.T("删除选中记录"):L.T("发送"));
            submit=button;
            if(editing){dock.AddView(button,new LP(-1,-2));return;}
            var files=selection.Items("selection");
            var stack=Column();
            var summary=Line();
            summary.Background=Shape(surface,17,true);
            summary.SetPadding(Dp(14),Dp(9),Dp(14),Dp(9));
            string label=L.F($"待发送  ·  {files.Length} 个文件  ·  {Bytes(files.Sum(f=>f.N("size")))}");
            string name=files.FirstOrDefault().S("name")+(files.Length>1?L.T(" 等"):"");
            var copy=Column();
            var caption=Text(label,14,ink,true);
            copy.AddView(caption);
            var detail=Text(name,13,muted);
            detail.SetSingleLine(true);detail.Ellipsize=Android.Text.TextUtils.TruncateAt.Middle;
            if(owner.Resources!.Configuration!.ScreenHeightDp>=420)copy.AddView(detail);
            summary.AddView(copy,new LP(0,-2,1));
            summary.AddView(new Glyph(owner,"chevron",accent),new LP(Dp(18),Dp(18)));
            summary.SetMinimumHeight(Dp(48));
            Tappable(summary,()=>{if(!sending)Open("outbox");},label+L.T("，查看待发送文件"));
            stack.AddView(summary,new LP(-1,-2){BottomMargin=Dp(7)});
            stack.AddView(button,new LP(-1,-2));
            dock.AddView(stack,new LP(-1,-2));
            return;
        }
        string conversation=key;
        var add=Icon("plus",L.T("添加文件"),()=>_=Pick(conversation));
        dock.AddView(add);
        var editor=new EditText(owner)
        {
            Hint=L.T("输入消息"),TextSize=16*font,Text=drafts.GetValueOrDefault(key,""),Background=Shape(surface,19,true),
            Gravity=GravityFlags.CenterVertical,InputType=Android.Text.InputTypes.ClassText|Android.Text.InputTypes.TextFlagMultiLine|Android.Text.InputTypes.TextFlagCapSentences
        };
        editor.SetPadding(Dp(13),Dp(9),Dp(13),Dp(9));editor.SetTextColor(ink);editor.SetHintTextColor(muted);
        editor.SetMinHeight(Dp(45));editor.SetMaxLines(owner.Resources!.Configuration!.ScreenHeightDp<440?2:5);
        editor.SetSelection(editor.Text?.Length??0);
        editor.TextChanged+=(_,_)=>{
            if(input!=editor)return;
            drafts[conversation]=editor.Text??"";UpdateDock();
        };
        input=editor;
        dock.AddView(editor,new LP(0,-2,1){LeftMargin=Dp(3),RightMargin=Dp(9)});
        submit=Icon("plane",L.T("发送消息"),()=>_=SendText(),true);
        dock.AddView(submit);
        if(restore)editor.Post(()=>
        {
            if(disposed||editor!=input||key!=conversation||!editor.Enabled||!editor.IsAttachedToWindow)return;
            int length=editor.Text?.Length??0;
            editor.RequestFocus();
            editor.SetSelection(Math.Clamp(selectionStart,0,length),Math.Clamp(selectionEnd,0,length));
        });
    }
    private void UpdateDock()
    {
        if(submit==null)return;
        bool enabled;
        if(sendLabel!=null)
        {
            sendLabel.Text=editing?L.F($"删除已选记录（{chosen.Count}）"):targets.Count==0?L.T("请选择接收设备"):L.F($"发送给 {targets.Count} 台设备");
            submit.ContentDescription=sendLabel.Text;
            enabled=editing?chosen.Count>0:targets.Count>0&&targets.All(k=>Peer(k).B("online"))&&!sending;
        }
        else
        {
            var peer=Peer(key);
            if(input!=null)
            {
                input.Enabled=peer.B("trusted");
                input.Hint=!peer.B("trusted")?L.T("此会话仅供查看"):!peer.B("online")?L.T("对方离线，可先写草稿"):L.T("输入消息");
            }
            enabled=!sending&&peer.B("online")&&!string.IsNullOrWhiteSpace(input?.Text);
            if(dock.GetChildAt(0) is {} plus){plus.Enabled=peer.B("online");plus.Alpha=plus.Enabled?1:.48f;}
        }
        submit.Enabled=enabled;submit.Alpha=enabled?1:.52f;
    }
    private async Task SendText()
    {
        var peer=Peer(key);
        var text=input?.Text?.Trim();
        if(sending||!peer.B("online")||string.IsNullOrWhiteSpace(text))return;
        sending=true;UpdateDock();
        string which=key;
        var result=await Call(new{type="chat-send",peerId=peer.S("id"),text});
        sending=false;
        if(disposed)return;
        if(result.B("ok")&&drafts.GetValueOrDefault(which)?.Trim()==text)
        {
            drafts.Remove(which);
            if(page=="chat"&&key==which&&input!=null)
            {
                input.Text="";ScrollEnd();
                var id=result.S("id");
                if(canAnimate&&query=="")list.PostDelayed(()=>
                {
                    if(disposed||page!="chat"||key!=which||editing)return;
                    for(int i=list.ChildCount-1;i>=0;i--)
                    {
                        if(list.GetChildAt(i) is not Holder row||row.Item?.TaskId!=id)continue;
                        row.Animate()?.Cancel();row.PivotX=row.Width-Dp(18);row.PivotY=row.Height;
                        row.TranslationY=Dp(18);row.ScaleX=row.ScaleY=.93f;row.Alpha=.38f;
                        row.Animate()!.TranslationY(0)!.ScaleX(1)!.ScaleY(1)!.Alpha(1)!.SetDuration(245)!
                            .SetInterpolator(new Android.Views.Animations.DecelerateInterpolator())!.Start();
                        break;
                    }
                },24);
            }
        }
        UpdateDock();
    }
    private void Search()
    {
        var field=Field(L.T("输入关键词"),query);
        Dialog(L.T("搜索消息或文件"),"",field,L.T("搜索"),()=>{query=field.Text?.Trim()??"";Render();list.SetSelection(0);});
    }
    private Row ClearQuery()=>new("search",L.T("搜索 “")+query+"”",L.T("点击清除搜索"),()=>{query="";Render();if(page=="chat")ScrollEnd();},"compact");
    private bool Match(JsonElement t)=>(t.S("chatText")+" "+t.S("name")).Contains(query,StringComparison.OrdinalIgnoreCase);
    private View ConversationRow(Row row)
    {
        var card=Line();card.Background=Shape(surface,20,true);
        card.SetPadding(Dp(14),Gap(13),Dp(14),Gap(13));
        var avatar=new FrameLayout(owner){Background=Shape(row.Marked?soft:Mix(surface,muted,.12f),15)};
        avatar.AddView(new Glyph(owner,row.Icon,row.Marked?accent:muted),new FrameLayout.LayoutParams(Dp(24),Dp(24),GravityFlags.Center));
        card.AddView(avatar,new LP(Dp(46),Dp(46)){RightMargin=Dp(12)});
        var copy=Column();
        var head=Line();
        var name=Text(row.Title,16,ink,true);name.SetMaxLines(2);name.Ellipsize=Android.Text.TextUtils.TruncateAt.End;
        head.AddView(name,new LP(0,-2,1));
        bool narrow=CompactActions();
        if(!narrow&&!string.IsNullOrEmpty(row.Moment))head.AddView(Text(row.Moment,12,muted),new LP(-2,-2){LeftMargin=Dp(8)});
        copy.AddView(head);
        string stateLine=row.Presence??"";
        if(narrow&&!string.IsNullOrEmpty(row.Moment))stateLine+="  ·  "+row.Moment;
        copy.AddView(Text(stateLine,12.5f,row.Marked?accent:muted),new LP(-1,-2){TopMargin=Dp(3)});
        var excerpt=Text(row.Detail,14,muted);excerpt.SetSingleLine(true);excerpt.Ellipsize=Android.Text.TextUtils.TruncateAt.End;
        copy.AddView(excerpt,new LP(-1,-2){TopMargin=Dp(6)});
        card.AddView(copy,new LP(0,-2,1));
        return card;
    }
    private IEnumerable<Row> Conversations()
    {
        if(query!="")yield return ClearQuery();
        var byKey=tasks.GroupBy(t=>t.S("conversationKey")).ToDictionary(g=>g.Key,g=>g.ToArray());
        var trusted=peers.Where(p=>p.B("trusted")).ToDictionary(p=>p.S("conversationKey"));
        bool any=false;
        foreach(string k in byKey.Keys.Concat(trusted.Keys).Distinct())
        {
            if(k=="")continue;
            var peer=trusted.GetValueOrDefault(k);
            var items=byKey.GetValueOrDefault(k,[]);
            var t=items.FirstOrDefault();
            string name=peer.B("trusted")?peer.S("name"):t.S("peer")+L.T(" · 历史会话");
            if(query!=""&&!name.Contains(query,StringComparison.OrdinalIgnoreCase)&&!items.Any(Match))continue;
            string preview=t.S("kind")=="text"?t.S("chatText"):t.S("name");
            string status=peer.B("trusted")?peer.S("connectionLabel"):L.T("已解除配对");
            preview=preview.Replace('\n',' ').Replace('\r',' ').Trim();
            if(preview!=""&&t.S("kind")!="text")preview=L.T("文件 · ")+preview;
            yield return new(peer.B("trusted")?peer.Icon():"chat",name,preview==""?L.T("开始对话"):preview,
                ()=>Open("chat",k),"conversation",Marked:peer.B("online"),TaskId:k,Moment:t.Time(),Presence:status);
            any=true;
        }
        if(!any)yield return query!=""?new("search",L.T("没有匹配的会话")):new("chat",L.T("开始新的对话"),L.T("与同一局域网的设备配对后，可发送消息和附件。"),()=>Pair());
    }
    private IEnumerable<Row> Messages()
    {
        var items=tasks.Where(t=>t.S("conversationKey")==key&&Match(t)).ToArray();
        if(editing)yield return Batch(items);
        if(query!="")yield return ClearQuery();
        if(items.Length==0)yield return new("chat",query==""?L.T("还没有消息"):L.T("没有搜索结果"),query==""?L.T("输入消息，或点下方加号选择文件。"):"");
        foreach(var t in items.Reverse())
        {
            string id=t.S("id");
            bool text=t.S("kind")=="text",sent=t.S("direction")=="send";
            string stateLabel=t.S("state") switch
            {
                "completed"=>sent?L.T("已送达"):"",
                "failed"=>sent?L.T("发送失败"):L.T("接收失败"),
                "connecting" or "transferring" or "queued" when text=>L.T("发送中"),
                _=>t.Status()
            };
            string status=string.Join(" · ",new[]{text?"":Bytes(t.N("total")),t.Time(),stateLabel}.Where(s=>s!=""));
            yield return new(text?"chat":"file",text?t.S("chatText"):t.S("name"),status,()=>
            {
                if(editing){Select(t);return;}
                MessageMenu(id);
            },editing?"card":sent?"outgoing":"message",Marked:chosen.Contains(id),TaskId:id,Failed:t.S("state")=="failed");
        }
    }
    private View MessageBubble(Row row,Holder holder)
    {
        bool mine=row.Kind=="outgoing",file=row.Icon=="file";
        var wrap=Column();wrap.SetGravity(mine?GravityFlags.Right:GravityFlags.Left);
        int limit=Math.Max(132,Math.Min(520,(int)(owner.Resources!.Configuration!.ScreenWidthDp*.78f)));
        var group=Column();holder.Bubble=group;group.SetGravity(mine?GravityFlags.Right:GravityFlags.Left);
        var bubble=Line();bubble.Background=Shape(mine?soft:surface,19);
        bubble.SetPadding(Dp(15),Dp(11),Dp(15),Dp(11));
        if(file)bubble.AddView(new Glyph(owner,"file",accent),new LP(Dp(24),Dp(24)){RightMargin=Dp(9)});
        var body=Text(row.Title,16,ink,file);body.SetMaxWidth(Dp(limit-(file?63:30)));
        bubble.AddView(body,new LP(-2,-2));
        group.AddView(bubble,new LP(-2,-2));
        var meta=Text(row.Detail,12,row.Failed?danger:muted);
        meta.Gravity=GravityFlags.Right;meta.SetMaxWidth(Dp(limit));
        group.AddView(meta,new LP(-2,-2){TopMargin=Dp(4),Gravity=GravityFlags.Right});
        wrap.AddView(group,new LP(-2,-2));
        return wrap;
    }
    private PopupWindow? actionMenu;
    private void MessageMenu(string id)
    {
        if(editing||page!="chat"||disposed)return;
        var item=tasks.FirstOrDefault(t=>t.S("id")==id&&t.S("conversationKey")==key);
        if(item.S("id")=="")return;
        var anchor=Enumerable.Range(0,list.ChildCount).Select(i=>list.GetChildAt(i)).OfType<Holder>()
            .FirstOrDefault(h=>h.Item?.TaskId==id)?.Bubble;
        if(anchor==null||!anchor.IsAttachedToWindow)return;
        actionMenu?.Dismiss();
        var items=Column();
        var scroll=new ScrollView(owner){VerticalScrollBarEnabled=false,OverScrollMode=OverScrollMode.Never};
        scroll.AddView(items);
        int width=Math.Min(list.Width-2*Gutter(),Dp(236));
        if(width<1)return;
        var popup=new PopupWindow(scroll,width,-2,true){OutsideTouchable=true,Elevation=Dp(12)};
        popup.SetBackgroundDrawable(Shape(surface,19,true));
        items.SetPadding(Dp(6),Dp(6),Dp(6),Dp(6));
        void Add(string label,Action? action,string symbol,bool destructive=false)
        {
            if(action==null)return;
            var row=Line();row.SetMinimumHeight(Dp(46));row.SetPadding(Dp(10),Dp(7),Dp(10),Dp(7));
            row.AddView(new Glyph(owner,symbol,destructive?danger:accent),new LP(Dp(21),Dp(21)){RightMargin=Dp(11)});
            var title=Text(label,14.5f,destructive?danger:ink);
            title.SetMaxLines(2);title.Ellipsize=Android.Text.TextUtils.TruncateAt.End;
            row.AddView(title,new LP(0,-2,1));
            Tappable(row,()=>{
                popup.Dismiss();
                if(page=="chat"&&tasks.Any(t=>t.S("id")==id&&t.S("conversationKey")==key))action();
            },label);
            items.AddView(row,new LP(-1,-2));
        }
        if(item.S("kind")=="text")
            Add(L.T("复制消息"),()=>{
                ((ClipboardManager)owner.GetSystemService(Context.ClipboardService)!).PrimaryClip=ClipData.NewPlainText(L.T("消息"),item.S("chatText"));
                Notify(L.T("已复制消息"));
            },"copy");
        if(item.S("state")=="failed"&&item.S("message") is {Length:>0} reason)
            Add(L.T("未能送达"),()=>Dialog(L.T("未能送达"),reason),"info");
        foreach(var row in Operations(item))Add(row.Title,row.Tap,row.Icon,row.Icon=="stop");
        if(item.Done())Add(L.T("选择记录"),()=>{editing=true;chosen.Clear();chosen.Add(id);Render();},"check");
        foreach(var row in Details(item))Add(row.Title,row.Tap,row.Icon,row.Kind=="danger");
        if(items.ChildCount==0)return;
        items.Measure(View.MeasureSpec.MakeMeasureSpec(width,MeasureSpecMode.Exactly),View.MeasureSpec.MakeMeasureSpec(0,MeasureSpecMode.Unspecified));
        popup.Height=Math.Min(items.MeasuredHeight,Math.Max(Dp(54),popup.GetMaxAvailableHeight(anchor)-Dp(14)));
        popup.DismissEvent+=(_,_)=>{if(actionMenu==popup)actionMenu=null;};
        actionMenu=popup;
        if(canAnimate&&Android.Animation.ValueAnimator.AreAnimatorsEnabled())
        {
            popup.SetEnterTransition(new Android.Transitions.Fade().SetDuration(155));
            popup.SetExitTransition(new Android.Transitions.Fade().SetDuration(110));
        }
        popup.ShowAsDropDown(anchor,0,Dp(5),item.S("direction")=="send"?GravityFlags.Right:GravityFlags.Left);
    }
    private void Select(JsonElement t)
    {
        if(!t.Done()){Notify(L.T("无法删除进行中的记录"));return;}
        string id=t.S("id");
        if(!chosen.Remove(id)&&chosen.Count<500)chosen.Add(id);
        Render();
    }
    private Row Batch(JsonElement[] visible)=>new("",L.T("已选择 ")+chosen.Count+L.T(" 条"),
        chosen.Count>0?L.T("取消全选"):L.T("全选已显示的结束记录（最多 500 条）"),()=>
    {
        if(chosen.Count>0)chosen.Clear();
        else foreach(var item in visible.Where(t=>t.Done()).Take(500))chosen.Add(item.S("id"));
        Render();
    });
    private void Delete(string[] ids)
    {
        if(ids.Length is 0 or >500)return;
        bool files=tasks.Any(t=>ids.Contains(t.S("id"))&&t.S("kind")!="text");
        Confirm(L.F($"删除 {ids.Length} 条记录？"),files?L.T("删除后无法恢复，已保存的文件会保留。"):L.T("只删除本机消息，删除后无法恢复。"),L.T("删除记录"),async ()=>
        {
            if(!(await Call(new{type="delete-records",ids,confirmed=true})).B("ok")||disposed)return;
            foreach(var id in ids)expanded.Remove(id);
            if(editing)Edit();else Render();
        });
    }
}
