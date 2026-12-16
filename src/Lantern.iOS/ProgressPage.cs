using L = Lantern.Core.UiText;
using Foundation;
using Lantern.AppLogic;
using System.Text.Json;
using UIKit;
using static Lantern.iOS.Values;

namespace Lantern.iOS;

internal sealed class ProgressPage(LanternTabs app):NativeList(app,L.T("传输进度"))
{
    private string filter="";
    private readonly HashSet<string> expanded=[];
    private readonly HashSet<string> chosen=[];
    private bool editing;
    protected override bool UpdateButton=>true;
    protected override void Buttons()
    {
        NavigationItem.LeftBarButtonItem=new UIBarButtonItem(editing?L.T("取消"):L.T("批量管理"),UIBarButtonItemStyle.Plain,(_,_)=>{
            editing=!editing;chosen.Clear();Buttons();Render();
        });
        NavigationItem.RightBarButtonItems=editing?
            [Button("trash",L.T("删除选中记录"),()=>Delete(App,chosen.ToArray(),()=>{chosen.Clear();editing=false;Buttons();Render();}))]:
            [Updates(),Button("folder",L.T("接收文件"),()=>Push(new ReceivedPage(App)))];
    }
    internal static void Delete(LanternTabs app,string[] ids,Action after)
    {
        if(ids.Length is 0 or >500){app.Message(L.T("请选择记录"),L.T("一次可删除 1 至 500 条已结束的记录。"));return;}
        bool files=app.Tasks.Any(t=>ids.Contains(t.S("id"))&&t.S("kind")!="text");
        app.Message(L.F($"删除 {ids.Length} 条记录？"),files?L.T("记录无法恢复。已保存的文件仍可在「传输 → 接收文件」中管理。"):L.T("只删除本机消息，删除后无法恢复。"),async ()=>
        {
            if((await app.Call(new{type="delete-records",ids,confirmed=true})).B("ok"))after();
        },L.T("删除记录"),true);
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
    private int limit=ProgressSummary.PageSize;
    private bool wide;
    private JsonElement[] visible=[];
    private ProgressSummary? summary;
    internal void Explain()=>App.Message(L.T("统计说明"),ProgressSummary.Explanation);
    internal void FilterBy(int index)
    {
        var next=index switch{1=>"send",2=>"receive",_=>""};
        if(next==filter)return;
        filter=next;chosen.Clear();limit=ProgressSummary.PageSize;AnimateList(true);
    }
    internal void ExpandAll()
    {
        var collapse=visible.Any(t=>expanded.Contains(t.S("id")));
        foreach(var t in visible)
        {
            if(collapse)expanded.Remove(t.S("id"));else expanded.Add(t.S("id"));
        }
        AnimateList(false);
    }
    private bool userChange,filterChange;
    private void AnimateList(bool filtering)
    {
        userChange=TableView.Window!=null&&!UIAccessibility.IsReduceMotionEnabled&&UIView.AnimationsEnabled;
        filterChange=filtering;
        try{Render();}finally{userChange=false;}
    }
    protected override bool UpdateVisible(UITableViewCell? cell,Row previous,Row current)
    {
        if(cell is not ProgressOverviewCell overview||current.Summary==null)return false;
        overview.Bind(App,current.Summary,current.Selected,wide,!editing&&visible.Length>0);
        return true;
    }
    protected override bool Transition(Group[] old,Group[] next)
    {
        if(!userChange||old.Length==0||next.Length==0||old[0].Rows[0].Summary==null)return false;
        userChange=false;
        var table=TableView;
        var remove=new List<NSIndexPath>();
        var add=new List<NSIndexPath>();
        var changed=new List<int>();
        if(!filterChange)
        {
            if(old.Length!=next.Length)return false;
            for(int i=1;i<old.Length;i++)
            {
                var before=old[i].Rows;var after=next[i].Rows;
                if(before[0].Transfer?.Id!=after[0].Transfer?.Id)return false;
                if(before.Length==after.Length)continue;
                if(before[0].Transfer==null||Math.Min(before.Length,after.Length)!=2)return false;
                changed.Add(i);
                for(int j=2;j<before.Length;j++)remove.Add(NSIndexPath.FromRowSection(j,i));
                for(int j=2;j<after.Length;j++)add.Add(NSIndexPath.FromRowSection(j,i));
            }
            if(changed.Count==0)return false;
        }
        var top=NSIndexPath.FromRowSection(0,0);
        UpdateVisible(table.CellAt(top),old[0].Rows[0],next[0].Rows[0]);
        // Only an explicit gesture enters this path. Keep section zero (including
        // its live UISegmentedControl) mounted while the following groups move.
        UIView.Animate(filterChange?.23:.28,0,UIViewAnimationOptions.BeginFromCurrentState|
            UIViewAnimationOptions.CurveEaseInOut|UIViewAnimationOptions.AllowUserInteraction,()=>
        {
            table.BeginUpdates();
            if(filterChange)
            {
                if(old.Length>1)table.DeleteSections(NSIndexSet.FromNSRange(new NSRange(1,old.Length-1)),UITableViewRowAnimation.Fade);
                if(next.Length>1)table.InsertSections(NSIndexSet.FromNSRange(new NSRange(1,next.Length-1)),UITableViewRowAnimation.Fade);
            }
            else
            {
                if(remove.Count>0)table.DeleteRows(remove.ToArray(),UITableViewRowAnimation.Top);
                if(add.Count>0)table.InsertRows(add.ToArray(),UITableViewRowAnimation.Top);
                foreach(int section in changed)
                {
                    var row=next[section].Rows[0];
                    if(table.CellAt(NSIndexPath.FromRowSection(0,section)) is TransferCell task)
                        task.Bind(App,row.Transfer!,row.Detail=="open",false,false);
                    table.ReloadRows([NSIndexPath.FromRowSection(1,section)],UITableViewRowAnimation.Fade);
                }
            }
            table.EndUpdates();
        },()=>{});
        return true;
    }
    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        bool next=TableView.Bounds.Width>=840;
        if(next!=wide){wide=next;Render();}
    }
    protected override bool ShowDisclosure=>false;
    public override UITableViewCell GetCell(UITableView tableView,NSIndexPath indexPath)
    {
        var row=RowAt(indexPath);
        if(row.Summary!=null)
        {
            var cells=tableView.DequeueReusableCell("metrics") as ProgressOverviewCell??new ProgressOverviewCell(this);
            cells.Bind(App,row.Summary,row.Selected,wide,!editing&&visible.Length>0);
            return cells;
        }
        if(row.Transfer!=null)
        {
            var task=tableView.DequeueReusableCell("transfer") as TransferCell??new TransferCell();
            task.Bind(App,row.Transfer,row.Detail=="open",editing,row.Selected);
            return task;
        }
        if(row.Symbol=="task-actions")
        {
            var job=visible.First(t=>t.S("id")==row.Title);
            var options=Operations(App,job,false).ToList();
            if(job.S("direction")=="receive"&&job.S("folder")!=""&&job.S("state")=="completed")
                options.Add(new("",L.T("打开文件"),"",()=>_=App.Call(new{type="open-folder",id=row.Title})));
            options.Add(new("",row.Detail,"",row.Tap));
            var cell=tableView.DequeueReusableCell("action-bar") as ActionBarCell??new ActionBarCell();
            cell.Bind(App,options);
            return cell;
        }
        return base.GetCell(tableView,indexPath);
    }
    protected override IEnumerable<Group> Build()
    {
        var jobs=ProgressSummary.Filtered(App.Tasks,filter);
        visible=jobs.Take(limit).ToArray();
        summary=ProgressSummary.From(jobs,filter);
        var eligible=visible.Where(t=>t.Done()).Select(t=>t.S("id")).ToHashSet();
        chosen.IntersectWith(eligible);
        bool collapse=visible.Any(t=>expanded.Contains(t.S("id")));
        yield return new("",[new("",wide?"wide":"compact",limit.ToString(),Selected:collapse,Summary:summary)]);
        if(editing)
        {
            if(NavigationItem.RightBarButtonItems?.FirstOrDefault() is {} delete)delete.Enabled=chosen.Count>0;
            yield return new("",[new("",L.F($"已选 {chosen.Count} 条"),chosen.Count>0?L.T("取消全选"):L.T("选择已显示的结束任务（最多 500 条）"),()=>
            {
                if(chosen.Count>0)chosen.Clear();else foreach(var id in eligible.Take(500))chosen.Add(id);
                Render();
            })]);
        }
        if(jobs.Length==0)
        {
            yield return new("",[new("tray",L.T("暂无传输任务"),filter==""?L.T("去选择文件"):L.T("查看全部任务"),()=>{if(filter=="")App.Select(0);else FilterBy(0);})]);
        }
        foreach(var job in visible)
        {
            string id=job.S("id");
            bool open=!editing&&expanded.Contains(id);
            var item=ProgressItem.From(job,Bytes);
            var rows=new List<Row>
            {
                new("",editing?"select":"task",open?"open":"closed",()=>
                {
                    var set=editing?chosen:expanded;
                    if(editing&&!job.Done())return;
                    if(!set.Remove(id)&&(!editing||set.Count<500))set.Add(id);
                    if(editing)Render();else AnimateList(false);
                },Selected:editing&&chosen.Contains(id),Transfer:item)
            };
            if(!editing)
            {
                rows.Add(new("task-actions",id,open?L.T("收起详情"):L.T("文件详情"),rows[0].Tap));
                if(open)
                {
                    rows.AddRange(Files(App,job));
                    rows.AddRange(Deletion(App,job,()=>{expanded.Remove(id);Render();}));
                }
            }
            yield return new("",rows.ToArray());
        }
        if(jobs.Length>visible.Length)yield return new("",[new("",L.T("加载更多任务"),L.F($"剩余 {jobs.Length-visible.Length} 项"),()=>{limit+=ProgressSummary.PageSize;Render();})]);
    }

