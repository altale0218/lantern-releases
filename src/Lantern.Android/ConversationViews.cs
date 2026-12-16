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
        string id=page+key+editing+themeRevision;
        if(id==dockId)return;
        dockId=id;
        dock.RemoveAllViews();input=null;submit=null;sendLabel=null;
        dock.Visibility=ViewStates.Gone;
        if(page is not ("chat" or "send" or "guide")&&!editing)return;
        dock.Visibility=ViewStates.Visible;
        dock.SetBackgroundColor(Color.Transparent);dock.SetPadding(Dp(10),Dp(8),Dp(10),Dp(8));
        if(page=="guide")
        {
            var done=Control("完成",()=>Back(),true);
            dock.AddView(done,new LP(-1,Dp(50)));
            return;
        }
        if(editing||page=="send")
        {
            var button=Line();button.SetGravity(GravityFlags.Center);
            button.Background=Shape(editing?danger:accent,17);button.SetMinimumHeight(Dp(50));
            sendLabel=Text("",16,editing?(dark?Color.Black:Color.White):onAccent,true);
            button.AddView(sendLabel);
            Tappable(button,()=>{if(editing)Delete(chosen.ToArray());else _=Send();},editing?"删除选中记录":"发送");
            submit=button;dock.AddView(button,new LP(-1,-2));
            return;
        }
        string conversation=key;
        var add=Icon("plus","添加文件",()=>_=Pick(conversation));
        dock.AddView(add);
        var editor=new EditText(owner)
        {
            Hint="输入消息",TextSize=16*font,Text=drafts.GetValueOrDefault(key,""),Background=Shape(background,18),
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
        submit=Icon("plane","发送消息",()=>_=SendText(),true);
        dock.AddView(submit);
    }
    private void UpdateDock()
    {
        if(submit==null)return;
        bool enabled;
        if(sendLabel!=null)
        {
            sendLabel.Text=editing?$"删除已选记录（{chosen.Count}）":targets.Count==0?"请选择接收设备":$"发送给 {targets.Count} 台设备";
            submit.ContentDescription=sendLabel.Text;
            enabled=editing?chosen.Count>0:targets.Count>0&&targets.All(k=>Peer(k).B("online"))&&!sending;
        }
        else
        {
            var peer=Peer(key);
            if(input!=null)
            {
                input.Enabled=peer.B("trusted");
                input.Hint=!peer.B("trusted")?"此会话仅供查看":!peer.B("online")?"对方离线，可先写草稿":"输入消息";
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
            if(page=="chat"&&key==which&&input!=null){input.Text="";ScrollEnd();}
        }
        UpdateDock();
    }
    private void Search()
    {
        var field=Field("输入关键词",query);
        Dialog("搜索消息或文件","",field,"搜索",()=>{query=field.Text?.Trim()??"";Render();list.SetSelection(0);});
    }
    private Row ClearQuery()=>new("search","搜索 “"+query+"”","点击清除搜索",()=>{query="";Render();if(page=="chat")ScrollEnd();},"compact");
    private bool Match(JsonElement t)=>(t.S("chatText")+" "+t.S("name")).Contains(query,StringComparison.OrdinalIgnoreCase);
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
            string name=peer.B("trusted")?peer.S("name"):t.S("peer")+" · 历史会话";
            if(query!=""&&!name.Contains(query,StringComparison.OrdinalIgnoreCase)&&!items.Any(Match))continue;
            string preview=t.S("kind")=="text"?t.S("chatText"):t.S("name");
            string status=peer.B("trusted")?peer.S("connectionLabel"):"已解除配对";
            yield return new(peer.B("trusted")?peer.Icon():"chat",name,status+"   "+t.Time()+"\n"+(preview==""?"点击开始对话":preview),
                ()=>Open("chat",k),"conversation");
            any=true;
        }
        if(!any)yield return query!=""?new("search","没有匹配的会话"):new("chat","开始新的对话","与同一局域网的设备配对后，可发送消息和附件。",()=>Pair());
    }
    private IEnumerable<Row> Messages()
    {
        var items=tasks.Where(t=>t.S("conversationKey")==key&&Match(t)).ToArray();
        if(editing)yield return Batch(items);
        if(query!="")yield return ClearQuery();
        if(items.Length==0)yield return new("chat",query==""?"还没有消息":"没有搜索结果",query==""?"输入消息，或点下方加号选择文件。":"");
        foreach(var t in items.Reverse())
        {
            string id=t.S("id");
            bool text=t.S("kind")=="text",sent=t.S("direction")=="send";
            string status=(sent?"我":"对方")+"  ·  "+t.Time()+"  ·  "+t.Status();
            if(!text)status+="  ·  "+Bytes(t.N("total"));
            yield return new(text?"chat":"file",text?t.S("chatText"):t.S("name"),status,()=>
            {
                if(editing){Select(t);return;}
                Open("record",id);
            },editing?"card":sent?"outgoing":"message",Marked:chosen.Contains(id));
        }
    }
    private IEnumerable<Row> Record()
    {
        var t=tasks.FirstOrDefault(t=>t.S("id")==key);
        if(t.S("id")==""){yield return new("file","记录已移除");yield break;}
        bool text=t.S("kind")=="text";
        yield return new(text?"chat":"file",text?t.S("chatText"):t.S("name"),t.S("peer")+"  ·  "+t.Time()+"  ·  "+t.Status());
        if(text)yield return new("file","复制消息","",()=>{
            ((ClipboardManager)owner.GetSystemService(Context.ClipboardService)!).PrimaryClip=ClipData.NewPlainText("消息",t.S("chatText"));
            Notify("已复制消息");
        });
        foreach(var action in Operations(t))yield return action;
        foreach(var row in Details(t))yield return row;
    }
    private void Select(JsonElement t)
    {
        if(!t.Done()){Notify("无法删除进行中的记录");return;}
        string id=t.S("id");
        if(!chosen.Remove(id)&&chosen.Count<500)chosen.Add(id);
        Render();
    }
    private Row Batch(JsonElement[] visible)=>new("","已选择 "+chosen.Count+" 条",
        chosen.Count>0?"取消全选":"全选已显示的结束记录（最多 500 条）",()=>
    {
        if(chosen.Count>0)chosen.Clear();
        else foreach(var item in visible.Where(t=>t.Done()).Take(500))chosen.Add(item.S("id"));
        Render();
    });
    private void Delete(string[] ids)
    {
        if(ids.Length is 0 or >500)return;
        Confirm($"删除 {ids.Length} 条记录？","删除后无法恢复，已保存的文件会保留。","删除记录",async ()=>
        {
            if(!(await Call(new{type="delete-records",ids,confirmed=true})).B("ok")||disposed)return;
            foreach(var id in ids)expanded.Remove(id);
            if(page=="record")Back();else if(editing)Edit();else Render();
        });
    }
}
