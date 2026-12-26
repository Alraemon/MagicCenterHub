using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace MagicCenterHub.Services;

/// <summary>
/// 命名管道 hook 消息模型（当前支持 Antigravity，预留其他 Agent 扩展）
/// </summary>
public class HookMessage
{
    /// <summary>
    /// LED 灯效模式编号（0-19）；为 -1 表示未直接指定
    /// </summary>
    public int LedMode { get; set; } = -1;

    /// <summary>
    /// 是否显式携带了 ledMode 字段
    /// </summary>
    public bool HasLedMode { get; set; }

    /// <summary>
    /// 来源 Agent（如 "antigravity"，预留后续扩展；为空时兼容旧协议不过滤）
    /// </summary>
    public string? Agent { get; set; }

    /// <summary>
    /// 生命周期事件名（如 Antigravity 的 "SessionStart"、"PreInvocation"、"PreToolUse"、"PostToolUse"、"PostInvocation"、"Stop"）
    /// </summary>
    public string? Event { get; set; }

    /// <summary>
    /// 工具名称（用于 PreToolUse / PostToolUse）
    /// </summary>
    public string? ToolName { get; set; }

    /// <summary>
    /// 错误信息（非空表示工具或回合出错）
    /// </summary>
    public string? Error { get; set; }

    /// <summary>
    /// 终止原因（用于 Stop 事件，如 "NO_TOOL_CALL"、"ERROR"、"USER_CANCELED"）
    /// </summary>
    public string? TerminationReason { get; set; }

    /// <summary>
    /// 当前回合内的模型调用序号（用于 PreInvocation / PostInvocation，0 表示新消息回合开始；-1 表示未提供）
    /// </summary>
    public int InvocationNum { get; set; } = -1;
}

/// <summary>
/// 命名管道监听服务，接收 Agent hook 消息
/// </summary>
public class NamedPipeListenerService : IDisposable
{
    // 保留既有管道名称以兼容现有 hook 脚本
    private const string PipeName = "ClaudeCodeMagicCenterHub";
    private CancellationTokenSource? _cts;
    private bool _isRunning;

    /// <summary>
    /// 收到 hook 消息时触发
    /// </summary>
    public event Action<HookMessage>? HookMessageReceived;

    /// <summary>
    /// 启动管道监听
    /// </summary>
    public void Start()
    {
        if (_isRunning)
            return;

        _isRunning = true;
        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        _ = Task.Run(() => ListenLoop(token));
    }

    /// <summary>
    /// 停止管道监听
    /// </summary>
    public void Stop()
    {
        if (!_isRunning)
            return;

        _isRunning = false;
        CancellationTokenSource? cts = _cts;
        _cts = null;
        if (cts != null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private async Task ListenLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // 设置管道安全属性，允许所有用户连接
                PipeSecurity pipeSecurity = new PipeSecurity();
                pipeSecurity.AddAccessRule(new PipeAccessRule(
                    new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                    PipeAccessRights.ReadWrite,
                    AccessControlType.Allow));

                await using NamedPipeServerStream server = NamedPipeServerStreamAcl.Create(
                    PipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    0, 0, pipeSecurity);

                await server.WaitForConnectionAsync(ct);

                using StreamReader reader = new StreamReader(server, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
                string? line = await reader.ReadLineAsync(ct);

                if (!string.IsNullOrWhiteSpace(line))
                    ParseMessage(line);

                // 断开连接，准备接受下一个请求
                server.Disconnect();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception error) // 管道异常，记录并短暂等待后重试
            {
                Trace.TraceWarning($"命名管道监听异常：{error.Message}");
                try
                {
                    await Task.Delay(1000, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private void ParseMessage(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json.TrimStart('\uFEFF'));
            JsonElement root = document.RootElement;
            bool hasLedMode = root.TryGetProperty("ledMode", out JsonElement modeElement) &&
                              modeElement.TryGetInt32(out int parsedLedMode);
            int ledMode = hasLedMode ? modeElement.GetInt32() : -1;

            static string? ReadString(JsonElement element, string name) =>
                element.TryGetProperty(name, out JsonElement prop) && prop.ValueKind == JsonValueKind.String
                    ? prop.GetString()
                    : null;

            int invocationNum = root.TryGetProperty("invocationNum", out JsonElement invElement) &&
                                invElement.TryGetInt32(out int parsedInvNum)
                ? parsedInvNum
                : -1;

            HookMessage msg = new HookMessage
            {
                LedMode = ledMode,
                HasLedMode = hasLedMode,
                Agent = ReadString(root, "agent"),
                Event = ReadString(root, "event"),
                ToolName = ReadString(root, "toolName"),
                Error = ReadString(root, "error"),
                TerminationReason = ReadString(root, "terminationReason"),
                InvocationNum = invocationNum
            };

            HookMessageReceived?.Invoke(msg);
        }
        catch (Exception error) // JSON 解析失败，记录并忽略
        {
            Trace.TraceWarning($"hook 消息解析失败：{error.Message}");
        }
    }

    /// <summary>
    /// 停止监听并释放资源
    /// </summary>
    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }
}
