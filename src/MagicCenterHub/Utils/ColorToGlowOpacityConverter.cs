using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace MagicCenterHub.Utils;

/// <summary>
/// 根据 LED 颜色亮度计算辉光、高光与灯芯的不透明度；熄灭（接近黑色或全透明）时返回 0。
/// </summary>
public class ColorToGlowOpacityConverter : IValueConverter
{
    private const byte OffThreshold = 12;

    /// <summary>
    /// 将 LED 颜色转换为 [0, 1] 范围的不透明度，可选 ConverterParameter 作为最大不透明度系数。
    /// 使用非线性响应曲线，使 RGB 峰值较低的灯效色（如 192）在点亮时也能呈现饱满亮度。
    /// </summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not Color color || color.A == 0)
            return 0.0;

        byte peak = Math.Max(color.R, Math.Max(color.G, color.B));
        if (peak <= OffThreshold)
            return 0.0;

        double normalized = (peak - OffThreshold) / (255.0 - OffThreshold);
        double boosted = Math.Min(1.0, Math.Pow(normalized, 0.45) * 1.12);
        double scale = 1.0;
        if (parameter is string paramStr &&
            double.TryParse(paramStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            scale = parsed;

        return Math.Clamp(boosted * scale, 0.0, 1.0);
    }

    /// <summary>
    /// 反向转换（未实现）
    /// </summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
