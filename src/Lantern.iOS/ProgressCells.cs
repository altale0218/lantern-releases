using L = Lantern.Core.UiText;
using Foundation;
using Lantern.AppLogic;
using UIKit;

namespace Lantern.iOS;

internal sealed class ProgressOverviewCell : UITableViewCell
{
    private readonly UIStackView grid=new(){Axis=UILayoutConstraintAxis.Vertical,Spacing=10};
    private readonly UIStackView first=Band(),second=Band();
    private readonly UIView[] tiles=new UIView[4];
    private readonly UILabel[] values=new UILabel[4],hints=new UILabel[4];
    internal readonly UISegmentedControl Filter=new(new[]{L.T("全部"),L.SendFilter,L.ReceiveFilter});
    private readonly UILabel count=new(){Font=UIFont.SystemFontOfSize(16,UIFontWeight.Semibold),TextColor=UIColor.Label,AdjustsFontSizeToFitWidth=true,MinimumScaleFactor=.7f};
    private readonly UIButton expand=new(UIButtonType.System);
    private bool wide;
    private static UIStackView Band()=>new(){Axis=UILayoutConstraintAxis.Horizontal,Distribution=UIStackViewDistribution.FillEqually,Spacing=10};
    private static UILabel Label(int size,bool bold=false)=>new()
    {
        TextColor=bold?UIColor.Label:UIColor.SecondaryLabel,Lines=1,AdjustsFontSizeToFitWidth=true,MinimumScaleFactor=.62f,
        Font=bold?UIFont.BoldSystemFontOfSize(size):UIFont.SystemFontOfSize(size)
    };
    internal ProgressOverviewCell(ProgressPage owner):base(UITableViewCellStyle.Default,"metrics")
    {
        SelectionStyle=UITableViewCellSelectionStyle.None;
        BackgroundConfiguration=UIBackgroundConfiguration.ClearConfiguration;
        grid.AddArrangedSubview(first);grid.AddArrangedSubview(second);
        string[] titles=[L.T("任务总大小"),L.T("已传输大小"),L.T("当前速度"),L.T("进行中的任务")];
        for(int i=0;i<4;i++)
        {
            var box=new UIStackView{Axis=UILayoutConstraintAxis.Vertical,Spacing=4,LayoutMarginsRelativeArrangement=true,
                LayoutMargins=new UIEdgeInsets(11,12,11,12),BackgroundColor=UIColor.SecondarySystemGroupedBackground};
            box.Layer.CornerRadius=18;
            var caption=Label(13);caption.Text=titles[i];box.AddArrangedSubview(caption);
            values[i]=Label(18,true);hints[i]=Label(12);
            box.AddArrangedSubview(values[i]);box.AddArrangedSubview(hints[i]);
            tiles[i]=box;
            (i<2?first:second).AddArrangedSubview(box);
        }
        var explain=new UIButton(UIButtonType.System);
        explain.SetTitle(L.T("统计说明"),UIControlState.Normal);
        explain.TouchUpInside+=(_,_)=>owner.Explain();
        expand.TouchUpInside+=(_,_)=>owner.ExpandAll();
        var tools=new UIStackView([count,explain,expand]){Axis=UILayoutConstraintAxis.Horizontal,Spacing=14};
        count.SetContentHuggingPriority(200,UILayoutConstraintAxis.Horizontal);
        count.SetContentCompressionResistancePriority(240,UILayoutConstraintAxis.Horizontal);
        tools.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active=true;
        Filter.ValueChanged+=(_,_)=>owner.FilterBy((int)Filter.SelectedSegment);
        Filter.HeightAnchor.ConstraintGreaterThanOrEqualTo(36).Active=true;
        var content=new UIStackView([grid,tools,Filter])
        {
            Axis=UILayoutConstraintAxis.Vertical,Spacing=4,TranslatesAutoresizingMaskIntoConstraints=false
        };
        ContentView.AddSubview(content);
        NSLayoutConstraint.ActivateConstraints([content.TopAnchor.ConstraintEqualTo(ContentView.TopAnchor,1),
            content.LeadingAnchor.ConstraintEqualTo(ContentView.LeadingAnchor),content.TrailingAnchor.ConstraintEqualTo(ContentView.TrailingAnchor),
            content.BottomAnchor.ConstraintEqualTo(ContentView.BottomAnchor,-2)]);
    }
    internal void Bind(LanternTabs app,ProgressSummary summary,bool collapse,bool isWide,bool hasTasks)
    {
        if(wide!=isWide)
        {
            wide=isWide;
            for(int i=2;i<4;i++)
            {
                (wide?second:first).RemoveArrangedSubview(tiles[i]);
                tiles[i].RemoveFromSuperview();
                (wide?first:second).AddArrangedSubview(tiles[i]);
            }
            second.Hidden=wide;
        }
        var metrics=summary.Metrics(Values.Bytes);
        for(int i=0;i<4;i++)
        {
            values[i].Text=metrics[i].Value;hints[i].Text=metrics[i].Hint;
            values[i].Font=UIFont.MonospacedDigitSystemFontOfSize(18*app.FontScale,UIFontWeight.Semibold);
            values[i].TextColor=i==2&&summary.Speed>0?app.Accent:UIColor.Label;
        }
        Filter.SelectedSegment=summary.Filter switch{"send"=>1,"receive"=>2,_=>0};
        count.Text=L.T("传输任务 ")+summary.Count;
        expand.Hidden=!hasTasks;
        expand.SetTitle(summary.Count>ProgressSummary.PageSize?(collapse?L.T("合并已显示"):L.T("展开已显示")):(collapse?L.T("全部合并"):L.T("全部展开")),UIControlState.Normal);
    }
}

