using L = Lantern.Core.UiText;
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
    private string address="",port="",rendered="",deviceName="";
    private bool discovered,invited,details;
    private string lastSuccess="",expectedId="";
    private int Dp(int n)=>(int)Math.Round(n*owner.Resources!.DisplayMetrics!.Density);
    private static JsonElement Get(JsonElement o,string key)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(key,out var v)?v:default;
    private static string Str(JsonElement o,string key)=>Get(o,key).ToString();
    private static bool Yes(JsonElement o,string key)=>Get(o,key).ValueKind==JsonValueKind.True;
    private static GradientDrawable Fill(Color color,int radius)
    {
        var bg=new GradientDrawable();bg.SetColor(color);bg.SetCornerRadius(radius);return bg;
    }
    private event Action? repaint;
    private void Style(Action apply){apply();repaint+=apply;}
    internal void Update(JsonElement state,bool isDark,Color accent)
    {
        if(disposed||!Open)return;
        if(dark!=isDark||tint.ToArgb()!=accent.ToArgb())
        {
            dark=isDark;tint=accent;
            body.Background=Fill(dark?Color.Rgb(25,31,41):Color.White,Dp(24));
            repaint?.Invoke();
        }
        Draw(state);
    }
    private Color Soft=>Color.Argb(dark?45:25,tint.R,tint.G,tint.B);
    private TextView Label(string text,int size=15,bool accent=false,bool centered=false)
    {
        var label=new TextView(context){Text=text,TextSize=size};
        label.SetPadding(0,Dp(7),0,Dp(7));
        Style(()=>label.SetTextColor(accent?tint:dark?Color.Rgb(224,229,239):Color.Rgb(48,57,72)));
        if(centered)label.Gravity=GravityFlags.Center;
        if(accent)label.SetTypeface(Typeface.Default,TypefaceStyle.Bold);
        body.AddView(label,new LinearLayout.LayoutParams(-1,-2));
        return label;
    }
    private Button ActionButton(string label,Func<Task> action,bool primary=false)
    {
        var b=new Button(context){Text=label};
        b.SetAllCaps(false);
        b.SetMinHeight(Dp(48));
        b.SetPadding(Dp(8),Dp(10),Dp(8),Dp(10));
        Style(()=>{
            b.SetTextColor(primary?(dark?Color.Black:Color.White):tint);
            b.Background=Fill(primary?tint:Soft,Dp(16));
        });
        b.Click+=async (_,_)=>
        {
            if(working||!Open||disposed)return;
            int active=generation;
            working=true;b.Enabled=false;
            try{await action();}
            catch(Exception ex) when(ex is not OutOfMemoryException){Notify(L.T("操作未完成，请重试"));}
            finally{if(active==generation){working=false;b.Enabled=true;}}
        };
        body.AddView(b,new LinearLayout.LayoutParams(-1,-2){TopMargin=Dp(9)});
        return b;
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
        address=Str(cmd,"address");port=Str(cmd,"port");deviceName=Str(cmd,"name");
        discovered=input&&address!="";invited=Str(cmd,"invitation")!="";details=false;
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
        if(Surface.PaddingLeft==side&&Surface.PaddingTop==top+Dp(10)&&Surface.PaddingBottom==bottom+Dp(9))return false;
        Surface.SetClipToPadding(false);
        Surface.SetPadding(side,top+Dp(10),side,bottom+Dp(14));
        return true;
    }
    internal void Close()
    {
        if(!Open)return;
        repaint=null;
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
        rendered=signature;repaint=null;
        if(body.FindFocus() is EditText field)
        {
            field.ClearFocus();
            if(owner.GetSystemService(Context.InputMethodService) is Android.Views.InputMethods.InputMethodManager ime)
                ime.HideSoftInputFromWindow(Surface.WindowToken,Android.Views.InputMethods.HideSoftInputFlags.None);
        }
        body.RemoveAllViews();
        Surface.ScrollTo(0,0);
        return true;
    }
    private void Digits(string code)
    {
        var row=new LinearLayout(context){Orientation=Orientation.Horizontal,LayoutDirection=LayoutDirection.Ltr,
            ContentDescription=L.T("本机匹配码 ")+string.Join(" ",code.ToCharArray()),ImportantForAccessibility=ImportantForAccessibility.Yes};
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
            Style(()=>{digit.SetTextColor(tint);digit.Background=Fill(Soft,Dp(10));});
            row.AddView(digit,new LinearLayout.LayoutParams(0,Dp(48),1){LeftMargin=Dp(i==0?0:i==4?12:4)});
        }
        body.AddView(row,new LinearLayout.LayoutParams(-1,-2){TopMargin=Dp(10)});
    }
    private EditText Field(string hint,string value,int length,InputTypes type)
    {
        Label(hint,13);
        var f=new EditText(context){Hint=length switch{15=>L.T("例如 192.168.1.10"),5=>L.T("默认 53319"),_=>L.T("输入对方显示的数字")},
            Text=value,InputType=type,TextSize=17,SaveEnabled=false,ImportantForAutofill=ImportantForAutofill.No};
        f.SetSingleLine(true);f.SetFilters([new InputFilterLengthFilter(length)]);
        f.ImeOptions=length==8?Android.Views.InputMethods.ImeAction.Done:Android.Views.InputMethods.ImeAction.Next;
        Style(()=>{
            f.SetHintTextColor(dark?Color.Rgb(168,178,194):Color.Rgb(91,102,117));
            f.BackgroundTintList=Android.Content.Res.ColorStateList.ValueOf(tint);
            f.SetTextColor(tint);
        });
        f.SetMinHeight(Dp(48));
        body.AddView(f,new LinearLayout.LayoutParams(-1,-2));return f;
    }
    private void Entry()
    {
        EditText? ip=null,endpoint=null;
        if(discovered)Label(deviceName==""?L.T("附近设备"):deviceName,22,true,true);
        else
        {
            ip=Field(L.T("对方局域网地址"),address,15,InputTypes.ClassText|InputTypes.TextVariationVisiblePassword|InputTypes.TextFlagNoSuggestions);
            endpoint=Field(L.T("传输端口"),port,5,InputTypes.ClassNumber);
        }
        Label(L.T("输入对方显示的 8 位配对码"),15,false,true);
        var strip=new FrameLayout(context){LayoutDirection=LayoutDirection.Ltr};
        var row=new LinearLayout(context){Orientation=Orientation.Horizontal,LayoutDirection=LayoutDirection.Ltr,
            ImportantForAccessibility=ImportantForAccessibility.NoHideDescendants};
        var cells=new TextView[8];
        for(int i=0;i<8;i++)
        {
            var d=cells[i]=new TextView(context){Gravity=GravityFlags.Center,TextAlignment=TextAlignment.Center,Typeface=Typeface.Monospace};
            d.SetIncludeFontPadding(false);
            d.SetAutoSizeTextTypeUniformWithConfiguration(12,24,1,(int)Android.Util.ComplexUnitType.Sp);
            Style(()=>d.SetTextColor(tint));
            row.AddView(d,new LinearLayout.LayoutParams(0,-1,1){LeftMargin=Dp(i==0?0:i==4?12:4)});
        }
        strip.AddView(row,new FrameLayout.LayoutParams(-1,-1));
        var pin=new EditText(context){InputType=InputTypes.ClassNumber,Background=null,SaveEnabled=false,
            ImportantForAutofill=ImportantForAutofill.No,ContentDescription=L.T("8 位配对码"),TextDirection=TextDirection.Ltr};
        pin.SetSingleLine(true);
        pin.SetCursorVisible(false);pin.SetTextColor(Color.Transparent);
        pin.SetFilters([new InputFilterLengthFilter(8)]);
        pin.ImeOptions=Android.Views.InputMethods.ImeAction.Done;
        strip.AddView(pin,new FrameLayout.LayoutParams(-1,-1));
        body.AddView(strip,new LinearLayout.LayoutParams(-1,Dp(52)){TopMargin=Dp(6),BottomMargin=Dp(8)});
        var connect=ActionButton(L.T("连接"),async ()=>
        {
            if(ip!=null&&endpoint!=null){address=ip.Text?.Trim()??"";port=endpoint.Text??"";}
            if(discovered&&expectedId==""){Notify(L.T("请刷新后重新选择设备"));return;}
            int.TryParse(port,out int number);
            var submitted=pin.Text??"";
            if(submitted.Length!=8||!submitted.All(char.IsAsciiDigit))return;
            int active=generation;
            var started=await Execute(new{type="pair",address,port=number,code=submitted,expectedId});
            if(Open&&active==generation&&Yes(started,"ok")){waiting=true;await Refresh();}
        },true);
        void Paint()
        {
            string value=pin.Text??"";
            for(int i=0;i<8;i++)
            {
                cells[i].Text=i<value.Length?value[i].ToString():"";
                var fill=Fill(i<value.Length?Soft:dark?Color.Rgb(47,54,65):Color.Rgb(239,242,246),Dp(10));
                if(i==value.Length&&pin.HasFocus)fill.SetStroke(Dp(2),tint);
                cells[i].Background=fill;
            }
            bool valid=value.Length==8&&value.All(char.IsAsciiDigit)&&(ip==null||
                !string.IsNullOrWhiteSpace(ip.Text)&&int.TryParse(endpoint?.Text,out var n)&&n is >=1024 and <=65535);
            connect.Enabled=valid&&!working;
            connect.Alpha=valid?1f:.46f;
        }
        pin.TextChanged+=(_,_)=>Paint();
        pin.FocusChange+=(_,_)=>Paint();
        pin.Click+=(_,_)=>pin.SetSelection(pin.Text?.Length??0);
        pin.EditorAction+=(_,a)=>{if(a.ActionId==Android.Views.InputMethods.ImeAction.Done&&connect.Enabled){a.Handled=true;connect.PerformClick();}};
        if(ip!=null&&endpoint!=null)
        {
            ip.TextChanged+=(_,_)=>Paint();
            endpoint.TextChanged+=(_,_)=>Paint();
            ActionButton(L.T("显示本机匹配码"),async ()=>{input=false;await Execute(new{type="open-pairing"});await Refresh();});
        }
        Style(Paint);
        if(discovered)pin.Post(()=>
        {
            if(!Open||disposed||!pin.IsAttachedToWindow)return;
            pin.RequestFocus();
            if(owner.GetSystemService(Context.InputMethodService) is Android.Views.InputMethods.InputMethodManager keyboard)
                keyboard.ShowSoftInput(pin,Android.Views.InputMethods.ShowFlags.Implicit);
        });
    }
    private void Pair(JsonElement state)
    {
        var success=Get(state,"pairSuccess");
        if(Str(success,"id") is {Length:>0} id&&id!=lastSuccess)
        {
            if(!Changed("success"+id))return;
            Label(L.T("双方已确认配对"),22,true,true);
            Label(Str(success,"name"),18,true,true);
            ActionButton(L.T("完成"),()=>{finish();return Task.CompletedTask;},true);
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
            Label(L.T("请确认两台设备显示的核对码相同。"),15,false,true);
            Label(Str(challenge,"verificationCode"),26,true,true).Typeface=Typeface.Monospace;
            ActionButton(L.T("核对一致，允许配对"),async ()=>{await Execute(new{type="pair-decision",id=request,accept=true});await Refresh();},true);
            ActionButton(L.T("拒绝配对"),async ()=>{await Execute(new{type="pair-decision",id=request,accept=false});if(Open)finish();});
            return;
        }
        if(Yes(state,"pairingBusy")||request!="")
        {
            waiting=true;
            if(Changed("waiting"))Label(L.T("正在等待双方确认，返回将取消配对。"),16,true);
            return;
        }
        if(waiting)
        {
            if(Changed("result"))
            {
                Label(L.T("配对尚未完成，请检查另一台设备的确认结果。"),15);
                ActionButton(L.T("返回配对"),async ()=>{waiting=false;await Refresh();});
            }
            return;
        }
        if(input)
        {
            if(Changed("enter"))Entry();
            return;
        }
        var pair=Get(state,"pairCode");
        string code=Str(pair,"code");
        if(!Changed(code+"|"+Str(pair,"expires")+"|"+details+(details?Str(state,"address"):"")))return;
        Label(L.T("本机匹配码"),19,true,true);
        if(code.Length==8)
        {
            Digits(code);
            if(DateTimeOffset.TryParse(Str(pair,"expires"),out var expires))Label(L.F($"有效至 {expires.ToLocalTime():HH:mm:ss}"),14,false,true);
        }
        else Label(L.T("匹配码已失效"),16,true,true);
        if(!invited)ActionButton(L.T("输入对方匹配码"),async ()=>{await Execute(new{type="close-pairing"});input=true;await Refresh();},true);
        ActionButton(L.T("重新生成匹配码"),async ()=>{await Execute(new{type="open-pairing"});await Refresh();});
        if(!invited)ActionButton(details?L.T("收起连接信息"):L.T("本机连接信息"),async ()=>{details=!details;await Refresh();});
        if(details)Label(Str(state,"address")+"  ·  "+Str(state,"port"),15,true,true);
        Label(L.T("仅向可信设备提供配对码，随后请在两端确认。"),14);
    }
    public void Dispose(){disposed=true;repaint=null;generation++;Surface.RemoveAllViews();}
}
