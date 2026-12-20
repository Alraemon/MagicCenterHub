# Antigravity Hook 调用脚本
# 功能：从 stdin 读取 Antigravity hooks.json 事件载荷，并转发到 MagicCenterHub 命名管道
# 管道：\\.\pipe\ClaudeCodeMagicCenterHub
# 输出：始终在 stdout 返回合法的空 JSON 对象 {}，确保不阻塞 Antigravity 执行循环
# 可选参数：-EnableLog 开启调试日志（输出到 %TEMP%\magichub-agy-hook.log）

param(
    [switch]$EnableLog
)

$ErrorActionPreference = 'SilentlyContinue'
$pipeName = 'ClaudeCodeMagicCenterHub'
$logPath = if ($EnableLog) { Join-Path $env:TEMP 'magichub-agy-hook.log' } else { $null }

function Write-DiagLog {
    param([string]$Text)
    if ($null -eq $logPath) { return }
    try {
        $ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff'
        Add-Content -Path $logPath -Value "[$ts] [pid=$PID] $Text" -Encoding UTF8
    } catch {}
}

try {
    # 显式使用 UTF-8 读取 stdin，避免 Windows PowerShell 5.1 默认代码页导致中文载荷解析失败
    [Console]::InputEncoding = [System.Text.Encoding]::UTF8
    $rawInput = [Console]::In.ReadToEnd()

    if (-not [string]::IsNullOrWhiteSpace($rawInput)) {
        $payload = $rawInput | ConvertFrom-Json

        $eventName = [string]$payload.hookEventName
        $toolName = if ($null -ne $payload.toolCall) { [string]$payload.toolCall.name } else { '' }
        $errorText = [string]$payload.error
        $terminationReason = [string]$payload.terminationReason
        $invocationNum = if ($null -ne $payload.PSObject.Properties['invocationNum']) { [int]$payload.invocationNum } else { -1 }

        $message = @{
            agent             = 'antigravity'
            event             = $eventName
            toolName          = $toolName
            error             = $errorText
            terminationReason = $terminationReason
            invocationNum     = $invocationNum
        } | ConvertTo-Json -Compress

        Write-DiagLog "RECV event=$eventName tool=$toolName inv=$invocationNum err=[$errorText] term=[$terminationReason]"

        # 先检查命名管道是否存在，避免 MagicCenterHub 未运行时每次 hook 阻塞等待超时
        $pipePath = "\\.\pipe\$pipeName"
        if ([System.IO.File]::Exists($pipePath) -or [System.IO.Directory]::GetFiles('\\.\pipe\') -contains $pipePath) {
            $pipe = New-Object System.IO.Pipes.NamedPipeClientStream('.', $pipeName, [System.IO.Pipes.PipeDirection]::Out)
            try {
                $pipe.Connect(200)
                $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
                $writer = New-Object System.IO.StreamWriter($pipe, $utf8NoBom)
                $writer.WriteLine($message)
                $writer.Flush()
                $writer.Dispose()
                Write-DiagLog "PIPE_OK event=$eventName tool=$toolName"
            } finally {
                $pipe.Dispose()
            }
        } else {
            Write-DiagLog "PIPE_MISSING event=$eventName tool=$toolName"
        }
    }
} catch {
    Write-DiagLog "ERROR $($_.Exception.GetType().FullName): $($_.Exception.Message)"
}

Write-Output '{}'
exit 0
