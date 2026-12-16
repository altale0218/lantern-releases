using L = Lantern.Core.UiText;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

namespace Lantern.AppLogic;

public sealed partial class AppController
{
    private sealed record DiagnosticEvent(string Time, string Direction, string Stage, string Error, int Code, string? Task, long Completed);
    private sealed record DiagnosticOptions(string Endpoint = "", bool Automatic = false);
    private static readonly HttpClient DiagnosticHttp = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };
    private readonly object diagnosticGate = new();
    private readonly SemaphoreSlim diagnosticUpload = new(1);
    private readonly Queue<DiagnosticEvent> diagnosticEvents = new();
    private DiagnosticOptions diagnosticOptions = new();
    private DateTimeOffset nextAutomaticReport;

    private string DiagnosticPath(string name) => Path.Combine(host.DataDirectory, name);

    private T? ReadDiagnosticFile<T>(string name) where T : class
    {
        try
        {
            var file = new FileInfo(DiagnosticPath(name));
            return file.Exists && file.Length <= 24 * 1024
                ? JsonSerializer.Deserialize<T>(File.ReadAllText(file.FullName), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private void WriteDiagnosticFile<T>(string name, T value)
    {
        string path = DiagnosticPath(name);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Json));
        File.Move(path + ".tmp", path, true);
    }

    private static bool ValidDiagnosticEndpoint(string value) =>
        value.Length <= 400 && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 &&
        uri.Fragment.Length == 0 && uri.Query.Length == 0 &&
        uri.AbsolutePath.EndsWith("/reports", StringComparison.Ordinal);

    private void InitializeDiagnostics()
    {
        var saved = ReadDiagnosticFile<DiagnosticOptions>("diagnostic-settings.json");
        if (saved is not null && ValidDiagnosticEndpoint(saved.Endpoint ?? "")) diagnosticOptions = saved;
        foreach (var entry in (ReadDiagnosticFile<DiagnosticEvent[]>("transfer-diagnostics.json") ?? []).TakeLast(64))
            diagnosticEvents.Enqueue(entry);
    }

    private object GetDiagnostics()
    {
        lock (diagnosticGate)
            return new { ok = true, endpoint = diagnosticOptions.Endpoint, automatic = diagnosticOptions.Automatic, entries = diagnosticEvents.ToArray() };
    }

    private object SetDiagnostics(string endpoint, bool automatic)
    {
        endpoint = endpoint.Trim();
        if ((endpoint.Length > 0 || automatic) && !ValidDiagnosticEndpoint(endpoint))
            throw new IOException(L.T("请输入以 /reports 结尾的 HTTPS 日志接收地址"));
        lock (diagnosticGate)
        {
            var updated = new DiagnosticOptions(endpoint, automatic);
            WriteDiagnosticFile("diagnostic-settings.json", updated);
            diagnosticOptions = updated;
        }
        return new { ok = true, message = L.T("诊断设置已保存") };
    }

    private void RecordTransferFailure(string direction, string stage, Exception error, UiTask? task)
    {
        if (error is OperationCanceledException) return;
        var socket = error as SocketException ?? error.InnerException as SocketException;
        lock (diagnosticGate)
        {
            if (diagnosticEvents.Count == 64) diagnosticEvents.Dequeue();
            diagnosticEvents.Enqueue(new(DateTimeOffset.UtcNow.ToString("O"), direction, stage,
                error.GetType().Name, socket?.ErrorCode ?? error.HResult, task?.Id, task?.Completed ?? 0));
            try { WriteDiagnosticFile("transfer-diagnostics.json", diagnosticEvents.ToArray()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (!diagnosticOptions.Automatic || DateTimeOffset.UtcNow < nextAutomaticReport) return;
            nextAutomaticReport = DateTimeOffset.UtcNow.AddMinutes(15);
        }
        _ = Task.Run(async () => await UploadDiagnosticsAsync(automatic: true));
    }

    private async Task<object> UploadDiagnosticsAsync(bool automatic = false)
    {
        if (!diagnosticUpload.Wait(0)) return new { ok = false, message = L.T("正在上传日志") };
        try
        {
            DiagnosticOptions options;
            DiagnosticEvent[] entries;
            lock (diagnosticGate) { options = diagnosticOptions; entries = diagnosticEvents.ToArray(); }
            if (automatic && !options.Automatic) return new { ok = false };
            if (!ValidDiagnosticEndpoint(options.Endpoint) || entries.Length == 0)
                return new { ok = false, message = L.T("请先配置接收地址，并确认有可上传的传输日志") };
            var id = Guid.NewGuid().ToString("N");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(life.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var request = new HttpRequestMessage(HttpMethod.Post, options.Endpoint)
            {
                Content = JsonContent.Create(new { id, version = AppRelease.Version, platform = host.Platform, entries }, options: Json)
            };
            using var response = await DiagnosticHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode != HttpStatusCode.Created)
                return new { ok = false, message = L.T("服务器没有接收日志，可稍后重试") };
            return new { ok = true, message = L.T("日志已上传，报告编号 ") + id };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        { return new { ok = false, message = L.T("日志上传失败，日志仍在本机") }; }
        finally { diagnosticUpload.Release(); }
    }
}
