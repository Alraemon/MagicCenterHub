using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace MagicCenterHub.Services;

/// <summary>
/// 开机自启服务：通过 Windows 计划任务（最高权限）启动，解决 requireAdministrator
/// 在注册表 Run 键中被 UAC 静默拦截的问题。
/// </summary>
public static class StartupService
{
    private const string TaskName = "MagicCenterHub";
    private const string LegacyRegRunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const int ProcessTimeoutMs = 5000;

    /// <summary>
    /// 查询当前是否已注册开机自启计划任务。
    /// </summary>
    public static bool IsEnabled()
    {
        (int exitCode, _) = RunSchtasks($"/Query /TN \"{TaskName}\"");
        return exitCode == 0;
    }

    /// <summary>
    /// 启用或禁用开机自启，并清理旧的注册表 Run 键记录。
    /// </summary>
    public static bool SetEnabled(bool enabled)
    {
        return enabled ? Register() : Unregister();
    }

    /// <summary>
    /// 注册当前用户登录时以最高权限静默运行的计划任务。
    /// </summary>
    public static bool Register(string? exePath = null)
    {
        try
        {
            exePath ??= Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(exePath))
                return false;

            exePath = Path.GetFullPath(exePath);
            string workingDir = Path.GetDirectoryName(exePath) ?? string.Empty;
            string userId = WindowsIdentity.GetCurrent().Name;

            string xml = BuildTaskXml(userId, exePath, workingDir);
            string tempXmlPath = Path.Combine(Path.GetTempPath(), $"MagicCenterHub-task-{Guid.NewGuid():N}.xml");
            try
            {
                // Task Scheduler 导入 XML 使用 UTF-16LE（带 BOM）最兼容中文用户名与路径。
                File.WriteAllText(tempXmlPath, xml, Encoding.Unicode);
                (int exitCode, string error) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F");
                if (exitCode != 0)
                {
                    Trace.TraceWarning($"注册开机自启计划任务失败（exit={exitCode}）：{error}");
                    return false;
                }

                RemoveLegacyRunEntry();
                return true;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempXmlPath))
                        File.Delete(tempXmlPath);
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"注册开机自启计划任务异常：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 删除开机自启计划任务，并清理旧的注册表 Run 键记录。
    /// </summary>
    public static bool Unregister()
    {
        try
        {
            RemoveLegacyRunEntry();
            if (!IsEnabled())
                return true;

            (int exitCode, string error) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            if (exitCode != 0)
            {
                Trace.TraceWarning($"删除开机自启计划任务失败（exit={exitCode}）：{error}");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"删除开机自启计划任务异常：{ex.Message}");
            return false;
        }
    }

    private static string BuildTaskXml(string userId, string exePath, string workingDir)
    {
        string escapedUser = SecurityElement.Escape(userId) ?? string.Empty;
        string escapedExe = SecurityElement.Escape(exePath) ?? string.Empty;
        string escapedWorkDir = SecurityElement.Escape(workingDir) ?? string.Empty;

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>MagicCenterHub 系统监控悬浮窗开机自启任务</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{escapedUser}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{escapedUser}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{escapedExe}</Command>
                  <WorkingDirectory>{escapedWorkDir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static void RemoveLegacyRunEntry()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(LegacyRegRunKey, true);
            key?.DeleteValue(TaskName, false);
        }
        catch { }
    }

    private static (int ExitCode, string Error) RunSchtasks(string arguments)
    {
        try
        {
            string schtasksPath = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            ProcessStartInfo startInfo = new()
            {
                FileName = schtasksPath,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using Process? process = Process.Start(startInfo);
            if (process == null)
                return (-1, "无法启动 schtasks.exe");

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(ProcessTimeoutMs))
            {
                try { process.Kill(true); } catch { }
                return (-1, "schtasks.exe 执行超时");
            }

            Task.WaitAll([stdoutTask, stderrTask], 1000);
            string stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result.Trim() : string.Empty;
            string stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result.Trim() : string.Empty;
            return (process.ExitCode, string.IsNullOrEmpty(stderr) ? stdout : stderr);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
