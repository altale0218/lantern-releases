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
    private AlertDialog? prompt;
    private bool welcomed,wifiNotice,invited;
    private string offer="",handled="";
    private void Present(AlertDialog dialog)
    {
        if(disposed||owner.IsFinishing)return;
        prompt=dialog;
        dialog.DismissEvent+=(_,_)=>{if(prompt==dialog){prompt=null;offer="";}};
        dialog.Window?.SetBackgroundDrawable(Shape(surface,26));
        dialog.Show();
        foreach(var b in new[]{DialogButtonType.Negative,DialogButtonType.Positive,DialogButtonType.Neutral})
            dialog.GetButton((int)b)?.SetTextColor(accent);
    }
    private void Dialog(string title,string body,View? view=null,string label="确定",Action? action=null,string cancel="取消",Action? onCancel=null)
    {
        using var builder=new AlertDialog.Builder(owner,Theme);
        builder.SetTitle(title);
        if(body!="")builder.SetMessage(body);
        if(view!=null)
        {
            var scroll=new ScrollView(builder.Context);
            scroll.SetPadding(Dp(18),Dp(8),Dp(18),Dp(4));scroll.AddView(view);
            builder.SetView(scroll);
        }
        builder.SetPositiveButton(label,(_,_)=>Act(action));
        if(action!=null)builder.SetNegativeButton(cancel,(_,_)=>Act(onCancel));
        var alert=builder.Create()!;
        if(onCancel!=null)alert.CancelEvent+=(_,_)=>Act(onCancel);
        Present(alert);
    }
    private void Confirm(string title,string body,string label,Action action)=>Dialog(title,body,null,label,action);
    private void Choose(string title,string[] options,Action<int> selected)
    {
        using var builder=new AlertDialog.Builder(owner,Theme);
        builder.SetTitle(title);
        builder.SetItems(options,(_,e)=>{int index=e.Which;if(index>=0&&index<options.Length)Act(()=>selected(index));});
        builder.SetNegativeButton("取消",(_,_)=>{});Present(builder.Create()!);
    }
    private EditText Field(string hint,string value)
    {
        var editor=new EditText(owner){Hint=hint,Text=value,TextSize=16*font};
        editor.SetTextColor(ink);editor.SetHintTextColor(muted);editor.SetSingleLine(true);
        editor.SetMinHeight(Dp(48));
        editor.BackgroundTintList=Android.Content.Res.ColorStateList.ValueOf(accent);
        return editor;
    }
    private void Reconnect(JsonElement p)
    {
        var fields=Column();
        var ip=Field("对方局域网地址",p.S("address"));fields.AddView(ip);
        var number=Field("传输端口",p.S("port"));number.InputType=Android.Text.InputTypes.ClassNumber;fields.AddView(number);
        Dialog("验证设备并连接","",fields,"连接",()=>{
            int.TryParse(number.Text,out int port);
            _=Call(new{type="reconnect-device",id=p.S("id"),address=ip.Text?.Trim()??"",port});
        });
    }
    private string shownPairInvite="";
    private void Prompt()
    {
        if(disposed||owner.IsFinishing||!started||panels.Open||info.Open||picking)return;
        var pending=state.Items("pending");
        if(prompt!=null)
        {
            if(offer!=""&&!pending.Any(p=>p.S("id")==offer))prompt.Dismiss();
            return;
        }
        if(pending.Length>0)
        {
            var p=pending[0];string id=p.S("id");
            if(id==handled)return;
            offer=id;
            void Decide(bool accept){handled=id;_=Call(new{type="decision",id,accept});}
            Dialog("接收文件？",$"{p.S("peer")} · {p.N("count")} 个文件\n{Bytes(p.N("total"))}\n设备身份已验证，校验后保存到：\n{host.ReceiveLocation}",null,"接收",()=>Decide(true),"拒绝",()=>Decide(false));
            return;
        }
        if(state.S("pairInvitation") is {Length:>0} token&&token!=shownPairInvite&&owner.HasWindowFocus)
        {
            shownPairInvite=token;Pair(invitation:token);return;
        }
        if(!welcomed&&state.Get("releaseNotes").B("showOnStartup"))
        {
            welcomed=true;
            var prefs=owner.GetSharedPreferences("lantern.native.intro",FileCreationMode.Private)!;
            void Seen(){prefs.Edit()!.PutBoolean("seen",true)!.Apply();_=Call(new{type="release-seen"});}
            if(!prefs.GetBoolean("seen",false))
                Dialog("欢迎使用闪传","同一网络，文件轻松互传\n\n1   在另一台设备上打开闪传。\n2   输入匹配码，在两端核对确认。\n3   选择文件与接收设备，进度页可查看或重试。\n\n接收文件会保存在手机公共目录。",null,"查看引导",()=>{Seen();Open("guide");},"跳过引导",Seen);
            else Dialog("闪传 "+AppRelease.Version,AppRelease.Notes,null,"开始使用",Seen,"稍后",Seen);
            return;
        }
        if(!wifiNotice&&state.Get("connection").B("needsConnection"))
        {
            wifiNotice=true;
            Dialog("连接局域网","请开启 Wi-Fi，或让另一台设备连接你的热点。",null,"打开 Wi-Fi",()=>_=Call(new{type="open-network-settings"}),"稍后");
            return;
        }
        var ota=state.Get("ota");var release=ota.Get("release");
        if(ota.S("phase") is "available" or "ready" && updateSeen.Add(release.S("sha256")))
        {
            Dialog("闪传 "+release.S("version"),release.S("notes"),null,"查看更新",Updates,"稍后");return;
        }
        if(!invited&&settings.B("transferNotifications")&&tasks.Any(t=>!t.Done()&&t.S("kind")!="text"))
        {invited=true;notifications.InvitePermission();}
        string notice=state.S("notice");
        if(notice!=""&&notice!=lastNotice){lastNotice=notice;if(!notice.StartsWith("双方已确认配对"))Notify(notice);}
    }
    private async void ChangeToggle(Switch sw,string name,bool value)
    {
        if(!changing.Add(name))return;
        sw.Enabled=false;
        try
        {
            if(name=="history"&&!value)
            {
                sw.Checked=true;
                Confirm("关闭记录保存？","将删除本机已有的聊天和传输记录，保留接收文件。","关闭并删除",()=>_=Call(new{type="setting",key=name,value=false}));
            }
            else
            {
                var r=await Call(new{type="setting",key=name,value});
                if(!disposed&&r.B("ok")&&name=="transferNotifications"&&value)notifications.InvitePermission();
            }
        }
        finally
        {
            if(!disposed&&sw.Handle!=IntPtr.Zero){sw.Checked=settings.B(name);sw.Enabled=true;}
            changing.Remove(name);
        }
    }
    private Row Toggle(string icon,string label,string name,string hint="")=>new(icon,label,hint,Kind:"compact",Marked:settings.B(name),Toggle:name);
    private Row Option(string icon,string label,string name,(string Value,string Title)[] values,bool number=false)
    {
        var current=settings.S(name);
        return new(icon,label,values.FirstOrDefault(v=>v.Value==current).Title??current,()=>
            Choose(label,values.Select(v=>(v.Value==current?"✓   ":"")+v.Title).ToArray(),i=>
            {
                object value=number?int.Parse(values[i].Value):values[i].Value;
                _=Call(new{type="setting",key=name,value});
            }),"compact");
    }
    private IEnumerable<Row> Settings()
    {
        yield return new("","接收与连接",Kind:"section");
        yield return Toggle("lock","自动接收认证设备的文件","autoAccept","仅限通过密钥认证的已配对设备");
        yield return Toggle("radio","允许局域网发现","discoverable","关闭后附近设备无法自动发现本机");
        yield return new("folder","接收位置",host.ReceiveLocation,()=>_=Call(new{type="choose-receive-folder"}));
        yield return new("phone","本机信息",host.DeviceModel,()=>info.ShowInfo(host,controller,dark,Tint),"compact");
        yield return new("","软件更新",Kind:"section");
        yield return new("update","更新中心","闪传 "+AppRelease.Version+"  ·  "+(settings.S("updateChannel")=="beta"?"测试版":"稳定版"),Updates);
        yield return new("","外观",Kind:"section");
        yield return Option("palette","颜色模式","theme",[("system","跟随系统"),("light","浅色"),("dark","深色")]);
        yield return Option("palette","主题色","accent",[("jade","翡翠"),("ocean","海蓝"),("iris","紫藤"),("berry","莓红"),("amber","琥珀"),("lime","青柠")]);
        (string,string)[] sizes=[("90","90%"),("100","100%"),("110","110%"),("125","125%"),("150","150%")];
        yield return Option("settings","字体大小","fontScale",sizes,true);
        yield return Option("settings","界面大小","uiScale",sizes,true);
        yield return new("","文件与记录",Kind:"section");
        yield return Toggle("photo","图片和视频缩略图","thumbnails","只在本机生成预览");
        yield return Toggle("chat","保存聊天与传输记录","history","加密存储在本机");
        yield return Option("speed","传输限速","limitMiB",[("0","不限速"),("10","10 MB/s"),("30","30 MB/s"),("60","60 MB/s")],true);
        yield return Option("file","分块大小","chunkBytes",[("262144","256 KB"),("1048576","1 MB")],true);
        yield return new("","通知",Kind:"section");
        yield return Toggle("bell","传输通知","transferNotifications","在通知栏查看进度和结果");
        yield return Toggle("file","在通知中显示文件名","notificationDetails","关闭以保护隐私");
        bool allowed=state.Get("transferNotifications").B("enabled");
        yield return new("bell","系统通知权限",allowed?"已启用":"点击申请",()=>{if(allowed)notifications.OpenSettings();else notifications.RequestPermission();});
        yield return new("bell","测试传输通知","持续 20 秒，显示方式由系统决定",()=>Notify(notifications.Preview(true)),"compact");
        yield return new("","关于闪传",Kind:"section");
        yield return new("info","使用引导","",()=>Open("guide"),"compact");
        yield return new("lock","安全与隐私","",()=>Dialog("安全与隐私","设备密钥用于每次连接的身份认证，IP 和设备名称不作为凭证。\n\n文件和消息在局域网加密传输并校验。接收文件解密后保存在所选公共目录。\n\n更新使用公开的 HTTPS 发布服务。诊断上传需要手动配置。"),"compact");
        yield return new("progress","传输诊断","",()=>{Open("diagnostics");_=LoadDiagnostics();},"compact");
    }
    private IEnumerable<Row> Guide()
    {
        yield return new("wifi","连接同一网络","打开两台设备的闪传，允许访问局域网。");
        yield return new("lock","确认配对","一端显示匹配码，另一端输入地址和数字。在两台设备核对验证码。");
        yield return new("plane","选择文件","支持多选文件，也可一次选择多台已认证设备。");
        yield return new("folder","查看接收文件",host.ReceiveLocation);
        yield return new("update","安装更新",host.CanInstallUpdates?"已允许安装此来源的应用":"可选。仅在安装更新时需要此权限。",host.CanInstallUpdates?null:()=>_=Call(new{type="ota-install-permission"}));
        yield return new("info","版本更新 · "+AppRelease.Version,AppRelease.Notes);
    }
    private async Task LoadDiagnostics()
    {
        diagnostics=await Call(new{type="diagnostics-read"},false);
        if(!disposed&&page=="diagnostics")Render();
    }
    private void SetDiagnostics()
    {
        var fields=Column();var endpoint=Field("HTTPS 接收地址",diagnostics.S("endpoint"));
        fields.AddView(endpoint);
        var auto=new Switch(owner){Text="允许自动上传",Checked=diagnostics.B("automatic")};
        auto.SetTextColor(ink);fields.AddView(auto);
        Dialog("配置诊断上传","仅向你信任的 HTTPS 服务提交诊断信息。",fields,"保存",async ()=>
        {
            await Call(new{type="diagnostics-settings",endpoint=endpoint.Text?.Trim()??"",automatic=auto.Checked});
            await LoadDiagnostics();
        });
    }
    private IEnumerable<Row> Diagnostics()
    {
        yield return new("settings",diagnostics.B("automatic")?"自动上传已开启":"仅手动上传",diagnostics.S("endpoint") is {Length:>0} url?url:"尚未配置接收地址",SetDiagnostics);
        yield return new("update","上传诊断日志","",()=>Confirm("确认上传诊断信息？",diagnostics.S("endpoint"),"上传",()=>_=Call(new{type="diagnostics-upload"})));
        foreach(var entry in diagnostics.Items("entries"))yield return new("file",entry.S("stage")+"  ·  "+entry.S("error"),entry.S("time")+"  "+entry.S("code")+"  "+Bytes(entry.N("completed")));
    }
}