internal sealed class TransferCell : UITableViewCell
{
    private readonly UILabel name=new(){Lines=1,LineBreakMode=UILineBreakMode.MiddleTruncation,TextColor=UIColor.Label};
    private readonly UILabel status=new(){Font=UIFont.SystemFontOfSize(13,UIFontWeight.Semibold),TextAlignment=UITextAlignment.Center};
    private readonly UILabel peer=Detail(),spec=Detail(),amount=Detail(),percent=Detail(),note=Detail(),expand=Detail();
    private readonly UIProgressView meter=new(UIProgressViewStyle.Default);
    private static UILabel Detail()=>new(){TextColor=UIColor.SecondaryLabel,Font=UIFont.SystemFontOfSize(13),Lines=1,
        AdjustsFontSizeToFitWidth=true,MinimumScaleFactor=.8f,LineBreakMode=UILineBreakMode.TailTruncation};
    private static UIStackView Line(UIView left,UIView right)
    {
        left.SetContentCompressionResistancePriority(200,UILayoutConstraintAxis.Horizontal);
        left.SetContentHuggingPriority(200,UILayoutConstraintAxis.Horizontal);
        return new UIStackView([left,right]){Axis=UILayoutConstraintAxis.Horizontal,Alignment=UIStackViewAlignment.Center,Spacing=9};
    }
    internal TransferCell():base(UITableViewCellStyle.Default,"transfer")
    {
        status.Layer.CornerRadius=7;status.ClipsToBounds=true;status.HeightAnchor.ConstraintGreaterThanOrEqualTo(24).Active=true;
        note.Lines=2;note.AdjustsFontSizeToFitWidth=false;
        var content=new UIStackView([Line(name,status),Line(peer,spec),meter,Line(amount,percent),Line(note,expand)])
        {Axis=UILayoutConstraintAxis.Vertical,Spacing=8,TranslatesAutoresizingMaskIntoConstraints=false};
        ContentView.AddSubview(content);
        NSLayoutConstraint.ActivateConstraints([content.TopAnchor.ConstraintEqualTo(ContentView.TopAnchor,14),
            content.LeadingAnchor.ConstraintEqualTo(ContentView.LeadingAnchor,15),content.TrailingAnchor.ConstraintEqualTo(ContentView.TrailingAnchor,-15),
            content.BottomAnchor.ConstraintEqualTo(ContentView.BottomAnchor,-13)]);
    }
    internal void Bind(LanternTabs app,ProgressItem item,bool open,bool editing,bool selected)
    {
        var tone=item.Failed?UIColor.SystemRed:item.State is "cancelled" or "rejected"?UIColor.SecondaryLabel:app.Accent;
        name.Text=item.Name;name.Font=UIFont.SystemFontOfSize(15*app.FontScale,UIFontWeight.Semibold);
        peer.Text=item.Caption;spec.Text=item.Spec;
        status.Text="  "+item.Status+"  ";status.TextColor=tone;status.BackgroundColor=tone.ColorWithAlpha(.12f);
        meter.ProgressTintColor=tone;
        note.Lines=open?0:2;
        note.TextColor=item.Failed?UIColor.SystemRed:UIColor.SecondaryLabel;
        expand.Text=editing&&item.State is not ("completed" or "cancelled" or "failed" or "rejected")?L.T("任务结束后可选择"):"";
        expand.Hidden=expand.Text=="";
        Accessory=editing&&selected?UITableViewCellAccessory.Checkmark:UITableViewCellAccessory.None;
        UpdateMeter(item,false);
    }
    internal void UpdateMeter(ProgressItem item,bool animate)
    {
        meter.SetProgress((float)item.Ratio,animate&&!UIAccessibility.IsReduceMotionEnabled&&item.Ratio>meter.Progress);
        amount.Text=item.Amount;percent.Text=$"{item.Ratio*100:0}%";note.Text=item.Note;
        AccessibilityLabel=string.Join("，",item.Name,item.Caption,item.Spec,item.Status,item.Amount,percent.Text,item.Note,expand.Text);
        IsAccessibilityElement=true;
    }
}

