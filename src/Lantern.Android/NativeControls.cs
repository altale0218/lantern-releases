using Android.App;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Lantern.AppLogic;
using System.Text.Json;
using WebView = Android.Webkit.WebView;

namespace Lantern.AndroidApp;

// Keep the OS widgets on the UI thread. Only layout changes cross the bridge.
internal sealed class NativeControls : IDisposable
{
    private readonly Activity activity;
    private readonly WebView web;
    private readonly FrameLayout layer;
    private readonly Dictionary<string, Switch> toggles = new();
    private readonly Dictionary<Switch, int> documentY = new();
    private readonly float density;
    private AlertDialog? info;
    private bool active, modal, applying, mounted;
    private int top, bottom;
    private int Dp(double value) => (int)Math.Round(value * density);

    public NativeControls(Activity activity, FrameLayout root, WebView web)
    {
        this.activity = activity;
        this.web = web;
        density = activity.Resources!.DisplayMetrics!.Density;
        layer = new FrameLayout(activity) { Visibility = ViewStates.Gone };
        root.AddView(layer, new FrameLayout.LayoutParams(-1,-1));
        web.ScrollChange += OnScroll;
    }

    private void OnScroll(object? sender, View.ScrollChangeEventArgs args) => Position();

    private void Position()
    {
        if (!active || modal) return;
        foreach (var toggle in toggles.Values)
        {
            var y = documentY[toggle] - web.ScrollY;
            toggle.SetY(y);
            toggle.Visibility = y + Dp(48) <= top || y >= web.Height - bottom ? ViewStates.Invisible : ViewStates.Visible;
        }
    }

    public bool Handle(JsonElement command)
    {
        switch (command.GetProperty("type").GetString())
        {
            case "modal-state": modal = command.GetProperty("open").GetBoolean(); break;
            case "switch-hide": active = false; break;
            case "switch-layout":
                top = Dp(command.GetProperty("top").GetDouble());
                bottom = Dp(command.GetProperty("bottom").GetDouble());
                using (var clip = new Rect(0, top, web.Width, Math.Max(top, web.Height - bottom)))
                    layer.ClipBounds = clip;
                int tint = command.GetProperty("tint").GetInt32();
                applying = true;
                try
                {
                    foreach (var item in command.GetProperty("items").EnumerateArray())
                        BindSwitch(item, tint);
                }
                finally { applying = false; }
                active = toggles.Count == 6;
                if (active && !mounted)
                {
                    mounted = true;
                    web.EvaluateJavascript("document.documentElement.dataset.androidSwitches='true'", null);
                }
                break;
            default: return false;
        }
        layer.Visibility = active && !modal ? ViewStates.Visible : ViewStates.Gone;
        Position();
        return true;
    }

    private void BindSwitch(JsonElement item, int tint)
    {
        string? key = item.GetProperty("key").GetString();
        if (key is not ("autoAccept" or "discoverable" or "history" or "thumbnails" or "transferNotifications" or "notificationDetails")) return;
        if (!toggles.TryGetValue(key, out var toggle))
        {
            toggle = new Switch(activity) { ShowText = false, Gravity = GravityFlags.CenterVertical };
            toggle.SetPadding(0,0,Dp(6),0);
            toggle.CheckedChange += (_, e) =>
            {
                if (applying || !active || modal || !toggle.Enabled) return;
                web.EvaluateJavascript($"window.lantern.nativeSwitch('{key}',{(e.IsChecked ? "true" : "false")})", null);
            };
            layer.AddView(toggle, new FrameLayout.LayoutParams(Dp(64), Dp(48)));
            toggles.Add(key, toggle);
        }
        toggle.ContentDescription = item.GetProperty("label").GetString() + "。" + item.GetProperty("hint").GetString();
        toggle.SetX(Dp(item.GetProperty("x").GetDouble() - 32));
        documentY[toggle] = Dp(item.GetProperty("y").GetDouble() - 24);
        int[][] states = [[Android.Resource.Attribute.StateChecked], []];
        toggle.ThumbTintList = new ColorStateList(states, [unchecked((int)0xff000000) | tint, unchecked((int)0xffa1a8b4)]);
        toggle.TrackTintList = new ColorStateList(states, [0x66000000 | tint, 0x557e8998]);
        toggle.Enabled = !item.GetProperty("busy").GetBoolean();
        if (toggle.Enabled && !toggle.Pressed) toggle.Checked = item.GetProperty("on").GetBoolean();
    }

    public void ShowInfo(AndroidHost host, AppController controller, bool dark, int tint)
    {
        if (info?.IsShowing == true || activity.IsFinishing || modal) return;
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

    public void Dispose()
    {
        web.ScrollChange -= OnScroll;
        info?.Dismiss();
        layer.RemoveAllViews();
        toggles.Clear();
        documentY.Clear();
    }
}
