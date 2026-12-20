using LibreHardwareMonitor.Hardware;
using MagicCenterHub.Models;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MagicCenterHub.Services;

/// <summary>
/// 从 LibreHardwareMonitor 读取本轮有效的传感器值。
/// </summary>
internal sealed class LibreHardwareProvider : IDisposable
{
    private const double BytesPerGiB = 1024d * 1024 * 1024;
    private readonly Computer _computer = new();

    public LibreHardwareProvider()
    {
        _computer.Open();
        Enable(() => _computer.IsCpuEnabled = true);
        Enable(() => _computer.IsGpuEnabled = true);
        Enable(() => _computer.IsMemoryEnabled = true);
        Enable(() => _computer.IsBatteryEnabled = true);
        Enable(() => _computer.IsStorageEnabled = true);
        Enable(() => _computer.IsNetworkEnabled = true);
    }

    private static void Enable(Action enable)
    {
        try
        {
            enable();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"硬件初始化失败：{error.Message}");
        }
    }

    public HardwareData Read(int gpuIndex = 0)
    {
        HardwareData data = new()
        {
            IsAcPower = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online
        };
        IList<IHardware> devices = _computer.Hardware;
        IHardware? gpu;
        bool checkNvidiaPowerState = false;
        bool? nvidiaPowerActive = IsNvidiaDisplayActive();

        if (gpuIndex == 1)
        {
            gpu = devices.FirstOrDefault(device => device.HardwareType == HardwareType.GpuNvidia);
            data.GpuName = FormatGpuName(gpu?.Name);
            checkNvidiaPowerState = true;
            if (gpu == null || nvidiaPowerActive == false)
            {
                data.GpuInactive = true;
                gpu = null;
            }
        }
        else
        {
            gpu = devices.FirstOrDefault(device => device.Identifier.ToString().StartsWith("/gpu-intel-integrated/", StringComparison.Ordinal))
                ?? devices.FirstOrDefault(device => device.HardwareType == HardwareType.GpuIntel)
                ?? devices.FirstOrDefault(device => device.HardwareType == HardwareType.GpuAmd)
                ?? devices.FirstOrDefault(device => device.HardwareType == HardwareType.GpuNvidia);
            data.GpuName = FormatGpuName(gpu?.Name);
        }

        double cpuPlatformWatt = 0;
        double cpuPackageWatt = 0;
        double iGpuWatt = 0;
        double dGpuWatt = 0;
        bool hasCpuPlatform = false;
        bool hasCpuPackage = false;
        bool hasIGpuPower = false;
        bool hasDGpuPower = false;

        foreach (IHardware device in devices)
        {
            if (device.HardwareType == HardwareType.Memory && device.Identifier.ToString() != "/ram")
                continue;

            bool isGpu = device.HardwareType is (HardwareType.GpuIntel or HardwareType.GpuNvidia or HardwareType.GpuAmd);
            bool isSelectedGpu = !isGpu || device == gpu;

            if (!isSelectedGpu)
            {
                // 未选中的独显仅在插电且处于 D0 活动状态时读取功率，避免唤醒休眠独显
                bool shouldSamplePowerOnly = data.IsAcPower &&
                                             device.HardwareType == HardwareType.GpuNvidia &&
                                             nvidiaPowerActive == true;
                if (!shouldSamplePowerOnly)
                    continue;
            }

            try
            {
                device.Update();
                if (isSelectedGpu)
                {
                    if (device.HardwareType == HardwareType.Cpu)
                        data.CpuName = FormatCpuName(device.Name);
                    ReadSensors(device.HardwareType, device.Sensors, data);
                }

                // 汇总整机功耗传感器（CPU 平台/封装 + 活动独显；仅在缺少 CPU 功耗时才补充核显功率）
                if (device.HardwareType == HardwareType.Cpu)
                {
                    if (ReadPowerSensor(device.Sensors, "CPU Platform") is double platform && platform >= 0)
                    {
                        cpuPlatformWatt = Math.Max(cpuPlatformWatt, platform);
                        hasCpuPlatform = true;
                    }
                    if (ReadPowerSensor(device.Sensors, "CPU Package") is double package && package >= 0)
                    {
                        cpuPackageWatt = Math.Max(cpuPackageWatt, package);
                        hasCpuPackage = true;
                    }
                }
                else if (device.HardwareType is (HardwareType.GpuNvidia or HardwareType.GpuAmd))
                {
                    if (ReadGpuPower(device.Sensors) is double gpuPower && gpuPower >= 0)
                    {
                        dGpuWatt += gpuPower;
                        hasDGpuPower = true;
                    }
                }
                else if (device.HardwareType == HardwareType.GpuIntel)
                {
                    if (ReadGpuPower(device.Sensors) is double gpuPower && gpuPower >= 0)
                    {
                        iGpuWatt += gpuPower;
                        hasIGpuPower = true;
                    }
                }
            }
            catch (Exception error)
            {
                Trace.TraceWarning($"读取 {device.Name} 失败：{error.Message}");
            }
        }

        if (checkNvidiaPowerState && !data.GpuUsageValid && !data.GpuTempValid && !data.GpuFreqValid)
            data.GpuInactive = true;

        // 优先使用 CPU Platform (PSYS)，否则回退到 CPU Package；若两者都无有效读数（例如未提权），退回核显+独显
        bool usePlatform = hasCpuPlatform && cpuPlatformWatt > 0;
        bool usePackage = hasCpuPackage && cpuPackageWatt > 0;
        if (usePlatform || usePackage || hasDGpuPower || hasIGpuPower)
        {
            double baseCpuWatt = usePlatform ? cpuPlatformWatt : (usePackage ? cpuPackageWatt : 0);
            data.SystemWatt = (usePlatform || usePackage)
                ? baseCpuWatt + dGpuWatt
                : iGpuWatt + dGpuWatt;
            data.SystemPowerValid = true;
        }

        return data;
    }

    private static double? ReadPowerSensor(ISensor[] sensors, string name)
    {
        float? value = sensors.FirstOrDefault(sensor => sensor.SensorType == SensorType.Power && sensor.Name == name)?.Value;
        return value is float number && float.IsFinite(number) ? number : null;
    }

    private static double? ReadGpuPower(ISensor[] sensors)
    {
        return ReadPowerSensor(sensors, "GPU Package")
            ?? ReadPowerSensor(sensors, "GPU Total")
            ?? ReadPowerSensor(sensors, "GPU Power")
            ?? (sensors.FirstOrDefault(sensor => sensor.SensorType == SensorType.Power)?.Value is float value && float.IsFinite(value)
                ? value
                : null);
    }

    /// <summary>
    /// 通过 Windows PnP DEVPKEY_Device_PowerData 查询 NVIDIA 独显电源状态，不发送任何驱动请求以避免强行唤醒独显。
    /// 返回 true 表示处于 D0 活动状态，false 表示处于低功耗/休眠状态，null 表示无法确定。
    /// </summary>
    private static bool? IsNvidiaDisplayActive()
    {
        try
        {
            const string displayClassGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}";
            const uint cmGetIdListFilterClass = 0x00000200;
            const uint cmGetIdListFilterPresent = 0x00000100;
            const uint cmLocateDevNodeNormal = 0;
            const int powerDeviceD0 = 1;

            if (CM_Get_Device_ID_List_SizeW(out uint bufferLen, displayClassGuid,
                    cmGetIdListFilterClass | cmGetIdListFilterPresent) != 0 || bufferLen == 0)
                return null;

            char[] buffer = new char[bufferLen];
            if (CM_Get_Device_ID_ListW(displayClassGuid, buffer, bufferLen,
                    cmGetIdListFilterClass | cmGetIdListFilterPresent) != 0)
                return null;

            DevPropKey powerDataKey = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 32);
            bool foundNvidia = false;
            bool anyActive = false;

            string[] deviceIds = new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            foreach (string deviceId in deviceIds)
            {
                if (!deviceId.StartsWith(@"PCI\VEN_10DE", StringComparison.OrdinalIgnoreCase))
                    continue;

                foundNvidia = true;
                if (CM_Locate_DevNodeW(out uint devInst, deviceId, cmLocateDevNodeNormal) != 0)
                    continue;

                uint dataSize = 64;
                byte[] powerData = new byte[dataSize];
                if (CM_Get_DevNode_PropertyW(devInst, ref powerDataKey, out uint propType, powerData, ref dataSize, 0) == 0 &&
                    dataSize >= 8)
                {
                    // CM_POWER_DATA.PD_MostRecentPowerState 位于偏移 4（紧跟 PD_Size）
                    int powerState = BitConverter.ToInt32(powerData, 4);
                    if (powerState == powerDeviceD0)
                        anyActive = true;
                }
                else
                {
                    return null;
                }
            }

            return foundNvidia ? anyActive : false;
        }
        catch
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey(Guid fmtid, uint pid)
    {
        public Guid FmtId = fmtid;
        public uint Pid = pid;
    }

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_ID_List_SizeW(out uint pulLen, string pszFilter, uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_ID_ListW(string pszFilter, [Out] char[] buffer, uint bufferLen, uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_DevNode_PropertyW(uint dnDevInst, ref DevPropKey propertyKey,
        out uint propertyType, [Out] byte[] propertyBuffer, ref uint propertyBufferSize, uint ulFlags);

    private static void ReadSensors(HardwareType type, ISensor[] sensors, HardwareData data)
    {
        // 悬浮窗只读取当前值，每轮也检查新出现的传感器。
        foreach (ISensor sensor in sensors)
        {
            if (sensor.ValuesTimeWindow != TimeSpan.Zero)
                sensor.ValuesTimeWindow = TimeSpan.Zero;
        }

        double? Value(SensorType kind, string name)
        {
            float? value = sensors.FirstOrDefault(sensor => sensor.SensorType == kind && sensor.Name == name)?.Value;

            return value is float number && float.IsFinite(number) ? number : null;
        }

        switch (type)
        {
            case HardwareType.Cpu:
                if (Value(SensorType.Load, "CPU Total") is double usage)
                {
                    data.CpuUsage = Math.Clamp(usage, 0, 100);
                    data.CpuUsageValid = true;
                }
                if ((Value(SensorType.Temperature, "CPU Package") ?? Value(SensorType.Temperature, "Core (Tctl/Tdie)")) is double cpuTemp)
                {
                    data.CpuTemp = cpuTemp;
                    data.CpuTempValid = true;
                }
                foreach (ISensor sensor in sensors)
                {
                    if (sensor.SensorType == SensorType.Clock && sensor.Name.Contains("Core #", StringComparison.Ordinal)
                        && sensor.Value is float frequency && float.IsFinite(frequency))
                        data.CpuFreqMHz = Math.Max(data.CpuFreqMHz, frequency);
                }
                data.CpuFreqValid = data.CpuFreqMHz > 0;
                break;

            case HardwareType.GpuIntel:
            case HardwareType.GpuAmd:
            case HardwareType.GpuNvidia:
                foreach (ISensor sensor in sensors)
                {
                    if (sensor.SensorType != SensorType.Load || sensor.Value is not float load || !float.IsFinite(load))
                        continue;
                    if (sensor.Name != "GPU Core" && !sensor.Name.StartsWith("D3D ", StringComparison.Ordinal))
                        continue;

                    data.GpuUsage = Math.Max(data.GpuUsage, Math.Clamp(load, 0, 100));
                    data.GpuUsageValid = true;
                }
                if (Value(SensorType.Temperature, "GPU Core") is double gpuTemp)
                {
                    data.GpuTemp = gpuTemp;
                    data.GpuTempValid = true;
                }
                if (Value(SensorType.Clock, "GPU Core") is double clock && clock > 0)
                {
                    data.GpuFreqMHz = clock;
                    data.GpuFreqValid = true;
                }
                break;

            case HardwareType.Memory:
                if (Value(SensorType.Data, "Memory Used") is double used &&
                    Value(SensorType.Data, "Memory Available") is double available && used + available > 0)
                {
                    data.MemoryUsedGB = used / BytesPerGiB;
                    data.MemoryTotalGB = (used + available) / BytesPerGiB;
                    data.MemoryValid = true;
                }
                break;

            case HardwareType.Battery:
                if (sensors.FirstOrDefault(sensor => sensor.SensorType == SensorType.Power && sensor.Index == 0)?.Value is float watts && float.IsFinite(watts))
                {
                    data.BatteryWatt += Math.Abs(watts);
                    data.BatteryValid = true;
                }
                break;

            case HardwareType.Storage:
                if (Value(SensorType.Throughput, "Read Rate") is double read && read >= 0 &&
                    Value(SensorType.Throughput, "Write Rate") is double write && write >= 0)
                {
                    data.DiskReadBps += read;
                    data.DiskWriteBps += write;
                    data.DiskValid = true;
                }
                break;

            case HardwareType.Network:
                if (Value(SensorType.Throughput, "Upload Speed") is double up && up >= 0 &&
                    Value(SensorType.Throughput, "Download Speed") is double down && down >= 0)
                {
                    data.NetUpBps = Math.Max(data.NetUpBps, up);
                    data.NetDownBps = Math.Max(data.NetDownBps, down);
                    data.NetValid = true;
                }
                break;
        }
    }

    private static string FormatCpuName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return string.Empty;

        string name = rawName
            .Replace("(R)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();

        while (name.Contains("  ", StringComparison.Ordinal))
            name = name.Replace("  ", " ", StringComparison.Ordinal);

        return name;
    }

    private static string FormatGpuName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return string.Empty;

        string name = rawName
            .Replace("(R)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();

        if (name.EndsWith(" GPU", StringComparison.OrdinalIgnoreCase))
            name = name[..^4].TrimEnd();

        while (name.Contains("  ", StringComparison.Ordinal))
            name = name.Replace("  ", " ", StringComparison.Ordinal);

        return name;
    }

    public void Dispose() => _computer.Close();
}