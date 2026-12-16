using L = Lantern.Core.UiText;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Lantern.Core.UiText;

namespace Lantern.Windows;
internal sealed partial class DesktopView
{
    readonly Dictionary<string,string> drafts=new();
    readonly HashSet<string> inFlight=new();
    Button? post;
    TextBox? composer;
    string lastMessage="";
    JsonElement ChatPeer(string k)=>peers.FirstOrDefault(p=>p.B("trusted")&&p.S("conversationKey")==k);
    string ChatName(string k)=>ChatPeer(k).S("name") is {Length:>0} name?name:tasks.FirstOrDefault(t=>t.S("conversationKey")==k).S("peer");
    void BuildDock()
    {
        if(route=="send")
        {
            sendButton=Btn(T("确认发送"),()=>_=Send(),primary:true);
            sendButton.MinHeight=45;
            dock.Child=MarginOf(sendButton,top:8,bottom:14);
            return;
        }
        if(route!="chat"){dock.Child=null;composer=null;post=null;return;}
        string k=key;
        var input=Input(T("输入消息"),drafts.GetValueOrDefault(k,""),true);composer=input;input.Tag=$"{key}/{revision}";
        input.MaxHeight=128;
        post=Btn(T("发送"),()=>_=SubmitMessage(k,input),"\uE724",true);
        input.TextChanged+=(_,_)=>{drafts[k]=input.Text;UpdateComposer();};
        input.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;_=SubmitMessage(k,input);}
        };
        post.ToolTip="Ctrl + Enter";
        var plus=IconButton(T("添加文件"),"\uE710",()=>_=Choose(null,k));
        plus.IsEnabled=ChatPeer(k).B("trusted");
        dock.Child=MarginOf(Box(Line(MarginOf(plus,right:8),input,MarginOf(post,left:8)),surface,7,16),top:5,bottom:12);
        UpdateComposer();
    }
    void UpdateComposer()
    {
        if(route!="chat"||post==null||composer==null)return;
        var p=ChatPeer(key);
        composer.IsReadOnly=!p.B("trusted");
        post.IsEnabled=p.B("online")&&!inFlight.Contains(key)&&!string.IsNullOrWhiteSpace(composer.Text);
    }
    async Task SubmitMessage(string k,TextBox input)
    {
        var peer=ChatPeer(k);
        var text=input.Text;
        if(!peer.B("online")||string.IsNullOrWhiteSpace(text)||!inFlight.Add(k))return;
        UpdateComposer();
        try
        {
            var result=await Run(new{type="chat-send",peerId=peer.S("id"),text});
            if(!result.B("ok"))return;
            if(drafts.GetValueOrDefault(k)==text)
            {
                drafts.Remove(k);
                if(key==k&&route=="chat")composer?.Clear();
            }
            if(route=="chat"&&key==k)scroller.ScrollToEnd();
        }
        finally{inFlight.Remove(k);UpdateComposer();}
    }
    FrameworkElement Search()
    {
        var box=Input(T("搜索消息或文件"),query);
        var hint=Txt(T("搜索消息或文件"),13,muted);hint.IsHitTestVisible=false;
        hint.VerticalAlignment=VerticalAlignment.Center;hint.Margin=Pad(12,0);
        var layer=new Grid();layer.Children.Add(box);layer.Children.Add(hint);
        hint.Visibility=query==""?Visibility.Visible:Visibility.Hidden;
        box.TextChanged+=(_,_)=>hint.Visibility=box.Text.Length==0?Visibility.Visible:Visibility.Hidden;
        box.TextChanged+=(_,_)=>{query=box.Text.Trim();Paint();};
        return Line(MarginOf(Symbol("\uE721",17,muted),right:10),layer,IconButton(T("清除搜索"),"\uE711",()=>box.Clear()));
    }
    bool Match(JsonElement t)=>query==""||new[]{t.S("chatText"),t.S("name"),t.S("peer")}.Any(s=>s.Contains(query,StringComparison.OrdinalIgnoreCase))||
        t.Items("files").Any(f=>f.S("name").Contains(query,StringComparison.OrdinalIgnoreCase));
    void History()
    {
        Part("search",0,Search);
        var groups=tasks.Where(t=>t.S("conversationKey")!="").GroupBy(t=>t.S("conversationKey")).ToDictionary(g=>g.Key,g=>g.ToArray());
        var ids=groups.Keys.Concat(peers.Where(p=>p.B("trusted")).Select(p=>p.S("conversationKey"))).Distinct();
        int count=0;
        foreach(string k in ids)
        {
            var p=ChatPeer(k);string name=ChatName(k);
            var thread=groups.GetValueOrDefault(k,[]);
            var last=thread.FirstOrDefault(Match);
            if(query!=""&&!name.Contains(query,StringComparison.OrdinalIgnoreCase)&&last.ValueKind==JsonValueKind.Undefined)continue;
            count++;
            string excerpt=last.S("kind")=="text"?last.S("chatText"):last.S("name");
            if(drafts.GetValueOrDefault(k) is {Length:>0} draft)excerpt=T("草稿")+" · "+draft;
            Part("thread:"+k,(name,excerpt,p.ToString(),last.S("created")),()=>{
                var b=Btn(name,()=>Go("chat",k),plain:true);b.Padding=new Thickness(13);b.Background=surface;
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                var detail=Txt(excerpt==""?T("开始对话"):excerpt,13,muted);detail.TextWrapping=TextWrapping.NoWrap;detail.TextTrimming=TextTrimming.CharacterEllipsis;
                var status=p.B("trusted")?p.S("connectionLabel"):T("已解除配对");
                var title=Line(null,Txt(name,15,ink,true),Txt(status,12,p.B("online")?accent:muted));
                b.Content=Line(Avatar(DeviceIcon(p.S("platform"))),Col(title,MarginOf(detail,top:6),MarginOf(Txt(last.S("created").Split('.')[0],12,muted),top:3)));
                return b;
            });
        }
        if(count==0)Part("none",query,()=>Box(Copy(query==""?T("还没有消息"):T("没有搜索结果"),T("与同一局域网的设备配对后，可发送消息和附件。"))));
        if(tasks.Any(t=>t.Done()))Part("clear",tasks.Length,()=>Flow(Btn(T("清空记录"),()=>Confirm(T("清空传输记录？"),
            T("将移除已结束任务的记录。已接收的文件仍保留在接收目录。"),T("清空记录"),()=>Run(new{type="clear-history"})),danger:true)));
    }
    void Chat()
    {
        UpdateComposer();
        var p=ChatPeer(key);
        Part("summary",(editing,p.ToString()),()=>{
            var label=p.B("trusted")?p.S("connectionLabel"):T("此会话仅供查看");
            return Line(null,Txt(label,13,p.B("online")?accent:muted),
                Btn(editing?T("完成"):T("批量管理"),Edit,"\uE762",plain:true));
        });
        Part("search",0,Search);
        var messages=tasks.Where(t=>t.S("conversationKey")==key&&Match(t)).ToArray();
        var visible=messages.Take(limit).ToArray();
        if(editing)Batch(visible);
        if(messages.Length==0)Part("none",query,()=>Txt(query==""?T("开始对话"):T("没有搜索结果"),14,muted));
        if(messages.Length>limit)Part("older",limit,()=>Btn(T("显示更多"),()=>{limit+=40;Paint();}));
        var newest=messages.FirstOrDefault().S("id");
        foreach(var job in visible.Reverse())
        {
            var id=job.S("id");bool sent=job.S("direction")=="send";
            Part("message:"+id,(job.GetRawText(),editing,chosen.Contains(id),fileLimits.GetValueOrDefault(id)),()=>{
                var text=job.S("chatText");
                var line=Col();
                if(job.S("kind")=="text")
                {
                    var copy=Txt(text,15);
                    var bubble=Box(copy,sent?tint:surface,12,16,false);
                    line.Children.Add(bubble);
                }
                else line.Children.Add(FileList(job));
                string phase=job.S("state")=="completed"&&sent&&job.S("kind")=="text"?T("已送达"):ProgressItem.From(job,Bytes).Status;
                var detail=Txt(job.S("created").Split('.')[0]+"    "+phase,12,job.S("state")=="failed"?red:muted);
                detail.TextAlignment=TextAlignment.Right;
                line.Children.Add(MarginOf(detail,top:4));
                if(job.S("state")=="failed")
                {
                    line.Children.Add(Txt(job.S("message"),13,red));
                    if(sent)line.Children.Add(Btn(T("重试发送"),()=>{
                        if(job.S("kind")=="text")Do(new{type="chat-retry",id});else _=Retry(id);
                    },"\uE72C",plain:true));
                }
                MessageMenu(line,job);
                line.HorizontalAlignment=sent?HorizontalAlignment.Right:HorizontalAlignment.Left;
                line.MaxWidth=Math.Max(200,Math.Min(650,contentWidth*.82));
                if(newest==id&&lastMessage!=""&&lastMessage!=id&&query=="")Enter(line,14);
                return Line(editing&&job.Done()?Check(id):null,line);
            });
        }
        lastMessage=newest;
    }
    void CopyText(string text)
    {
        try{Clipboard.SetText(text);Toast(T("已复制消息"));}
        catch(System.Runtime.InteropServices.ExternalException e){Toast(L.Error(e.Message));}
    }
}
