using L = Lantern.Core.UiText;
using CoreGraphics;
using Foundation;
using ImageIO;
using Lantern.AppLogic;
using Lantern.Core;
using QuickLook;
using QuickLookThumbnailing;
using UIKit;
using UniformTypeIdentifiers;

namespace Lantern.iOS;

internal sealed class AppleHost(Func<UIViewController> presenter) : IPlatformHost
{
    private bool picking;
    public string Platform { get; } = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad ? "iPadOS" : "iOS";
    public string DeviceModel { get; } = AppleModel.Read();
    public string DeviceName => DeviceModel;
    private string DeviceFamily => Platform == "iPadOS" ? "iPad" : "iPhone";
    public string SystemTheme { get; set; } = "light";
    public double SystemFontScale { get; set; } = 1;
    public bool UseUdpDiscovery => false;
    public string DataDirectory { get; } = Path.Combine(Folder(NSSearchPathDirectory.ApplicationSupportDirectory), "Lantern");
    private string Documents => Folder(NSSearchPathDirectory.DocumentDirectory);
    public string TransferInbox => Path.Combine(DataDirectory, "Incoming");
    public string ReceiveLocation => L.T("文件 App / 我的") + DeviceFamily + L.T(" / 闪传 Lantern / Received");
    private string Received => Path.Combine(Documents, "Received");
    internal sealed record SavedItem(string Path,string Title,long Size,DateTime Written);
    internal SavedItem[] ReadSavedItems()
    {
        // The public directory is authoritative, even when history is disabled or cleared.
        // Never treat a partial batch in Application Support as a delivered file.
        string root=Received;
        if(!Directory.Exists(root))return [];
        if(IsLink(root))throw new IOException(L.T("接收目录已移动"));
        var files=new List<SavedItem>();
        foreach(string dir in Directory.EnumerateDirectories(root,"Transfer-*"))
        {
            if(!Guid.TryParseExact(Path.GetFileName(dir)[9..],"N",out _))continue;
            try
            {
                if(IsLink(dir))continue;
                foreach(string path in Directory.EnumerateFiles(BatchFolder(dir,root)))
                {
                    var f=new FileInfo(path);
                    if(!f.Exists||f.Name.StartsWith('.')||IsLink(path))continue;
                    var title=f.Name.Length>9&&f.Name[8]=='-'&&f.Name[..8].All(Uri.IsHexDigit)?f.Name[9..]:f.Name;
                    files.Add(new(path,title,f.Length,f.LastWriteTimeUtc));
                }
            }
            catch(DirectoryNotFoundException){}
            catch(FileNotFoundException){}
        }
        return files.OrderByDescending(f=>f.Written).ThenBy(f=>f.Title).ToArray();
    }
    internal void ValidateSavedItem(SavedItem item)
    {
        var f=new FileInfo(ReceivedFile(item.Path));
        if(f.Length!=item.Size||f.LastWriteTimeUtc!=item.Written)throw new IOException(L.T("文件已更改，请刷新后再操作"));
    }
    public ISecretStore Secrets { get; } = new KeychainStore();

    public void PrepareDataDirectory()
    {
        Directory.CreateDirectory(DataDirectory);
        using var directory = NSUrl.FromFilename(DataDirectory);
        using var exclude = NSNumber.FromBoolean(true);
        // The Keychain entry is bound to this device; backing up its ciphertext cannot restore that history on another device.
        if (!directory.SetResource(NSUrl.IsExcludedFromBackupKey, exclude, out _))
            System.Diagnostics.Trace.TraceWarning("Could not exclude the private Lantern directory from device backup.");
    }

    public Task<bool> ConfirmAppleRouteAsync(string source)
    {
        var owner = presenter();
        if (owner is UIAlertController || owner.View?.Window is null) return Task.FromResult(false);
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var line = source == "gitee" ? L.T("国内 · Gitee") : L.T("国际 · GitHub");
        var alert = UIAlertController.Create(L.T("使用") + line + "？",
            L.T("闪传会记住这条线路。以后可从「备用方式」手动切换。AltStore 内已有的订阅需要单独管理。"),
            UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create(L.T("取消"), UIAlertActionStyle.Cancel, _ => result.TrySetResult(false)));
        alert.AddAction(UIAlertAction.Create(L.T("确认使用"), UIAlertActionStyle.Default, _ => result.TrySetResult(true)));
        owner.PresentViewController(alert, true, null);
        return result.Task;
    }

