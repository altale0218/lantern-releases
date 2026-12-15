using Foundation;
using System.Text.Json;
using UIKit;
using static Lantern.iOS.Values;

namespace Lantern.iOS;

internal sealed class ProgressPage(LanternTabs app):NativeList(app,"传输进度")
{
    private string filter="";
    private readonly HashSet<string> expanded=[];
    private readonly HashSet<string> chosen=[];
    private bool editing;
    protected override bool UpdateButton=>true;
    protected override void Buttons()
    {
        NavigationItem.LeftBarButtonItem=new UIBarButtonItem(editing?"取消":"选择",UIBarButtonItemStyle.Plain,(_,_)=>{
            editing=!editing;chosen.Clear();Buttons();Render();
        });
        NavigationItem.RightBarButtonItem=editing?Button("trash","删除选中记录",()=>Delete(App,chosen.ToArray(),()=>{chosen.Clear();editing=false;Buttons();Render();})):Updates();
    }
    internal static void Delete(LanternTabs app,string[] ids,Action after)
    {
        if(ids.Length is 0 or >500){app.Message("请选择记录","一次可删除 1 至 500 条已结束的记录。");return;}
        app.Message($"删除 {ids.Length} 条记录？","操作无法撤销。已保存的文件会保留。",async ()=>
        {
            if((await app.Call(new{type="delete-records",ids,confirmed=true})).B("ok"))after();
        },"删除记录",true);
    }
    internal static string FileIcon(JsonElement f)
    {
        string mime=f.S("mime");
        if(mime.StartsWith("image/"))return "photo";
        if(mime.StartsWith("video/"))return "film";
        if(mime.StartsWith("audio/"))return "music.note";
        return Path.GetExtension(f.S("name")).ToLowerInvariant() switch
        {
            ".ppt" or ".pptx" or ".key"=>"rectangle.on.rectangle",
            ".zip" or ".rar" or ".7z"=>"doc.zipper",
            ".xls" or ".xlsx" or ".csv"=>"tablecells",
            _=>"doc.text"
        };
    }
    protected override IEnumerable<Group> Build()
    {
        var files=App.Tasks.Where(t=>t.S("kind")!="text").ToArray();
        var jobs=files.Where(t=>filter==""||t.S("direction")==filter).ToArray();
        var active=files.Where(t=>!t.Done()).ToArray();
        double total=files.Sum(t=>t.N("total")),done=files.Sum(t=>t.N("completed"));
        if(editing)
        {
            NavigationItem.RightBarButtonItem!.Enabled=chosen.Count>0;
            yield return new("",[new("checkmark.circle",$"已选 {chosen.Count} 条","选择前 500 条已结束的任务",()=>
            {
                chosen.Clear();foreach(var t in jobs.Where(t=>t.Done()).Take(500))chosen.Add(t.S("id"));Render();
            })]);
        }
        else
        {
            yield return new("",[new("chart.bar.fill",active.Length==0?"暂无进行中的传输":$"{active.Length} 项进行中  ·  {Bytes(active.Sum(t=>t.N("speed")))}/s",
                $"已传 {Bytes(done)}   /   共 {Bytes(total)}  ·  {files.Length} 项",Hero:true)]);
        }
        yield return new("",[new("line.3.horizontal.decrease.circle","筛选任务",filter=="send"?"仅发送":filter=="receive"?"仅接收":"全部",Filters)]);
        if(jobs.Length==0)yield return new("",[new("tray","这里还没有任务","选择文件后，可在这里查看传输进度。")]);
        foreach(var job in jobs)
        {
            string id=job.S("id");
            bool sent=job.S("direction")=="send";
            string detail=$"{(sent?"发给":"来自")} {job.S("peer")}   ·   {job.When()}\n{job.Status()}   {Bytes(job.N("completed"))} / {Bytes(job.N("total"))}";
            if(job.N("speed")>0)detail+="  ·  "+Bytes(job.N("speed"))+"/s";
            var rows=new List<Row>
            {
                new(sent?"arrow.up.circle":"arrow.down.circle",job.S("name"),detail,()=>
                {
                    var set=editing?chosen:expanded;
                    if(editing&&!job.Done())return;
                    if(!set.Remove(id)&&(!editing||set.Count<500))set.Add(id);Render();
                },Selected:editing&&chosen.Contains(id),Progress:editing||job.Done()?null:job.N("completed")/Math.Max(1,job.N("total")))
            };
            if(!editing)
            {
                if(!job.Done()||job.S("state")=="failed")rows.AddRange(Operations(App,job));
                if(expanded.Contains(id))
                {
                    rows.AddRange(Files(App,job));
                    rows.AddRange(Deletion(App,job,()=>{expanded.Remove(id);Render();}));
                }
            }
            yield return new("",rows.ToArray());
        }
    }
    private void Filters()
    {
        var menu=UIAlertController.Create("筛选任务",null,UIAlertControllerStyle.Alert);
        foreach(var (key,name) in new[]{("","全部"),("send","发送"),("receive","接收")})
            menu.AddAction(UIAlertAction.Create(name,UIAlertActionStyle.Default,_=>{filter=key;chosen.Clear();Render();}));
        menu.AddAction(UIAlertAction.Create("取消",UIAlertActionStyle.Cancel,null));PresentViewController(menu,true,null);
    }
    internal static IEnumerable<Row> Operations(LanternTabs app,JsonElement job)
    {
        string id=job.S("id");
        if(job.S("state") is "paused" or "transferring")
            yield return new("pause.circle",job.S("state")=="paused"?"继续传输":"暂停传输","",()=>_=app.Call(new{type="pause",id}));
        if(!job.Done()&&job.S("state")!="saving")
            yield return new("xmark.circle","取消传输","",()=>app.Message("取消传输？",job.S("name"),()=>_=app.Call(new{type="cancel",id}),"停止传输",true),Danger:true);
        if(job.S("state")=="failed")
        {
            yield return new("exclamationmark.triangle","未能传输",job.S("message"));
            if(job.S("direction")=="send")
                yield return new("arrow.clockwise","重试发送","",()=>
                {
                    if(job.S("kind")=="text")_=app.Call(new{type="chat-retry",id});
                    else _=SendPage.Pick(app,job.S("conversationKey"),id);
                });
        }
    }
    internal static IEnumerable<Row> Files(LanternTabs app,JsonElement job)
    {
        string id=job.S("id");
        foreach(var file in job.Items("files"))
        {
            string fileId=file.S("id");
            bool received=job.S("direction")=="receive";
            bool open=file.B("canOpen")&&job.Done()&&(!received||job.S("state")=="completed");
            yield return new(FileIcon(file),file.S("name"),file.B("deleted")?"已删除":Bytes(file.N("size")),
                open?()=>_=app.Call(new{type="open-file",id,fileId}):null,
                ThumbnailTask:id,FileId:file.B("hasPreview")?fileId:null);
            if(open&&received)yield return new("square.and.arrow.up","另存到“文件”","",()=>_=app.Call(new{type="export-apple-file",id,fileId}));
        }
    }
    internal static IEnumerable<Row> Deletion(LanternTabs app,JsonElement job,Action after)
    {
        if(!job.Done())yield break;
        string id=job.S("id");
        if(job.S("direction")=="receive"&&job.S("folder")!="")
            yield return new("trash","删除接收文件","保留传输记录",()=>app.Message("删除此任务接收的全部文件？","此操作无法撤销。",()=>_=app.Call(new{type="delete-received",id,confirmed=true}),"删除文件",true),Danger:true);
        yield return new("trash","删除记录","保留接收文件",()=>Delete(app,[id],after),Danger:true);
    }
}

internal sealed class RecordPage(LanternTabs app,string id):NativeList(app,"记录详情")
{
    protected override IEnumerable<Group> Build()
    {
        var item=App.Tasks.FirstOrDefault(t=>t.S("id")==id);
        if(item.S("id")==""){yield return new("",[new("tray","记录已移除")]);yield break;}
        string text=item.S("chatText");
        yield return new(item.Status()+"  ·  "+item.When(),[new(text==""?"doc":"bubble.left",text==""?item.S("name"):text)]);
        if(text!="")yield return new("",[new("doc.on.doc","复制消息","",()=>UIPasteboard.General.String=text)]);
        yield return new("",ProgressPage.Operations(App,item).ToArray());
        yield return new("",ProgressPage.Files(App,item).ToArray());
        yield return new("",ProgressPage.Deletion(App,item,()=>NavigationController?.PopViewController(true)).ToArray());
    }
}
