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
        builder.SetPositiveButton(L.T(label),(_,_)=>Act(action));
        if(action!=null)builder.SetNegativeButton(L.T(cancel),(_,_)=>Act(onCancel));
        var alert=builder.Create()!;
        if(onCancel!=null)alert.CancelEvent+=(_,_)=>Act(onCancel);
        Present(alert);
    }
    private void Confirm(string title,string body,string label,Action action)=>Dialog(title,body,null,label,action);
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
        var ip=Field(L.T("对方局域网地址"),p.S("address"));fields.AddView(ip);
        var number=Field(L.T("传输端口"),p.S("port"));number.InputType=Android.Text.InputTypes.ClassNumber;fields.AddView(number);
        Dialog(L.T("验证设备并连接"),"",fields,L.T("连接"),()=>{
            int.TryParse(number.Text,out int port);
            _=Call(new{type="reconnect-device",id=p.S("id"),address=ip.Text?.Trim()??"",port});
        });
    }
    private string shownPairInvite="";
    private void Prompt()
    {
        if(disposed||owner.IsFinishing||!started||panels.Open||picking)return;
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
            Dialog(L.T("接收文件？"),L.F($"{p.S("peer")} · {p.N("count")} 个文件\n{Bytes(p.N("total"))}\n设备身份已验证，校验后保存到：\n{host.ReceiveLocation}"),null,L.T("接收"),()=>Decide(true),L.T("拒绝"),()=>Decide(false));
            return;
        }
        if(Primary&&!editing&&query==""&&state.S("pairInvitation") is {Length:>0} token&&token!=shownPairInvite&&owner.HasWindowFocus)
        {
            shownPairInvite=token;Pair(invitation:token);return;
        }
        if(!welcomed&&state.Get("releaseNotes").B("showOnStartup"))
        {
            welcomed=true;
            var prefs=owner.GetSharedPreferences("lantern.native.intro",FileCreationMode.Private)!;
            void Seen(){prefs.Edit()!.PutBoolean("seen",true)!.Apply();_=Call(new{type="release-seen"});}
            if(!prefs.GetBoolean("seen",false))
                Dialog(L.T("欢迎使用闪传"),L.T("同一网络，文件轻松互传\n\n1   在另一台设备上打开闪传。\n2   输入匹配码，在两端核对确认。\n3   选择文件与接收设备，进度页可查看或重试。\n\n接收文件会保存在手机公共目录。"),null,L.T("查看引导"),()=>{Seen();Open("guide");},L.T("跳过引导"),Seen);
            else ReleaseNotice(true);
            return;
        }
        if(!wifiNotice&&state.Get("connection").B("needsConnection"))
        {
            wifiNotice=true;
            Dialog(L.T("连接局域网"),L.T("请开启 Wi-Fi，或让另一台设备连接你的热点。"),null,L.T("打开 Wi-Fi"),()=>_=Call(new{type="open-network-settings"}),L.T("稍后"));
            return;
        }
        var ota=state.Get("ota");var release=ota.Get("release");
        if(page=="transfer"&&!editing&&!keyboard&&owner.HasWindowFocus&&
            ota.S("phase") is "available" or "ready"&&Remind(release.S("version")))
        {
            ReleaseNotice(false,UpdateDisplay.From(ota));return;
        }
        if(!invited&&settings.B("transferNotifications")&&tasks.Any(t=>!t.Done()&&t.S("kind")!="text"))
        {invited=true;notifications.InvitePermission();}
        string notice=state.S("notice");
        if(notice!=""&&notice!=lastNotice){lastNotice=notice;if(!notice.StartsWith(L.T("双方已确认配对")))Notify(notice);}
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
                Confirm(L.T("关闭记录保存？"),L.T("将删除本机已有的聊天和传输记录，保留接收文件。"),L.T("关闭并删除"),()=>_=Call(new{type="setting",key=name,value=false}));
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
    private IEnumerable<Row> Settings()
    {
        yield return new("",L.T("接收与连接"),Kind:"section");
        yield return Toggle("lock",L.T("自动接收"),"autoAccept",L.T("仅限通过密钥认证的已配对设备"));
        yield return Toggle("radio",L.T("局域网发现"),"discoverable",L.T("关闭后附近设备无法自动发现本机"));
        yield return new("folder",L.T("接收位置"),host.ReceiveLocation,()=>_=Call(new{type="choose-receive-folder"}));
        yield return new("phone",L.T("本机信息"),host.DeviceModel,()=>Open("local-info"),"compact");
        yield return new("",L.T("软件更新"),Kind:"section");
        yield return new("update",L.T("更新中心"),L.T("闪传 ")+AppRelease.Version+"  ·  "+(settings.S("updateChannel")=="beta"?L.T("测试渠道"):L.T("稳定渠道")),Updates);
        yield return new("",L.T("外观"),Kind:"section");
        yield return Option("appearance",L.T("语言"),"language",L.Options());
        yield return Option("appearance",L.T("外观模式"),"theme",[("system",L.T("跟随系统")),("light",L.T("浅色")),("dark",L.T("深色"))]);
        yield return Option("palette",L.T("主题色"),"accent",[("jade",L.T("翡翠")),("ocean",L.T("海蓝")),("iris",L.T("紫藤")),("berry",L.T("莓红")),("amber",L.T("琥珀")),("lime",L.T("青柠"))]);
        (string,string)[] sizes=[("90","90%"),("100","100%"),("110","110%"),("125","125%"),("150","150%")];
        yield return Option("font",L.T("字体大小"),"fontScale",sizes,true);
        yield return Option("spacing",L.T("界面间距"),"uiScale",sizes,true);
        yield return new("",L.T("文件与记录"),Kind:"section");
        yield return Toggle("photo",L.T("图片和视频缩略图"),"thumbnails",L.T("只在本机生成预览"));
        yield return Toggle("chat",L.T("保存聊天与传输记录"),"history",L.T("加密存储在本机"));
        yield return Option("speed",L.T("传输限速"),"limitMiB",[("0",L.T("不限速")),("10","10 MB/s"),("30","30 MB/s"),("60","60 MB/s")],true);
        yield return Option("layers",L.T("分块大小"),"chunkBytes",[("262144","256 KB"),("1048576","1 MB")],true);
        yield return new("",L.T("通知"),Kind:"section");
        yield return Toggle("bell",L.T("传输通知"),"transferNotifications",L.T("在通知栏查看进度和结果"));
        yield return Toggle("file",L.T("在通知中显示文件名"),"notificationDetails",L.T("关闭以保护隐私"));
        bool allowed=state.Get("transferNotifications").B("enabled");
        yield return new("shield",L.T("系统通知权限"),allowed?L.T("已启用"):L.T("点击申请"),()=>{if(allowed)notifications.OpenSettings();else notifications.RequestPermission();});
        yield return new("plane",L.T("测试传输通知"),L.T("持续 20 秒，显示方式由系统决定"),()=>Notify(notifications.Preview(true)),"compact");
        yield return new("",L.T("关于闪传"),Kind:"section");
        yield return new("info",L.T("使用引导"),"",()=>Open("guide"),"compact");
        yield return new("shield",L.T("安全与隐私"),"",()=>Open("privacy"),"compact");
        yield return new("progress",L.T("传输诊断"),"",()=>{Open("diagnostics");_=LoadDiagnostics();},"compact");
    }
    private IEnumerable<Row> Guide()
    {
        yield return new("wifi",L.T("连接同一网络"),L.T("打开两台设备的闪传，允许访问局域网。"));
        yield return new("lock",L.T("确认配对"),L.T("点选附近设备，输入八位配对码，再在两端核对验证码。"));
        yield return new("plane",L.T("选择文件"),L.T("支持多选文件，也可一次选择多台已认证设备。"));
        yield return new("folder",L.T("查看接收文件"),host.ReceiveLocation);
        yield return new("update",L.T("安装更新"),host.CanInstallUpdates?L.T("已允许安装此来源的应用"):L.T("可选。仅在安装更新时需要此权限。"),host.CanInstallUpdates?null:()=>_=Call(new{type="ota-install-permission"}));
        yield return new("info",L.T("更新日志"),L.T("闪传 ")+AppRelease.Version,()=>ShowReleaseNotes(AppRelease.Version,AppRelease.LocalNotes),"link");
    }
    private async Task LoadDiagnostics()
    {
        diagnostics=await Call(new{type="diagnostics-read"},false);
        if(!disposed&&page=="diagnostics")Render();
    }
    private void SetDiagnostics()
    {
        var fields=Column();var endpoint=Field(L.T("HTTPS 接收地址"),diagnostics.S("endpoint"));
        fields.AddView(endpoint);
        var auto=new Switch(owner){Text=L.T("允许自动上传"),Checked=diagnostics.B("automatic")};
        auto.SetTextColor(ink);fields.AddView(auto);
        Dialog(L.T("配置诊断上传"),L.T("仅向你信任的 HTTPS 服务提交诊断信息。"),fields,L.T("保存"),async ()=>
        {
            await Call(new{type="diagnostics-settings",endpoint=endpoint.Text?.Trim()??"",automatic=auto.Checked});
            await LoadDiagnostics();
        });
    }
    private IEnumerable<Row> Diagnostics()
    {
        var entries=diagnostics.Items("entries");
        string endpoint=diagnostics.S("endpoint");
        yield return new("settings",endpoint==""?L.T("配置诊断上传"):diagnostics.B("automatic")?L.T("自动上传已开启"):L.T("仅手动上传"),
            endpoint==""?L.T("可选。未配置时，错误记录只保存在本机。"):endpoint,SetDiagnostics,"link");
        if(entries.Length>0&&endpoint!="")
            yield return new("upload",L.T("上传诊断日志"),"",()=>Confirm(L.T("确认上传诊断信息？"),endpoint,L.T("上传"),()=>_=Call(new{type="diagnostics-upload"})));
        yield return new("",L.T("本地诊断"),Kind:"section");
        if(entries.Length==0)yield return new("progress",L.T("暂无错误记录"),L.T("传输失败时可在这里查看原因。"));
        foreach(var entry in entries.Reverse())yield return new("file",entry.S("stage")+"  ·  "+entry.S("error"),entry.S("time")+"  "+entry.S("code")+"  "+Bytes(entry.N("completed")));
    }
}
