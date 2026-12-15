using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using Lantern.AppLogic;
using System.Text.Json;

using View = Android.Views.View;

namespace Lantern.AndroidApp;

// Dialog content is owned by the activity. Code entry never crosses the page bridge.
internal sealed class NativePanels(Activity owner,AppController controller) : IDisposable
{
    private AlertDialog? panel;
    internal bool Open=>panel?.IsShowing==true;
    private LinearLayout body=null!;
    private Context context=null!;
    private Color tint;
    private bool dark,pairing,input,working,waiting,disposed;
    private int generation;
    private string address="",port="",rendered="";
    private string lastSuccess="",expectedId="";
    private TextView? telemetry;
    private ProgressBar? progress;
    private int Dp(int n)=>(int)Math.Round(n*owner.Resources!.DisplayMetrics!.Density);
    private int Theme=>dark?Android.Resource.Style.ThemeMaterialDialogAlert:Android.Resource.Style.ThemeMaterialLightDialogAlert;
    private static JsonElement Get(JsonElement o,string key)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(key,out var v)?v:default;
    private static string Str(JsonElement o,string key)=>Get(o,key).ToString();
    private static bool Yes(JsonElement o,string key)=>Get(o,key).ValueKind==JsonValueKind.True;
    private static double Num(JsonElement o,string key)=>Get(o,key) is {ValueKind:JsonValueKind.Number} v?v.GetDouble():0;
    private static GradientDrawable Fill(Color color,int radius)
    {
        var bg=new GradientDrawable();bg.SetColor(color);bg.SetCornerRadius(radius);return bg;
    }
    private Color Soft=>Color.Argb(dark?45:25,tint.R,tint.G,tint.B);
    private TextView Label(string text,int size=15,bool accent=false,bool centered=false)
    {
        var label=new TextView(context){Text=text,TextSize=size};
        label.SetPadding(0,Dp(7),0,Dp(7));
        label.SetTextColor(accent?tint:dark?Color.Rgb(224,229,239):Color.Rgb(48,57,72));
        if(centered)label.Gravity=GravityFlags.Center;
        if(accent)label.SetTypeface(Typeface.Default,TypefaceStyle.Bold);
        body.AddView(label,new LinearLayout.LayoutParams(-1,-2));
        return label;
    }
    private void ActionButton(string label,Func<Task> action,bool primary=false)
    {
        var b=new Button(context){Text=label};
        b.SetAllCaps(false);
        b.SetMinHeight(Dp(48));
        b.SetPadding(Dp(8),Dp(10),Dp(8),Dp(10));
        b.SetTextColor(primary?(dark?Color.Black:Color.White):tint);
        b.Background=Fill(primary?tint:Soft,Dp(16));
        b.Click+=async (_,_)=>
        {
            if(working||panel==null||disposed)return;
            int active=generation;
            working=true;b.Enabled=false;
            try{await action();}
            catch(Exception ex) when(ex is not OutOfMemoryException){Notify("操作未完成，请重试");}
            finally{if(active==generation){working=false;b.Enabled=true;}}
        };
        body.AddView(b,new LinearLayout.LayoutParams(-1,-2){TopMargin=Dp(9)});
    }
    private void Notify(string message)
    {
        if(!disposed&&message!="")Toast.MakeText(owner,message,ToastLength.Long)?.Show();
    }
    private async Task<JsonElement> Execute(object command)
    {
        var request=JsonSerializer.SerializeToElement(command,AppController.Json);
        var result=JsonSerializer.SerializeToElement(await controller.DispatchAsync(request),AppController.Json);
        if(!Yes(result,"ok"))Notify(Str(result,"message"));
        return result;
    }
    private async Task Refresh()
    {
        int active=generation;
        var state=JsonSerializer.SerializeToElement(await controller.GetStateAsync(false),AppController.Json);
        if(panel!=null&&active==generation)Draw(state);
    }
    public async Task OpenAsync(JsonElement cmd,bool isDark)
    {
        if(disposed||panel!=null||owner.IsFinishing)return;
        pairing=Str(cmd,"type")=="native-pair";dark=isDark;
        tint=new Color(unchecked((int)0xff000000)|(cmd.GetProperty("tint").GetInt32()&0xffffff));
        input=Yes(cmd,"input");waiting=working=false;rendered="";
        lastSuccess=Str(cmd,"lastSuccess");
        expectedId=Str(cmd,"id");
        address=Str(cmd,"address");port=Str(cmd,"port");
        if(port=="")port="53319";
        generation++;
        using var builder=new AlertDialog.Builder(owner,Theme);
        context=builder.Context!;
        body=new LinearLayout(context){Orientation=Orientation.Vertical};
        body.SetPadding(Dp(18),Dp(6),Dp(18),Dp(8));
        var scroll=new ScrollView(context);
        scroll.AddView(body);
        builder.SetTitle(pairing?"配对设备":"更新中心");
        builder.SetView(scroll);
        builder.SetNegativeButton("关闭",(_,_)=>{});
        var dialog=builder.Create()!;
        panel=dialog;
        dialog.SetCanceledOnTouchOutside(false);
        dialog.Window?.SetBackgroundDrawable(Fill(dark?Color.Rgb(27,32,42):Color.Rgb(249,250,253),Dp(28)));
        dialog.Window?.SetSoftInputMode(SoftInput.AdjustResize);
        dialog.DismissEvent+=(_,_)=>Shutdown(dialog);
        dialog.Show();
        dialog.GetButton((int)DialogButtonType.Negative)?.SetTextColor(tint);
        if(pairing&&!input)
        {
            var token=Str(cmd,"invitation");
            await Execute(new{type="open-pairing",invitation=token==""?null:token});
        }
        if(pairing&&input&&Str(cmd,"id") is {Length:>0} peerId)
            _=Execute(new{type="invite-pairing",id=peerId});
        await Refresh();
    }
    private void Shutdown(AlertDialog current)
    {
        if(panel!=current)return;
        panel=null;generation++;telemetry=null;progress=null;
        if(disposed)return;
        if(pairing)_=Execute(new{type="close-pairing"});

    }
    public void Update(JsonElement state){if(!disposed&&Open)Draw(state);}
    private void Draw(JsonElement state)
    {
        if(pairing)Pair(state);else Updates(state);
    }
    private bool Changed(string signature)
    {
        if(rendered==signature)return false;
        rendered=signature;
        body.RemoveAllViews();
        telemetry=null;progress=null;
        return true;
    }
    private void Digits(string code)
    {
        var row=new LinearLayout(context){Orientation=Orientation.Horizontal,LayoutDirection=LayoutDirection.Ltr,
            ContentDescription="本机匹配码 "+string.Join(" ",code.ToCharArray()),ImportantForAccessibility=ImportantForAccessibility.Yes};
        for(int i=0;i<code.Length;i++)
        {
            var digit=new TextView(context)
            {
                Text=code[i].ToString(),Gravity=GravityFlags.Center,TextAlignment=TextAlignment.Center,
                Typeface=Typeface.Monospace,Background=Fill(Soft,Dp(10)),
                ImportantForAccessibility=ImportantForAccessibility.No
            };
            digit.SetIncludeFontPadding(false);
            digit.SetPadding(0,0,0,0);
            digit.SetAutoSizeTextTypeUniformWithConfiguration(12,24,1,(int)Android.Util.ComplexUnitType.Sp);
            digit.SetTextColor(tint);
            row.AddView(digit,new LinearLayout.LayoutParams(0,Dp(48),1){LeftMargin=Dp(i==0?0:i==4?12:4)});
        }
        body.AddView(row,new LinearLayout.LayoutParams(-1,-2){TopMargin=Dp(10)});
    }
    private EditText Field(string hint,string value,int length,InputTypes type)
    {
        var f=new EditText(context){Hint=hint,Text=value,InputType=type,TextSize=17};
        f.SetSingleLine(true);f.SetFilters([new InputFilterLengthFilter(length)]);
        f.SetTextColor(tint);f.SetMinHeight(Dp(48));
        body.AddView(f,new LinearLayout.LayoutParams(-1,-2));return f;
    }
    private void Pair(JsonElement state)
    {
        var success=Get(state,"pairSuccess");
        if(Str(success,"id") is {Length:>0} id&&id!=lastSuccess)
        {
            if(!Changed("success"+id))return;
            panel?.SetTitle("双方已确认配对");
            Label(Str(success,"name"),18,true,true);
            if(panel?.GetButton((int)DialogButtonType.Negative) is {} done)done.Text="完成";
            return;
        }
        var challenges=Get(state,"pairingRequests");
        var challenge=challenges.ValueKind==JsonValueKind.Array&&challenges.GetArrayLength()>0?challenges[0]:default;
        string request=Str(challenge,"id");
        if(request!=""&&!Yes(challenge,"answered"))
        {
            waiting=true;
            if(!Changed("confirm"+request))return;
            var peer=Get(challenge,"peer");
            Label(Str(peer,"name")+" · "+Str(peer,"platform"),18,true,true);
            Label("请确认两台设备显示的核对码相同。",15,false,true);
            Label(Str(challenge,"verificationCode"),26,true,true).Typeface=Typeface.Monospace;
            ActionButton("核对一致，允许配对",async ()=>{await Execute(new{type="pair-decision",id=request,accept=true});await Refresh();},true);
            ActionButton("拒绝配对",async ()=>{await Execute(new{type="pair-decision",id=request,accept=false});panel?.Dismiss();});
            return;
        }
        if(Yes(state,"pairingBusy")||request!="")
        {
            waiting=true;
            if(Changed("waiting"))Label("正在等待双方确认，关闭将取消配对。",16,true);
            return;
        }
        if(waiting)
        {
            if(Changed("result"))
            {
                Label("配对尚未完成，请检查另一台设备的确认结果。",15);
                ActionButton("返回配对",async ()=>{waiting=false;await Refresh();});
            }
            return;
        }
        if(input)
        {
            if(!Changed("enter"))return;
            Label("输入对方匹配码",17,true);
            var ip=Field("对方局域网地址",address,15,InputTypes.ClassText|InputTypes.TextVariationVisiblePassword|InputTypes.TextFlagNoSuggestions);
            var endpoint=Field("传输端口",port,5,InputTypes.ClassNumber);
            var pin=Field("8 位匹配码","",8,InputTypes.ClassNumber);
            pin.Gravity=GravityFlags.Center;pin.Typeface=Typeface.Monospace;pin.LetterSpacing=.12f;
            ActionButton("连接",async ()=>
            {
                address=ip.Text?.Trim()??"";port=endpoint.Text??"";
                int.TryParse(port,out var number);
                var started=await Execute(new{type="pair",address,port=number,code=pin.Text??"",expectedId});
                if(Yes(started,"ok")){waiting=true;await Refresh();}
            },true);
            ActionButton("显示本机匹配码",async ()=>{input=false;await Execute(new{type="open-pairing"});await Refresh();});
            return;
        }
        var pair=Get(state,"pairCode");
        string code=Str(pair,"code");
        if(!Changed(code+"|"+Str(pair,"expires")+"|"+Str(state,"address")))return;
        Label("在另一台设备上输入以下匹配码。",15,false,true);
        if(code.Length==8)
        {
            Digits(code);
            if(DateTimeOffset.TryParse(Str(pair,"expires"),out var expires))Label($"有效至 {expires.ToLocalTime():HH:mm:ss}",14,false,true);
        }
        else Label("匹配码已失效",16,true,true);
        Label("本机地址   "+Str(state,"address")+"\n服务端口   "+Str(state,"port"),16,true);
        ActionButton("输入对方匹配码",async ()=>{await Execute(new{type="close-pairing"});input=true;await Refresh();},true);
        ActionButton("重新生成匹配码",async ()=>{await Execute(new{type="open-pairing"});await Refresh();});
        Label("请在两台设备上核对验证码，只与信任的设备配对。",14);
    }
    private static string Source(string id)=>id switch{"gitee"=>"国内 · Gitee","github"=>"国际 · GitHub",_=>"自动选择"};
    private void Choose(string title,string[] labels,string[] values,string current,Func<string,Task> action)
    {
        using var builder=new AlertDialog.Builder(owner,Theme);
        builder.SetTitle(title);
        builder.SetItems(labels.Select((l,i)=>values[i]==current?"✓  "+l:l).ToArray(),async (_,e)=>
        {
            if(e.Which<0||e.Which>=values.Length||current==values[e.Which]||disposed)return;
            await action(values[e.Which]);
        });
        builder.SetNegativeButton("取消",(_,_)=>{});
        builder.Show()?.GetButton((int)DialogButtonType.Negative)?.SetTextColor(tint);
    }
    private void Confirm(string title,string hint,string action,Func<Task> next)
    {
        using var builder=new AlertDialog.Builder(owner,Theme);
        builder.SetTitle(title);builder.SetMessage(hint);
        builder.SetNegativeButton("取消",(_,_)=>{});
        builder.SetPositiveButton(action,async (_,_)=>{if(!disposed&&panel!=null)await next();});
        builder.Show()?.GetButton((int)DialogButtonType.Positive)?.SetTextColor(tint);
    }
    private async Task Run(string type)
    {
        var result=await Execute(new{type});
        if(Yes(result,"ok")&&type=="ota-install")Notify(Str(result,"message"));
        await Refresh();
    }
    private async Task Save(string source,string channel)
    {
        if(Yes(await Execute(new{type="ota-options",source,channel}),"ok"))await Run("ota-check");
    }
    private static string Size(double bytes)=>bytes>=1048576?$"{bytes/1048576:0.0} MB":$"{bytes/1024:0.0} KB";
    private void Updates(JsonElement state)
    {
        var ota=Get(state,"ota");var settings=Get(state,"settings");var release=Get(ota,"release");
        string phase=Str(ota,"phase"),version=Str(release,"version"),message=Str(ota,"message");
        string source=Str(settings,"updateSource"),channel=Str(settings,"updateChannel");
        bool busy=phase is "checking" or "downloading" or "verifying",ready=phase=="ready";
        double size=Num(release,"size");
        if(Changed($"{phase}/{source}/{channel}/{version}/{message}/{Yes(state,"canInstallUpdates")}"))
        {
            Label("闪传 "+(version==""?AppRelease.Version:version),22,true);
            Label(version==""?Source(source):Source(Str(release,"source"))+" · "+Size(size),15);
            if(message!="")Label(message,15,true);
            if(phase is "downloading" or "verifying")
            {
                telemetry=Label("");
                progress=new ProgressBar(context,null,Android.Resource.Attribute.ProgressBarStyleHorizontal){Max=1000,
                    ProgressTintList=Android.Content.Res.ColorStateList.ValueOf(tint),Indeterminate=phase=="verifying"};
                body.AddView(progress,new LinearLayout.LayoutParams(-1,Dp(12)));
                if(phase=="downloading")ActionButton("取消下载",()=>Run("ota-cancel"));
            }
            if(phase=="available")ActionButton("下载更新",()=>Run("ota-download"),true);
            if(ready)
            {
                ActionButton(Yes(state,"canInstallUpdates")?"安装更新":"允许安装此来源的应用",()=>Run("ota-install"),true);
                ActionButton("删除安装包",()=>{Confirm("删除已下载的安装包？","仅删除更新缓存，保留应用和接收的文件。","删除",()=>Run("ota-clear"));return Task.CompletedTask;});
            }
            if(!busy&&!ready)ActionButton("检查更新",()=>Run("ota-check"),phase!="available");
            if(version!=""){Label("更新内容",17,true);Label(Str(release,"notes"));}
            Label("备用方式",17,true);
            if(!busy&&!ready)
            {
                ActionButton("手动切换更新源  ·  "+Source(source),()=>
                {
                    Choose("选择更新源",["自动选择","国内 · Gitee","国际 · GitHub"],["auto","gitee","github"],source,
                        s=>{Confirm("更改更新源？","将使用"+Source(s)+"检查新版，更新渠道不变。","切换",()=>Save(s,channel));return Task.CompletedTask;});
                    return Task.CompletedTask;
                });
                ActionButton("更新渠道  ·  "+(channel=="beta"?"测试版":"稳定版"),()=>
                {
                    Choose("更新渠道",["稳定版","测试版"],["stable","beta"],channel,s=>Save(source,s));
                    return Task.CompletedTask;
                });
            }
            else Label(ready?"如需切换更新源，请先安装或删除已校验的更新包。":"当前操作结束后可切换更新源。");
            Label("当前版本 · "+AppRelease.Version,16,true);
            Label(AppRelease.Notes);
        }
        if(progress!=null&&telemetry!=null)
        {
            double done=Num(ota,"completed");
            progress.Progress=(int)Math.Clamp(done/Math.Max(1,size)*1000,0,1000);
            telemetry.Text=Size(done)+" / "+Size(size)+" · "+Size(Num(ota,"speed"))+"/s";
        }
    }
    public void Dispose(){disposed=true;panel?.Dismiss();}
}
