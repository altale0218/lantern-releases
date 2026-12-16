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
internal sealed class NativePanels(Activity owner,AppController controller,Action finish) : IDisposable
{
    internal ScrollView Surface {get;}=new(owner){Visibility=ViewStates.Gone};
    internal bool Open=>Surface.Visibility==ViewStates.Visible;
    private LinearLayout body=null!;
    private Context context=null!;
    private Color tint;
    private bool dark,input,working,waiting,disposed;
    private int generation;
    private string address="",port="",rendered="";
    private string lastSuccess="",expectedId="";
    private int Dp(int n)=>(int)Math.Round(n*owner.Resources!.DisplayMetrics!.Density);
    private static JsonElement Get(JsonElement o,string key)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(key,out var v)?v:default;
    private static string Str(JsonElement o,string key)=>Get(o,key).ToString();
    private static bool Yes(JsonElement o,string key)=>Get(o,key).ValueKind==JsonValueKind.True;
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
            if(working||!Open||disposed)return;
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
        if(Open&&active==generation)Draw(state);
    }
    public async Task OpenAsync(JsonElement cmd,bool isDark)
    {
        if(disposed||Open||owner.IsFinishing)return;
        dark=isDark;
        tint=new Color(unchecked((int)0xff000000)|(cmd.GetProperty("tint").GetInt32()&0xffffff));
        input=Yes(cmd,"input");waiting=working=false;rendered="";
        lastSuccess=Str(cmd,"lastSuccess");
        expectedId=Str(cmd,"id");
        address=Str(cmd,"address");port=Str(cmd,"port");
        if(port=="")port="53319";
        generation++;
        context=owner;
        body=new LinearLayout(context){Orientation=Orientation.Vertical};
        body.SetPadding(Dp(18),Dp(15),Dp(18),Dp(18));
        body.Background=Fill(dark?Color.Rgb(25,31,41):Color.White,Dp(24));
        Surface.RemoveAllViews();
        Surface.AddView(body,new FrameLayout.LayoutParams(-1,-2));
        Surface.Visibility=ViewStates.Visible;
        Resize();
        if(!input)
        {
            var token=Str(cmd,"invitation");
            await Execute(new{type="open-pairing",invitation=token==""?null:token});
        }
        if(input&&Str(cmd,"id") is {Length:>0} peerId)
            _=Execute(new{type="invite-pairing",id=peerId});
        await Refresh();
    }
    internal bool Resize(int top=0,int bottom=0)
    {
        int side=Dp(Math.Max(16,(owner.Resources!.Configuration!.ScreenWidthDp-530)/2));
        if(Surface.PaddingLeft==side&&Surface.PaddingTop==top+Dp(10)&&Surface.PaddingBottom==bottom+Dp(14))return false;
        Surface.SetClipToPadding(false);
        Surface.SetPadding(side,top+Dp(10),side,bottom+Dp(14));
        return true;
    }
    internal void Close()
    {
        if(!Open)return;
        Surface.Visibility=ViewStates.Gone;
        Surface.RemoveAllViews();
        generation++;
        _=Execute(new{type="close-pairing"});
    }
    public void Update(JsonElement state){if(!disposed&&Open)Draw(state);}
    private void Draw(JsonElement state)=>Pair(state);
    private bool Changed(string signature)
    {
        if(rendered==signature)return false;
        rendered=signature;
        body.RemoveAllViews();
        Surface.ScrollTo(0,0);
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
        Label(hint,13);
        var f=new EditText(context){Hint=length switch{15=>"例如 192.168.1.10",5=>"默认 53319",_=>"输入对方显示的数字"},
            Text=value,InputType=type,TextSize=17,SaveEnabled=false,ImportantForAutofill=ImportantForAutofill.No};
        f.SetSingleLine(true);f.SetFilters([new InputFilterLengthFilter(length)]);
        f.ImeOptions=length==8?Android.Views.InputMethods.ImeAction.Done:Android.Views.InputMethods.ImeAction.Next;
        f.SetHintTextColor(dark?Color.Rgb(168,178,194):Color.Rgb(91,102,117));
        f.BackgroundTintList=Android.Content.Res.ColorStateList.ValueOf(tint);
        f.SetTextColor(tint);f.SetMinHeight(Dp(48));
        body.AddView(f,new LinearLayout.LayoutParams(-1,-2));return f;
    }
    private void Pair(JsonElement state)
    {
        var success=Get(state,"pairSuccess");
        if(Str(success,"id") is {Length:>0} id&&id!=lastSuccess)
        {
            if(!Changed("success"+id))return;
            Label("双方已确认配对",22,true,true);
            Label(Str(success,"name"),18,true,true);
            ActionButton("完成",()=>{finish();return Task.CompletedTask;},true);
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
            ActionButton("拒绝配对",async ()=>{await Execute(new{type="pair-decision",id=request,accept=false});if(Open)finish();});
            return;
        }
        if(Yes(state,"pairingBusy")||request!="")
        {
            waiting=true;
            if(Changed("waiting"))Label("正在等待双方确认，返回将取消配对。",16,true);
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
            Label("输入对方匹配码",20,true);
            var ip=Field("对方局域网地址",address,15,InputTypes.ClassText|InputTypes.TextVariationVisiblePassword|InputTypes.TextFlagNoSuggestions);
            var endpoint=Field("传输端口",port,5,InputTypes.ClassNumber);
            var pin=Field("8 位匹配码","",8,InputTypes.ClassNumber);
            pin.Gravity=GravityFlags.Center;pin.Typeface=Typeface.Monospace;
            pin.TextChanged+=(_,_)=>pin.LetterSpacing=pin.Text?.Length>0?.12f:0;
            if(address!="")pin.RequestFocus();
            ActionButton("连接",async ()=>
            {
                address=ip.Text?.Trim()??"";port=endpoint.Text??"";
                int.TryParse(port,out var number);
                var started=await Execute(new{type="pair",address,port=number,code=pin.Text??"",expectedId});
                if(Open&&Yes(started,"ok")){waiting=true;await Refresh();}
            },true);
            ActionButton("显示本机匹配码",async ()=>{input=false;await Execute(new{type="open-pairing"});await Refresh();});
            return;
        }
        var pair=Get(state,"pairCode");
        string code=Str(pair,"code");
        if(!Changed(code+"|"+Str(pair,"expires")+"|"+Str(state,"address")))return;
        Label("本机匹配码",19,true,true);
        if(code.Length==8)
        {
            Digits(code);
            if(DateTimeOffset.TryParse(Str(pair,"expires"),out var expires))Label($"有效至 {expires.ToLocalTime():HH:mm:ss}",14,false,true);
        }
        else Label("匹配码已失效",16,true,true);
        Label("本机地址   "+Str(state,"address")+"\n服务端口   "+Str(state,"port"),16,true);
        ActionButton("输入对方匹配码",async ()=>{await Execute(new{type="close-pairing"});input=true;await Refresh();},true);
        ActionButton("重新生成匹配码",async ()=>{await Execute(new{type="open-pairing"});await Refresh();});
        Label("在另一台设备上输入本机匹配码，并在两端核对验证码。",14);
    }
    public void Dispose(){disposed=true;generation++;Surface.RemoveAllViews();}
}
