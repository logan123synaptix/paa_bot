namespace SimplePLC.Application.Logic.Compilation;

using SimplePLC.Protocol.Constants;

/// <summary>
/// Single Source of Truth capacity validator for Option A unified Outbound communication slots
/// (MQTT_PUB + HTTP_CLIENT &lt;= 16) and MQTT_SUB slots (&lt;= 8).
/// </summary>
public static class CommunicationCapacityPolicy
{
    /// <summary>Diagnostic error code emitted when total Outbound slots exceed 16.</summary>
    public const string ErrOutboundCapacityExceeded = "SPLC-COMP-COMM-OUTBOUND-LIMIT";

    /// <summary>Diagnostic error code emitted when MQTT_SUB slots exceed 8.</summary>
    public const string ErrMqttSubCapacityExceeded = "SPLC-COMP-COMM-SUB-LIMIT";

    /// <summary>
    /// Validates communication block counts against MCU hardware limits and emits structured
    /// <see cref="CompileDiagnostic"/> errors when exceeded.
    /// </summary>
    /// <param name="mqttPubCount">Number of MQTT_PUB blocks.</param>
    /// <param name="httpClientCount">Number of HTTP_CLIENT blocks.</param>
    /// <param name="mqttSubCount">Number of MQTT_SUB blocks.</param>
    /// <param name="diagnostics">Optional diagnostic list to append errors to.</param>
    /// <returns><c>true</c> if all counts are within capacity; otherwise <c>false</c>.</returns>
    public static bool Validate(
        int mqttPubCount,
        int httpClientCount,
        int mqttSubCount,
        ICollection<CompileDiagnostic>? diagnostics = null,
        int maxOutboundSlots = ModbusRegisterMap.MqttMaxBlocks,
        int maxSubBlocks = ModbusRegisterMap.MqttSubscribeMaxBlocks)
    {
        bool valid = true;
        int totalOutbound = mqttPubCount + httpClientCount;
        if (totalOutbound > maxOutboundSlots)
        {
            diagnostics?.Add(new CompileDiagnostic(
                ErrOutboundCapacityExceeded,
                DiagnosticSeverity.Error,
                $"Total Outbound blocks (MQTT_PUB={mqttPubCount} + HTTP_CLIENT={httpClientCount} = {totalOutbound}) exceeds MCU limit of {maxOutboundSlots} shared slots (0x2000..0x33FF)."));
            valid = false;
        }

        if (mqttSubCount > maxSubBlocks)
        {
            diagnostics?.Add(new CompileDiagnostic(
                ErrMqttSubCapacityExceeded,
                DiagnosticSeverity.Error,
                $"Total MQTT_SUB blocks ({mqttSubCount}) exceeds MCU limit of {maxSubBlocks} slots (0x3400..0x37FF)."));
            valid = false;
        }

        return valid;
    }
}
