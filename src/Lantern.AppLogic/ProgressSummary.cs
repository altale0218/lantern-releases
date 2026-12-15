using System.Text.Json;

namespace Lantern.AppLogic;

// Both native clients use the same scope for counters, filters and bulk actions.
public sealed record ProgressSummary(int Count,long Total,long Completed,double Speed,int Active,string Filter)
{
    public const int PageSize=40;
    public const string Explanation="已传输包含等待校验的数据。剩余大小也计入失败或取消任务中尚未传输的部分。速度仅汇总当前筛选下正在传输的任务。";
    public static bool ActiveTask(JsonElement item)=>item.GetProperty("state").GetString() is
        "connecting" or "waiting" or "queued" or "transferring" or "paused" or "saving";
    public static JsonElement[] Filtered(IEnumerable<JsonElement> tasks,string filter)=>tasks
        .Where(t=>t.GetProperty("kind").GetString()!="text" && (filter==""||t.GetProperty("direction").GetString()==filter))
        .OrderByDescending(ActiveTask).ToArray();
    public static ProgressSummary From(JsonElement[] jobs,string filter)
    {
        long total=0,completed=0;double speed=0;int active=0;
        foreach(var t in jobs)
        {
            long size=Math.Max(0,t.GetProperty("total").GetInt64());
            total+=size;
            completed+=Math.Clamp(t.GetProperty("completed").GetInt64(),0,size);
            if(!ActiveTask(t))continue;
            active++;
            if(t.GetProperty("state").GetString()=="transferring")speed+=Math.Max(0,t.GetProperty("speed").GetDouble());
        }
        return new(jobs.Length,total,completed,speed,active,filter);
    }
    public (string Label,string Value,string Hint)[] Metrics(Func<double,string> bytes)=>
    [
        ("任务总大小",bytes(Total),Count+" 个任务 · "+(Filter=="send"?"仅发送":Filter=="receive"?"仅接收":"发送与接收")),
        ("已传输大小",bytes(Completed),"剩余 "+bytes(Total-Completed)),
        ("当前速度",Speed>0?bytes(Speed)+"/s":"—",Speed>0?"按当前筛选汇总":Active>0?"等待传输":"暂无传输"),
        ("进行中的任务",Active+" 个",Active==0?"暂无进行中的任务":"含等待、暂停与保存")
    ];
}

public sealed record ProgressItem(string Id,string Name,string State,bool Sent,string Caption,string Spec,
    string Amount,double Ratio,string Note,string Status)
{
    public bool Failed=>State=="failed";
    public static ProgressItem From(JsonElement task,Func<double,string> bytes)
    {
        string Text(string name)=>task.TryGetProperty(name,out var v)?v.ToString():"";
        long size=Math.Max(0,task.GetProperty("total").GetInt64());
        long done=Math.Clamp(task.GetProperty("completed").GetInt64(),0,size);
        string state=Text("state");
        bool sent=Text("direction")=="send";
        double ratio=size>0?done/(double)size:state=="completed"?1:0;
        string date=DateTime.TryParse(Text("created"),out var when)?when.ToString(when.Date==DateTime.Today?"HH:mm":"MM/dd HH:mm"):"";
        int count=task.GetProperty("files").GetArrayLength();
        double speed=state=="transferring"?Math.Max(0,task.GetProperty("speed").GetDouble()):0;
        int seconds=speed>0?(int)Math.Min(int.MaxValue,Math.Ceiling((size-done)/speed)):0;
        string note=state switch
        {
            "completed"=>"SHA-256 已校验",
            "failed" when Text("message").Contains("end of the stream",StringComparison.OrdinalIgnoreCase)
                =>"连接提前中断，请确认对方仍在线后重试。",
            "failed"=>Text("message") is {Length:>0} error?error:"未完成传输，请检查两端连接。",
            "transferring" when speed>0=>bytes(speed)+"/s"+(seconds==0?"":seconds<60?$" · 约 {seconds} 秒":$" · 约 {Math.Ceiling(seconds/60d)} 分钟"),
            "waiting"=>"正在等待对方接收", "saving"=>"正在保存已校验的文件",_=>""
        };
        string status=state switch
        {
            "completed"=>"已完成","rejected"=>"已拒绝","failed"=>"传输失败","cancelled"=>"已取消",
            "paused"=>"已暂停","transferring"=>"传输中","waiting"=>"待接收","saving"=>"保存中","queued"=>"排队中",_=>"连接中"
        };
        return new(Text("id"),Text("name"),state,sent,(sent?"发送至 ":"接收自 ")+Text("peer"),
            (count>0?$"{count} 个文件  ·  ":"")+date,bytes(done)+" / "+bytes(size),ratio,note,status);
    }
}
