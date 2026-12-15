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
    private IEnumerable<Row> Home()
    {
        yield return new("","","",Kind:"hero");
        if(state.Get("connection").B("needsConnection"))
            yield return new("wifi","请连接局域网","打开 Wi-Fi，或连接另一台设备的热点",()=>_=Call(new{type="open-network-settings"}));
        var active=tasks.Where(t=>!t.Done()&&t.S("kind")!="text").ToArray();
        if(active.Length>0)
            yield return new("transfer",$"{active.Length} 项传输中",Bytes(active.Sum(t=>t.N("speed")))+"/s",ShowProgress,
                Ratio:active.Sum(t=>t.N("completed"))/Math.Max(1,active.Sum(t=>t.N("total"))));
        var known=peers.Where(p=>p.B("trusted")).ToArray();
        var nearby=peers.Where(p=>!p.B("trusted")&&p.B("online")).ToArray();
        yield return new("refresh","我的设备",known.Count(p=>p.B("online"))+" 台在线",RefreshPeers,"section");
        foreach(var p in known)
            yield return new(p.Icon(),p.S("name"),p.S("platform")+"  ·  "+(p.B("online")?"在线":"离线"),()=>Open("device",p.S("conversationKey")));
        if(known.Length==0)
            yield return new("plus","配对新设备","输入对方匹配码，或显示本机匹配码",()=>Pair());
        yield return new("","附近待配对",nearby.Length+" 台",Kind:"section");
        foreach(var p in nearby)yield return new(p.Icon(),p.S("name"),p.S("platform")+"  ·  点击配对",()=>Pair(p));
        if(nearby.Length==0)
            yield return new("radio",settings.B("discoverable")?"暂未发现附近设备":"设备发现已关闭",
                settings.B("discoverable")?"在另一台设备打开闪传，连接同一局域网。":"前往设置开启局域网发现",settings.B("discoverable")?RefreshPeers:()=>Tab("settings"));
        if(known.Length==0)yield return new("info","连接帮助","查看配对与接收步骤",()=>Open("guide"),"compact");
    }
    private IEnumerable<Row> Device()
    {
        var p=Peer(key);
        if(!p.B("trusted")){yield return new("lock","配对关系已失效");yield break;}
        string id=p.S("id"),address=p.S("address");
        bool online=p.B("online");
        yield return new(p.Icon(),p.S("name"),p.S("platform")+" · "+(online?"在线":"离线")+"\n配对于 "+p.S("pairedAt"));
        yield return new("plane","发送文件",online?"":"等待设备上线",online?()=>_=Pick(key):null,online?"primary":"card");
        yield return new("chat","聊天与记录","",()=>Open("chat",key));
        yield return new("speed","双向测速",online?"自动测试上传和下载速度":"仅在线时可用",online?()=>{Open("speed",key);_=Call(new{type="speed-test-start",peerId=id});}:null);
        yield return new("wifi","局域网地址",address==""?"等待设备上线":address+"  ·  "+p.S("port"));
        yield return new("refresh","手动重新连接","使用已保存的设备密钥验证身份",()=>Reconnect(p));
        yield return new("trash","移除设备信任","聊天记录会保留",()=>Confirm("移除信任？","将中止传输，下次连接需重新配对。","移除",async ()=>{
            if((await Call(new{type="forget",id})).B("ok"))Back();
        }),"danger");
    }
    private IEnumerable<Row> Speed()
    {
        var peer=Peer(key);var s=state.Get("speedTest");
        if(peer.S("id")!=s.S("peerId"))s=default;
        var busy=s.S("phase") is "upload" or "download" or "connecting" or "negotiating";
        yield return new("speed",peer.S("name"),s.S("message")+"  "+(busy?Bytes(s.N("currentSpeed"))+"/s":""),Ratio:s.N("progress"));
        foreach(var (field,title) in new[]{("upload","本机 → 对方"),("download","对方 → 本机")})
        {
            var rate=s.Get(field);
            yield return new("transfer",title,rate.B("verified")?Bytes(rate.N("bytesPerSecond"))+"/s  ·  已校验":"—");
        }
        if(busy)yield return new("stop","停止测速","",()=>_=Call(new{type="speed-test-cancel",id=s.S("id")}));
        else if(peer.B("online"))yield return new("refresh","重新测速","",()=>_=Call(new{type="speed-test-start",peerId=peer.S("id")}),"primary");
    }
    private async Task Pick(string preferred="",string retry="")
    {
        if(picking)return;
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
        var files=selection.Items("selection");
        var trusted=peers.Where(p=>p.B("trusted")).ToArray();
        targets.RemoveWhere(k=>!trusted.Any(p=>p.S("conversationKey")==k));
        yield return new("","选择接收设备",targets.Count+" 台已选",Kind:"section");
        foreach(var p in trusted)
        {
            string k=p.S("conversationKey");
            yield return new(p.Icon(),p.S("name"),p.S("platform")+"  ·  "+(p.B("online")?"在线":"已离线"),()=>{
                if(!targets.Remove(k)&&p.B("online"))
                {
                    if(targets.Count>=state.N("sendTargetLimit")){Notify("已达到单次发送设备上限");return;}
                    targets.Add(k);
                }
                Render();
            },Marked:targets.Contains(k));
        }
        yield return new("plus","配对新设备","",()=>Pair(),"compact");
        yield return new("","待发送文件",files.Length+" 项  ·  "+Bytes(files.Sum(f=>f.N("size"))),Kind:"section");
        foreach(var f in files)yield return FileRow(f,default,true);
    }
    private async Task Send()
    {
        if(sending||page!="send")return;
        var ids=targets.Select(Peer).Where(d=>d.B("online")).Select(d=>d.S("id")).ToArray();
        if(ids.Length==0||targets.Count!=ids.Length){Notify("请选择在线且已配对的设备");return;}
        string revision=selection.S("selectionId");
        sending=true;UpdateDock();
        var sent=await Call(new{type="send",selectionId=revision,peerIds=ids});
        sending=false;
        if(disposed||revision!=selection.S("selectionId"))return;
        if(sent.B("ok"))ShowProgress();else UpdateDock();
    }
    private View Stats()
    {
        var jobs=tasks.Where(t=>t.S("kind")!="text").ToArray();
        var live=jobs.Where(t=>!t.Done()).ToArray();
        var stats=Column();
        LinearLayout band=null!;
        void Tile(string label,string value,bool first)
        {
            if(first){band=Line();stats.AddView(band,new LP(-1,-2){BottomMargin=Gap(6)});}
            var tile=Column();tile.Background=Shape(first?soft:surface,20);
            tile.SetPadding(Gap(13),Gap(14),Gap(13),Gap(14));
            tile.AddView(Text(label,13,muted));var number=Text(value,20,first?accent:ink,true);
            number.SetPadding(0,Gap(6),0,0);number.SetSingleLine(true);
            number.SetAutoSizeTextTypeUniformWithConfiguration(11,(int)(22*font),1,(int)Android.Util.ComplexUnitType.Sp);
            tile.AddView(number,new LP(-1,Gap(32)));
            band.AddView(tile,new LP(0,-2,1){LeftMargin=first?0:Dp(4),RightMargin=first?Dp(4):0});
        }
        Tile("传输总量",Bytes(jobs.Sum(t=>t.N("total"))),true);
        Tile("已传输",Bytes(jobs.Sum(t=>t.N("completed"))),false);
        Tile("实时速度",Bytes(live.Sum(t=>t.N("speed")))+"/s",true);
        Tile("进行中",live.Length+" 项",false);return stats;
    }
    private IEnumerable<Row> Progress()
    {
        var all=tasks.Where(t=>t.S("kind")!="text").ToArray();
        var visible=all.Where(t=>filter==""||t.S("direction")==filter).OrderBy(t=>t.Done()).ToArray();
        if(!editing)
        {
            yield return new("",$"{all.Length}:{all.Sum(t=>t.N("total"))}:{all.Sum(t=>t.N("completed"))}:{all.Sum(t=>t.N("speed"))}:{all.Count(t=>!t.Done())}",Kind:"stats");
            yield return new("progress","传输任务  ·  "+visible.Length,filter switch{"send"=>"仅发送","receive"=>"仅接收",_=>"全部任务"},()=>
                Choose("筛选任务",["全部","发送","接收"],i=>{filter=new[]{"","send","receive"}[i];Render();}),"compact");
        }
        else yield return Batch(visible);
        if(visible.Length==0)yield return new("folder","暂无任务","发送与接收的文件将在这里显示。");
        foreach(var t in visible)
        {
            string id=t.S("id");
            bool done=t.Done(),open=expanded.Contains(id);
            double ratio=t.N("completed")/Math.Max(1,t.N("total"));
            string status=(t.S("direction")=="send"?"发给 ":"来自 ")+t.S("peer")+"  ·  "+t.Time()+"\n"+t.Status()+" · "+Bytes(t.N("completed"))+" / "+Bytes(t.N("total"));
            if(!done)status+=$"  ·  {ratio:P0}  {Bytes(t.N("speed"))}/s";
            if(t.S("state")=="failed")status+="\n"+t.S("message");
            yield return new("transfer",t.S("name"),status,()=>{
                if(editing){Select(t);return;}
                if(!expanded.Remove(id))expanded.Add(id);Render();
            },Marked:editing?chosen.Contains(id):open,Ratio:done?null:ratio);
            if(editing)continue;
            foreach(var action in Operations(t))yield return action;
            if(open)foreach(var row in Details(t))yield return row;
        }
    }
    private IEnumerable<Row> Operations(JsonElement t)
    {
        string id=t.S("id");
        if(t.S("state") is "paused" or "transferring")
            yield return new("pause",t.S("state")=="paused"?"继续传输":"暂停传输","",()=>_=Call(new{type="pause",id}),"compact");
        if(!t.Done()&&t.S("state")!="saving")
            yield return new("stop","取消传输","",()=>Confirm("取消传输？",t.S("name"),"停止",()=>_=Call(new{type="cancel",id})),"compact");
        if(t.S("state")=="failed"&&t.S("direction")=="send")
            yield return new("refresh","重试发送","",()=>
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
            yield return new("folder","打开接收文件","",()=>_=Call(new{type="open-folder",id}),"compact");
            if(!t.S("folder").StartsWith("lantern-public:"))
                yield return new("update","导出到手机公共目录","",()=>_=Call(new{type="export-received",id}));
            yield return new("trash","删除接收文件","保留传输记录",()=>Confirm("删除此任务全部接收文件？","此操作无法撤销。","删除文件",()=>_=Call(new{type="delete-received",id,confirmed=true})),"danger");
        }
        yield return new("trash","删除记录","保留文件",()=>Delete([id]),"danger");
    }
    private Row FileRow(JsonElement f,JsonElement t,bool picked)
    {
        var name=f.S("name");string extension=System.IO.Path.GetExtension(name).ToLowerInvariant();
        bool doc=extension is ".txt" or ".md" or ".csv" or ".tsv" or ".json" or ".xml" or ".ini" or ".log" or ".docx" or ".pptx" or ".xlsx";
        bool image=f.S("mime").StartsWith("image/")||f.S("mime").StartsWith("video/");
        string? preview=picked&&settings.B("thumbnails")?f.S("preview"):null;
        bool thumb=f.B("hasPreview")||!string.IsNullOrEmpty(preview);
        bool ready=picked||t.Done()&&!f.B("deleted");
        string label=f.B("deleted")?"已删除":Bytes(f.N("size"));
        if(ready&&(thumb||doc))label+=thumb?" · 缩略图":" · 预览";
        return new(image?"photo":"file",name,label,ready&&(thumb||doc)?()=>_=Preview(f,t,picked,thumb):null,"compact",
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
                Dialog("缩略图 · "+f.S("name"),"",image);
            }
            catch(FormatException){Notify("无法读取缩略图");}
            return;
        }
        var result=picked?await Call(new{type="preview-selection",selectionId=selection.S("selectionId"),fileId},false)
            :await Call(new{type="preview-document",id,fileId},false);
        if(!result.B("ok")||disposed)return;
        var doc=result.Get("document");
        var parts=doc.Items("sections").Select(s=>s.S("title")+"\n"+s.S("text")+(s.Get("rows") is {ValueKind:JsonValueKind.Array} rows?
            string.Join("\n",rows.EnumerateArray().Select(r=>string.Join("  ",r.EnumerateArray().Select(v=>v.ToString())))):""));
        Dialog(f.S("name"),string.Join("\n\n",parts)+(doc.B("limited")?"\n仅显示部分内容":""));
    }
}
