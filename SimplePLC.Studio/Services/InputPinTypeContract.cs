using System;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;

namespace SimplePLC.Studio.Services;

/// <summary>
/// Ràng buộc kiểu dữ liệu yêu cầu tại một chân nhận tín hiệu (Input Connector) trên khối đích.
/// </summary>
public enum PinTypeRequirement
{
    /// <summary>Chấp nhận cả BOOL lẫn Thanh ghi số (INT32 / REAL).</summary>
    Any = 0,

    /// <summary>Chỉ chấp nhận tín hiệu rời rạc 1-bit (BOOL / Digital).</summary>
    BoolOnly = 1,

    /// <summary>Chỉ chấp nhận tín hiệu thanh ghi số (INT16 / INT32 / REAL).</summary>
    RegisterOnly = 2
}

/// <summary>
/// Hợp đồng kiểu dữ liệu duy nhất (Single Source of Truth) cho dây nối từ khối Input tới các chân đích.
/// Dùng chung cho UI Tag Filter, Connection-Time Guard và RuleCompiler.
/// </summary>
public static class InputPinTypeContract
{
    /// <summary>
    /// Xác định yêu cầu kiểu dữ liệu của một chân nhận (target connector) trên khối đích.
    /// </summary>
    /// <param name="targetConnector">Chân cắm đích của dây nối.</param>
    /// <returns>Kiểu dữ liệu yêu cầu tại chân đích đó.</returns>
    public static PinTypeRequirement GetRequirement(ConnectorViewModel? targetConnector)
    {
        if (targetConnector?.Node == null)
        {
            return PinTypeRequirement.Any;
        }

        switch (targetConnector.Node)
        {
            case ModbusWriteNodeViewModel mbWrite:
            {
                bool isTrigPin = targetConnector == mbWrite.TrigConnector ||
                                 string.Equals(targetConnector.Title, "Trig", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(targetConnector.Title, "EN", StringComparison.OrdinalIgnoreCase);
                if (isTrigPin)
                {
                    return PinTypeRequirement.BoolOnly;
                }

                bool isChannelIndexedPin = targetConnector == mbWrite.ChannelConnector ||
                                           targetConnector == mbWrite.CommandConnector ||
                                           targetConnector == mbWrite.ParamConnector ||
                                           string.Equals(targetConnector.Title, "Channel", StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(targetConnector.Title, "Command", StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(targetConnector.Title, "Param", StringComparison.OrdinalIgnoreCase);
                if (isChannelIndexedPin)
                {
                    return PinTypeRequirement.RegisterOnly;
                }

                bool isBitFc = mbWrite.FunctionCode is ModbusMasterWriteFunctionCode.WriteSingleCoil
                    or ModbusMasterWriteFunctionCode.WriteMultipleCoils;
                return isBitFc ? PinTypeRequirement.BoolOnly : PinTypeRequirement.RegisterOnly;
            }

            case GuardNodeViewModel:
            case TimerNodeViewModel:
            case CounterNodeViewModel:
            case ActionNodeViewModel:
            case ModbusReadNodeViewModel:
                return PinTypeRequirement.BoolOnly;

            case TriggerNodeViewModel trig:
                return (trig.HasComparison || trig.TriggerType == TriggerType.INTERVAL)
                    ? PinTypeRequirement.Any
                    : PinTypeRequirement.BoolOnly;

            case ScaleNodeViewModel:
            case MathNodeViewModel:
                return PinTypeRequirement.RegisterOnly;

            case MqttPublishNodeViewModel mqtt:
            {
                bool isTrigPin = targetConnector == mqtt.TriggerConnector ||
                                 string.Equals(targetConnector.Title, "Trig", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(targetConnector.Title, "EN", StringComparison.OrdinalIgnoreCase);
                return isTrigPin ? PinTypeRequirement.BoolOnly : PinTypeRequirement.Any;
            }

            case HttpClientNodeViewModel http:
            {
                bool isTrigPin = targetConnector == http.TrigConnector ||
                                 string.Equals(targetConnector.Title, "Trig", StringComparison.OrdinalIgnoreCase);
                return isTrigPin ? PinTypeRequirement.BoolOnly : PinTypeRequirement.Any;
            }

            case TcpClientNodeViewModel tcp:
            {
                bool isTrigPin = targetConnector == tcp.TrigConnector ||
                                 string.Equals(targetConnector.Title, "Trig", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(targetConnector.Title, "Send", StringComparison.OrdinalIgnoreCase);
                return isTrigPin ? PinTypeRequirement.BoolOnly : PinTypeRequirement.Any;
            }

            case DirectWriteNodeViewModel dw:
            {
                if (targetConnector == dw.TrigConnector ||
                    string.Equals(targetConnector.Title, "Trig", StringComparison.OrdinalIgnoreCase) ||
                    (targetConnector == dw.ParamConnector &&
                     string.Equals(targetConnector.Title, "En", StringComparison.OrdinalIgnoreCase)))
                {
                    return PinTypeRequirement.BoolOnly;
                }

                if (dw.Mode == DirectWriteMode.DigitalOutput && targetConnector == dw.ChannelConnector)
                {
                    return PinTypeRequirement.BoolOnly;
                }

                return PinTypeRequirement.RegisterOnly;
            }

            default:
                return PinTypeRequirement.Any;
        }
    }

    /// <summary>
    /// Kiểm tra Tag nguồn có tương thích với yêu cầu kiểu dữ liệu của chân đích hay không.
    /// </summary>
    /// <param name="tag">Tag nguồn cần kiểm tra (nếu null hoặc None thì coi là chưa chọn Tag).</param>
    /// <param name="requirement">Yêu cầu kiểu dữ liệu tại chân đích.</param>
    /// <returns><c>true</c> nếu tương thích hoặc chưa chọn Tag; <c>false</c> nếu sai kiểu dữ liệu.</returns>
    public static bool IsTagCompatible(TagModel? tag, PinTypeRequirement requirement)
    {
        if (tag == null || tag.Kind == TagKind.None || requirement == PinTypeRequirement.Any)
        {
            return true;
        }

        bool isBool = tag.IsDigital || tag.DataType == TagDataType.Boolean;
        return requirement switch
        {
            PinTypeRequirement.BoolOnly => isBool,
            PinTypeRequirement.RegisterOnly => !isBool,
            _ => true
        };
    }

    /// <summary>
    /// Trả về nhãn mô tả ngắn gọn kiểu dữ liệu yêu cầu phục vụ thông báo lỗi / cảnh báo.
    /// </summary>
    /// <param name="requirement">Yêu cầu kiểu dữ liệu.</param>
    /// <param name="isVietnamese">Hiển thị tiếng Việt nếu <c>true</c>.</param>
    /// <returns>Chuỗi mô tả kiểu dữ liệu.</returns>
    public static string GetRequirementLabel(PinTypeRequirement requirement, bool isVietnamese)
    {
        return requirement switch
        {
            PinTypeRequirement.BoolOnly => "BOOL",
            PinTypeRequirement.RegisterOnly => isVietnamese ? "Thanh ghi (INT/REAL)" : "Register (INT/REAL)",
            _ => "ANY"
        };
    }
}
