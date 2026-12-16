using L = Lantern.Core.UiText;
using UIKit;
using Foundation;

namespace Lantern.iOS;

internal sealed class PairCodeCell : UITableViewCell
{
    internal readonly UILabel[] Digits = new UILabel[8];
    private readonly UILabel expiry = new()
    {
        TextAlignment=UITextAlignment.Center,Font=UIFont.PreferredFootnote,
        AdjustsFontForContentSizeCategory=true,TextColor=UIColor.SecondaryLabel,Lines=0
    };

    internal PairCodeCell():base(UITableViewCellStyle.Default,"digits")
    {
        SelectionStyle=UITableViewCellSelectionStyle.None;
        var strip=new UIStackView{Axis=UILayoutConstraintAxis.Horizontal,Spacing=4,
            Distribution=UIStackViewDistribution.FillEqually,SemanticContentAttribute=UISemanticContentAttribute.ForceLeftToRight};
        for(int i=0;i<Digits.Length;i++)
        {
            var label=new UILabel
            {
                TextAlignment=UITextAlignment.Center,AdjustsFontSizeToFitWidth=true,MinimumScaleFactor=.45f,
                BaselineAdjustment=UIBaselineAdjustment.AlignCenters,ClipsToBounds=true,Lines=1
            };
            label.Layer.CornerRadius=10;
            label.SetContentCompressionResistancePriority((float)UILayoutPriority.DefaultLow,UILayoutConstraintAxis.Horizontal);
            Digits[i]=label;strip.AddArrangedSubview(label);
            if(i==3)strip.SetCustomSpacing(12,label);
        }
        strip.HeightAnchor.ConstraintEqualTo(50).Active=true;
        var stack=new UIStackView([strip,expiry]){Axis=UILayoutConstraintAxis.Vertical,Spacing=12,TranslatesAutoresizingMaskIntoConstraints=false};
        ContentView.AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints([stack.LeadingAnchor.ConstraintEqualTo(ContentView.LeadingAnchor,12),
            stack.TrailingAnchor.ConstraintEqualTo(ContentView.TrailingAnchor,-12),
            stack.TopAnchor.ConstraintEqualTo(ContentView.TopAnchor,18),stack.BottomAnchor.ConstraintEqualTo(ContentView.BottomAnchor,-16)]);
    }
    internal void Display(LanternTabs app,string code,string detail)
    {
        for(int i=0;i<8;i++)
        {
            var digit=Digits[i];
            digit.Text=code[i].ToString();
            digit.Font=UIFont.MonospacedDigitSystemFontOfSize(23*app.FontScale,UIFontWeight.Semibold);
            digit.TextColor=app.Accent;
            digit.BackgroundColor=app.Accent.ColorWithAlpha(.12f);
        }
        expiry.Text=detail;
        IsAccessibilityElement=true;
        AccessibilityLabel=L.T("本机匹配码 ")+string.Join(" ",code.ToCharArray())+"，"+detail;
    }
}
