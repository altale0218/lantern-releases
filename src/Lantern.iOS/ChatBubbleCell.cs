using L = Lantern.Core.UiText;
using CoreGraphics;
using UIKit;

namespace Lantern.iOS;

internal sealed class ChatBubbleCell:UITableViewCell
{
    private readonly UILabel text=new(){Lines=0,LineBreakMode=UILineBreakMode.WordWrap};
    private readonly UIImageView icon=new(){ContentMode=UIViewContentMode.ScaleAspectFill,ClipsToBounds=true};
    internal readonly UILabel Meta=new(){TextAlignment=UITextAlignment.Right,Lines=1,AdjustsFontSizeToFitWidth=true,MinimumScaleFactor=.8f};
    internal readonly UIStackView Bubble;
    private readonly UIStackView stack;
    private readonly NSLayoutConstraint left,right;
    private UIViewPropertyAnimator? animation;
    internal string? Id {get;private set;}
    private string? previewId;

    internal ChatBubbleCell():base(UITableViewCellStyle.Default,"bubble")
    {
        SelectionStyle=UITableViewCellSelectionStyle.None;
        BackgroundConfiguration=UIBackgroundConfiguration.ClearConfiguration;
        BackgroundColor=UIColor.Clear;
        icon.Layer.CornerRadius=8;
        var size=icon.WidthAnchor.ConstraintEqualTo(34);size.Priority=999;size.Active=true;
        icon.HeightAnchor.ConstraintEqualTo(34).Active=true;
        Bubble=new UIStackView([icon,text]){Axis=UILayoutConstraintAxis.Horizontal,Spacing=9,Alignment=UIStackViewAlignment.Center,
            LayoutMarginsRelativeArrangement=true,LayoutMargins=new UIEdgeInsets(10,15,10,15)};
        Bubble.Layer.CornerRadius=19;
        Bubble.Layer.CornerCurve=CoreAnimation.CACornerCurve.Continuous;
        stack=new UIStackView([Bubble,Meta]){Axis=UILayoutConstraintAxis.Vertical,Spacing=4,TranslatesAutoresizingMaskIntoConstraints=false};
        ContentView.AddSubview(stack);
        left=stack.LeadingAnchor.ConstraintEqualTo(ContentView.LeadingAnchor,16);
        right=stack.TrailingAnchor.ConstraintEqualTo(ContentView.TrailingAnchor,-16);
        NSLayoutConstraint.ActivateConstraints([
            stack.TopAnchor.ConstraintEqualTo(ContentView.TopAnchor,5),
            stack.BottomAnchor.ConstraintEqualTo(ContentView.BottomAnchor,-6),
            stack.WidthAnchor.ConstraintLessThanOrEqualTo(ContentView.WidthAnchor,.8f),
            stack.WidthAnchor.ConstraintLessThanOrEqualTo(530)]);
        text.SetContentCompressionResistancePriority(735,UILayoutConstraintAxis.Horizontal);
        Meta.SetContentCompressionResistancePriority(739,UILayoutConstraintAxis.Horizontal);
        IsAccessibilityElement=true;
    }

    internal void Bind(LanternTabs app,Row item)
    {
        ResetAnimation();
        Id=item.ThumbnailTask;previewId=item.FileId;
        bool sent=item.Sent==true;
        left.Active=false;right.Active=false;
        (sent?right:left).Active=true;
        text.Text=item.Title;text.TextColor=UIColor.Label;
        text.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(16*app.FontScale,
            item.Symbol==""?UIFontWeight.Regular:UIFontWeight.Medium));
        text.TextAlignment=UITextAlignment.Natural;
        Bubble.BackgroundColor=sent?app.Accent.ColorWithAlpha(.16f):UIColor.SecondarySystemGroupedBackground;
        icon.Hidden=item.Symbol=="";
        icon.Image=icon.Hidden?null:UIImage.GetSystemImage(item.Symbol);
        icon.TintColor=app.Accent;icon.ContentMode=UIViewContentMode.ScaleAspectFit;
        Meta.Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(12*app.FontScale));
        Status(item);
    }
    internal void Status(Row item)
    {
        Meta.Text=item.Detail;
        Meta.TextColor=item.Failed?UIColor.SystemRed:UIColor.SecondaryLabel;
        Accessory=item.Selected?UITableViewCellAccessory.Checkmark:UITableViewCellAccessory.None;
        AccessibilityLabel=(item.Sent==true?L.T("我发送的，"):L.T("收到的，"))+item.Title+"，"+item.Detail;
        AccessibilityHint=item.Failed?L.T("轻点查看失败原因和重试选项"):L.T("轻点查看详情");
    }
    internal void Preview(Row row,UIImage image)
    {
        if(row.ThumbnailTask!=Id||row.FileId!=previewId)return;
        icon.ContentMode=UIViewContentMode.ScaleAspectFill;icon.Image=image;
    }
    private void ResetAnimation()
    {
        if(animation?.State==UIViewAnimatingState.Active)animation.StopAnimation(true);
        animation?.Dispose();animation=null;
        stack.Transform=CGAffineTransform.MakeIdentity();stack.Alpha=1;
    }
    internal void Send()
    {
        if(UIAccessibility.IsReduceMotionEnabled||Window==null)return;
        ResetAnimation();
        stack.Transform=new CGAffineTransform(.91f,0,0,.91f,9,21);
        stack.Alpha=.28f;
        animation=new UIViewPropertyAnimator(.34,.83f,()=>
        {
            stack.Transform=CGAffineTransform.MakeIdentity();stack.Alpha=1;
        });
        animation.StartAnimation();
    }
    public override void PrepareForReuse(){ResetAnimation();Id=previewId=null;base.PrepareForReuse();}
}
