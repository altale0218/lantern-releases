using Android.App;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Lantern.AppLogic;
using System.Text.Json;
namespace Lantern.AndroidApp;

internal sealed class NativeControls(Activity activity) : IDisposable
{
    private AlertDialog? info;
    public bool Open=>info?.IsShowing==true;
    private int Dp(double value)=>(int)Math.Round(value*(activity.Resources?.DisplayMetrics?.Density??1));
    public void ShowInfo(AndroidHost host, AppController controller, bool dark, int tint)
    {
        if (info?.IsShowing == true || activity.IsFinishing) return;
        var accent = new Color(unchecked((int)0xff000000) | tint);
        bool tablet = activity.Resources!.Configuration!.SmallestScreenWidthDp >= 600;
        using var builder = new AlertDialog.Builder(activity, dark ? Android.Resource.Style.ThemeMaterialDialogAlert :
            Android.Resource.Style.ThemeMaterialLightDialogAlert);
        var icon = activity.GetDrawable(tablet ? Resource.Drawable.device_tablet : Resource.Drawable.device_phone)?.Mutate();
        icon?.SetTint(accent);
        builder.SetIcon(icon);
        builder.SetTitle("本机信息");
        var scroll = new ScrollView(builder.Context);
        var rows = new LinearLayout(builder.Context) { Orientation = Android.Widget.Orientation.Vertical };
        rows.SetPadding(Dp(24), Dp(8), Dp(24), Dp(6));
        scroll.AddView(rows);
        void AddRow(string name, string value)
        {
            var caption = new TextView(builder.Context) { Text = name, TextSize = 13 };
            caption.SetTextColor(accent);
            caption.SetPadding(0, Dp(12), 0, Dp(2));
            rows.AddView(caption);
            rows.AddView(new TextView(builder.Context) { Text = value, TextSize = 17 });
        }
        AddRow(tablet ? "Android 平板" : "Android 手机", host.DeviceModel);
        AddRow("局域网地址", controller.LocalAddress);
        AddRow("传输端口", controller.ListeningPort > 0 ? controller.ListeningPort.ToString() : "等待连接");
        AddRow("接收文件夹", host.ReceiveLocation);
        builder.SetView(scroll);
        builder.SetPositiveButton("完成", (_, _) => { });
        info = builder.Create()!;
        var surface = new GradientDrawable();
        surface.SetCornerRadius(Dp(28));
        surface.SetColor(dark ? Color.Rgb(29,34,42) : Color.Rgb(249,250,253));
        info.Window?.SetBackgroundDrawable(surface);
        info.DismissEvent += (_, _) => info = null;
        info.Show();
        info.GetButton((int)Android.Content.DialogButtonType.Positive)?.SetTextColor(accent);
        if (Android.Animation.ValueAnimator.AreAnimatorsEnabled())
        {
            rows.TranslationY = Dp(12);
            rows.Alpha = .45f;
            rows.Animate()!.Alpha(1)!.TranslationY(0)!.SetDuration(220)!
                .SetInterpolator(new Android.Views.Animations.DecelerateInterpolator());
        }
    }

    public void Dispose()=>info?.Dismiss();
}
