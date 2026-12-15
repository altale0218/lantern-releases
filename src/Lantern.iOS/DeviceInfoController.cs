using Foundation;
using UIKit;

namespace Lantern.iOS;

// A system sheet presents above the entire tab controller, including both bars.
internal sealed class DeviceInfoController(AppleHost host, string address, int port)
    : UITableViewController(UITableViewStyle.InsetGrouped)
{
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        NavigationItem.Title = "本机信息";
        NavigationItem.RightBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Close,
            (_, _) => DismissViewController(true, null)) { AccessibilityLabel = "关闭" };
        TableView.AllowsSelection = false;
        TableView.RowHeight = UITableView.AutomaticDimension;
        TableView.EstimatedRowHeight = 68;
    }

    public override nint RowsInSection(UITableView tableView, nint section) => 4;

    public override UITableViewCell GetCell(UITableView tableView, NSIndexPath indexPath)
    {
        var (symbol, title, value) = indexPath.Row switch
        {
            0 => (host.Platform == "iPadOS" ? "ipad" : "iphone", host.DeviceModel, host.Platform),
            1 => ("wifi", "局域网地址", address),
            2 => ("network", "传输端口", port > 0 ? port.ToString() : "等待连接"),
            _ => ("folder", "接收文件夹", host.ReceiveLocation)
        };
        var cell = tableView.DequeueReusableCell("info") ?? new UITableViewCell(UITableViewCellStyle.Subtitle, "info");
        var content = cell.DefaultContentConfiguration;
        content.Image = UIImage.GetSystemImage(symbol);
        content.Text = title;
        content.TextProperties.NumberOfLines = 0;
        content.SecondaryText = value;
        content.SecondaryTextProperties.NumberOfLines = 0;
        content.SecondaryTextProperties.Color = UIColor.SecondaryLabel;
        cell.ContentConfiguration = content;
        return cell;
    }
}