internal sealed class ActionBarCell:UITableViewCell
{
    private readonly UIStackView strip=new(){Axis=UILayoutConstraintAxis.Horizontal,
        Distribution=UIStackViewDistribution.FillEqually,TranslatesAutoresizingMaskIntoConstraints=false};
    internal ActionBarCell():base(UITableViewCellStyle.Default,"action-bar")
    {
        SelectionStyle=UITableViewCellSelectionStyle.None;
        ContentView.AddSubview(strip);
        NSLayoutConstraint.ActivateConstraints([strip.LeadingAnchor.ConstraintEqualTo(ContentView.LeadingAnchor,6),
            strip.TrailingAnchor.ConstraintEqualTo(ContentView.TrailingAnchor,-6),
            strip.TopAnchor.ConstraintEqualTo(ContentView.TopAnchor),strip.BottomAnchor.ConstraintEqualTo(ContentView.BottomAnchor),
            strip.HeightAnchor.ConstraintGreaterThanOrEqualTo(46)]);
    }
    internal void Bind(LanternTabs app,List<Row> options)
    {
        foreach(var old in strip.ArrangedSubviews){strip.RemoveArrangedSubview(old);old.RemoveFromSuperview();old.Dispose();}
        foreach(var action in options)
        {
            var button=new UIButton(UIButtonType.System);
            button.SetTitle(action.Title,UIControlState.Normal);
            button.SetTitleColor(action.Danger?UIColor.SystemRed:app.Accent,UIControlState.Normal);
            button.TitleLabel!.Font=UIFont.SystemFontOfSize(15*app.FontScale,UIFontWeight.Medium);
            button.TitleLabel.AdjustsFontSizeToFitWidth=true;
            button.TitleLabel.MinimumScaleFactor=.65f;
            button.TouchUpInside+=(_,_)=>action.Tap?.Invoke();
            strip.AddArrangedSubview(button);
        }
    }
}
