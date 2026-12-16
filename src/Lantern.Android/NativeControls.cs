using L = Lantern.Core.UiText;
using Android.App;
using Android.Content;
using Android.Views;
using Android.Widget;
using Lantern.AppLogic;
using static Lantern.AndroidApp.ViewData;

namespace Lantern.AndroidApp;

internal sealed partial class NativeShell
{
    private string optionTitle="";
    private bool numericOption;
    private (string Value,string Title)[] choices=[];
    private Row Option(string icon,string label,string name,(string Value,string Title)[] values,bool number=false)
    {
        var current=settings.S(name);
        return new(icon,label,values.FirstOrDefault(v=>v.Value==current).Title??current,()=>
        {
            optionTitle=label;choices=values;numericOption=number;
            Open("options",name);
        },"compact");
    }
    private IEnumerable<Row> PreferenceOptions()
    {
        var name=key;
        foreach(var option in choices)
        {
            var current=settings.S(name)==option.Value;
            yield return new("",option.Title,"",current?null:async ()=>
            {
                if(!changing.Add(name))return;
                try
                {
                    object value=numericOption?int.Parse(option.Value):option.Value;
                    await Call(new{type="setting",key=name,value});
                }
                finally{changing.Remove(name);}
            },"choice",Marked:current);
        }
    }
    private IEnumerable<Row> LocalInfo()
    {
        bool tablet=owner.Resources!.Configuration!.SmallestScreenWidthDp>=600;
        yield return new(tablet?"tablet":"phone",host.DeviceModel,tablet?L.T("Android 平板"):L.T("Android 手机"));
        yield return new("",L.T("局域网连接"),Kind:"section");
        var address=state.S("address");
        yield return new("wifi",L.T("本机地址"),string.IsNullOrWhiteSpace(address)?L.T("等待连接"):address);
        yield return new("radio",L.T("服务端口"),state.S("port"));
        yield return new("",L.T("文件"),Kind:"section");
        yield return new("folder",L.T("接收位置"),host.ReceiveLocation,()=>_=Call(new{type="choose-receive-folder"}),"link");
    }
    private IEnumerable<Row> Privacy()
    {
        yield return new("lock",L.T("配对认证"),L.T("请在两台设备上核对验证码。下次连接会验证设备密钥，设备名称和 IP 不能代替认证。"));
        yield return new("transfer",L.T("加密与校验"),L.T("消息和文件在局域网内加密传输，接收后校验完整性。"));
        yield return new("folder",L.T("接收文件"),L.T("校验后文件会解密到接收位置。删除传输记录会保留文件。"));
        yield return new("wifi",L.T("网络访问"),L.T("检查更新时会访问所选发布服务器。"));
        yield return new("progress",L.T("传输诊断"),L.T("仅在配置接收地址后，手动上传或开启自动上传时发送诊断信息。"),()=>{Open("diagnostics");_=LoadDiagnostics();},"link");
    }
}
