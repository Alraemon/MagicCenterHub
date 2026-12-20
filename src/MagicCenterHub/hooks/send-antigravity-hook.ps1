# Antigravity Hook 调用脚本
# 功能：从 stdin 读取 Antigravity hooks.json 事件载荷，并转发到 MagicCenterHub 命名管道
# 管道：\\.\pipe\ClaudeCodeMagicCenterHub
# 输出：始终在 stdout 返回合法的空 JSON 对象 {}，确保不阻塞 Antigravity 执行循环

$ErrorActionPreference = 'SilentlyContinue'
$pipeName = 'ClaudeCodeMagicCenterHub'

try {
    $rawInput = [Console]::In.ReadToEnd()
    if (-not [string]::IsNullOrWhiteSpace($rawInput)) {
        $payload = $rawInput | ConvertFrom-Json

        $eventName = [string]$payload.hookEventName
        $toolName = if ($null -ne $payload.toolCall) { [string]$payload.toolCall.name } else { '' }
        $errorText = [string]$payload.error
        $terminationReason = [string]$payload.terminationReason

        $message = @{
            agent             = 'antigravity'
            event             = $eventName
            toolName          = $toolName
            error             = $errorText
            terminationReason = $terminationReason
        } | ConvertTo-Json -Compress

        $pipe = New-Object System.IO.Pipes.NamedPipeClientStream('.', $pipeName, [System.IO.Pipes.PipeDirection]::Out)
        $pipe.Connect(1000)
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        $writer = New-Object System.IO.StreamWriter($pipe, $utf8NoBom)
        $writer.WriteLine($message)
        $writer.Flush()
        $writer.Dispose()
        $pipe.Dispose()
    }
} catch {
    # 静默失败（fail-open），避免影响 Antigravity 正常执行
}

Write-Output '{}'
exit 0
