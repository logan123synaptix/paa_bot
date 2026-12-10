namespace SimplePLC.Studio.Models;

/// <summary>Represents the physical or simulated connection state of the PLC target.</summary>
public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Simulator
}

/// <summary>Represents the compilation state of the active Logic Canvas graph.</summary>
public enum CompileState
{
    NotCompiled,
    Stale,
    Valid,
    Invalid
}

/// <summary>Represents the deployment pipeline state when flashing rules and configs to the MCU.</summary>
public enum DeployState
{
    Idle,
    Preparing,
    Staging,
    ReadyToCommit,
    Applying,
    Success,
    Failed,
    Unknown
}

/// <summary>Identifies whether runtime telemetry originates from the simulator or a live device.</summary>
public enum RuntimeSource
{
    Simulator,
    LiveDevice
}

/// <summary>Severity level for compiler and runtime diagnostics.</summary>
public enum DiagnosticSeverity
{
    Info,
    Warning,
    Error
}

/// <summary>Represents a compiler or authoring diagnostic message optionally bound to a node and pin.</summary>
public sealed record Diagnostic(
    DiagnosticSeverity Severity,
    string Message,
    int? RuleIndex = null,
    string? NodeId = null,
    string? FieldName = null,
    IReadOnlyList<string>? RelatedNodeIds = null,
    bool IsHardAuthoringError = false);

/// <summary>Represents metadata for an active device or simulator session.</summary>
public sealed record DeviceSession(
    string Port,
    ConnectionState State,
    uint? FirmwareVersion = null,
    ushort? ProtocolVersion = null,
    ushort? RuleFormatVersion = null,
    ushort? DeviceProfile = null,
    uint? ActiveConfigVersion = null)
{
    public bool IsCompatible => State == ConnectionState.Connected
        && (ProtocolVersion == 1 || ProtocolVersion == 2)
        && (RuleFormatVersion == 1 || RuleFormatVersion == 7)
        && (DeviceProfile == 1 || DeviceProfile == 2);
}

/// <summary>Encapsulates the compiled rules, diagnostics, and binary program output from Studio compilation.</summary>
public sealed record CompileResult(
    IReadOnlyList<RuleItemModel> Rules,
    IReadOnlyList<Diagnostic> Diagnostics,
    SimplePLC.Application.Logic.Compilation.CompiledProgram? Program = null)
{
    public bool IsValid => Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error);
}

/// <summary>Evaluation outcome of a single rule during a simulation or live scan cycle.</summary>
public enum RuleEvaluationStatus
{
    Pass,
    Skip,
    BlockedByGuard,
    WaitingDwell,
    Disabled
}

/// <summary>Captures a tag state change produced by an action execution.</summary>
public sealed record ActionExecutionDelta(
    int TargetTagIndex,
    string TargetTagName,
    ActionType ActionType,
    int BeforeValue,
    int AfterValue,
    string FormattedDelta);

/// <summary>Detailed trace record of a rule evaluation in a scan pass.</summary>
public sealed record RuleEvaluationRecord(
    int RuleIndex,
    string RuleName,
    RuleEvaluationStatus Status,
    string TriggerSummary,
    string? GuardSummary,
    long DwellElapsedMs,
    long DwellRequiredMs,
    ActionExecutionDelta? ActionDelta,
    bool IsChainedInSameScan,
    string SummaryLine);

/// <summary>Represents a timestamped runtime event emitted during execution.</summary>
public sealed record RuntimeEvent(
    long TickMs,
    int RuleIndex,
    string Message,
    DiagnosticSeverity Severity = DiagnosticSeverity.Info);

/// <summary>Snapshot of all tag values, pending dwell timers, and rule evaluations at a scan tick.</summary>
public sealed record RuntimeSnapshot(
    long TickMs,
    IReadOnlyDictionary<int, int> Values,
    IReadOnlyList<RuntimeEvent> Events,
    IReadOnlyDictionary<int, long> PendingDwellMs,
    long ScanNumber = 0,
    IReadOnlyList<RuleEvaluationRecord>? Evaluations = null,
    IReadOnlyList<string>? FormattedTrace = null)
{
    public IReadOnlyList<RuleEvaluationRecord> Evaluations { get; init; } = Evaluations ?? Array.Empty<RuleEvaluationRecord>();
    public IReadOnlyList<string> FormattedTrace { get; init; } = FormattedTrace ?? Array.Empty<string>();
}
