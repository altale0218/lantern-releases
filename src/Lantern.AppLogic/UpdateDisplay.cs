using L = Lantern.Core.UiText;
using System.Text.Json;

namespace Lantern.AppLogic;

// Display only. Eligibility, source checks, verification and installation stay in AppController.
public sealed record UpdateDisplay(string Phase,string Title,string Detail,string Version,string Origin,
    long Size,long Completed,double Speed,string Notes,bool Newer)
{
    public bool HasOutcome {get;init;}
    public bool Busy=>Phase is "checking" or "downloading" or "verifying";
    public bool HasProgress=>Phase is "downloading" or "verifying";
    public double Ratio=>Size==0?0:Completed/(double)Size;
    public string VersionLine=>Newer?L.F($"闪传 {AppRelease.Version}  →  {Version}"):L.F($"闪传 {AppRelease.Version}");
    public static string SourceName(string source)=>source switch
    {
        "gitee" or "altstore-cn"=>L.T("国内 · Gitee"),
        "github" or "altstore"=>L.T("国际 · GitHub"),_=>L.T("自动选择")
    };
    public static string[] Lines(string notes,string version)
    {
        var result=new List<string>();
        foreach(var item in notes.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            string line=item.TrimStart('#','•','-','*',' ').Trim();
            if(line.Length==0||line==version||line=="v"+version||line==L.T("闪传 ")+version||
                line==L.T("闪传 Lantern ")+version+L.T(" 测试版")||line==L.T("闪传 Lantern ")+version)continue;
            if(line==L.T("AltStore Classic 订阅源"))break;
            if(line.StartsWith('[')&&line.Contains("](https://",StringComparison.Ordinal))continue;
            result.Add(line);
        }
        return result.Count>0?result.ToArray():[L.T("此版本未提供更新说明。")];
    }
    public static UpdateDisplay From(JsonElement ota,bool apple=false,bool selecting=false)
    {
        static string Get(JsonElement o,string key)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(key,out var v)?v.ToString():"";
        static long Number(JsonElement o,string key)=>long.TryParse(Get(o,key),out var n)?Math.Max(0,n):0;
        var r=ota.ValueKind==JsonValueKind.Object&&ota.TryGetProperty("release",out var raw)?raw:default;
        string phase=Get(ota,"phase"),version=Get(r,"version"),message=Get(ota,"message");
        bool newer=System.Version.TryParse(version,out var v)&&v>System.Version.Parse(AppRelease.Version);
        long size=Number(r,"size"),done=Math.Min(size,Number(ota,"completed"));
        var speed=ota.ValueKind==JsonValueKind.Object&&ota.TryGetProperty("speed",out var s)&&s.ValueKind==JsonValueKind.Number?s.GetDouble():0;
        string title=phase switch
        {
            "checking"=>selecting?L.T("正在检测线路"):L.T("正在检查更新"),
            "choosing"=>L.T("选择更新线路"),"available"=>L.T("发现新版本"),"current"=>L.T("已是最新版本"),
            "downloading"=>apple?L.T("正在下载备用 IPA"):L.T("正在下载更新"),
            "verifying"=>L.T("正在校验安装包"),"ready"=>L.T("可以安装更新"),"failed"=>L.T("检查未完成"),
            _=>selecting?L.T("选择更新线路"):message.Length>0?L.T("暂无可用更新"):L.T("检查新版本")
        };
        string outcome=Get(ota,"outcome");
        bool showOutcome=outcome is "interrupted" or "saved" or "ahead";
        string detail=phase switch
        {
            "checking"=>selecting?L.T("比较两条线路的响应、下载速度和稳定性。"):L.T("离开页面后会继续检查。"),
            "choosing"=>L.T("根据实测表现推荐线路，确认后会记住选择。"),
            "downloading"=>L.T("可以离开本页，下载会继续。"),"verifying"=>L.T("校验通过后才能使用安装包。"),
            "ready"=>L.T("安装包已校验，退出后仍可安装。"),
            "available" or "current" when showOutcome=>message,
            "available"=>apple?L.T("使用 AltStore Classic 安装新版。"):L.T("确认下载后会自动校验安装包。"),
            "current"=>L.T("所选更新源没有更高版本。"),
            _=>message
        };
        return new(phase,title,detail,version,Get(r,"source"),size,done,Math.Max(0,speed),Get(r,"notes"),newer){HasOutcome=showOutcome};
    }
}
