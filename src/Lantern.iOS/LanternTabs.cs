using System.Text.Json;
using CoreGraphics;
using Foundation;
using Lantern.AppLogic;
using UIKit;
using WebKit;

namespace Lantern.iOS;

internal sealed class LanternTabs : UITabBarController
{
    private static readonly string[] Routes = ["transfer", "progress", "history", "settings"];
    private const string Handler = "lantern";
    private readonly AppleHost host;
    private readonly AppController controller;
    private readonly BonjourDiscovery discovery;
    private readonly NSUrl appUrl;
    private readonly WKWebView web;
    private readonly WKUserContentController scripts;
    private readonly NavigationPolicy navigation;
    private readonly UIViewController[] tabs;
    private readonly ContentPage[] pages;
    private readonly TabSelection? nativeSelection;
    private Task? initializing;
    private NSTimer? timer;
    private NSLayoutConstraint[]? constraints;
    private UIView? webParent;
    private string? lastState;
    private string? contentSizeCategory;
    private bool loaded, ready, polling, suspended, closing;
    private bool showingWebModal;
    private string? lastInsets;
    private string? lastNavigation;
    private string? displayedRoute;
    private readonly Dictionary<string, UISwitch> switches = new(StringComparer.Ordinal);

    public LanternTabs()
    {
        host = new AppleHost(Presenter);
        controller = new AppController(host);
        discovery = new BonjourDiscovery(controller);
        string directory = Path.Combine(NSBundle.MainBundle.ResourcePath!, "ui");
        appUrl = NSUrl.FromFilename(Path.Combine(directory, "index.html"));
        scripts = new WKUserContentController();
        scripts.AddScriptMessageHandler(new ScriptMessages(this), Handler);
        string bridge = "window.LanternUIKit=true;window.LanternNativePlatform=" + JsonSerializer.Serialize(host.Platform) + ";" +
            "window.LanternNative=Object.freeze({postMessage:message=>window.webkit.messageHandlers.lantern.postMessage(message)});";
        using var source = new NSString(bridge);
        using var script = new WKUserScript(source, WKUserScriptInjectionTime.AtDocumentStart, true);
        scripts.AddUserScript(script);
        var options = new WKWebViewConfiguration { UserContentController = scripts, WebsiteDataStore = WKWebsiteDataStore.DefaultDataStore };
        options.Preferences.JavaScriptCanOpenWindowsAutomatically = false;
        navigation = new NavigationPolicy(appUrl.AbsoluteString!);
        web = new WKWebView(CoreGraphics.CGRect.Empty, options)
        {
            NavigationDelegate = navigation,
            TranslatesAutoresizingMaskIntoConstraints = false,
            Opaque = false,
            BackgroundColor = UIColor.SystemBackground
        };
        web.ScrollView.ContentInsetAdjustmentBehavior = UIScrollViewContentInsetAdjustmentBehavior.Never;
        web.ScrollView.KeyboardDismissMode = UIScrollViewKeyboardDismissMode.Interactive;
        if (OperatingSystem.IsIOSVersionAtLeast(26))
        {
            web.ScrollView.TopEdgeEffect.Style = UIScrollEdgeEffectStyle.SoftStyle;
            web.ScrollView.BottomEdgeEffect.Style = UIScrollEdgeEffectStyle.SoftStyle;
        }
        pages = [new(this, "传输中心"), new(this, "传输进度"), new(this, "设备聊天"), new(this, "设置")];
        tabs = [CreateTab("传输", "arrow.left.arrow.right", 0), CreateTab("进度", "chart.bar", 1),
            CreateTab("聊天", "bubble.left.and.bubble.right", 2), CreateTab("设置", "gearshape", 3)];
        if (OperatingSystem.IsIOSVersionAtLeast(18) && host.Platform == "iPadOS")
        {
            Mode = UITabBarControllerMode.TabBar;
            SetTabs(tabs.Select((view, index) => new UITab(view.TabBarItem.Title!, view.TabBarItem.Image!, Routes[index], _ => view)).ToArray(), false);
            nativeSelection = new TabSelection(this);
            Delegate = nativeSelection;
        }
        else
        {
            SetViewControllers(tabs, false);
            ViewControllerSelected += (_, eventArgs) => ShowTab(eventArgs.ViewController);
            ShouldSelectViewController = (_, _) => !showingWebModal;
        }
        AttachWebView(tabs[0]);
    }

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if (loaded) return;
        loaded = true;
        UpdateSystemAppearance();
        initializing = InitializeServicesAsync();
        using var resourceDirectory = NSUrl.FromFilename(Path.GetDirectoryName(appUrl.Path!)!);
        web.LoadFileUrl(appUrl, resourceDirectory);
    }

    private async Task InitializeServicesAsync()
    {
        await Task.Run(() =>
        {
            host.PrepareDataDirectory();
            return controller.InitializeAsync();
        });
        // Start Bonjour on the first foreground launch, independently of WebKit readiness.
        if (!closing && !suspended) discovery.Refresh();
    }

    private sealed class ContentPage(LanternTabs owner, string title) : UIViewController
    {
        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            NavigationItem.Title = title;
            EdgesForExtendedLayout = UIRectEdge.All;
            ExtendedLayoutIncludesOpaqueBars = true;
            View!.KeyboardLayoutGuide.FollowsUndockedKeyboard = true;
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();
            owner.UpdateInsets(View!);
        }

        public override void ViewDidAppear(bool animated)
        {
            base.ViewDidAppear(animated);
            // Re-measure after the tab transition, once the scroll view is in its final window.
            if (owner.ready && owner.webParent == View && this == owner.pages[3])
                owner.Evaluate("window.lantern?.refreshSwitches()");
        }

        public override void ViewSafeAreaInsetsDidChange()
        {
            base.ViewSafeAreaInsetsDidChange();
            owner.UpdateInsets(View!);
        }
    }

    private UIViewController CreateTab(string title, string symbol, int index)
    {
        using var configuration = UIImageSymbolConfiguration.Create(19, UIImageSymbolWeight.Medium, UIImageSymbolScale.Small);
        var icon = host.Platform == "iPadOS" ? UIImage.GetSystemImage(symbol) : UIImage.GetSystemImage(symbol, configuration);
        return new UINavigationController(pages[index]) { TabBarItem = new UITabBarItem(title, icon, index) };
    }

    private void UpdateInsets(UIView view)
    {
        if (!ready || closing || view != webParent || view.Window is null) return;
        var safe = view.SafeAreaInsets;
        var keyboard = view.KeyboardLayoutGuide.LayoutFrame;
        bool visible = keyboard.Height > safe.Bottom + 1 && keyboard.Y < view.Bounds.Height;
        string value = JsonSerializer.Serialize(new { top = (double)safe.Top, bottom = (double)safe.Bottom,
            left = (double)safe.Left, right = (double)safe.Right, keyboardVisible = visible,
            keyboardX = (double)keyboard.X, keyboardY = (double)keyboard.Y,
            keyboardWidth = (double)keyboard.Width, keyboardHeight = (double)keyboard.Height });
        if (lastInsets == value) return;
        lastInsets = value;
        Evaluate("window.lantern?.setInsets(" + value + ")");
    }

    private UIBarButtonItem ActionItem(string symbol, string label, string action)
    {
        return new UIBarButtonItem(UIImage.GetSystemImage(symbol)!, UIBarButtonItemStyle.Plain, (_, _) =>
        {
            if (!ready || showingWebModal || closing || suspended || PresentedViewController != null) return;
            if (action == "self") PresentDeviceInfo();
            else Evaluate("window.lantern?.nativeAction(" + JsonSerializer.Serialize(action) + ")");
        }) { AccessibilityLabel = label };
    }

    private void PresentDeviceInfo()
    {
        var info = new DeviceInfoController(host, controller.LocalAddress, controller.ListeningPort);
        var panel = new UINavigationController(info)
        {
            ModalPresentationStyle = UIModalPresentationStyle.FormSheet,
            PreferredContentSize = new CGSize(480, 460),
            OverrideUserInterfaceStyle = OverrideUserInterfaceStyle
        };
        panel.View!.TintColor = View!.TintColor;
        // An iPad form sheet already has its own height. Applying the phone's
        // medium detent halves the form, leaving the last two rows out of view.
        if (TraitCollection.HorizontalSizeClass == UIUserInterfaceSizeClass.Compact &&
            panel.SheetPresentationController is { } sheet)
        {
            sheet.Detents = [UISheetPresentationControllerDetent.CreateMediumDetent(),
                UISheetPresentationControllerDetent.CreateLargeDetent()];
            sheet.PrefersGrabberVisible = true;
        }
        PresentViewController(panel, true, null);
    }

    private void ConfigureNavigation(JsonElement command)
    {
        string route = command.GetProperty("route").GetString() ?? "";
        string title = command.GetProperty("title").GetString() ?? "";
        int tint = command.GetProperty("tint").GetInt32();
        bool update = command.GetProperty("update").GetBoolean();
        bool searchable = command.GetProperty("searchable").GetBoolean();
        if (tint is < 0 or > 0xffffff || title.Length > 160) return;
        int index = Array.FindIndex(pages, page => page.IsViewLoaded && page.View == webParent);
        if (index < 0) return;
        var color = UIColor.FromRGB((byte)(tint >> 16), (byte)(tint >> 8), (byte)tint);
        View!.TintColor = color;
        TabBar.TintColor = color;
        foreach (var control in switches.Values)
        {
            control.OnTintColor = color;
            control.Hidden = showingWebModal || route != "settings";
        }
        var item = pages[index].NavigationItem;
        item.Title = title;
        bool animate = displayedRoute is not null && displayedRoute != route && !UIAccessibility.IsReduceMotionEnabled;
        var leading = route is "chat" or "updates" or "speed-test"
            ? ActionItem("chevron.backward", "返回", "secondary-back")
            : route == "transfer" ? ActionItem("info.circle", "本机连接信息", "self") : null;
        item.SetLeftBarButtonItem(leading, animate);
        var actions = new List<UIBarButtonItem>();
        if (route == "transfer") actions.Add(ActionItem("plus", "配对新设备", "pair"));
        if (route == "chat")
        {
            actions.Add(ActionItem("ellipsis.circle", "管理聊天记录", "chat-record-menu"));
            var search = ActionItem("magnifyingglass", "搜索聊天记录", "chat-search");
            search.Enabled = searchable;
            actions.Add(search);
        }
        if (route != "updates")
            actions.Add(ActionItem(update ? "arrow.down.circle.fill" : "arrow.down.circle", update ? "有可用更新" : "更新中心", "open-updates"));
        item.SetRightBarButtonItems(actions.ToArray(), animate);
        displayedRoute = route;
        lastNavigation = command.GetRawText();
    }

    // These views live in the scrolling document, so UIKit handles swipes, inertia
    // and the glass interaction without a script message on every scroll frame.
    private void LayoutSwitches(JsonElement command)
    {
        if (displayedRoute != "settings") return;
        var scroll = web.ScrollView;
        var scale = scroll.ZoomScale;
        foreach (var row in command.GetProperty("items").EnumerateArray())
        {
            string? key = row.GetProperty("key").GetString();
            if (key is not ("discoverable" or "autoAccept" or "history" or "thumbnails")) continue;
            double x = row.GetProperty("x").GetDouble(), y = row.GetProperty("y").GetDouble();
            if (!double.IsFinite(x) || !double.IsFinite(y) || x < 0 || y < 0) continue;
            if (!switches.TryGetValue(key, out var control))
            {
                control = new UISwitch { OnTintColor = View!.TintColor };
                control.SizeToFit();
                control.ValueChanged += (_, _) =>
                {
                    if (showingWebModal || displayedRoute != "settings") return;
                    Evaluate("window.lantern.nativeSwitch(" + JsonSerializer.Serialize(key) + "," +
                        (control.On ? "true" : "false") + ")");
                };
                switches.Add(key, control);
                scroll.AddSubview(control);
            }
            control.AccessibilityLabel = row.GetProperty("label").GetString();
            control.AccessibilityHint = row.GetProperty("hint").GetString();
            control.Center = new CGPoint(x * scale, y * scale);
            bool enabled = !row.GetProperty("busy").GetBoolean();
            if (enabled && !control.Tracking)
                control.SetState(row.GetProperty("on").GetBoolean(), false);
            control.Enabled = enabled;
            control.Hidden = showingWebModal;
            scroll.BringSubviewToFront(control);
        }
    }

    private UIViewController Presenter()
    {
        UIViewController view = this;
        while (view.PresentedViewController is { IsBeingDismissed: false } next) view = next;
        return view;
    }

    private void AttachWebView(UIViewController child)
    {
        int index = Array.IndexOf(tabs, child);
        if (index < 0) return;
        var page = pages[index];
        UIView view = page.View!;
        if (view == webParent) return;
        foreach (var control in switches.Values) control.Hidden = true;
        if (constraints is not null) NSLayoutConstraint.DeactivateConstraints(constraints);
        web.RemoveFromSuperview();
        view.BackgroundColor = UIColor.SystemBackground;
        view.AddSubview(web);
        webParent = view;
        // UIKit draws the bars above the scroll view. Only interactive content needs insets.
        constraints = [web.LeadingAnchor.ConstraintEqualTo(view.LeadingAnchor), web.TrailingAnchor.ConstraintEqualTo(view.TrailingAnchor),
            web.TopAnchor.ConstraintEqualTo(view.TopAnchor), web.BottomAnchor.ConstraintEqualTo(view.BottomAnchor)];
        NSLayoutConstraint.ActivateConstraints(constraints);
        page.SetContentScrollView(web.ScrollView, NSDirectionalRectEdge.Top);
        page.SetContentScrollView(web.ScrollView, NSDirectionalRectEdge.Bottom);
        lastNavigation = lastInsets = null;
        displayedRoute = null;
        UpdateInsets(view);
    }

    private void ShowTab(UIViewController child)
    {
        AttachWebView(child);
        int selected = Array.IndexOf(tabs, child);
        if (ready && selected >= 0) Evaluate("window.lantern?.openTab(" + JsonSerializer.Serialize(Routes[selected]) + ")");
    }

    private void UpdateSystemAppearance()
    {
        // Read the scene's traits so overriding this controller's appearance does not override the system preference.
        host.SystemTheme = View?.Window?.WindowScene?.TraitCollection.UserInterfaceStyle == UIUserInterfaceStyle.Dark ? "dark" : "light";
        var traits = TraitCollection;
        if (contentSizeCategory != traits.PreferredContentSizeCategory)
        {
            contentSizeCategory = traits.PreferredContentSizeCategory;
            double systemSize = (double)UIFontMetrics.DefaultMetrics.GetScaledValue(17, traits);
            host.SystemFontScale = Math.Round(Math.Clamp(systemSize / 17, 1, 1.5), 2);
        }
    }

    public void Resume()
    {
        suspended = false;
        if (!closing && initializing?.IsCompletedSuccessfully == true) discovery.Refresh(restart: true);
        if (ready)
        {
            StartTimer();
            _ = PublishStateAsync();
        }
    }

    public void Suspend()
    {
        suspended = true;
        StopTimer();
        discovery.Stop();
    }

    private void StartTimer()
    {
        if (timer is null) timer = NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromMilliseconds(600), timer => { _ = PublishStateAsync(); });
    }

    private void StopTimer()
    {
        timer?.Invalidate();
        timer?.Dispose();
        timer = null;
    }

    private async Task PublishStateAsync()
    {
        if (polling || closing || suspended || !ready) return;
        polling = true;
        try
        {
            UpdateSystemAppearance();
            discovery.Refresh();
            var appearance = controller.ThemePreference switch
            {
                "dark" => UIUserInterfaceStyle.Dark,
                "light" => UIUserInterfaceStyle.Light,
                _ => UIUserInterfaceStyle.Unspecified
            };
            if (OverrideUserInterfaceStyle != appearance) OverrideUserInterfaceStyle = appearance;
            string state = JsonSerializer.Serialize(await controller.GetStateAsync(includeThumbnailData: false), AppController.Json);
            if (closing || suspended || state == lastState) return;
            await web.EvaluateJavaScriptAsync("window.lantern?.setState(" + state + ")");
            lastState = state;
        }
        catch (NSErrorException) { /* A navigation or scene teardown may invalidate evaluation. */ }
        finally { polling = false; }
    }

    private async Task HandleMessageAsync(WKScriptMessage message)
    {
        if (closing || !message.FrameInfo.MainFrame || message.FrameInfo.Request.Url?.AbsoluteString != appUrl.AbsoluteString ||
            message.Body is not NSString text || text.Length > 24000) return;
        int id = 0;
        try
        {
            using var document = JsonDocument.Parse(text.ToString());
            id = document.RootElement.GetProperty("id").GetInt32();
            var command = document.RootElement.GetProperty("command");
            string? type = command.GetProperty("type").GetString();
            if (id == 0 && type == "switch-layout")
            {
                LayoutSwitches(command);
                return;
            }
            if (id == 0 && type == "navigation")
            {
                if (lastNavigation != command.GetRawText()) ConfigureNavigation(command);
                return;
            }
            if (id == 0 && type == "modal-state")
            {
                showingWebModal = command.GetProperty("open").GetBoolean();
                foreach (var control in switches.Values) control.Hidden = showingWebModal || displayedRoute != "settings";
                return;
            }
            if (id == 0 && type == "sync-tab")
            {
                int index = Array.IndexOf(Routes, command.GetProperty("tab").GetString());
                if (index >= 0)
                {
                    if (OperatingSystem.IsIOSVersionAtLeast(18) && nativeSelection is not null) SelectedTab = GetTab(Routes[index]);
                    else SelectedIndex = index;
                    AttachWebView(tabs[index]);
                }
                return;
            }
            if (id == 0 && type == "ready")
            {
                await (initializing ?? Task.CompletedTask);
                if (closing) return;
                ready = true;
                if (webParent is not null) UpdateInsets(webParent);
                if (!suspended) StartTimer();
                ShowTab(SelectedViewController ?? tabs[0]);
            }
            else if (id > 0 && ready)
            {
                if (type == "device-info")
                {
                    if (!suspended && !showingWebModal && PresentedViewController == null) PresentDeviceInfo();
                    Evaluate($"window.lanternNativeResult?.({id},{{\"ok\":true}})");
                    return;
                }
                if (!suspended && type == "refresh-devices") discovery.Refresh(restart: true);
                var result = await controller.DispatchAsync(command);
                Evaluate($"window.lanternNativeResult?.({id},{JsonSerializer.Serialize(result, AppController.Json)})");
            }
            await PublishStateAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (closing) return;
            if (id > 0)
                Evaluate($"window.lanternNativeResult?.({id},{{\"ok\":false,\"message\":\"操作暂时无法完成\"}})");
            else if (!ready)
            {
                var alert = UIAlertController.Create("闪传启动失败", "请重新打开闪传。若仍无法启动，请检查设备存储与局域网设置。", UIAlertControllerStyle.Alert);
                alert.AddAction(UIAlertAction.Create("确定", UIAlertActionStyle.Default, null));
                Presenter().PresentViewController(alert, true, null);
            }
        }
    }

    private void Evaluate(string script)
    {
        if (!closing) web.EvaluateJavaScript(script, (_, _) => { });
    }

    public async Task CloseAsync()
    {
        if (closing) return;
        closing = true;
        Suspend();
        scripts.RemoveScriptMessageHandler(Handler);
        foreach (var control in switches.Values)
        {
            control.RemoveFromSuperview();
            control.Dispose();
        }
        switches.Clear();
        try { if (initializing is not null) await initializing; }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        finally
        {
            await controller.DisposeAsync();
        }
    }

    private sealed class ScriptMessages(LanternTabs owner) : NSObject, IWKScriptMessageHandler
    {
        public void DidReceiveScriptMessage(WKUserContentController userContentController, WKScriptMessage message) =>
            _ = owner.HandleMessageAsync(message);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("ios18.0")]
    private sealed class TabSelection(LanternTabs owner) : UITabBarControllerDelegate
    {
        public override void DidSelectTab(UITabBarController controller, UITab selectedTab, UITab? previousTab) =>
            owner.ShowTab(selectedTab.ViewController!);

        public override bool ShouldSelectTab(UITabBarController controller, UITab tab) => !owner.showingWebModal;
    }

    private sealed class NavigationPolicy(string entry) : WKNavigationDelegate
    {
        public override void DecidePolicy(WKWebView webView, WKNavigationAction action, Action<WKNavigationActionPolicy> decisionHandler) =>
            decisionHandler(action.TargetFrame is { MainFrame: true } && action.Request.Url?.AbsoluteString == entry
                ? WKNavigationActionPolicy.Allow : WKNavigationActionPolicy.Cancel);
    }
}
