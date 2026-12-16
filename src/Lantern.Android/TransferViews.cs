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
    private void RefreshPeers()=>_=Call(new{type="refresh-devices"});
    private void ReceivedFiles()
    {
        if(!host.CanReceive){_=Call(new{type="choose-receive-folder"});return;}
        try{host.BrowseReceived();}
        catch(Exception e)when(e is not OutOfMemoryException){Dialog(L.T("接收文件"),L.T("请在系统文件管理器中打开\n")+host.ReceiveLocation);}
    }
    private IEnumerable<Row> Home()
    {
        yield return new("","","",Kind:"hero");
        if(state.Get("connection").B("needsConnection"))
            yield return new("wifi",L.T("请连接局域网"),L.T("打开 Wi-Fi 或连接热点"),()=>_=Call(new{type="open-network-settings"}),"compact");
        var active=tasks.Where(t=>!t.Done()&&t.S("kind")!="text").ToArray();
        if(active.Length>0)
        {
            double speed=active.Sum(t=>t.N("speed"));
            yield return new("transfer",L.F($"{active.Length} 项传输任务"),speed>0?Bytes(speed)+"/s":L.T("查看进度"),ShowProgress,"compact",
                Ratio:active.Sum(t=>t.N("completed"))/Math.Max(1,active.Sum(t=>t.N("total"))));
        }
        var known=peers.Where(p=>p.B("trusted")).ToArray();
        var nearby=peers.Where(p=>!p.B("trusted")&&p.B("online")).ToArray();
        if(known.Length>0)
        {
            yield return new("refresh",L.T("我的设备"),known.Count(p=>p.B("online"))+L.T(" 台在线"),RefreshPeers,"section");
            foreach(var p in known)
                yield return new(p.Icon(),p.S("name"),p.S("platform")+" · "+p.S("connectionLabel"),
                    ()=>Open("device",p.S("conversationKey")),"peer",Marked:p.B("online"),TaskId:p.S("conversationKey"));
        }
        if(nearby.Length>0||known.Length==0)
            yield return new("refresh",L.T("附近设备"),nearby.Length>0?nearby.Length+L.T(" 台"):"",known.Length==0?RefreshPeers:null,"section");
        foreach(var p in nearby)
        {
            var label=LocalServiceIdentity.NearbyLabel(p.S("name"),p.S("platform"),p.S("id"));
            yield return new(p.Icon(),label.Title,label.Detail,()=>Pair(p),"link");
        }
        if(!settings.B("discoverable"))
            yield return new("radio",L.T("设备发现已关闭"),L.T("前往设置开启局域网发现"),()=>Tab("settings"),"compact");
        if(known.Length==0)
        {
            yield return new("plus",L.T("配对新设备"),nearby.Length==0&&settings.B("discoverable")?L.T("在同一网络的另一台设备上打开闪传"):L.T("查看配对码或手动连接"),()=>Pair(),"link");
            yield return new("info",L.T("连接帮助"),"",()=>Open("guide"),"link");
        }
    }
    private View PeerCard(Row row)
    {
        string id=row.TaskId!;
        var card=Column();card.Background=Shape(surface,20,true);
        card.SetPadding(Dp(12),Gap(10),Dp(9),Gap(10));
        var line=Line();var top=Line();
        top.SetMinimumHeight(Dp(48));
        var avatar=new FrameLayout(owner){Background=Shape(row.Marked?soft:background,12)};
        avatar.AddView(new Glyph(owner,row.Icon,row.Marked?accent:muted),new FrameLayout.LayoutParams(Dp(22),Dp(22),GravityFlags.Center));
        top.AddView(avatar,new LP(Dp(36),Dp(36)){RightMargin=Dp(12)});
        var copy=Column();
        var name=Text(row.Title,16,ink,true);
        name.SetMaxLines(2);name.Ellipsize=Android.Text.TextUtils.TruncateAt.End;
        copy.AddView(name,new LP(-1,-2));
        copy.AddView(Text(row.Detail,13,muted),new LP(-1,-2){TopMargin=Dp(4)});
        top.AddView(copy,new LP(0,-2,1));
        Tappable(top,row.Tap!,row.Title+"，"+row.Detail+L.T("，设备详情"),false);
        top.TooltipText=L.T("设备详情");
        line.AddView(top,new LP(0,-2,1));
        card.AddView(line,new LP(-1,-2));
        void SendOrConnect()
        {
            var p=Peer(id);
            if(!p.B("trusted")){Notify(L.T("设备配对已失效"));return;}
            if(p.B("online"))_=Pick(id);else Reconnect(p);
        }
        string action=row.Marked?L.T("发送文件"):L.T("重新连接");
        if(CompactActions())
        {
            var actions=Line();
            actions.AddView(Control(L.T("聊天"),()=>Open("chat",id)),new LP(0,Dp(46),1));
            actions.AddView(Control(action,SendOrConnect),new LP(0,Dp(46),1));
            card.AddView(actions,new LP(-1,-2){TopMargin=Gap(4)});
        }
        else
        {
            var chat=Icon("chat",L.T("与")+row.Title+L.T("聊天"),()=>Open("chat",id),false,48);
            chat.TooltipText=L.T("聊天");line.AddView(chat);
            var send=Icon(row.Marked?"plane":"refresh",action+" · "+row.Title,SendOrConnect,false,48);
            send.TooltipText=action;
            send.Background=Shape(row.Marked?soft:background,16);
            line.AddView(send);
        }
        return card;
    }
    private IEnumerable<Row> Device()
    {
        var p=Peer(key);
        if(!p.B("trusted")){yield return new("lock",L.T("配对关系已失效"));yield break;}
        string id=p.S("id"),address=p.S("address");
        bool online=p.B("online");
        yield return new(p.Icon(),p.S("name"),p.S("platform")+" · "+p.S("connectionLabel")+L.T("\n配对于 ")+p.S("pairedAt"));
        yield return new("plane",L.T("发送文件"),online?"":L.T("等待设备上线"),online?()=>_=Pick(key):null,online?"primary":"card");
        yield return new("chat",L.T("聊天与记录"),"",()=>Open("chat",key));
        yield return new("speed",L.T("双向测速"),online?L.T("自动测试上传和下载速度"):L.T("仅在线时可用"),online?()=>{Open("speed",key);_=StartSpeed(id);}:null);
        yield return new("wifi",L.T("局域网地址"),address==""?L.T("等待设备上线"):address+"  ·  "+p.S("port"));
        yield return new("refresh",L.T("手动重新连接"),L.T("使用已保存的设备密钥验证身份"),()=>Reconnect(p));
        yield return new("trash",L.T("移除设备信任"),L.T("聊天记录会保留"),()=>Confirm(L.T("移除信任？"),L.T("将中止传输，下次连接需重新配对。"),L.T("移除"),async ()=>{
            if((await Call(new{type="forget",id})).B("ok"))Back();
        }),"danger");
    }
    private int speedVisit;
    private string speedSession="";
    private async Task StartSpeed(string peerId)
    {
        int visit=++speedVisit;
        var result=await Call(new{type="speed-test-start",peerId});
        if(!result.B("ok")||disposed)return;
        var id=result.S("id");
        if(page=="speed"&&speedVisit==visit)speedSession=id;
        else _=Call(new{type="speed-test-cancel",id});
    }
    private void LeaveSpeed()
    {
        speedVisit++;
        var s=state.Get("speedTest");
        if(speedSession!=""&&s.S("id")==speedSession&&s.S("phase") is "upload" or "download" or "connecting" or "negotiating")
            _=Call(new{type="speed-test-cancel",id=speedSession});
        speedSession="";
    }
    private IEnumerable<Row> Speed()
    {
        var peer=Peer(key);var s=state.Get("speedTest");
        if(peer.S("id")!=s.S("peerId"))s=default;
        var busy=s.S("phase") is "upload" or "download" or "connecting" or "negotiating";
        yield return new("speed",peer.S("name"),s.S("message")+"  "+(busy?Bytes(s.N("currentSpeed"))+"/s":""),Ratio:s.N("progress"));
        foreach(var (field,title) in new[]{("upload",L.T("本机 → 对方")),("download",L.T("对方 → 本机"))})
        {
            var rate=s.Get(field);
            yield return new("transfer",title,rate.B("verified")?Bytes(rate.N("bytesPerSecond"))+L.T("/s  ·  已校验"):"—");
        }
        if(busy)yield return new("stop",L.T("停止测速"),"",()=>_=Call(new{type="speed-test-cancel",id=s.S("id")}));
        else if(peer.B("online"))yield return new("refresh",L.T("重新测速"),"",()=>_=StartSpeed(peer.S("id")),"primary");
    }
    private async Task Pick(string preferred="",string retry="")
    {
        if(picking)return;
        if(retry==""&&!peers.Any(p=>p.B("trusted"))){Pair();return;}
        picking=true;
        try
        {
            var result=retry==""?await Call(new{type="pick"},false):await Call(new{type="prepare-retry",id=retry},false);
            if(disposed||result.Items("selection").Length==0)return;
            selection=result;targets.Clear();
            if(preferred!=""&&Peer(preferred).B("online"))targets.Add(preferred);
            Open("send");RefreshPeers();
        }
        finally{picking=false;}
    }
    private IEnumerable<Row> Sending()
    {
        var trusted=peers.Where(p=>p.B("trusted")).ToArray();
        targets.RemoveWhere(k=>!trusted.Any(p=>p.S("conversationKey")==k));
        yield return new("",L.T("选择接收设备"),targets.Count+L.T(" 台已选"),Kind:"section");
        if(targets.Any(k=>!Peer(k).B("online")))yield return new("",L.T("已选设备暂不可用，请取消勾选或等待重新连接。"),Kind:"hint");
        foreach(var p in trusted)
        {
            string k=p.S("conversationKey");
            yield return new(p.Icon(),p.S("name"),p.S("platform")+"  ·  "+p.S("connectionLabel"),()=>{
                if(sending)return;
                if(!targets.Remove(k))
                {
                    if(!Peer(k).B("online")){Notify(L.T("请等待设备上线或刷新列表"));return;}
                    if(targets.Count>=state.N("sendTargetLimit")){Notify(L.T("已达到单次发送设备上限"));return;}
                    targets.Add(k);
                }
                Render();
            },Marked:targets.Contains(k));
        }
        if(trusted.Length==0)yield return new("",L.T("没有已配对的设备，请返回传输中心。"),Kind:"hint");
    }
    private async Task Send()
    {
        if(sending||page!="send")return;
        var ids=targets.Select(Peer).Where(d=>d.B("online")).Select(d=>d.S("id")).ToArray();
        if(ids.Length==0||targets.Count!=ids.Length){Notify(L.T("请选择在线且已配对的设备"));return;}
        string revision=selection.S("selectionId");
        sending=true;UpdateDock();
        var sent=await Call(new{type="send",selectionId=revision,peerIds=ids});
        sending=false;
        if(disposed||revision!=selection.S("selectionId"))return;
        if(sent.B("ok"))ShowProgress();else UpdateDock();
    }
    private int progressLimit=ProgressSummary.PageSize;
    private IEnumerable<Row> Progress()
    {
        var jobs=ProgressSummary.Filtered(tasks,filter);
        var visible=jobs.Take(progressLimit).ToArray();
        chosen.IntersectWith(visible.Where(t=>t.Done()).Select(t=>t.S("id")));
        if(!editing)yield return new("","","",Summary:ProgressSummary.From(jobs,filter));
        bool collapse=visible.Any(t=>expanded.Contains(t.S("id")));
        yield return new("",jobs.Length.ToString(),filter,Kind:"filters",Marked:collapse,
            TaskId:(editing?"select":"browse")+progressLimit);
        if(editing)yield return Batch(visible);
        if(visible.Length==0)yield return new("folder",L.T("暂无传输任务"),filter==""?L.T("去选择文件"):L.T("查看全部任务"),()=>{
            if(filter=="")Tab("transfer");else FilterProgress("");
        });
        foreach(var job in visible)
        {
            string id=job.S("id");
            bool open=!editing&&expanded.Contains(id);
            var card=ProgressItem.From(job,Bytes);
            var extra=open?Details(job).ToArray():[];
            yield return new("",editing?"select":"task",extra.Length>0?"open":"closed",editing&&!job.Done()?null:()=>
            {
                if(editing){Select(job);return;}
                ChangeDetails([id]);
            },Kind:"task",Marked:editing&&chosen.Contains(id),Transfer:card);
            for(int i=0;i<extra.Length;i++)yield return extra[i] with{Nested=true,TaskId=id,Last=i==extra.Length-1};
        }
        if(jobs.Length>visible.Length)yield return new("",L.T("加载更多任务"),L.F($"剩余 {jobs.Length-visible.Length} 项"),()=>{progressLimit+=ProgressSummary.PageSize;Render();});
    }
    private void FilterProgress(string direction)
    {
        if(filter==direction&&filterTarget==null)return;
        FinishDetails();
        StopFilter();
        if(filter==direction){Render();return;}
        bool animate=canAnimate&&list.IsShown&&Android.Animation.ValueAnimator.AreAnimatorsEnabled();
        int epoch=filterEpoch;
        var positions=new Dictionary<string,int>();
        if(animate)
        {
            filterTarget=direction;
            for(int i=0;i<list.ChildCount;i++)
            {
                if(list.GetChildAt(i) is not Holder h)continue;
                if(h.Item?.Transfer is {} job)positions[job.Id]=h.Top;
                if(h.Item?.Transfer==null&&h.Item?.Nested!=true)continue;
                bool keep=direction==""||h.Item?.Transfer is {} t&&t.Sent==(direction=="send");
                if(!keep)h.Animate()!.Alpha(0).TranslationY(-Dp(6)).SetDuration(95)!
                    .SetInterpolator(new Android.Views.Animations.AccelerateInterpolator())!.Start();
            }
        }
        void Commit()
        {
            if(disposed||page!="progress"||epoch!=filterEpoch)return;
            filterTarget=null;
            ResetFilterRows();
            slideFrom=animate?filter:null;
            filter=direction;chosen.Clear();progressLimit=ProgressSummary.PageSize;Render();
            if(!animate)return;
            list.PostOnAnimation(new Java.Lang.Runnable(()=>
            {
                if(disposed||epoch!=filterEpoch||page!="progress")return;
                list.Post(()=>
                {
                    if(disposed||epoch!=filterEpoch||page!="progress")return;
                    slideFrom=null;
                    for(int i=0;i<list.ChildCount;i++)
                    {
                        if(list.GetChildAt(i) is not Holder h||h.Item?.Transfer==null&&h.Item?.Nested!=true)continue;
                        int prior=0;
                        bool kept=h.Item.Transfer is {} t&&positions.TryGetValue(t.Id,out prior);
                        h.Alpha=kept?1:0;
                        h.TranslationY=kept?Math.Clamp(prior-h.Top,-Dp(44),Dp(44)):Dp(12);
                        h.Animate()!.TranslationY(0).Alpha(1).SetDuration(215)!
                            .SetInterpolator(new Android.Views.Animations.PathInterpolator(.18f,.8f,.2f,1))!.Start();
                    }
                });
            }));
        }
        if(animate)list.PostDelayed(Commit,95);else Commit();
    }
    private int filterEpoch;
    private string? filterTarget,slideFrom;
    private void ResetFilterRows()
    {
        for(int i=0;i<list.ChildCount;i++)
            if(list.GetChildAt(i) is Holder h&&(h.Item?.Transfer!=null||h.Item?.Nested==true))
            {h.Animate()?.Cancel();h.Alpha=1;h.TranslationY=0;}
    }
    private void StopFilter()
    {
        filterEpoch++;slideFrom=filterTarget=null;
        if(page=="progress")ResetFilterRows();
    }
    private void ExpandTasks()
    {
        var visible=ProgressSummary.Filtered(tasks,filter).Take(progressLimit).ToArray();
        ChangeDetails(visible.Select(t=>t.S("id")).ToArray());
    }
    private readonly HashSet<string> movingDetails=[];
    private Android.Animation.ValueAnimator? detailMotion;
    private float detailFraction=1;
    private bool collapsing;
    private void FinishDetails()
    {
        var active=detailMotion;
        detailMotion=null;
        if(active!=null)
        {
            active.RemoveAllUpdateListeners();
            active.RemoveAllListeners();
            active.Cancel();
            active.Dispose();
        }
        if(collapsing)expanded.ExceptWith(movingDetails);
        movingDetails.Clear();detailFraction=1;collapsing=false;
    }
    private void ChangeDetails(string[] ids)
    {
        StopFilter();
        FinishDetails();
        collapsing=ids.Any(expanded.Contains);
        foreach(string id in ids)
            if(collapsing?expanded.Contains(id):expanded.Add(id))movingDetails.Add(id);
        if(!canAnimate||!Android.Animation.ValueAnimator.AreAnimatorsEnabled()||!list.IsShown||movingDetails.Count==0)
        {FinishDetails();Render();return;}
        detailFraction=collapsing?1:0;
        var motion=detailMotion=Android.Animation.ValueAnimator.OfFloat(0f,1f)!;
        motion.SetDuration(collapsing?195:270);
        motion.SetInterpolator(collapsing?new Android.Views.Animations.PathInterpolator(.35f,0,.25f,1):
            new Android.Views.Animations.PathInterpolator(.18f,.82f,.24f,1));
        void Frame(float amount)
        {
            detailFraction=amount;
            for(int i=0;i<list.ChildCount;i++)
                if(list.GetChildAt(i) is Holder {Item:{Nested:true,TaskId:{} id}} row&&movingDetails.Contains(id))
                    row.RequestLayout();
        }
        motion.Update+=(_,_)=>{
            if(detailMotion==motion&&!disposed)Frame(collapsing?1-motion.AnimatedFraction:motion.AnimatedFraction);
        };
        motion.AnimationEnd+=(_,_)=>{
            if(detailMotion!=motion||disposed)return;
            Frame(1);FinishDetails();Render();
        };
        Render();
        motion.Start();
    }

    private IEnumerable<Row> Operations(JsonElement t)
    {
        string id=t.S("id");
        if(t.S("state") is "paused" or "transferring")
            yield return new("pause",t.S("state")=="paused"?L.T("继续传输"):L.T("暂停传输"),"",()=>_=Call(new{type="pause",id}),"compact");
        if(!t.Done()&&t.S("state")!="saving")
            yield return new("stop",L.T("取消传输"),"",()=>Confirm(L.T("取消传输？"),t.S("name"),L.T("停止"),()=>_=Call(new{type="cancel",id})),"compact");
        if(t.S("state")=="failed"&&t.S("direction")=="send")
            yield return new("refresh",L.T("重试发送"),"",()=>
            {
                if(t.S("kind")=="text")_=Call(new{type="chat-retry",id});else _=Pick(t.S("conversationKey"),id);
            },"compact");
    }
    private IEnumerable<Row> Details(JsonElement t)
    {
        string id=t.S("id");
        foreach(var f in t.Items("files"))yield return FileRow(f,t,false);
        if(!t.Done())yield break;
        if(t.S("direction")=="receive"&&t.S("folder")!="")
        {
            yield return new("folder",t.S("folder").StartsWith("lantern-public:")?L.T("打开保存目录"):L.T("查看旧版文件"),"",()=>_=Call(new{type="open-folder",id}),"compact");
            if(!t.S("folder").StartsWith("lantern-public:"))
                yield return new("update",L.T("导出到手机公共目录"),"",()=>_=Call(new{type="export-received",id}));
            yield return new("trash",L.T("删除接收文件"),L.T("保留传输记录"),()=>Confirm(L.T("删除此任务全部接收文件？"),L.T("此操作无法撤销。"),L.T("删除文件"),()=>_=Call(new{type="delete-received",id,confirmed=true})),"danger");
        }
        yield return new("trash",L.T("删除记录"),t.S("kind")=="text"?L.T("仅从本机移除"):t.S("direction")=="send"?L.T("保留原文件"):L.T("保留接收文件"),()=>Delete([id]),"danger");
    }
    private Row FileRow(JsonElement f,JsonElement t,bool picked)
    {
        var name=f.S("name");string extension=System.IO.Path.GetExtension(name).ToLowerInvariant();
        bool doc=extension is ".txt" or ".md" or ".csv" or ".tsv" or ".json" or ".xml" or ".ini" or ".log" or ".docx" or ".pptx" or ".xlsx";
        bool image=f.S("mime").StartsWith("image/")||f.S("mime").StartsWith("video/");
        string? preview=picked&&settings.B("thumbnails")?f.S("preview"):null;
        bool thumb=f.B("hasPreview")||!string.IsNullOrEmpty(preview);
        bool ready=picked||t.Done()&&!f.B("deleted");
        string label=f.B("deleted")?L.T("已删除"):!picked&&!t.Done()?Bytes(f.N("completed"))+" / "+Bytes(f.N("size")):Bytes(f.N("size"));
        if(ready&&(thumb||doc))label+=thumb?L.T(" · 缩略图"):L.T(" · 预览");
        bool open=ready&&!picked&&t.S("direction")=="receive"&&t.S("state")=="completed"&&t.S("folder").StartsWith("lantern-public:");
        if(open&&!thumb&&!doc)label+=L.T(" · 打开文件");
        return new(image?"photo":"file",name,label,ready&&(thumb||doc)?()=>_=Preview(f,t,picked,thumb):
            open?()=>_=Call(new{type="open-file",id=t.S("id"),fileId=f.S("id")}):null,"compact",
            Preview:preview,File:f.B("hasPreview")?f.S("id"):null,TaskId:t.S("id"));
    }
    private async Task Preview(JsonElement f,JsonElement t,bool picked,bool thumb)
    {
        string fileId=f.S("id"),id=t.S("id");
        if(thumb)
        {
            string data=picked?f.S("preview"):(await Call(new{type="preview-thumbnails",items=new[]{new{taskId=id,fileId}}},false)).Items("thumbnails").FirstOrDefault().S("source");
            if(data.Length is 0 or >180000||disposed)return;
            try
            {
                byte[] bytes=Convert.FromBase64String(data[(data.IndexOf(',')+1)..]);
                using var bitmap=await BitmapFactory.DecodeByteArrayAsync(bytes,0,bytes.Length);
                if(bitmap==null||disposed)return;
                var image=new ImageView(owner);image.SetAdjustViewBounds(true);image.SetImageBitmap(bitmap);
                Dialog(L.T("缩略图 · ")+f.S("name"),"",image);
            }
            catch(FormatException){Notify(L.T("无法读取缩略图"));}
            return;
        }
        var result=picked?await Call(new{type="preview-selection",selectionId=selection.S("selectionId"),fileId},false)
            :await Call(new{type="preview-document",id,fileId},false);
        if(!result.B("ok")||disposed)return;
        var doc=result.Get("document");
        var parts=doc.Items("sections").Select(s=>s.S("title")+"\n"+s.S("text")+(s.Get("rows") is {ValueKind:JsonValueKind.Array} rows?
            string.Join("\n",rows.EnumerateArray().Select(r=>string.Join("  ",r.EnumerateArray().Select(v=>v.ToString())))):""));
        Dialog(f.S("name"),string.Join("\n\n",parts)+(doc.B("limited")?L.T("\n仅显示部分内容"):""));
    }
}
