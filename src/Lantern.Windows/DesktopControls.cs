using L = Lantern.Core.UiText;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using static Lantern.Core.UiText;

namespace Lantern.Windows;

internal sealed partial class DesktopView : Grid
{
    bool dark,compact;
    double font=1,scale=1;
    SolidColorBrush canvas=null!,surface=null!,ink=null!,muted=null!,edge=null!,tint=null!,accent=null!,onAccent=null!,red=null!,hover=null!;
    static SolidColorBrush Brush(string hex)
    {
        var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;
    }
    static bool Motion=>SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;
    static void Tween(DependencyObject target,DependencyProperty prop,double from,double to,int ms,Action? end=null)
    {
        var a=(IAnimatable)target;
        if(!Motion){a.BeginAnimation(prop,null);end?.Invoke();return;}
        var motion=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){
            EasingFunction=new CubicEase{EasingMode=to==0&&prop==OpacityProperty?EasingMode.EaseIn:EasingMode.EaseOut},
            FillBehavior=FillBehavior.Stop};
        if(end!=null)motion.Completed+=(_,_)=>end();
        a.BeginAnimation(prop,motion,HandoffBehavior.SnapshotAndReplace);
    }
    static void Enter(FrameworkElement item,double dy=9)
    {
        if(!Motion)return;
        var slide=new TranslateTransform();item.RenderTransform=slide;
        Tween(slide,TranslateTransform.YProperty,dy,0,220);
        Tween(item,OpacityProperty,.18,1,166);
    }
    void Palette()
    {
        var cfg=Settings;
        dark=(cfg.S("theme")=="system"?state.S("systemTheme"):cfg.S("theme"))=="dark";
        scale=cfg.N("uiScale") is >=90 and <=150?cfg.N("uiScale")/100:1;
        font=cfg.N("fontScale") is >=90 and <=150?cfg.N("fontScale")/100:1;
        var pair=cfg.S("accent") switch{
            "ocean"=>("#125FB0","#88C7FF"),"iris"=>("#6941AE","#C6ABFF"),
            "berry"=>("#A22B59","#FFA4C8"),"amber"=>("#915000","#FFC178"),
            "lime"=>("#506B09","#C7E881"),_=>("#00765E","#69E3BF")};
        canvas=Brush(dark?"#13171D":"#F4F6F9");surface=Brush(dark?"#1E242D":"#FFFFFF");
        ink=Brush(dark?"#F1F4FA":"#182231");muted=Brush(dark?"#B7C2D1":"#546477");
        edge=Brush(dark?"#333E4B":"#DFE5EC");red=Brush(dark?"#FF9898":"#B32C3C");
        accent=Brush(dark?pair.Item2:pair.Item1);onAccent=Brush(dark?"#101820":"#FFFFFF");
        byte Blend(byte a,byte b)=>(byte)(a*.87+b*.13);
        var s=surface.Color;var c=accent.Color;
        tint=new(Color.FromRgb(Blend(s.R,c.R),Blend(s.G,c.G),Blend(s.B,c.B)));
        hover=Brush(dark?"#35404C":"#E8EEF4");
        if(SystemParameters.HighContrast)
        {
            canvas=surface=SystemColors.WindowBrush;muted=ink=red=SystemColors.WindowTextBrush;
            accent=SystemColors.HighlightBrush;onAccent=SystemColors.HighlightTextBrush;
            edge=SystemColors.WindowTextBrush;tint=hover=SystemColors.ControlBrush;
        }
        Resources["SecondaryInk"]=muted;Resources["HoverFill"]=hover;
        Background=canvas;caption(dark,canvas.Color);
        Resources[SystemColors.WindowBrushKey]=surface;Resources[SystemColors.WindowTextBrushKey]=ink;
        Resources[SystemColors.ControlBrushKey]=surface;Resources[SystemColors.ControlTextBrushKey]=ink;
    }
    static Thickness Pad(double x,double y)=>new(x,y,x,y);
    static TElement MarginOf<TElement>(TElement child,double left=0,double top=0,double right=0,double bottom=0) where TElement:FrameworkElement
    {child.Margin=new Thickness(left,top,right,bottom);return child;}
    static StackPanel Col(params UIElement[] nodes)
    {
        var p=new StackPanel();foreach(var n in nodes)p.Children.Add(n);return p;
    }
    static WrapPanel Flow(params UIElement[] nodes)
    {
        var p=new WrapPanel();
        p.Resources[typeof(Button)]=new Style(typeof(Button)){Setters={new Setter(MarginProperty,new Thickness(0,2,6,2))}};
        foreach(FrameworkElement n in nodes){n.Margin=new Thickness(0,3,7,3);p.Children.Add(n);}
        return p;
    }
    static Grid Line(FrameworkElement? start,FrameworkElement middle,FrameworkElement? end=null)
    {
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        void Add(FrameworkElement? child,int column)
        {
            if(child==null)return;SetColumn(child,column);child.VerticalAlignment=VerticalAlignment.Center;
            grid.Children.Add(child);
        }
        Add(start,0);Add(middle,1);Add(end,2);return grid;
    }
    static Grid Tiles(int columns,params FrameworkElement[] items)
    {
        var grid=new Grid();
        for(int i=0;i<columns;i++)grid.ColumnDefinitions.Add(new());
        for(int i=0;i<items.Length;i++)
        {
            if(i%columns==0)grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var x=items[i];SetColumn(x,i%columns);SetRow(x,i/columns);
            x.Margin=new Thickness(i%columns==0?0:5,i<columns?0:10,i%columns==columns-1?0:5,0);
            grid.Children.Add(x);
        }
        return grid;
    }
    TextBlock Txt(string text,double size=14,Brush? color=null,bool bold=false)=>new()
    {
        Text=text,Foreground=color??ink,FontSize=size*font,
        TextWrapping=TextWrapping.Wrap,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
        LineStackingStrategy=LineStackingStrategy.MaxHeight
    };
    FrameworkElement Copy(string title,string detail="",double size=15)
    {
        var body=Col(Txt(title,size,ink,true));
        if(detail.Length>0)body.Children.Add(MarginOf(Txt(detail,13,muted),top:4));
        return body;
    }
    static readonly FontFamily symbols=new("Segoe Fluent Icons, Segoe MDL2 Assets");
    TextBlock Symbol(string glyph,double size=18,Brush? color=null)=>new(){
        FontFamily=symbols,FontSize=size,Text=glyph,Foreground=color??accent,
        VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
    Border Box(UIElement content,Brush? fill=null,double padding=17,double radius=16,bool outline=true)=>new(){
        Child=content,Padding=new Thickness(padding),CornerRadius=new CornerRadius(radius),
        BorderThickness=new Thickness(outline?1:0),BorderBrush=edge,Background=fill??surface};
    Border Avatar(string icon,Brush? fg=null)=>MarginOf(new Border{
        Width=42,Height=42,CornerRadius=new CornerRadius(13),Background=tint,Child=Symbol(icon,20,fg)},right:13);
    static string DeviceIcon(string platform)=>platform switch{"iOS" or "Android"=>"\uE8EA","iPadOS"=>"\uE70A",_=>"\uE7F4"};
    static string Bytes(double n)
    {
        int i=0;while(n>=1024&&i<4){n/=1024;i++;}
        return n.ToString(i==0?"0":"0.##",System.Globalization.CultureInfo.GetCultureInfo(L.Code))+" "+new[]{"B","KB","MB","GB","TB"}[i];
    }
    static ControlTemplate ButtonShape()
    {
        var frame=new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));
        foreach(var pair in new[]{(Border.BackgroundProperty,Control.BackgroundProperty),(Border.PaddingProperty,Control.PaddingProperty),
            (Border.BorderThicknessProperty,Control.BorderThicknessProperty),(Border.BorderBrushProperty,Control.BorderBrushProperty)})
            frame.SetValue(pair.Item1,new TemplateBindingExtension(pair.Item2));
        var host=new FrameworkElementFactory(typeof(ContentPresenter));
        host.SetValue(HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        host.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
        frame.AppendChild(host);
        var t=new ControlTemplate(typeof(Button)){VisualTree=frame};
        void Rule(DependencyProperty property,bool value,double opacity)
        {
            var trigger=new Trigger{Property=property,Value=value};
            trigger.Setters.Add(new Setter(OpacityProperty,opacity));t.Triggers.Add(trigger);
        }
        Rule(IsMouseOverProperty,true,.83);Rule(ButtonBase.IsPressedProperty,true,.62);Rule(IsEnabledProperty,false,.52);
        return t;
    }
    static readonly ControlTemplate buttonShape=ButtonShape();
    Button Btn(string label,Action onClick,string glyph="",bool primary=false,bool plain=false,bool danger=false)
    {
        var fg=danger?red:primary?onAccent:plain?accent:ink;
        var b=new Button{Template=buttonShape,MinHeight=36,MinWidth=36,Padding=Pad(label==""?8:12,8),
            BorderBrush=edge,BorderThickness=new Thickness(primary||plain?0:1),
            Background=primary?accent:plain?Brushes.Transparent:surface,Foreground=fg,
            Cursor=Cursors.Hand,HorizontalContentAlignment=HorizontalAlignment.Center};
        var text=Txt(label,13.5,fg,true);
        b.Content=glyph==""?text:label==""?Symbol(glyph,16,fg):Line(MarginOf(Symbol(glyph,16,fg),right:8),text);
        AutomationProperties.SetName(b,label);
        b.PreviewMouseLeftButtonDown+=(_,_)=>{
            if(!Motion)return;
            var pulse=new ScaleTransform(1,1);
            b.RenderTransformOrigin=new Point(.5,.5);b.RenderTransform=pulse;
            Tween(pulse,ScaleTransform.ScaleXProperty,.96,1,180);
            Tween(pulse,ScaleTransform.ScaleYProperty,.96,1,180);
        };
        b.Click+=(_,_)=>onClick();
        return b;
    }
    Button IconButton(string label,string glyph,Action action)
    {
        var b=Btn("",action,glyph,plain:true);b.ToolTip=label;AutomationProperties.SetName(b,label);return b;
    }
    CheckBox CheckControl(string label,bool value)
    {
        var visual=new FrameworkElementFactory(typeof(ContentPresenter));
        visual.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
        var box=new CheckBox{IsChecked=value,Template=new ControlTemplate(typeof(CheckBox)){VisualTree=visual},
            VerticalContentAlignment=VerticalAlignment.Center,Cursor=Cursors.Hand,MinHeight=36};
        AutomationProperties.SetName(box,label);
        var check=Symbol("\uE73E",14,onAccent);
        var mark=Box(check,accent,2,7);mark.Width=mark.Height=23;
        void Refresh()
        {
            bool selected=box.IsChecked==true;
            check.Visibility=selected?Visibility.Visible:Visibility.Hidden;
            mark.Background=selected?accent:canvas;mark.BorderBrush=selected?accent:muted;
            if(selected&&box.IsLoaded)Enter(check,3);
        }
        box.Checked+=(_,_)=>Refresh();box.Unchecked+=(_,_)=>Refresh();
        box.Content=mark;Refresh();return box;
    }
    TextBox Input(string label,string value="",bool multiline=false)
    {
        var box=new TextBox{Text=value,Padding=Pad(10,8),MinHeight=38,Background=surface,Foreground=ink,
            FontSize=14*font,BorderBrush=edge,BorderThickness=new Thickness(1),CaretBrush=accent,
            VerticalContentAlignment=VerticalAlignment.Center,ToolTip=label,MaxLength=multiline?16384:512,
            TextWrapping=multiline?TextWrapping.Wrap:TextWrapping.NoWrap,AcceptsReturn=multiline,
            VerticalScrollBarVisibility=multiline?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled};
        var frame=new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        frame.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
        frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));
        frame.AppendChild(new FrameworkElementFactory(typeof(ScrollViewer),"PART_ContentHost"));
        box.Template=new ControlTemplate(typeof(TextBox)){VisualTree=frame};
        box.GotKeyboardFocus+=(_,_)=>box.BorderBrush=accent;
        box.LostKeyboardFocus+=(_,_)=>box.BorderBrush=edge;
        AutomationProperties.SetName(box,label);
        return box;
    }
    static ScrollViewer Scroller(UIElement view)=>new(){Content=view,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly};
}
