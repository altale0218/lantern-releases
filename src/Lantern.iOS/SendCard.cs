using CoreAnimation;
using CoreGraphics;
using UIKit;

namespace Lantern.iOS;

internal sealed class SendCard : UITableViewCell
{
    private readonly CAGradientLayer wash = new();
    private readonly UIImageView plane = new(UIImage.GetSystemImage("paperplane.fill")!);
    private readonly UILabel heading = new() { Text="发送文件",Lines=0 };
    private readonly UILabel hint = new() { Text="同一网络，文件轻松互传",Lines=0,TextColor=UIColor.SecondaryLabel };
    private readonly UIButton picker = new(UIButtonType.System);
    internal SendCard(LanternTabs app):base(UITableViewCellStyle.Default,"send-card")
    {
        SelectionStyle=UITableViewCellSelectionStyle.None;
        ContentView.BackgroundColor=UIColor.SecondarySystemGroupedBackground;
        ContentView.ClipsToBounds=true;
        wash.StartPoint=new CGPoint(0,0);wash.EndPoint=new CGPoint(1,1);
        ContentView.Layer.InsertSublayer(wash,0);
        plane.ContentMode=UIViewContentMode.ScaleAspectFit;
        plane.PreferredSymbolConfiguration=UIImageSymbolConfiguration.Create(34,UIImageSymbolWeight.Medium);
        plane.WidthAnchor.ConstraintEqualTo(48).Active=true;
        var copy = new UIStackView([heading,hint]){Axis=UILayoutConstraintAxis.Vertical,Spacing=4};
        var title = new UIStackView([plane,copy]){Axis=UILayoutConstraintAxis.Horizontal,Spacing=12,Alignment=UIStackViewAlignment.Center};
        picker.AccessibilityIdentifier="choose-files";
        picker.TouchUpInside+=(_,_)=>{_=SendPage.Pick(app);};
        var stack = new UIStackView([title,picker]){Axis=UILayoutConstraintAxis.Vertical,Spacing=19,TranslatesAutoresizingMaskIntoConstraints=false};
        ContentView.AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints([stack.LeadingAnchor.ConstraintEqualTo(ContentView.LeadingAnchor,20),
            stack.TrailingAnchor.ConstraintEqualTo(ContentView.TrailingAnchor,-20),
            stack.TopAnchor.ConstraintEqualTo(ContentView.TopAnchor,22),stack.BottomAnchor.ConstraintEqualTo(ContentView.BottomAnchor,-20),
            picker.HeightAnchor.ConstraintGreaterThanOrEqualTo(48)]);
    }
    internal void StyleCard(LanternTabs app)
    {
        heading.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.BoldSystemFontOfSize(22*app.FontScale));
        hint.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(14*app.FontScale));
        plane.TintColor=app.Accent;
        var resolved=app.Accent.GetResolvedColor(app.TraitCollection);
        wash.Colors=[resolved.ColorWithAlpha(.17f).CGColor,resolved.ColorWithAlpha(.025f).CGColor];
        var config=UIButtonConfiguration.FilledButtonConfiguration;
        config.Title="选择文件";config.Image=UIImage.GetSystemImage("plus");config.ImagePadding=8;
        config.BaseBackgroundColor=app.Accent;
        config.BaseForegroundColor=UIColor.SystemBackground;
        config.CornerStyle=UIButtonConfigurationCornerStyle.Capsule;
        picker.Configuration=config;
    }
    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        CATransaction.Begin();CATransaction.DisableActions=true;
        wash.Frame=ContentView.Bounds;
        CATransaction.Commit();
    }
}