    public async Task OpenAltStoreAsync(string source, string? version, bool copyOnly = false)
    {
        var feed = ServerUpdateClient.AppleFeed(source);
        if (copyOnly) { UIPasteboard.General.String = feed; return; }
        string target = version is null ? feed : ServerUpdateClient.ApplePackage(version, source);
        string action = version is null ? "source" : "install";
        foreach (string scheme in new[] { "altstore-classic", "altstore" })
        {
            using var url = new NSUrl($"{scheme}://{action}?url={Uri.EscapeDataString(target)}");
            if (await UIApplication.SharedApplication.OpenUrlAsync(url, new UIApplicationOpenUrlOptions())) return;
        }
        var alert = UIAlertController.Create(L.T("未能打开 AltStore Classic"),
            L.T("安装 AltStore Classic 后，可在「来源」中粘贴闪传测试源地址。"), UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create(L.T("复制订阅地址"), UIAlertActionStyle.Default,
            _ => UIPasteboard.General.String = feed));
        alert.AddAction(UIAlertAction.Create(L.T("取消"), UIAlertActionStyle.Cancel, null));
        presenter().PresentViewController(alert, true, null);
    }

    public string SaveApplePackage(string verifiedFile, string version)
    {
        string folder = Path.Combine(Documents, "Updates");
        Directory.CreateDirectory(folder);
        if (IsLink(folder)) throw new IOException(L.T("更新目录不可用"));
        string name = "Lantern-" + version + ".ipa";
        string destination = Path.Combine(folder, name);
        if (File.Exists(destination) && IsLink(destination)) throw new IOException(L.T("更新文件位置不可用"));
        File.Move(verifiedFile, destination, overwrite: true);
        return L.F($"“文件” → 我的{DeviceFamily} → 闪传 Lantern → Updates → {name}");
    }

    private static string Folder(NSSearchPathDirectory location) => NSFileManager.DefaultManager
        .GetUrls(location, NSSearchPathDomain.User)[0].Path ?? throw new IOException(L.T("无法打开本机目录"));

    public async Task<IReadOnlyList<PickedFile>> PickAsync()
    {
        if (picking) throw new IOException(L.T("文件选择器已打开"));
        picking = true;
        try
        {
            var answer = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var picker = new UIDocumentPickerViewController([UTTypes.Data], asCopy: true) { AllowsMultipleSelection = true };
            picker.DidPickDocumentAtUrls += (_, result) =>
                answer.TrySetResult(result.Urls.Select(url => url.IsFileUrl ? url.Path : null).OfType<string>().ToArray());
            picker.WasCancelled += (_, _) => answer.TrySetResult([]);
            presenter().PresentViewController(picker, true, null);
            string[] paths = await answer.Task;
            if (paths.Length > Transfers.MaxFiles) throw new IOException(L.T("一次最多选择 1000 个文件"));
            var files = new List<PickedFile>();
            foreach (string path in paths.Distinct(StringComparer.Ordinal))
            {
                var item = new FileInfo(path);
                if (!item.Exists || IsLink(item.FullName)) throw new IOException(L.T("文件已移动或无法读取"));
                string mime = UTType.CreateFromExtension(item.Extension.TrimStart('.'))?.PreferredMimeType ?? "application/octet-stream";
                files.Add(new(new(item.Name, item.Length, mime, () => Task.FromResult<Stream>(Read(item.FullName))),
                    files.Count < 12 ? await ThumbnailAsync(item.FullName, mime) : null, item.FullName));
            }
            return files;
        }
        finally { picking = false; }
    }

    public Task<string?> ThumbnailAsync(string file, string mime)
    {
        if (mime.StartsWith("video/", StringComparison.Ordinal)) return VideoThumbnailAsync(file);
        if (!mime.StartsWith("image/", StringComparison.Ordinal)) return Task.FromResult<string?>(null);
        return Task.Run<string?>(() =>
        {
            using var url = NSUrl.FromFilename(file);
            using var source = CGImageSource.FromUrl(url);
            using var thumbnail = source?.CreateThumbnail(0, new CGImageThumbnailOptions
            {
                CreateThumbnailFromImageAlways = true,
                CreateThumbnailWithTransform = true,
                MaxPixelSize = 320
            });
            if (thumbnail is null) return null;
            using var image = new UIImage(thumbnail);
            return EncodeThumbnail(image);
        });
    }

    private static async Task<string?> VideoThumbnailAsync(string file)
    {
        if (Path.GetExtension(file).ToLowerInvariant() is not (".mov" or ".mp4" or ".m4v")) return null;
        using var url = NSUrl.FromFilename(file);
        using var request = new QLThumbnailGenerationRequest(url, new CGSize(320, 320), 1,
            QLThumbnailGenerationRequestRepresentationTypes.Thumbnail);
        var generator = QLThumbnailGenerator.SharedGenerator;
        try
        {
            using var thumbnail = await generator.GenerateBestRepresentationAsync(request).WaitAsync(TimeSpan.FromSeconds(2));
            using var image = thumbnail?.UIImage;
            return image is null ? null : EncodeThumbnail(image);
        }
        catch (NSErrorException) { return null; }
        catch (TimeoutException) { generator.CancelRequest(request); return null; }
    }