    internal static IEnumerable<Row> Operations(LanternTabs app,JsonElement job,bool includeError=true)
    {
        string id=job.S("id");
        if(job.S("state") is "paused" or "transferring")
            yield return new("pause.circle",job.S("state")=="paused"?L.T("继续传输"):L.T("暂停传输"),"",()=>_=app.Call(new{type="pause",id}));
        if(!job.Done()&&job.S("state")!="saving")
            yield return new("xmark.circle",L.T("取消传输"),"",()=>app.Message(L.T("取消传输？"),job.S("name"),()=>_=app.Call(new{type="cancel",id}),L.T("停止传输"),true),Danger:true);
        if(job.S("state")=="failed")
        {
            if(includeError)
            {
                var explanation=job.S("message");
                if(explanation.Contains("Connection refused",StringComparison.OrdinalIgnoreCase))
                    explanation=L.T("连接被拒绝。请在对方设备上打开闪传，确认两端接入同一局域网后重试。");
                yield return new("exclamationmark.triangle",job.S("kind")=="text"?L.T("消息未送达"):L.T("未能传输"),explanation);
            }
            if(job.S("direction")=="send")
                yield return new("arrow.clockwise",L.T("重试发送"),"",()=>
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
            yield return new(FileIcon(file),file.S("name"),file.B("deleted")?L.T("已删除"):job.Done()?Bytes(file.N("size")):Bytes(file.N("completed"))+" / "+Bytes(file.N("size")),
                open?()=>_=app.Call(new{type="open-file",id,fileId}):null,
                ThumbnailTask:id,FileId:file.B("hasPreview")?fileId:null);
            if(open&&received)yield return new("square.and.arrow.up",L.T("另存到“文件”"),"",()=>_=app.Call(new{type="export-apple-file",id,fileId}));
        }
    }
    internal static IEnumerable<Row> Deletion(LanternTabs app,JsonElement job,Action after)
    {
        if(!job.Done())yield break;
        string id=job.S("id");
        if(job.S("direction")=="receive"&&job.S("folder")!="")
            yield return new("trash",L.T("删除接收文件"),L.T("保留传输记录"),()=>app.Message(L.T("删除此任务接收的全部文件？"),L.T("此操作无法撤销。"),()=>_=app.Call(new{type="delete-received",id,confirmed=true}),L.T("删除文件"),true),Danger:true);
        yield return new("trash",L.T("删除记录"),job.S("kind")=="text"?L.T("仅从本机移除"):job.S("direction")=="send"?L.T("保留原文件"):L.T("保留接收文件"),()=>Delete(app,[id],after),Danger:true);
    }
}

internal sealed class RecordPage(LanternTabs app,string id):NativeList(app,L.T("记录详情"))
{
    protected override IEnumerable<Group> Build()
    {
        var item=App.Tasks.FirstOrDefault(t=>t.S("id")==id);
        if(item.S("id")==""){yield return new("",[new("tray",L.T("记录已移除"))]);yield break;}
        string text=item.S("chatText");
        yield return new(item.Status()+"  ·  "+item.When(),[new(text==""?"doc":"bubble.left",text==""?item.S("name"):text)]);
        if(text!="")yield return new("",[new("doc.on.doc",L.T("复制消息"),"",()=>UIPasteboard.General.String=text,Direct:true)]);
        yield return new("",ProgressPage.Operations(App,item).ToArray());
        yield return new("",ProgressPage.Files(App,item).ToArray());
        yield return new("",ProgressPage.Deletion(App,item,()=>NavigationController?.PopViewController(true)).ToArray());
    }
}
