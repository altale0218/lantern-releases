using UIKit;

namespace Lantern.iOS;

internal sealed class PairSuccessPage(string device,UIColor accent):UIViewController
{
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        var root=View!;
        root.BackgroundColor=UIColor.SystemBackground;
        var safe=root.SafeAreaLayoutGuide;
        var badge=new UIImageView(UIImage.GetSystemImage("checkmark.circle.fill")!)
        {TintColor=accent,ContentMode=UIViewContentMode.ScaleAspectFit};
        badge.HeightAnchor.ConstraintEqualTo(58).Active=true;
        var heading=new UILabel{Text="双方已确认配对",TextAlignment=UITextAlignment.Center,
            Font=UIFont.BoldSystemFontOfSize(23),TextColor=UIColor.Label,Lines=0};
        var peer=new UILabel{Text=device,TextAlignment=UITextAlignment.Center,
            Font=UIFont.PreferredBody,TextColor=UIColor.SecondaryLabel,Lines=2,LineBreakMode=UILineBreakMode.MiddleTruncation};
        var done=new UIButton(UIButtonType.System);
        var config=UIButtonConfiguration.FilledButtonConfiguration;
        config.Title="完成";config.CornerStyle=UIButtonConfigurationCornerStyle.Large;
        config.BaseBackgroundColor=accent;
        config.BaseForegroundColor=TraitCollection.UserInterfaceStyle==UIUserInterfaceStyle.Dark?UIColor.Black:UIColor.White;
        done.Configuration=config;
        done.TouchUpInside+=(_,_)=>DismissViewController(true,null);
        done.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active=true;
        var stack=new UIStackView([badge,heading,peer,done])
        {Axis=UILayoutConstraintAxis.Vertical,Spacing=12,TranslatesAutoresizingMaskIntoConstraints=false};
        stack.SetCustomSpacing(24,peer);
        root.AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints([
            stack.LeadingAnchor.ConstraintEqualTo(safe.LeadingAnchor,24),
            stack.TrailingAnchor.ConstraintEqualTo(safe.TrailingAnchor,-24),
            stack.CenterYAnchor.ConstraintEqualTo(safe.CenterYAnchor)]);
    }
    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        NavigationController?.SetNavigationBarHidden(true,animated);
        if(TraitCollection.HorizontalSizeClass==UIUserInterfaceSizeClass.Compact &&
            NavigationController?.SheetPresentationController is {} sheet)
            sheet.Detents=[UISheetPresentationControllerDetent.CreateMediumDetent()];
    }
}