    private static string? EncodeThumbnail(UIImage image)
    {
        using var jpeg = image.AsJPEG(.75f);
        return jpeg is { Length: > 0 and <= 131072 } ? "data:image/jpeg;base64," + Convert.ToBase64String(jpeg.ToArray()) : null;
    }

    public Task<string> PublishReceivedAsync(string folder, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string staged = BatchFolder(folder, TransferInbox);
        Directory.CreateDirectory(Received);
        if (IsLink(Received)) throw new IOException(L.T("接收位置无法使用"));
        string destination = Path.Combine(Received, Path.GetFileName(staged));
        Directory.Move(staged, destination);
        return Task.FromResult(destination);
    }

    public Task OpenFolderAsync(string folder)
    {
        var paths = Directory.EnumerateFiles(BatchFolder(folder, Received)).Where(path => !IsLink(path)).ToArray();
        ShowPreview(paths);
        return Task.CompletedTask;
    }

    // iOS can assign a new container UUID when an app is updated.
    public string RestoreReceivedFolder(string folder)
    {
        string name = Path.GetFileName(folder);
        return name.StartsWith("Transfer-", StringComparison.Ordinal) && Guid.TryParseExact(name[9..], "N", out _)
            ? Path.Combine(Received, name) : folder;
    }

    public Task ExportReceivedFileAsync(string file)
    {
        string path = ReceivedFile(file);
        using var url = NSUrl.FromFilename(path);
        var picker = new UIDocumentPickerViewController([url], asCopy: true);
        presenter().PresentViewController(picker, true, null);
        return Task.CompletedTask;
    }

    public Task OpenLocalFileAsync(string file, bool reveal, bool received)
    {
        string path = received ? ReceivedFile(file) : Path.GetFullPath(file);
        if (!File.Exists(path) || IsLink(path)) throw new IOException(L.T("文件已移动或删除"));
        if (reveal && received) return OpenFolderAsync(Path.GetDirectoryName(path)!);
        ShowPreview([path]);
        return Task.CompletedTask;
    }

    public Task<Stream> OpenReceivedPreviewAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult<Stream>(Read(ReceivedFile(path)));
    }

    public Task DeleteReceivedAsync(string folder)
    {
        Directory.Delete(BatchFolder(folder, Received), true);
        return Task.CompletedTask;
    }

    public Task DeleteLocalFileAsync(string file)
    {
        File.Delete(ReceivedFile(file));
        return Task.CompletedTask;
    }

    private string ReceivedFile(string file)
    {
        string path = Path.GetFullPath(file);
        BatchFolder(Path.GetDirectoryName(path)!, Received);
        if (!File.Exists(path) || IsLink(path)) throw new IOException(L.T("文件已移动或删除"));
        return path;
    }

    private static string BatchFolder(string folder, string root)
    {
        string path = Path.GetFullPath(folder);
        string name = Path.GetFileName(path);
        if (!name.StartsWith("Transfer-", StringComparison.Ordinal) || !Guid.TryParseExact(name[9..], "N", out _) ||
            Path.GetDirectoryName(path) != root || !Directory.Exists(path) || IsLink(root) || IsLink(path))
            throw new IOException(L.T("接收文件夹已移动或无法读取"));
        return path;
    }

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    private static FileStream Read(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
        FileOptions.Asynchronous | FileOptions.SequentialScan);

    private void ShowPreview(string[] paths)
    {
        if (paths.Length == 0) throw new IOException(L.T("没有可打开的接收文件"));
        var preview = new FilePreview(paths);
        preview.NavigationItem.RightBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Done, (_, _) =>
            preview.DismissViewController(true, null));
        var navigation = new UINavigationController(preview);
        navigation.ModalPresentationStyle = UIModalPresentationStyle.FullScreen;
        presenter().PresentViewController(navigation, true, null);
    }

    private sealed class FilePreview : QLPreviewController
    {
        private readonly FileItems items;
        public FilePreview(string[] paths) { items = new(paths); DataSource = items; }
    }

    private sealed class FileItems(string[] paths) : QLPreviewControllerDataSource
    {
        public override nint PreviewItemCount(QLPreviewController controller) => paths.Length;
        public override IQLPreviewItem GetPreviewItem(QLPreviewController controller, nint index) => new FileItem(paths[(int)index]);
    }

    private sealed class FileItem(string path) : QLPreviewItem
    {
        public override NSUrl PreviewItemUrl { get; } = NSUrl.FromFilename(path);
        public override string PreviewItemTitle => Path.GetFileName(path);
    }
}
