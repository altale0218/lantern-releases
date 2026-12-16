using L = Lantern.Core.UiText;
using Foundation;
using UIKit;

namespace Lantern.iOS;

// One real text field handles keyboard input, paste and VoiceOver for all eight slots.
internal sealed class PairEntryCell:UITableViewCell
{
    internal readonly UITextField Code=new(){KeyboardType=UIKeyboardType.NumberPad,TextColor=UIColor.Clear,
        TintColor=UIColor.Clear,TextContentType=UITextContentType.OneTimeCode,AccessibilityLabel=L.T("8 位配对码"),
        AutocorrectionType=UITextAutocorrectionType.No,SpellCheckingType=UITextSpellCheckingType.No,
        TranslatesAutoresizingMaskIntoConstraints=false};
    internal readonly UILabel[] Digits=new UILabel[8];
    internal readonly UIButton Connect=new(UIButtonType.System);
    private readonly UITextField? ip,port;
    private readonly UIColor tint;
    private readonly Action<string,int,string> submit;
    private readonly string address;
    private readonly int number;
    private bool pending;

    internal PairEntryCell(LanternTabs app,string name,string address,int number,Action<string,int,string> submit)
        :base(UITableViewCellStyle.Default,"entry")
    {
        this.submit=submit;this.address=address;this.number=number;tint=app.Accent;
        SelectionStyle=UITableViewCellSelectionStyle.None;
        var content=new UIStackView{Axis=UILayoutConstraintAxis.Vertical,Spacing=12,TranslatesAutoresizingMaskIntoConstraints=false};
        ContentView.AddSubview(content);
        NSLayoutConstraint.ActivateConstraints([
            content.LeadingAnchor.ConstraintEqualTo(ContentView.LeadingAnchor,14),
            content.TrailingAnchor.ConstraintEqualTo(ContentView.TrailingAnchor,-14),
            content.TopAnchor.ConstraintEqualTo(ContentView.TopAnchor,20),
            content.BottomAnchor.ConstraintEqualTo(ContentView.BottomAnchor,-16)]);
        if(address=="")
        {
            UITextField Field(string title,string value,UIKeyboardType kind)
            {
                var field=new UITextField{Text=value,Placeholder=title,AccessibilityLabel=title,BorderStyle=UITextBorderStyle.RoundedRect,
                    KeyboardType=kind,Font=UIFont.PreferredBody,AdjustsFontForContentSizeCategory=true};
                field.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active=true;
                field.EditingChanged+=(_,_)=>Paint();
                content.AddArrangedSubview(field);return field;
            }
            ip=Field(L.T("对方局域网地址"),"",UIKeyboardType.NumbersAndPunctuation);
            port=Field(L.T("端口"),"53319",UIKeyboardType.NumberPad);
        }
        else
        {
            var title=new UILabel{Text=name.Length==0?L.T("附近设备"):name,Lines=0,TextAlignment=UITextAlignment.Center,
                Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(22*app.FontScale,UIFontWeight.Semibold)),
                AdjustsFontForContentSizeCategory=true};
            content.AddArrangedSubview(title);
            content.SetCustomSpacing(6,title);
        }
        content.AddArrangedSubview(new UILabel{Text=L.T("输入对方显示的 8 位配对码"),Lines=0,TextAlignment=UITextAlignment.Center,
            Font=UIFont.PreferredSubheadline,TextColor=UIColor.SecondaryLabel,AdjustsFontForContentSizeCategory=true});
        var strip=new UIStackView{Axis=UILayoutConstraintAxis.Horizontal,Spacing=4,Distribution=UIStackViewDistribution.FillEqually,
            SemanticContentAttribute=UISemanticContentAttribute.ForceLeftToRight,AccessibilityElementsHidden=true,UserInteractionEnabled=false};
        for(int i=0;i<8;i++)
        {
            var d=Digits[i]=new UILabel{TextAlignment=UITextAlignment.Center,TextColor=tint,
                Font=UIFont.MonospacedDigitSystemFontOfSize(23*app.FontScale,UIFontWeight.Semibold),
                AdjustsFontSizeToFitWidth=true,MinimumScaleFactor=.45f,BaselineAdjustment=UIBaselineAdjustment.AlignCenters,ClipsToBounds=true};
            d.Layer.CornerRadius=10;
            d.SetContentCompressionResistancePriority(245,UILayoutConstraintAxis.Horizontal);
            strip.AddArrangedSubview(d);
            if(i==3)strip.SetCustomSpacing(12,d);
        }
        content.AddArrangedSubview(strip);
        strip.HeightAnchor.ConstraintEqualTo(50).Active=true;
        ContentView.AddSubview(Code);
        NSLayoutConstraint.ActivateConstraints([Code.LeadingAnchor.ConstraintEqualTo(strip.LeadingAnchor),
            Code.TrailingAnchor.ConstraintEqualTo(strip.TrailingAnchor),Code.TopAnchor.ConstraintEqualTo(strip.TopAnchor),
            Code.BottomAnchor.ConstraintEqualTo(strip.BottomAnchor)]);
        Code.ShouldChangeCharacters=(_,range,replacement)=>replacement.All(char.IsAsciiDigit)
            &&(Code.Text?.Length??0)-range.Length+replacement.Length<=8;
        Code.EditingChanged+=(_,_)=>Paint();
        Code.EditingDidBegin+=(_,_)=>Paint();
        Code.EditingDidEnd+=(_,_)=>Paint();
        Code.ShouldReturn=_=>{Send();return false;};
        var style=UIButtonConfiguration.FilledButtonConfiguration;
        style.Title=L.T("连接");style.BaseBackgroundColor=tint;style.CornerStyle=UIButtonConfigurationCornerStyle.Large;
        style.BaseForegroundColor=UIColor.SystemBackground;
        Connect.Configuration=style;
        Connect.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active=true;
        Connect.TouchUpInside+=(_,_)=>Send();
        content.AddArrangedSubview(Connect);
        content.SetCustomSpacing(18,strip);
        Paint();
    }
    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        foreach(var d in Digits)if(d.Layer.BorderWidth>0)d.Layer.BorderColor=tint.GetResolvedColor(TraitCollection).CGColor;
    }
    internal void Focus()=> (ip??Code).BecomeFirstResponder();
    internal void Reset(){pending=false;Code.Text="";Paint();}
    internal void Paint()
    {
        var value=Code.Text??"";
        for(int i=0;i<8;i++)
        {
            var d=Digits[i];bool focus=i==value.Length&&Code.IsFirstResponder;
            d.Text=i<value.Length?value[i].ToString():"";
            d.BackgroundColor=i<value.Length?tint.ColorWithAlpha(.14f):UIColor.TertiarySystemFill;
            d.Layer.BorderWidth=focus?2:0;d.Layer.BorderColor=tint.GetResolvedColor(TraitCollection).CGColor;
        }
        Connect.Enabled=!pending&&value.Length==8&&value.All(char.IsAsciiDigit)&&
            (ip==null||!string.IsNullOrWhiteSpace(ip.Text)&&int.TryParse(port?.Text,out int n)&&n is >=1024 and <=65535);
    }
    private void Send()
    {
        Paint();
        if(!Connect.Enabled)return;
        int p=number;
        if(port!=null&&!int.TryParse(port.Text,out p))return;
        pending=true;Connect.Enabled=false;
        string pin=Code.Text!;
        Code.Text="";ContentView.EndEditing(true);Paint();
        submit(ip?.Text?.Trim()??address,p,pin);
    }
}
