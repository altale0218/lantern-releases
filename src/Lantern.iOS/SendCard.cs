using L = Lantern.Core.UiText;
using CoreGraphics;
using UIKit;

namespace Lantern.iOS;

internal sealed class SendCard:UITableViewCell
{
    internal readonly UIButton Picker=new(UIButtonType.System),Inbox=new(UIButtonType.System);
    private readonly UIStackView stack;
    private double minimumWidth;
    internal SendCard(LanternTabs app,Action receive):base(UITableViewCellStyle.Default,"send-card")
    {
        SelectionStyle=UITableViewCellSelectionStyle.None;
        BackgroundConfiguration=UIBackgroundConfiguration.ClearConfiguration;
        BackgroundColor=UIColor.Clear;
        Picker.AccessibilityIdentifier="choose-files";
        Inbox.AccessibilityIdentifier="received-files";
        Picker.TouchUpInside+=(_,_)=>{_=SendPage.Pick(app);};
        Inbox.TouchUpInside+=(_,_)=>receive();
        stack=new UIStackView([Picker,Inbox]){Spacing=10,Distribution=UIStackViewDistribution.FillEqually,
            TranslatesAutoresizingMaskIntoConstraints=false};
        ContentView.AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints([
            stack.LeadingAnchor.ConstraintEqualTo(ContentView.LeadingAnchor),
            stack.TrailingAnchor.ConstraintEqualTo(ContentView.TrailingAnchor),
            stack.TopAnchor.ConstraintEqualTo(ContentView.TopAnchor),
            stack.BottomAnchor.ConstraintEqualTo(ContentView.BottomAnchor),
            Picker.HeightAnchor.ConstraintGreaterThanOrEqualTo(54),
            Inbox.HeightAnchor.ConstraintGreaterThanOrEqualTo(54)]);
    }
    public override void LayoutSubviews()
    {
        var axis=ContentView.Bounds.Width<minimumWidth?UILayoutConstraintAxis.Vertical:UILayoutConstraintAxis.Horizontal;
        if(ContentView.Bounds.Width>0&&stack.Axis!=axis)stack.Axis=axis;
        base.LayoutSubviews();
    }
    internal void StyleCard(LanternTabs app,double width)
    {
        var size=UIFontMetrics.DefaultMetrics.GetScaledValue(16*app.FontScale);
        minimumWidth=Math.Max(268,2*(4*size+55)+10);
        stack.Axis=width-40<minimumWidth?UILayoutConstraintAxis.Vertical:UILayoutConstraintAxis.Horizontal;
        void Style(UIButton button,string label,string icon,bool primary)
        {
            var c=primary?UIButtonConfiguration.FilledButtonConfiguration:UIButtonConfiguration.TintedButtonConfiguration;
            c.AttributedTitle=new Foundation.NSAttributedString(label,new UIStringAttributes{
                Font=UIFontMetrics.DefaultMetrics.GetScaledFont(UIFont.SystemFontOfSize(16*app.FontScale,UIFontWeight.Medium))});
            c.Image=UIImage.GetSystemImage(icon);c.ImagePadding=8;
            c.ContentInsets=new NSDirectionalEdgeInsets(12,9,12,9);
            c.BaseForegroundColor=primary?UIColor.SystemBackground:app.Accent;
            c.BaseBackgroundColor=app.Accent;
            c.CornerStyle=UIButtonConfigurationCornerStyle.Large;
            button.Configuration=c;
        }
        Style(Picker,L.T("选择文件"),"paperplane.fill",true);
        Style(Inbox,L.T("接收文件"),"folder",false);
        minimumWidth=Math.Max(minimumWidth,2*Math.Max(Picker.IntrinsicContentSize.Width,Inbox.IntrinsicContentSize.Width)+14);
    }
}

internal sealed class HomeActions:UIStackView
{
    internal HomeActions(string name,bool online,Action chat,Action send):base(new CGRect(0,0,92,44))
    {
        Axis=UILayoutConstraintAxis.Horizontal;
        Distribution=UIStackViewDistribution.FillEqually;
        Spacing=4;
        void Add(string label,string icon,Action action,bool filled)
        {
            var button=new UIButton(UIButtonType.System){AccessibilityLabel=name+"，"+label};
            var style=filled?UIButtonConfiguration.TintedButtonConfiguration:UIButtonConfiguration.PlainButtonConfiguration;
            style.Image=UIImage.GetSystemImage(icon);
            style.CornerStyle=UIButtonConfigurationCornerStyle.Large;
            style.ContentInsets=new NSDirectionalEdgeInsets(6,6,6,6);
            button.Configuration=style;
            button.TouchUpInside+=(_,_)=>action();
            AddArrangedSubview(button);
        }
        Add(L.T("聊天"),"bubble.left",chat,false);
        Add(online?L.T("发送文件"):L.T("重新连接"),online?"paperplane.fill":"arrow.clockwise",send,true);
    }
}
