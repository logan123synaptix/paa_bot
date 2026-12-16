using SimplePLC.Application.Logic.Compilation;
using SimplePLC.Application.Logic.Graph;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;

namespace SimplePLC.Studio.Services;

/// <summary>
/// Giao diện dịch vụ biên dịch sơ đồ FBD trực quan thành bảng luật logic và cấu hình nhị phân ngoại vi.
/// </summary>
public interface IRuleCompiler
{
    SimplePLC.Studio.Models.CompileResult Compile(
        IEnumerable<GraphNodeViewModel> nodes,
        IEnumerable<ConnectionViewModel> connections,
        TagCatalogViewModel tagCatalog,
        ProductDefinition? product = null,
        IEnumerable<SimplePLC.Studio.Models.ModbusPortConfigModel>? modbusPorts = null);
}

/// <summary>
/// Trình biên dịch sơ đồ FBD cấp Studio tích hợp phân tích ngữ pháp, kiểm tra ranh giới và đóng gói cấu hình.
/// </summary>
public sealed class RuleCompiler : IRuleCompiler
{
    private readonly SimplePLC.Application.Logic.Compilation.RuleCompiler _coreCompiler = new();

    public SimplePLC.Studio.Models.CompileResult Compile(
        IEnumerable<GraphNodeViewModel> nodes,
        IEnumerable<ConnectionViewModel> connections,
        TagCatalogViewModel tagCatalog,
        ProductDefinition? product = null,
        IEnumerable<SimplePLC.Studio.Models.ModbusPortConfigModel>? modbusPorts = null)
    {
        ProductDefinition targetProduct = product 
            ?? tagCatalog?.CurrentProduct 
            ?? AppServices.Instance.CurrentProduct 
            ?? ProductDefinition.CreateRemoteIo8Di8Do4Ai();
        var graph = new LogicGraph();

        // Bỏ qua các khối tài liệu hóa Studio (Comment, Group) — 0 byte MCU overhead
        var nodeList = nodes
            .Where(n => n is not CommentNodeViewModel && n is not GroupNodeViewModel)
            .ToList();
        var connectionList = connections.ToList();
        var studioDiagnostics = new List<SimplePLC.Studio.Models.Diagnostic>();

        // Capability Interlock / Hardware Feature Gating Check
        var portList = modbusPorts?.ToList();
        int effectivePhysicalPorts = product != null
            ? (int)targetProduct.PhysicalRs485PortCount
            : (portList != null && portList.Count > 0 ? Math.Max((int)targetProduct.PhysicalRs485PortCount, portList.Count) : (int)targetProduct.PhysicalRs485PortCount);
        // 0. Kiểm tra lỗi nhập liệu giữ nguyên trên Node Inspector (chặn Compile & Flash)
        foreach (var node in nodeList)
        {
            foreach (var inputErr in node.GetInputValidationErrors())
            {
                bool isVi = LocalizationService.Instance.IsVietnamese;
                string msg = isVi
                    ? $"[LỖI NHẬP LIỆU] [{node.DisplayTitle}] {inputErr.FieldName} = '{inputErr.RawText}': {inputErr.Message}"
                    : $"[INPUT ERROR] [{node.DisplayTitle}] {inputErr.FieldName} = '{inputErr.RawText}': {inputErr.Message}";
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                    msg,
                    NodeId: node.Id,
                    FieldName: inputErr.FieldName,
                    IsHardAuthoringError: true));
            }
        }

        if (targetProduct.HardwareCapabilities != SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.NONE)
        {
            foreach (var node in nodeList)
            {
                if (node is MqttPublishNodeViewModel && !targetProduct.SupportsMqttPublish)
                {
                    studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                        SimplePLC.Studio.Models.DiagnosticSeverity.Warning,
                        string.Format(LocalizationService.Instance.IsVietnamese
                            ? "Thiết bị mục tiêu '{0}' không có cấu hình phần cứng hỗ trợ MQTT Publish."
                            : "Target device '{0}' hardware profile does not support MQTT Publish.", targetProduct.ProductName),
                        NodeId: node.Id));
                }
                else if (node is MqttSubscribeNodeViewModel && !targetProduct.SupportsMqttSubscribe)
                {
                    studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                        SimplePLC.Studio.Models.DiagnosticSeverity.Warning,
                        string.Format(LocalizationService.Instance.IsVietnamese
                            ? "Thiết bị mục tiêu '{0}' không có cấu hình phần cứng hỗ trợ MQTT Subscribe."
                            : "Target device '{0}' hardware profile does not support MQTT Subscribe.", targetProduct.ProductName),
                        NodeId: node.Id));
                }
                else if (node is ModbusReadNodeViewModel mbRead)
                {
                    if (!targetProduct.SupportsModbusMaster)
                    {
                        studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Warning,
                            string.Format(LocalizationService.Instance.IsVietnamese
                                ? "Thiết bị mục tiêu '{0}' không có cấu hình phần cứng hỗ trợ Modbus Master."
                                : "Target device '{0}' hardware profile does not support Modbus Master.", targetProduct.ProductName),
                            NodeId: node.Id));
                    }
                    else if (effectivePhysicalPorts == 0)
                    {
                        studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                            string.Format(LocalizationService.Instance.IsVietnamese
                                ? "Thiết bị mục tiêu '{0}' không có cổng RS-485 vật lý nào."
                                : "Target device '{0}' has no physical RS-485 ports.", targetProduct.ProductName),
                            NodeId: node.Id,
                            IsHardAuthoringError: true));
                    }
                    else if (mbRead.PortIndex >= effectivePhysicalPorts)
                    {
                        studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                            string.Format(LocalizationService.Instance.IsVietnamese
                                ? "Khối Modbus Read được gán cho Cổng {0}, vượt quá số cổng RS-485 vật lý hiện hữu của thiết bị ({1} cổng)."
                                : "Modbus Read block is assigned to Port {0}, exceeding device's physical RS-485 port count ({1}).",
                                mbRead.PortIndex + 1, effectivePhysicalPorts),
                            NodeId: node.Id,
                            IsHardAuthoringError: true));
                    }
                }
                else if (node is ModbusWriteNodeViewModel mbWrite)
                {
                    if (!targetProduct.SupportsModbusMaster)
                    {
                        studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Warning,
                            string.Format(LocalizationService.Instance.IsVietnamese
                                ? "Thiết bị mục tiêu '{0}' không có cấu hình phần cứng hỗ trợ Modbus Master."
                                : "Target device '{0}' hardware profile does not support Modbus Master.", targetProduct.ProductName),
                            NodeId: node.Id));
                    }
                    else if (effectivePhysicalPorts == 0)
                    {
                        studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                            string.Format(LocalizationService.Instance.IsVietnamese
                                ? "Thiết bị mục tiêu '{0}' không có cổng RS-485 vật lý nào."
                                : "Target device '{0}' has no physical RS-485 ports.", targetProduct.ProductName),
                            NodeId: node.Id,
                            IsHardAuthoringError: true));
                    }
                    else if (mbWrite.PortIndex >= effectivePhysicalPorts)
                    {
                        studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                            string.Format(LocalizationService.Instance.IsVietnamese
                                ? "Khối Modbus Write được gán cho Cổng {0}, vượt quá số cổng RS-485 vật lý hiện hữu của thiết bị ({1} cổng)."
                                : "Modbus Write block is assigned to Port {0}, exceeding device's physical RS-485 port count ({1}).",
                                mbWrite.PortIndex + 1, effectivePhysicalPorts),
                            NodeId: node.Id,
                            IsHardAuthoringError: true));
                    }
                }
                else if (node is HttpClientNodeViewModel && !targetProduct.SupportsHttpClient)
                {
                    studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                        SimplePLC.Studio.Models.DiagnosticSeverity.Warning,
                        string.Format(LocalizationService.Instance.IsVietnamese
                            ? "Thiết bị mục tiêu '{0}' không có cấu hình phần cứng hỗ trợ HTTP Client."
                            : "Target device '{0}' hardware profile does not support HTTP Client.", targetProduct.ProductName),
                        NodeId: node.Id));
                }
                else if (node is TcpClientNodeViewModel && !targetProduct.SupportsTcpClient)
                {
                    studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                        SimplePLC.Studio.Models.DiagnosticSeverity.Warning,
                        string.Format(LocalizationService.Instance.IsVietnamese
                            ? "Thiết bị mục tiêu '{0}' không có cấu hình phần cứng hỗ trợ TCP Client / Socket Stream."
                            : "Target device '{0}' hardware profile does not support TCP Client / Socket Stream.", targetProduct.ProductName),
                        NodeId: node.Id));
                }
            }
        }

        // Kiểm tra giới hạn số lượng khối Outbound (MQTT Pub + HTTP Client) và MQTT Sub theo năng lực phần cứng
        var limits = targetProduct.BlockLimits;
        var outboundNodes = nodeList.Where(n => n is MqttPublishNodeViewModel or HttpClientNodeViewModel).ToList();
        int mqttPubCount = outboundNodes.OfType<MqttPublishNodeViewModel>().Count();
        int httpClientCount = outboundNodes.OfType<HttpClientNodeViewModel>().Count();
        if (outboundNodes.Count > limits.MaxOutboundSlots)
        {
            string msg = string.Format(LocalizationService.Instance.IsVietnamese
                ? "Tổng số khối Outbound (MQTT Publish {0} + HTTP Client {1} = {2}) vượt quá giới hạn tối đa cho phép của phần cứng ({3} khối)."
                : "Total Outbound blocks (MQTT Publish {0} + HTTP Client {1} = {2}) exceeds maximum hardware capacity ({3} blocks).",
                mqttPubCount, httpClientCount, outboundNodes.Count, limits.MaxOutboundSlots);
            AddCapacityOverflowDiagnostics(studioDiagnostics, outboundNodes, limits.MaxOutboundSlots, msg);
        }

        var mqttSubNodes = nodeList.OfType<MqttSubscribeNodeViewModel>().ToList();
        if (mqttSubNodes.Count > limits.MaxMqttSubBlocks)
        {
            string msg = string.Format(LocalizationService.Instance.IsVietnamese
                ? "Số lượng khối MQTT Subscribe ({0}) vượt quá giới hạn tối đa cho phép của phần cứng ({1} khối)."
                : "MQTT Subscribe node count ({0}) exceeds maximum hardware capacity ({1} blocks).",
                mqttSubNodes.Count, limits.MaxMqttSubBlocks);
            AddCapacityOverflowDiagnostics(studioDiagnostics, mqttSubNodes, limits.MaxMqttSubBlocks, msg);
        }

        // Kiểm tra giới hạn số lượng khối Modbus Read / Write / DirectWrite theo phần cứng
        var mbReadNodes = nodeList.OfType<ModbusReadNodeViewModel>().ToList();
        if (mbReadNodes.Count > limits.MaxModbusReadBlocks)
        {
            string msg = string.Format(LocalizationService.Instance.IsVietnamese
                ? "Số lượng khối Modbus Read ({0}) vượt quá giới hạn tối đa cho phép của phần cứng ({1} khối)."
                : "Modbus Read node count ({0}) exceeds maximum hardware capacity ({1} blocks).",
                mbReadNodes.Count, limits.MaxModbusReadBlocks);
            AddCapacityOverflowDiagnostics(studioDiagnostics, mbReadNodes, limits.MaxModbusReadBlocks, msg);
        }

        var mbWriteNodes = nodeList.OfType<ModbusWriteNodeViewModel>().ToList();
        if (mbWriteNodes.Count > limits.MaxModbusWriteBlocks)
        {
            string msg = string.Format(LocalizationService.Instance.IsVietnamese
                ? "Số lượng khối Modbus Write ({0}) vượt quá giới hạn tối đa cho phép của phần cứng ({1} khối)."
                : "Modbus Write node count ({0}) exceeds maximum hardware capacity ({1} blocks).",
                mbWriteNodes.Count, limits.MaxModbusWriteBlocks);
            AddCapacityOverflowDiagnostics(studioDiagnostics, mbWriteNodes, limits.MaxModbusWriteBlocks, msg);
        }

        var dwNodes = nodeList.OfType<DirectWriteNodeViewModel>().ToList();
        if (dwNodes.Count > limits.MaxDirectWriteBlocks)
        {
            string msg = string.Format(LocalizationService.Instance.IsVietnamese
                ? "Số lượng khối PulseOut / Direct Write ({0}) vượt quá giới hạn tối đa cho phép của phần cứng ({1} khối)."
                : "PulseOut / Direct Write node count ({0}) exceeds maximum hardware capacity ({1} blocks).",
                dwNodes.Count, limits.MaxDirectWriteBlocks);
            AddCapacityOverflowDiagnostics(studioDiagnostics, dwNodes, limits.MaxDirectWriteBlocks, msg);
        }

        var timerNodes = nodeList.OfType<TimerNodeViewModel>().ToList();
        if (timerNodes.Count > limits.MaxTimers)
        {
            string msg = string.Format(LocalizationService.Instance.IsVietnamese
                ? "Số lượng khối Timer ({0}) vượt quá giới hạn tối đa cho phép của phần cứng ({1} khối)."
                : "Timer node count ({0}) exceeds maximum hardware capacity ({1} blocks).",
                timerNodes.Count, limits.MaxTimers);
            AddCapacityOverflowDiagnostics(studioDiagnostics, timerNodes, limits.MaxTimers, msg);
        }

        var counterNodes = nodeList.OfType<CounterNodeViewModel>().ToList();
        if (counterNodes.Count > limits.MaxCounters)
        {
            string msg = string.Format(LocalizationService.Instance.IsVietnamese
                ? "Số lượng khối Counter ({0}) vượt quá giới hạn tối đa cho phép của phần cứng ({1} khối)."
                : "Counter node count ({0}) exceeds maximum hardware capacity ({1} blocks).",
                counterNodes.Count, limits.MaxCounters);
            AddCapacityOverflowDiagnostics(studioDiagnostics, counterNodes, limits.MaxCounters, msg);
        }

        ValidateNodeEndpointAndStringLimits(nodeList, studioDiagnostics, limits);

        // Kiểm tra giới hạn số Pin / Tag trên từng khối so với BlockLimits (Hardware Ground Truth)
        foreach (var mbr in nodeList.OfType<ModbusReadNodeViewModel>())
        {
            if (mbr.Pins.Count > limits.MaxModbusPinsPerBlock)
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                    string.Format(LocalizationService.Instance.IsVietnamese
                        ? "Khối '{0}' có {1} chân đọc, vượt quá giới hạn tối đa {2} chân/khối của phần cứng."
                        : "Block '{0}' has {1} read pins, exceeding hardware limit of {2} pins per block.",
                        mbr.DisplayTitle, mbr.Pins.Count, limits.MaxModbusPinsPerBlock),
                    NodeId: mbr.Id,
                    IsHardAuthoringError: true));
            }
        }

        foreach (var mbw in nodeList.OfType<ModbusWriteNodeViewModel>())
        {
            if (mbw.WriteMode == SimplePLC.Protocol.Enums.ModbusWriteMode.DirectRegisters &&
                mbw.Pins.Count > limits.MaxModbusPinsPerBlock)
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                    string.Format(LocalizationService.Instance.IsVietnamese
                        ? "Khối '{0}' có {1} chân ghi, vượt quá giới hạn tối đa {2} chân/khối của phần cứng."
                        : "Block '{0}' has {1} write pins, exceeding hardware limit of {2} pins per block.",
                        mbw.DisplayTitle, mbw.Pins.Count, limits.MaxModbusPinsPerBlock),
                    NodeId: mbw.Id,
                    IsHardAuthoringError: true));
            }
        }

        foreach (var mqttPub in nodeList.OfType<MqttPublishNodeViewModel>())
        {
            if (mqttPub.Fields.Count > limits.MaxMqttPubTagsPerBlock)
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                    string.Format(LocalizationService.Instance.IsVietnamese
                        ? "Khối '{0}' có {1} trường dữ liệu, vượt quá giới hạn tối đa {2} Tag/khối của phần cứng."
                        : "Block '{0}' has {1} fields, exceeding hardware limit of {2} tags per block.",
                        mqttPub.DisplayTitle, mqttPub.Fields.Count, limits.MaxMqttPubTagsPerBlock),
                    NodeId: mqttPub.Id,
                    IsHardAuthoringError: true));
            }
        }

        foreach (var mqttSub in nodeList.OfType<MqttSubscribeNodeViewModel>())
        {
            if (mqttSub.Pins.Count > limits.MaxMqttSubPinsPerBlock)
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                    string.Format(LocalizationService.Instance.IsVietnamese
                        ? "Khối '{0}' có {1} chân trích xuất, vượt quá giới hạn tối đa {2} chân/khối của phần cứng."
                        : "Block '{0}' has {1} pins, exceeding hardware limit of {2} pins per block.",
                        mqttSub.DisplayTitle, mqttSub.Pins.Count, limits.MaxMqttSubPinsPerBlock),
                    NodeId: mqttSub.Id,
                    IsHardAuthoringError: true));
            }
        }

        // Kiểm tra tương thích kiểu dữ liệu dây nối từ các khối Input (Single Source of Truth với UI Filter)
        ValidateInputWireTypes(nodeList, connectionList, studioDiagnostics);

        // 1. Build POCO Graph Nodes
        int actionOrder = 0;
        foreach (var node in nodeList)
        {
            switch (node)
            {
                case InputNodeViewModel inp:
                    ushort inTagIdx = ResolveTagIndex(inp.Tag, targetProduct);
                    graph.Nodes.Add(LogicNode.CreateInput(inp.Id, inTagIdx, inp.DisplayTitle));
                    break;

                case TriggerNodeViewModel trig:
                    ushort? trigTagIdx = trig.InputTag != null && trig.InputTag.Kind != TagKind.None
                        ? ResolveTagIndex(trig.InputTag, targetProduct)
                        : null;

                    graph.Nodes.Add(LogicNode.CreateTrigger(
                        trig.Id,
                        (TriggerKind)trig.TriggerType,
                        (CompareOperator)trig.CompareOp,
                        trig.ThresholdLo,
                        trig.ThresholdHi,
                        trig.ForMs,
                        trig.DisplayTitle,
                        inputTagIndex: trigTagIdx));
                    break;

                case GuardNodeViewModel grd:
                    ushort grdTagIdx = ResolveTagIndex(grd.GuardTag, targetProduct);
                    graph.Nodes.Add(LogicNode.CreateGuard(grd.Id, grdTagIdx, grd.Negate, grd.DisplayTitle));
                    break;

                case ActionNodeViewModel act:
                    ushort actTagIdx = ResolveTagIndex(act.TargetTag, targetProduct);
                    graph.Nodes.Add(LogicNode.CreateAction(
                        act.Id,
                        actTagIdx,
                        (ActionKind)act.ActionType,
                        act.ActionParam,
                        executionOrder: actionOrder++,
                        act.DisplayTitle));
                    break;

                case TimerNodeViewModel tm:
                    ushort? tmInTag = tm.InputTag != null && tm.InputTag.Kind != TagKind.None ? ResolveTagIndex(tm.InputTag, targetProduct) : null;
                    ushort? tmQTag = tm.OutputTag != null && tm.OutputTag.Kind != TagKind.None ? ResolveTagIndex(tm.OutputTag, targetProduct) : null;

                    // Resolve connections directly if wired on canvas
                    var inConn = connectionList.FirstOrDefault(c => c.Target?.Node == tm &&
                        (string.Equals(c.Target.Title, "In", StringComparison.OrdinalIgnoreCase) ||
                         c.Target == tm.InputConnectors.FirstOrDefault()));
                    if (inConn?.Source?.Node is InputNodeViewModel tmInNode && tmInNode.Tag != null)
                    {
                        tmInTag = ResolveTagIndex(tmInNode.Tag, targetProduct);
                    }
                    else if (inConn?.Source?.Node is TriggerNodeViewModel trigVm)
                    {
                        var trigInConn = connectionList.FirstOrDefault(c => c.Target?.Node == trigVm);
                        if (trigInConn?.Source?.Node is InputNodeViewModel trigInNode && trigInNode.Tag != null)
                        {
                            tmInTag = ResolveTagIndex(trigInNode.Tag, targetProduct);
                        }
                    }
                    else if (inConn?.Source?.Node is GuardNodeViewModel guardVm)
                    {
                        var guardInConn = connectionList.FirstOrDefault(c => c.Target?.Node == guardVm);
                        if (guardInConn?.Source?.Node is InputNodeViewModel guardDirectIn && guardDirectIn.Tag != null)
                        {
                            tmInTag = ResolveTagIndex(guardDirectIn.Tag, targetProduct);
                        }
                        else if (guardInConn?.Source?.Node is TriggerNodeViewModel gTrigVm)
                        {
                            var trigInConn = connectionList.FirstOrDefault(c => c.Target?.Node == gTrigVm);
                            if (trigInConn?.Source?.Node is InputNodeViewModel trigInNode && trigInNode.Tag != null)
                            {
                                tmInTag = ResolveTagIndex(trigInNode.Tag, targetProduct);
                            }
                        }
                    }

                    var wiredTimerActions = connectionList
                        .Where(c => c.Source?.Node == tm &&
                            (string.Equals(c.Source.Title, "Q", StringComparison.OrdinalIgnoreCase) ||
                             c.Source == tm.OutputConnectors.FirstOrDefault()) &&
                            c.Target?.Node is ActionNodeViewModel actVm &&
                            actVm.TargetTag != null &&
                            actVm.TargetTag.Kind != TagKind.None)
                        .Select(c => (ActionNodeViewModel)c.Target!.Node!)
                        .ToList();

                    var primaryTmActNode = wiredTimerActions.FirstOrDefault(a =>
                        (ActionKind)a.ActionType != ActionKind.SetTag || a.ActionParam != 0)
                        ?? wiredTimerActions.FirstOrDefault();

                    if (primaryTmActNode?.TargetTag != null)
                    {
                        tmQTag = ResolveTagIndex(primaryTmActNode.TargetTag, targetProduct);
                    }

                    // Nếu khối Timer thiếu ngõ vào IN
                    if (!tmInTag.HasValue)
                    {
                        studioDiagnostics.Add(new(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                            string.Format(LocalizationService.Tr("Diag_SPLC-COMP-TIMER-IN"), tm.DisplayTitle),
                            NodeId: tm.Id,
                            FieldName: "In"));
                    }

                    // Nếu khối Timer thiếu ngõ ra Q
                    if (!tmQTag.HasValue)
                    {
                        studioDiagnostics.Add(new(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                            string.Format(LocalizationService.Tr("Diag_SPLC-COMP-TIMER-Q"), tm.DisplayTitle),
                            NodeId: tm.Id,
                            FieldName: "Q"));
                    }

                    if (!tmInTag.HasValue || !tmQTag.HasValue)
                    {
                        break;
                    }

                    TimerMacroType tmType = tm.TimerMode switch
                    {
                        "TOF" => TimerMacroType.Tof,
                        "TP" => TimerMacroType.Tp,
                        "CYCLE" => TimerMacroType.Cycle,
                        _ => TimerMacroType.Ton
                    };
                    graph.Nodes.Add(LogicNode.CreateTimer(
                        tm.Id,
                        tmType,
                        tmInTag.Value,
                        tm.PresetMs,
                        tmQTag.Value,
                        executionOrder: actionOrder++,
                        tm.DisplayTitle,
                        onTimeMs: tm.OnTimeMs,
                        offTimeMs: tm.OffTimeMs,
                        startWithOn: tm.StartWithOn));
                    break;

                case CounterNodeViewModel cnt:
                    ushort? cntInTag = cnt.InputTag != null && cnt.InputTag.Kind != TagKind.None ? ResolveTagIndex(cnt.InputTag, targetProduct) : null;
                    var defaultCounterTag = tagCatalog?.AllTags.FirstOrDefault(t => t.Kind == TagKind.Counter);
                    ushort cntCvTag = cnt.CvTag != null && cnt.CvTag.Kind != TagKind.None 
                        ? ResolveTagIndex(cnt.CvTag, targetProduct)
                        : (defaultCounterTag != null
                            ? ResolveTagIndex(defaultCounterTag, targetProduct)
                            : (targetProduct.Tags.FirstOrDefault(t => t.Kind == TagKind.Counter)?.TagIndex ?? 116));
                    ushort? cntQTag = cnt.OutputTag != null && cnt.OutputTag.Kind != TagKind.None ? ResolveTagIndex(cnt.OutputTag, targetProduct) : null;
                    ushort? cntResetTag = cnt.ResetTag != null && cnt.ResetTag.Kind != TagKind.None ? ResolveTagIndex(cnt.ResetTag, targetProduct) : null;

                    // Resolve connections directly if wired on canvas
                    var cuConn = connectionList.FirstOrDefault(c => c.Target?.Node == cnt &&
                        (string.Equals(c.Target.Title, "CU", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(c.Target.Title, "CD", StringComparison.OrdinalIgnoreCase) ||
                         c.Target == cnt.InputConnectors.FirstOrDefault()));
                    if (cuConn?.Source?.Node is InputNodeViewModel inNode && inNode.Tag != null)
                    {
                        cntInTag = ResolveTagIndex(inNode.Tag, targetProduct);
                    }
                    else if (cuConn?.Source?.Node is TriggerNodeViewModel cuTrigVm)
                    {
                        var trigInConn = connectionList.FirstOrDefault(c => c.Target?.Node == cuTrigVm);
                        if (trigInConn?.Source?.Node is InputNodeViewModel trigInNode && trigInNode.Tag != null)
                        {
                            cntInTag = ResolveTagIndex(trigInNode.Tag, targetProduct);
                        }
                    }

                    var rConn = connectionList.FirstOrDefault(c => c.Target?.Node == cnt &&
                        (string.Equals(c.Target.Title, "R", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(c.Target.Title, "Reset", StringComparison.OrdinalIgnoreCase) ||
                         (cnt.InputConnectors.Count > 1 && c.Target == cnt.InputConnectors[1])));
                    if (rConn?.Source?.Node is InputNodeViewModel rNode && rNode.Tag != null)
                    {
                        cntResetTag = ResolveTagIndex(rNode.Tag, targetProduct);
                    }

                    var wiredCounterActions = connectionList
                        .Where(c => c.Source?.Node == cnt &&
                            (string.Equals(c.Source.Title, "Q", StringComparison.OrdinalIgnoreCase) ||
                             c.Source == cnt.OutputConnectors.FirstOrDefault()) &&
                            c.Target?.Node is ActionNodeViewModel actVm &&
                            actVm.TargetTag != null &&
                            actVm.TargetTag.Kind != TagKind.None)
                        .Select(c => (ActionNodeViewModel)c.Target!.Node!)
                        .ToList();

                    var primaryCntActNode = wiredCounterActions.FirstOrDefault(a =>
                        (ActionKind)a.ActionType != ActionKind.SetTag || a.ActionParam != 0)
                        ?? wiredCounterActions.FirstOrDefault();

                    if (primaryCntActNode?.TargetTag != null)
                    {
                        cntQTag = ResolveTagIndex(primaryCntActNode.TargetTag, targetProduct);
                    }

                    // Nếu khối Counter thiếu ngõ vào đếm
                    if (!cntInTag.HasValue)
                    {
                        string portName = cnt.CounterMode == "CTD" ? "CD" : "CU";
                        studioDiagnostics.Add(new(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                            string.Format(LocalizationService.Tr("Diag_SPLC-COMP-COUNTER-IN"), cnt.DisplayTitle, portName),
                            NodeId: cnt.Id,
                            FieldName: portName));
                    }

                    // Nếu khối Counter thiếu ngõ ra Q
                    if (!cntQTag.HasValue)
                    {
                        studioDiagnostics.Add(new(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                            string.Format(LocalizationService.Tr("Diag_SPLC-COMP-COUNTER-Q"), cnt.DisplayTitle),
                            NodeId: cnt.Id,
                            FieldName: "Q"));
                    }

                    if (!cntInTag.HasValue || !cntQTag.HasValue)
                    {
                        break;
                    }

                    CounterMacroType cntType = cnt.CounterMode switch
                    {
                        "CTD" => CounterMacroType.Ctd,
                        _ => CounterMacroType.Ctu
                    };
                    graph.Nodes.Add(LogicNode.CreateCounter(
                        cnt.Id,
                        cntType,
                        cntInTag.Value,
                        cntResetTag,
                        cntCvTag,
                        cnt.PresetValue,
                        cntQTag.Value,
                        executionOrder: actionOrder++,
                        cnt.DisplayTitle));
                    break;

                case ScaleNodeViewModel scl:
                    ushort sclInTag = scl.InputTag != null ? ResolveTagIndex(scl.InputTag, targetProduct) : (ushort)0;
                    var sclInConn = connectionList.FirstOrDefault(c => c.Target?.Node == scl &&
                        (string.Equals(c.Target.Title, "IN", StringComparison.OrdinalIgnoreCase) ||
                          c.Target == scl.InputConnectors.FirstOrDefault()));
                    if (sclInConn?.Source?.Node is InputNodeViewModel sclInVm && sclInVm.Tag != null)
                    {
                        sclInTag = ResolveTagIndex(sclInVm.Tag, targetProduct);
                    }

                    ushort? sclOutTag = scl.OutputTag != null ? ResolveTagIndex(scl.OutputTag, targetProduct) : null;
                    var sclOutConn = connectionList.FirstOrDefault(c => c.Source?.Node == scl);
                    if (sclOutConn?.Target?.Node is ActionNodeViewModel actOut && actOut.TargetTag != null)
                    {
                        sclOutTag = ResolveTagIndex(actOut.TargetTag, targetProduct);
                    }

                    graph.Nodes.Add(LogicNode.CreateScale(
                        scl.Id,
                        sclInTag,
                        sclOutTag,
                        scl.Gain,
                        scl.Offset,
                        scl.IsClamped,
                        scl.ClampMin,
                        scl.ClampMax,
                        scl.DecimalPlaces,
                        scl.Unit,
                        executionOrder: actionOrder++,
                        scl.DisplayTitle));
                    break;

                case ComparatorNodeViewModel cmp:
                    ushort cmpInTag = cmp.InputTag != null && cmp.InputTag.Kind != TagKind.None ? ResolveTagIndex(cmp.InputTag, targetProduct) : (ushort)0;
                    var cmpInConn = connectionList.FirstOrDefault(c => c.Target?.Node == cmp &&
                        (string.Equals(c.Target.Title, "IN", StringComparison.OrdinalIgnoreCase) ||
                         c.Target == cmp.InputConnectors.FirstOrDefault()));
                    if (cmpInConn?.Source?.Node is InputNodeViewModel cmpInVm && cmpInVm.Tag != null)
                    {
                        cmpInTag = ResolveTagIndex(cmpInVm.Tag, targetProduct);
                    }
                    else if (cmpInConn?.Source?.Node is ScaleNodeViewModel cmpSclSource)
                    {
                        if (cmpSclSource.OutputTag != null) cmpInTag = ResolveTagIndex(cmpSclSource.OutputTag, targetProduct);
                        else if (cmpSclSource.InputTag != null) cmpInTag = ResolveTagIndex(cmpSclSource.InputTag, targetProduct);
                    }

                    graph.Nodes.Add(LogicNode.CreateComparator(
                        cmp.Id,
                        cmpInTag,
                        (CompareOperator)cmp.CompareOp,
                        cmp.ThresholdLo,
                        cmp.ThresholdHi,
                        executionOrder: actionOrder++,
                        label: cmp.DisplayTitle));
                    break;

                case MqttPublishNodeViewModel mqtt:
                    ushort? mqttEnTag = null;
                    ushort? mqttDataTag = mqtt.DataTag != null && mqtt.DataTag.Kind != TagKind.None ? ResolveTagIndex(mqtt.DataTag, targetProduct) : null;

                    // Resolve incoming connections to Trig (EN) only when in Event mode
                    if (mqtt.IsEventMode)
                    {
                        var trigConn = connectionList.FirstOrDefault(c => c.Target?.Node == mqtt &&
                            (c.Target == mqtt.TriggerConnector ||
                             string.Equals(c.Target.Title, "Trig", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(c.Target.Title, "EN", StringComparison.OrdinalIgnoreCase)));
                        if (trigConn?.Source?.Node is InputNodeViewModel trigInVm && trigInVm.Tag != null)
                        {
                            mqttEnTag = ResolveTagIndex(trigInVm.Tag, targetProduct);
                        }
                        // Trigger / Guard / Comparator chains wired to PUB.Trig are lowered to scratch VFLAG Reset/Set rules in Application.CommunicationMacroLowering.
                    }

                    var valConn = connectionList.FirstOrDefault(c => c.Target?.Node == mqtt &&
                        (c.Target == mqtt.DefaultValConnector ||
                         string.Equals(c.Target.Title, "Val", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(c.Target.Title, "IN", StringComparison.OrdinalIgnoreCase)));
                    if (valConn?.Source?.Node is InputNodeViewModel valInVm && valInVm.Tag != null)
                    {
                        mqttDataTag = ResolveTagIndex(valInVm.Tag, targetProduct);
                    }
                    else if (valConn?.Source?.Node is ScaleNodeViewModel sclVal && sclVal.OutputTag != null)
                    {
                        mqttDataTag = ResolveTagIndex(sclVal.OutputTag, targetProduct);
                    }

                    var fieldDtos = mqtt.Fields.Select(f =>
                    {
                        ushort tagIndex = f.Tag != null ? ResolveTagIndex(f.Tag, targetProduct) : (ushort)0;
                        var fConn = connectionList.FirstOrDefault(c => c.Target?.Node == mqtt &&
                            (c.Target == f.Connector || (!string.IsNullOrEmpty(f.Key) && string.Equals(c.Target.Title, f.Key, StringComparison.OrdinalIgnoreCase))));
                        if (fConn?.Source?.Node is InputNodeViewModel fInVm && fInVm.Tag != null)
                        {
                            tagIndex = ResolveTagIndex(fInVm.Tag, targetProduct);
                        }
                        else if (fConn?.Source?.Node is ScaleNodeViewModel fScl && fScl.OutputTag != null)
                        {
                            tagIndex = ResolveTagIndex(fScl.OutputTag, targetProduct);
                        }
                        else if (fConn?.Source?.Node is ModbusReadNodeViewModel mbSrc)
                        {
                            var srcPin = mbSrc.Pins.FirstOrDefault(p => p.Connector == fConn.Source || string.Equals(p.Label, fConn.Source.Title, StringComparison.OrdinalIgnoreCase) || string.Equals(p.DisplayTitle, fConn.Source.Title, StringComparison.OrdinalIgnoreCase));
                            if (srcPin?.TargetTag != null)
                            {
                                tagIndex = ResolveTagIndex(srcPin.TargetTag, targetProduct);
                            }
                        }

                        return new SimplePLC.Protocol.Dto.MqttPayloadFieldDto
                        {
                            Key = f.Key,
                            TagIndex = tagIndex,
                            Unit = f.Unit
                        };
                    }).ToList();

                    if (mqtt.IsCustomTemplateVisible && mqtt.CustomConnectors.Count > 0)
                    {
                        var customDtos = new List<SimplePLC.Protocol.Dto.MqttPayloadFieldDto>();
                        for (int i = 0; i < mqtt.CustomConnectors.Count; i++)
                        {
                            var c = mqtt.CustomConnectors[i];
                            ushort tagIndex = 0xFFFF;
                            var cConn = connectionList.FirstOrDefault(conn => conn.Target?.Node == mqtt &&
                                (conn.Target == c || string.Equals(conn.Target.Title, c.Title, StringComparison.OrdinalIgnoreCase)));
                            if (cConn?.Source?.Node is InputNodeViewModel cInVm && cInVm.Tag != null)
                            {
                                tagIndex = ResolveTagIndex(cInVm.Tag, targetProduct);
                            }
                            else if (cConn?.Source?.Node is ScaleNodeViewModel cScl && cScl.OutputTag != null)
                            {
                                tagIndex = ResolveTagIndex(cScl.OutputTag, targetProduct);
                            }
                            else
                            {
                                var mappedTag = mqtt.GetCustomConnectorTag(c.Title);
                                if (mappedTag != null)
                                {
                                    tagIndex = ResolveTagIndex(mappedTag, targetProduct);
                                }
                            }

                            if (tagIndex != 0xFFFF)
                            {
                                customDtos.Add(new SimplePLC.Protocol.Dto.MqttPayloadFieldDto
                                {
                                    Key = c.Title,
                                    TagIndex = tagIndex
                                });
                                if (mqttDataTag == null)
                                {
                                    mqttDataTag = tagIndex;
                                }
                            }
                        }
                        if (customDtos.Count > 0)
                        {
                            fieldDtos = customDtos;
                        }
                    }

                    string effectiveTemplate = mqtt.CustomTemplate;
                    string effectivePayloadMode = mqtt.PayloadMode;

                    if (!mqtt.IsCustomTemplateVisible && (fieldDtos.Count > 0 || mqttDataTag != null))
                    {
                        var sb = new System.Text.StringBuilder();
                        sb.Append('{');
                        if (mqtt.IncludeDevice) sb.Append("\"device\":\"{device}\",");
                        if (mqtt.IncludeTimestamp) sb.Append("\"ts\":{ts},");
                        if (mqtt.WrapValues) sb.Append("\"values\":{");

                        if (fieldDtos.Count > 0)
                        {
                            for (int i = 0; i < fieldDtos.Count; i++)
                            {
                                if (i > 0) sb.Append(',');
                                string k = string.IsNullOrWhiteSpace(fieldDtos[i].Key) ? $"val{i + 1}" : fieldDtos[i].Key;
                                sb.Append($"\"{k}\":{{val{i + 1}}}");
                            }
                        }
                        else if (mqtt.DataTag != null)
                        {
                            string k = mqtt.DataTag.Name.ToLowerInvariant();
                            sb.Append($"\"{k}\":{{val1}}");
                        }

                        if (mqtt.WrapValues) sb.Append('}');
                        sb.Append('}');

                        effectiveTemplate = sb.ToString();
                        effectivePayloadMode = "Custom";
                    }

                    if (string.Equals(effectivePayloadMode, "Custom", StringComparison.OrdinalIgnoreCase) || mqtt.IsCustomTemplateVisible)
                    {
                        int mqttTagCount = fieldDtos.Count > 0 ? fieldDtos.Count : (mqttDataTag != null ? 1 : 0);
                        var calc = SimplePLC.Protocol.Utils.MqttPayloadLengthCalculator.Calculate(effectiveTemplate, mqttTagCount);
                        if (calc.IsExceeded)
                        {
                            studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                                SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                                string.Format(LocalizationService.Instance.IsVietnamese
                                    ? "Bản mẫu MQTT Publish của khối '{0}' vượt quá dung lượng đệm 512 bytes của MCU (Độ dài xấu nhất: {1} bytes)."
                                    : "MQTT Publish template for node '{0}' exceeds MCU 512-byte buffer capacity (Worst-case length: {1} bytes).",
                                    mqtt.DisplayTitle, calc.WorstCaseLength),
                                NodeId: mqtt.Id));
                        }
                    }

                    graph.Nodes.Add(LogicNode.CreateMqttPublish(
                        mqtt.Id,
                        mqttEnTag,
                        mqttDataTag,
                        mqtt.Topic,
                        mqtt.PublishMode,
                        mqtt.Deadband,
                        mqtt.IntervalMs,
                        mqtt.Qos,
                        mqtt.Retain,
                        effectivePayloadMode,
                        mqtt.Unit,
                        mqtt.IncludeDevice,
                        mqtt.IncludeTimestamp,
                        fieldDtos,
                        effectiveTemplate,
                        executionOrder: actionOrder++,
                        label: mqtt.DisplayTitle));
                    break;

                case MqttSubscribeNodeViewModel sub:
                    // MQTT Subscribe là tiến trình thường trực, không cần chân EN
                    ushort? subEnTag = null;
                    var pinDtos = new List<SimplePLC.Protocol.Dto.MqttPinBindingDto>();
                    foreach (var pin in sub.Pins)
                    {
                        var dto = pin.ToDto();
                        if (pin.TargetTag != null && pin.TargetTag.Kind != TagKind.None)
                        {
                            dto.TargetTagIndex = ResolveTagIndex(pin.TargetTag, targetProduct);
                        }
                        else
                        {
                            var pinConn = connectionList.FirstOrDefault(c => c.Source?.Node == sub &&
                                (c.Source == pin.Connector ||
                                 string.Equals(c.Source.Title, pin.Label, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(c.Source.Id, pin.Id, StringComparison.OrdinalIgnoreCase)));
                            if (pinConn?.Target?.Node is ActionNodeViewModel subActNode && subActNode.TargetTag != null)
                            {
                                dto.TargetTagIndex = ResolveTagIndex(subActNode.TargetTag, targetProduct);
                            }
                        }
                        pinDtos.Add(dto);
                    }

                    graph.Nodes.Add(LogicNode.CreateMqttSubscribe(
                        sub.Id,
                        subEnTag,
                        sub.Topic,
                        sub.Qos,
                        sub.QueueMode,
                        sub.QueueCapacity,
                        sub.IgnoreRetained,
                        sub.TimeoutMs,
                        sub.FailSafeAction,
                        pinDtos,
                        executionOrder: actionOrder++,
                        label: sub.DisplayTitle));
                    break;

                case ModbusReadNodeViewModel mb:
                    ushort? mbEnTag = null;
                    var mbEnConn = connectionList.FirstOrDefault(c => c.Target?.Node == mb &&
                        (string.Equals(c.Target.Title, "Trig", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(c.Target.Title, "EN", StringComparison.OrdinalIgnoreCase) ||
                         c.Target == mb.TrigConnector ||
                         c.Target == mb.EnableConnector ||
                         c.Target == mb.InputConnectors.FirstOrDefault()));
                    if (mbEnConn?.Source?.Node is InputNodeViewModel enMbInVm && enMbInVm.Tag != null)
                    {
                        mbEnTag = ResolveTagIndex(enMbInVm.Tag, targetProduct);
                    }
                    else if (mbEnConn?.Source?.Node is TriggerNodeViewModel trigMb)
                    {
                        var trigIn = connectionList.FirstOrDefault(c => c.Target?.Node == trigMb);
                        if (trigIn?.Source?.Node is InputNodeViewModel trigInNode && trigInNode.Tag != null)
                        {
                            mbEnTag = ResolveTagIndex(trigInNode.Tag, targetProduct);
                        }
                    }

                    var mbPinDtos = new List<SimplePLC.Protocol.Dto.ModbusMasterPinBindingDto>();
                    foreach (var pin in mb.Pins)
                    {
                        var dto = pin.ToDto();
                        if (pin.TargetTag != null && pin.TargetTag.Kind != TagKind.None)
                        {
                            dto.TargetTagIndex = ResolveTagIndex(pin.TargetTag, targetProduct);
                        }
                        else
                        {
                            var pinConn = connectionList.FirstOrDefault(c => c.Source?.Node == mb &&
                                (c.Source == pin.Connector ||
                                 string.Equals(c.Source.Title, pin.Label, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(c.Source.Id, pin.Id, StringComparison.OrdinalIgnoreCase)));
                            if (pinConn?.Target?.Node is ActionNodeViewModel mbActNode && mbActNode.TargetTag != null)
                            {
                                dto.TargetTagIndex = ResolveTagIndex(mbActNode.TargetTag, targetProduct);
                            }
                            else if (pinConn?.Target?.Node is MqttPublishNodeViewModel mqttTarget)
                            {
                                var targetField = mqttTarget.Fields.FirstOrDefault(fld => fld.Connector == pinConn.Target || string.Equals(fld.Key, pinConn.Target.Title, StringComparison.OrdinalIgnoreCase));
                                if (targetField?.Tag != null)
                                {
                                    dto.TargetTagIndex = ResolveTagIndex(targetField.Tag, targetProduct);
                                }
                            }
                        }
                        mbPinDtos.Add(dto);
                    }

                    if (modbusPorts != null)
                    {
                        var targetPort = modbusPorts.FirstOrDefault(p => p.PortIndex == mb.PortIndex);
                        if (targetPort != null && !targetPort.Enabled)
                        {
                            studioDiagnostics.Add(new(
                                SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                                LocalizationService.Instance.IsVietnamese
                                    ? $"Khối '{mb.DisplayTitle}' sử dụng Cổng {mb.PortIndex + 1} ({targetPort.PortName}) nhưng cổng này đang bị vô hiệu hóa trong cấu hình thiết bị."
                                    : $"Block '{mb.DisplayTitle}' references Port {mb.PortIndex + 1} ({targetPort.PortName}) which is disabled in device settings.",
                                NodeId: mb.Id));
                        }
                        else if (targetPort != null && string.Equals(targetPort.Role, "Slave", StringComparison.OrdinalIgnoreCase))
                        {
                            studioDiagnostics.Add(new(
                                SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                                LocalizationService.Instance.IsVietnamese
                                    ? $"Cổng RS-485 #{targetPort.PortIndex + 1} ({targetPort.PortName}) đang ở chế độ Modbus Slave, không thể sử dụng cho khối Modbus Master '{mb.DisplayTitle}'."
                                    : $"RS-485 Port #{targetPort.PortIndex + 1} ({targetPort.PortName}) is configured as Modbus Slave and cannot be assigned to Modbus Master block '{mb.DisplayTitle}'.",
                                NodeId: mb.Id));
                        }
                    }

                    ushort? mbValidTag = null;
                    var mbValidConn = connectionList.FirstOrDefault(c => c.Source?.Node == mb &&
                        (c.Source == mb.ValidConnector || string.Equals(c.Source.Title, "Valid", StringComparison.OrdinalIgnoreCase)));
                    if (mbValidConn?.Target?.Node is ActionNodeViewModel actValid && actValid.TargetTag != null)
                    {
                        mbValidTag = ResolveTagIndex(actValid.TargetTag, targetProduct);
                    }

                    ushort? mbErrorTag = null;
                    var mbErrorConn = connectionList.FirstOrDefault(c => c.Source?.Node == mb &&
                        (c.Source == mb.ErrorConnector || string.Equals(c.Source.Title, "Error", StringComparison.OrdinalIgnoreCase)));
                    if (mbErrorConn?.Target?.Node is ActionNodeViewModel actError && actError.TargetTag != null)
                    {
                        mbErrorTag = ResolveTagIndex(actError.TargetTag, targetProduct);
                    }

                    ushort? mbErrCodeTag = null;
                    var mbErrCodeConn = connectionList.FirstOrDefault(c => c.Source?.Node == mb &&
                        (c.Source == mb.ErrCodeConnector || string.Equals(c.Source.Title, "ErrCode", StringComparison.OrdinalIgnoreCase)));
                    if (mbErrCodeConn?.Target?.Node is ActionNodeViewModel actErrCode && actErrCode.TargetTag != null)
                    {
                        mbErrCodeTag = ResolveTagIndex(actErrCode.TargetTag, targetProduct);
                    }

                    graph.Nodes.Add(LogicNode.CreateModbusRead(
                        mb.Id,
                        mbEnTag,
                        mb.SlaveId,
                        mb.FunctionCode,
                        mb.StartAddress,
                        mb.RegCount,
                        mb.PollIntervalMs,
                        mb.TimeoutMs,
                        mbPinDtos,
                        portIndex: mb.PortIndex,
                        executionOrder: actionOrder++,
                        label: mb.DisplayTitle,
                        validTag: mbValidTag,
                        errorTag: mbErrorTag,
                        errCodeTag: mbErrCodeTag));
                    break;

                case ModbusWriteNodeViewModel mbw:
                    ushort? mbwTrigTag = null;
                    var mbwTrigConn = connectionList.FirstOrDefault(c => c.Target?.Node == mbw &&
                        (string.Equals(c.Target.Title, "Trig", StringComparison.OrdinalIgnoreCase) ||
                         c.Target == mbw.TrigConnector ||
                         c.Target == mbw.InputConnectors.FirstOrDefault()));
                    if (mbwTrigConn?.Source?.Node is InputNodeViewModel mbwTrigInVm && mbwTrigInVm.Tag != null)
                    {
                        mbwTrigTag = ResolveTagIndex(mbwTrigInVm.Tag, targetProduct);
                    }
                    else if (mbwTrigConn?.Source?.Node is TriggerNodeViewModel trigWNode)
                    {
                        var trigIn = connectionList.FirstOrDefault(c => c.Target?.Node == trigWNode);
                        if (trigIn?.Source?.Node is InputNodeViewModel trigInNode && trigInNode.Tag != null)
                        {
                            mbwTrigTag = ResolveTagIndex(trigInNode.Tag, targetProduct);
                        }
                    }

                    ushort? ResolveConnectorTag(ConnectorViewModel? connector, string connectorName)
                    {
                        var conn = connectionList.FirstOrDefault(c => c.Target?.Node == mbw &&
                            (c.Target == connector || string.Equals(c.Target.Title, connectorName, StringComparison.OrdinalIgnoreCase)));
                        if (conn?.Source?.Node is InputNodeViewModel inVm && inVm.Tag != null)
                            return ResolveTagIndex(inVm.Tag, targetProduct);
                        if (conn?.Source?.Node is TriggerNodeViewModel trigNode)
                        {
                            var tIn = connectionList.FirstOrDefault(c => c.Target?.Node == trigNode);
                            if (tIn?.Source?.Node is InputNodeViewModel tInNode && tInNode.Tag != null)
                                return ResolveTagIndex(tInNode.Tag, targetProduct);
                        }
                        if (conn?.Source?.Node is ScaleNodeViewModel sclVm && sclVm.OutputTag != null)
                            return ResolveTagIndex(sclVm.OutputTag, targetProduct);
                        return null;
                    }

                    ushort? mbwChannelTag = ResolveConnectorTag(mbw.ChannelConnector, "Channel");
                    ushort? mbwCommandTag = ResolveConnectorTag(mbw.CommandConnector, "Command");
                    ushort? mbwParamTag = ResolveConnectorTag(mbw.ParamConnector, "Param");

                    var mbwPinDtos = new List<SimplePLC.Protocol.Dto.ModbusMasterPinBindingDto>();
                    foreach (var pin in mbw.Pins)
                    {
                        var dto = pin.ToDto();
                        if (pin.TargetTag != null && pin.TargetTag.Kind != TagKind.None)
                        {
                            dto.TargetTagIndex = ResolveTagIndex(pin.TargetTag, targetProduct);
                        }
                        else
                        {
                            var pinConn = connectionList.FirstOrDefault(c => c.Target?.Node == mbw &&
                                (c.Target == pin.Connector ||
                                 string.Equals(c.Target.Title, pin.Label, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(c.Target.Id, pin.Id, StringComparison.OrdinalIgnoreCase)));
                            if (pinConn?.Source?.Node is InputNodeViewModel pinInNode && pinInNode.Tag != null)
                            {
                                dto.TargetTagIndex = ResolveTagIndex(pinInNode.Tag, targetProduct);
                            }
                            else if (pinConn?.Source?.Node is ScaleNodeViewModel sclVm && sclVm.OutputTag != null)
                            {
                                dto.TargetTagIndex = ResolveTagIndex(sclVm.OutputTag, targetProduct);
                            }
                        }
                        mbwPinDtos.Add(dto);
                    }

                    if (modbusPorts != null)
                    {
                        var targetPort = modbusPorts.FirstOrDefault(p => p.PortIndex == mbw.PortIndex);
                        if (targetPort != null && !targetPort.Enabled)
                        {
                            studioDiagnostics.Add(new(
                                SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                                LocalizationService.Instance.IsVietnamese
                                    ? $"Khối '{mbw.DisplayTitle}' sử dụng Cổng {mbw.PortIndex + 1} ({targetPort.PortName}) nhưng cổng này đang bị vô hiệu hóa trong cấu hình thiết bị."
                                    : $"Block '{mbw.DisplayTitle}' references Port {mbw.PortIndex + 1} ({targetPort.PortName}) which is disabled in device settings.",
                                NodeId: mbw.Id));
                        }
                        else if (targetPort != null && string.Equals(targetPort.Role, "Slave", StringComparison.OrdinalIgnoreCase))
                        {
                            studioDiagnostics.Add(new(
                                SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                                LocalizationService.Instance.IsVietnamese
                                    ? $"Cổng RS-485 #{targetPort.PortIndex + 1} ({targetPort.PortName}) đang ở chế độ Modbus Slave, không thể sử dụng cho khối Modbus Master '{mbw.DisplayTitle}'."
                                    : $"RS-485 Port #{targetPort.PortIndex + 1} ({targetPort.PortName}) is configured as Modbus Slave and cannot be assigned to Modbus Master block '{mbw.DisplayTitle}'.",
                                NodeId: mbw.Id));
                        }
                    }

                    graph.Nodes.Add(LogicNode.CreateModbusWrite(
                        mbw.Id,
                        trigTag: mbwTrigTag,
                        slaveId: mbw.SlaveId,
                        writeMode: mbw.WriteMode,
                        functionCode: mbw.FunctionCode,
                        startAddress: mbw.StartAddress,
                        pointCount: mbw.PointCount,
                        baseAddressCommand: mbw.BaseAddressCommand,
                        baseAddressParam: mbw.BaseAddressParam,
                        channelCount: mbw.ChannelCount,
                        isExclusiveChannel: mbw.IsExclusiveChannel,
                        triggerMode: mbw.TriggerMode,
                        cyclicIntervalMs: mbw.CyclicIntervalMs,
                        timeoutMs: mbw.TimeoutMs,
                        channelTag: mbwChannelTag,
                        commandTag: mbwCommandTag,
                        paramTag: mbwParamTag,
                        portIndex: mbw.PortIndex,
                        executionOrder: actionOrder++,
                        label: mbw.DisplayTitle,
                        pins: mbwPinDtos));
                    break;

                case DirectWriteNodeViewModel dw:
                    int maxDo = targetProduct.Resources?.DigitalOutputs ?? 8;
                    if ((byte)dw.TargetPin >= maxDo)
                    {
                        studioDiagnostics.Add(new(
                            SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                            LocalizationService.Instance.IsVietnamese
                                ? $"Chân ngõ ra DO{(byte)dw.TargetPin} vượt quá số lượng DO phần cứng hỗ trợ ({maxDo} DO)."
                                : $"Hardware pin DO{(byte)dw.TargetPin} exceeds device limit ({maxDo} DO).",
                            NodeId: dw.Id));
                    }

                    ushort? dwTrigTag = null;
                    var dwTrigConn = connectionList.FirstOrDefault(c => c.Target?.Node == dw &&
                        (string.Equals(c.Target.Title, "Trig", StringComparison.OrdinalIgnoreCase) ||
                         c.Target == dw.TrigConnector ||
                         c.Target == dw.InputConnectors.FirstOrDefault()));
                    if (dwTrigConn?.Source?.Node is InputNodeViewModel dwTrigInVm && dwTrigInVm.Tag != null)
                    {
                        dwTrigTag = ResolveTagIndex(dwTrigInVm.Tag, targetProduct);
                    }
                    else if (dwTrigConn?.Source?.Node is TriggerNodeViewModel trigDwNode)
                    {
                        var trigIn = connectionList.FirstOrDefault(c => c.Target?.Node == trigDwNode);
                        if (trigIn?.Source?.Node is InputNodeViewModel trigInNode && trigInNode.Tag != null)
                        {
                            dwTrigTag = ResolveTagIndex(trigInNode.Tag, targetProduct);
                        }
                    }

                    ushort? ResolveDwConnectorTag(ConnectorViewModel? connector, string connectorName)
                    {
                        var conn = connectionList.FirstOrDefault(c => c.Target?.Node == dw &&
                            (c.Target == connector || string.Equals(c.Target.Title, connectorName, StringComparison.OrdinalIgnoreCase)));
                        if (conn?.Source?.Node is InputNodeViewModel inVm && inVm.Tag != null)
                            return ResolveTagIndex(inVm.Tag, targetProduct);
                        if (conn?.Source?.Node is TriggerNodeViewModel trigNode)
                        {
                            var tIn = connectionList.FirstOrDefault(c => c.Target?.Node == trigNode);
                            if (tIn?.Source?.Node is InputNodeViewModel tInNode && tInNode.Tag != null)
                                return ResolveTagIndex(tInNode.Tag, targetProduct);
                        }
                        if (conn?.Source?.Node is ScaleNodeViewModel sclVm && sclVm.OutputTag != null)
                            return ResolveTagIndex(sclVm.OutputTag, targetProduct);
                        return null;
                    }

                    ushort? ResolveDwOutputTag(ConnectorViewModel? connector, string connectorName)
                    {
                        var conn = connectionList.FirstOrDefault(c => c.Source?.Node == dw &&
                            (c.Source == connector || string.Equals(c.Source.Title, connectorName, StringComparison.OrdinalIgnoreCase)));
                        if (conn?.Target?.Node is ActionNodeViewModel actVm && actVm.TargetTag != null)
                            return ResolveTagIndex(actVm.TargetTag, targetProduct);
                        return null;
                    }

                    ushort? dwChannelTag = ResolveDwConnectorTag(dw.ChannelConnector, "Chan")
                        ?? ResolveDwConnectorTag(dw.ChannelConnector, "In")
                        ?? ResolveDwConnectorTag(dw.ChannelConnector, "Duty")
                        ?? ResolveDwConnectorTag(dw.ChannelConnector, "Pulses");
                    ushort? dwParamTag = ResolveDwConnectorTag(dw.ParamConnector, "Param")
                        ?? ResolveDwConnectorTag(dw.ParamConnector, "Freq")
                        ?? ResolveDwConnectorTag(dw.ParamConnector, "En");
                    ushort? dwDoneTag = ResolveDwOutputTag(dw.DoneConnector, "Done");
                    ushort? dwErrorTag = ResolveDwOutputTag(dw.ErrorConnector, "Err");

                    graph.Nodes.Add(LogicNode.CreateDirectWrite(
                        dw.Id,
                        trigTag: dwTrigTag,
                        targetPin: dw.TargetPin,
                        mode: dw.Mode,
                        channelCount: dw.ChannelCount,
                        isExclusiveChannel: dw.IsExclusiveChannel,
                        pulseWidthUs: dw.PulseWidthUs,
                        pwmFrequencyHz: dw.PwmFrequencyHz,
                        triggerMode: dw.TriggerMode,
                        timeoutMs: dw.TimeoutMs,
                        channelTag: dwChannelTag,
                        paramTag: dwParamTag,
                        defaultColorRgb: dw.DefaultColorRgb,
                        executionOrder: actionOrder++,
                        label: dw.DisplayTitle,
                        doneTag: dwDoneTag,
                        errorTag: dwErrorTag));
                    break;

                case HttpClientNodeViewModel http:
                    ushort? ResolveConnectedSourceTag(ConnectionViewModel? conn)
                    {
                        if (conn?.Source?.Node is InputNodeViewModel srcIn && srcIn.Tag != null)
                            return ResolveTagIndex(srcIn.Tag, targetProduct);
                        if (conn?.Source?.Node is ScaleNodeViewModel srcScl && srcScl.OutputTag != null)
                            return ResolveTagIndex(srcScl.OutputTag, targetProduct);
                        if (conn?.Source?.Node is MathNodeViewModel srcMth && srcMth.OutputTag != null)
                            return ResolveTagIndex(srcMth.OutputTag, targetProduct);
                        if (conn?.Source?.Node is ModbusReadNodeViewModel srcMb)
                        {
                            var mbPin = srcMb.Pins.FirstOrDefault(p =>
                                p.Connector == conn.Source ||
                                string.Equals(p.Label, conn.Source.Title, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(p.DisplayTitle, conn.Source.Title, StringComparison.OrdinalIgnoreCase));
                            if (mbPin?.TargetTag != null)
                                return ResolveTagIndex(mbPin.TargetTag, targetProduct);
                        }
                        return null;
                    }

                    ushort? httpDataTag = http.DataTag != null && http.DataTag.Kind != TagKind.None
                        ? ResolveTagIndex(http.DataTag, targetProduct)
                        : null;
                    if (httpDataTag == null)
                    {
                        var httpDataConn = connectionList.FirstOrDefault(c => c.Target?.Node == http &&
                            (c.Target == http.DataConnector || string.Equals(c.Target.Title, "Data", StringComparison.OrdinalIgnoreCase)));
                        httpDataTag = ResolveConnectedSourceTag(httpDataConn);
                    }

                    var compiledHttpFields = new List<SimplePLC.Protocol.Dto.MqttPayloadFieldDto>();
                    if (http.IsCustomTemplateVisible && http.CustomConnectors.Count > 0)
                    {
                        foreach (var c in http.CustomConnectors)
                        {
                            var cConn = connectionList.FirstOrDefault(conn => conn.Target?.Node == http &&
                                (conn.Target == c || string.Equals(conn.Target.Title, c.Title, StringComparison.OrdinalIgnoreCase)));
                            ushort? resolvedCustomTag = ResolveConnectedSourceTag(cConn);
                            if (!resolvedCustomTag.HasValue)
                            {
                                var mappedTag = http.GetCustomConnectorTag(c.Title);
                                if (mappedTag != null && mappedTag.Kind != TagKind.None)
                                {
                                    resolvedCustomTag = ResolveTagIndex(mappedTag, targetProduct);
                                }
                            }
                            if (!resolvedCustomTag.HasValue)
                            {
                                var directTag = targetProduct.Tags.FirstOrDefault(t =>
                                    t.Kind != TagKind.None && string.Equals(t.Name, c.Title, StringComparison.OrdinalIgnoreCase));
                                if (directTag != null)
                                {
                                    resolvedCustomTag = directTag.TagIndex;
                                }
                            }

                            if (resolvedCustomTag.HasValue)
                            {
                                compiledHttpFields.Add(new SimplePLC.Protocol.Dto.MqttPayloadFieldDto
                                {
                                    Key = c.Title,
                                    Unit = string.Empty,
                                    TagIndex = resolvedCustomTag.Value
                                });
                            }
                        }
                    }
                    else
                    {
                        foreach (var f in http.Fields)
                        {
                            var fConn = connectionList.FirstOrDefault(c => c.Target?.Node == http &&
                                (c.Target == f.Connector || (!string.IsNullOrEmpty(f.Key) && string.Equals(c.Target.Title, f.Key, StringComparison.OrdinalIgnoreCase))));
                            ushort? resolvedFieldTag = ResolveConnectedSourceTag(fConn);
                            if (!resolvedFieldTag.HasValue && f.Tag != null && f.Tag.Kind != TagKind.None)
                            {
                                resolvedFieldTag = ResolveTagIndex(f.Tag, targetProduct);
                            }

                            if (resolvedFieldTag.HasValue)
                            {
                                compiledHttpFields.Add(new SimplePLC.Protocol.Dto.MqttPayloadFieldDto
                                {
                                    Key = f.Key ?? string.Empty,
                                    Unit = f.Unit ?? string.Empty,
                                    TagIndex = resolvedFieldTag.Value
                                });
                            }
                        }
                    }

                    graph.Nodes.Add(new LogicNode
                    {
                        Id = http.Id,
                        Kind = LogicNodeKind.HttpClient,
                        Label = http.DisplayTitle,
                        HttpClientData = new HttpClientNodeData
                        {
                            DataInTagIndex = httpDataTag,
                            Url = http.Url,
                            Method = http.Method,
                            CustomHeaders = http.CustomHeaders,
                            TimeoutSec = http.TimeoutSec,
                            TriggerMode = http.TriggerMode,
                            PeriodicIntervalSec = http.PeriodicIntervalSec,
                            PayloadMode = http.PayloadMode,
                            CustomTemplate = http.CustomTemplate,
                            Fields = compiledHttpFields
                        }
                    });
                    break;

                case TcpClientNodeViewModel tcp:
                    var firstTcpTag = tcp.DataTag ?? tcp.Fields.FirstOrDefault(f => f.Tag != null && f.Tag.Kind != TagKind.None)?.Tag;
                    ushort? tcpDataTag = firstTcpTag != null && firstTcpTag.Kind != TagKind.None
                        ? ResolveTagIndex(firstTcpTag, targetProduct)
                        : null;
                    var compiledTcpFields = new List<SimplePLC.Protocol.Dto.MqttPayloadFieldDto>();
                    if (tcp.IsCustomTemplateVisible)
                    {
                        foreach (var c in tcp.CustomConnectors)
                        {
                            var customConn = connectionList.FirstOrDefault(conn => conn.Target?.Node == tcp &&
                                (conn.Target == c || string.Equals(conn.Target.Title, c.Title, StringComparison.OrdinalIgnoreCase)));
                            ushort? resolvedCustomTag = ResolveConnectedSourceTag(customConn);
                            if (!resolvedCustomTag.HasValue)
                            {
                                var assignedTag = tcp.GetCustomConnectorTag(c.Title);
                                if (assignedTag != null && assignedTag.Kind != TagKind.None)
                                {
                                    resolvedCustomTag = ResolveTagIndex(assignedTag, targetProduct);
                                }
                            }
                            if (!resolvedCustomTag.HasValue && tcp.CustomConnectors.Count == 1 && tcpDataTag.HasValue)
                            {
                                resolvedCustomTag = tcpDataTag;
                            }
                            if (resolvedCustomTag.HasValue)
                            {
                                compiledTcpFields.Add(new SimplePLC.Protocol.Dto.MqttPayloadFieldDto
                                {
                                    Key = c.Title,
                                    Unit = string.Empty,
                                    TagIndex = resolvedCustomTag.Value
                                });
                            }
                        }
                    }
                    else
                    {
                        foreach (var f in tcp.Fields)
                        {
                            var fConn = connectionList.FirstOrDefault(c => c.Target?.Node == tcp &&
                                (c.Target == f.Connector || (!string.IsNullOrEmpty(f.Key) && string.Equals(c.Target.Title, f.Key, StringComparison.OrdinalIgnoreCase))));
                            ushort? resolvedFieldTag = ResolveConnectedSourceTag(fConn);
                            if (!resolvedFieldTag.HasValue && f.Tag != null && f.Tag.Kind != TagKind.None)
                            {
                                resolvedFieldTag = ResolveTagIndex(f.Tag, targetProduct);
                            }
                            if (resolvedFieldTag.HasValue)
                            {
                                compiledTcpFields.Add(new SimplePLC.Protocol.Dto.MqttPayloadFieldDto
                                {
                                    Key = f.Key ?? string.Empty,
                                    Unit = f.Unit ?? string.Empty,
                                    TagIndex = resolvedFieldTag.Value
                                });
                            }
                        }
                    }
                    graph.Nodes.Add(new LogicNode
                    {
                        Id = tcp.Id,
                        Kind = LogicNodeKind.TcpClient,
                        Label = tcp.DisplayTitle,
                        TcpClientData = new TcpClientNodeData
                        {
                            DataInTagIndex = tcpDataTag,
                            RemoteHost = tcp.RemoteHost,
                            RemotePort = tcp.RemotePort,
                            ReconnectDelaySec = tcp.ReconnectDelaySec,
                            HeartbeatIntervalSec = tcp.HeartbeatIntervalSec,
                            HeartbeatPayload = tcp.HeartbeatPayload,
                            RegistrationType = tcp.RegistrationType,
                            RegistrationPayload = tcp.RegistrationPayload,
                            TriggerMode = tcp.TriggerMode,
                            PeriodicIntervalSec = tcp.PeriodicIntervalSec,
                            PayloadMode = tcp.PayloadMode,
                            CustomTemplate = tcp.CustomTemplate,
                            Fields = compiledTcpFields
                        }
                    });
                    break;

                case MathNodeViewModel math:
                    ushort? mathOutTag = math.OutputTag != null && math.OutputTag.Kind != TagKind.None
                        ? ResolveTagIndex(math.OutputTag, targetProduct)
                        : null;

                    var mathData = new MathNodeData
                    {
                        Operator = math.Operator,
                        TypeMode = math.TypeMode,
                        OutTagIndex = mathOutTag
                    };

                    foreach (var pin in math.Pins)
                    {
                        ushort? pinTag = pin.Tag != null && pin.Tag.Kind != TagKind.None
                            ? ResolveTagIndex(pin.Tag, targetProduct)
                            : null;

                        mathData.Pins.Add(new MathPinData
                        {
                            Id = pin.Id,
                            Label = pin.Label,
                            TagIndex = pinTag,
                            IsConstant = pin.IsConstant,
                            ConstantValue = pin.ConstantValue
                        });
                    }

                    graph.Nodes.Add(new LogicNode
                    {
                        Id = math.Id,
                        Kind = LogicNodeKind.Math,
                        Label = math.DisplayTitle,
                        MathData = mathData
                    });
                    break;

                default:
                    studioDiagnostics.Add(new(SimplePLC.Studio.Models.DiagnosticSeverity.Error, LocalizationService.Tr("DiagUnsupportedNode"), NodeId: node.Id, IsHardAuthoringError: true));
                    break;
            }
        }

        // 2. Build POCO Graph Edges
        var validNodeIds = new HashSet<string>(graph.Nodes.Select(n => n.Id));
        foreach (var conn in connectionList)
        {
            if (conn.Source?.Node != null && conn.Target?.Node != null)
            {
                // Chỉ bổ sung cạnh nếu cả Source Node và Target Node đều có mặt trong đồ thị.
                // Tránh lỗi kỹ thuật "Target/Source node '<GUID>' not found" khi một khối macro dở dang chưa được nạp vào đồ thị.
                if (validNodeIds.Contains(conn.Source.Node.Id) && validNodeIds.Contains(conn.Target.Node.Id))
                {
                    graph.Edges.Add(new LogicEdge(
                        conn.Source.Node.Id,
                        conn.Target.Node.Id,
                        conn.Source.Title,
                        conn.Target.Title));
                }
            }
        }

        // 3. Delegate to Core Application Compiler
        var coreResult = _coreCompiler.Compile(graph, targetProduct);

        if (coreResult.Program != null && coreResult.Program.Rules.Count > targetProduct.MaxRules)
        {
            studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                string.Format(LocalizationService.Instance.IsVietnamese
                    ? "Tổng số Rule sinh ra ({0}) vượt quá giới hạn tối đa của thiết bị '{1}' ({2} rules)."
                    : "Compiled rule count ({0}) exceeds maximum capacity of device '{1}' ({2} rules).",
                    coreResult.Program.Rules.Count, targetProduct.ProductName, targetProduct.MaxRules),
                IsHardAuthoringError: true));
        }

        // 4. Map Diagnostics
        foreach (var diag in coreResult.Diagnostics)
        {
            var severity = diag.Severity switch
            {
                SimplePLC.Application.Logic.Compilation.DiagnosticSeverity.Error => SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                SimplePLC.Application.Logic.Compilation.DiagnosticSeverity.Warning => SimplePLC.Studio.Models.DiagnosticSeverity.Warning,
                _ => SimplePLC.Studio.Models.DiagnosticSeverity.Info
            };

            var msg = LocalizeDiagnostic(diag, nodeList);
            bool isHard = severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error && IsHardCoreErrorCode(diag.Code);

            studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                severity,
                msg,
                NodeId: diag.NodeId,
                FieldName: diag.FieldName,
                RelatedNodeIds: diag.RelatedNodeIds,
                IsHardAuthoringError: isHard));
        }

        // 5. Project Domain Rules to RuleItemModels for UI display
        var rules = new List<RuleItemModel>();
        if (coreResult.Program != null)
        {
            var allTags = tagCatalog?.AllTags ?? (IEnumerable<TagModel>)Array.Empty<TagModel>();
            foreach (var domainRule in coreResult.Program.Rules)
            {
                var ruleItem = RuleItemModel.FromDomainRule(domainRule, allTags);
                ruleItem.Id = $"R{domainRule.RuleIndex + 1}";

                // Gắn SourceMap attribution từ Macro (Disassembly attribution)
                if (coreResult.Program.SourceMap.TryGetValue(domainRule.RuleIndex, out var origin))
                {
                    ruleItem.DiagramId = origin.SourceNodeId;
                    string labelPart = !string.IsNullOrWhiteSpace(origin.DisplayLabel) ? $" \"{origin.DisplayLabel}\"" : "";
                    int macroRuleCount = coreResult.Program.SourceMap.Values.Count(v => v.SourceNodeId == origin.SourceNodeId);
                    if (macroRuleCount <= 0) macroRuleCount = 2;
                    ruleItem.MacroAttribution = $"{origin.MacroType}{labelPart} ({origin.ExpansionIndex + 1}/{macroRuleCount})";
                }

                ruleItem.UpdateNarrative();
                rules.Add(ruleItem);
            }
        }

        return new SimplePLC.Studio.Models.CompileResult(rules, studioDiagnostics, coreResult.Program);
    }

    private static string LocalizeDiagnostic(SimplePLC.Application.Logic.Compilation.CompileDiagnostic diag, IReadOnlyList<GraphNodeViewModel>? nodes = null)
    {
        var targetNode = !string.IsNullOrEmpty(diag.NodeId)
            ? nodes?.FirstOrDefault(n => n.Id == diag.NodeId)
            : null;
        var nodeLabel = targetNode?.DisplayTitle ?? (!string.IsNullOrEmpty(diag.NodeId) ? "Node" : diag.FieldName ?? "");

        var key = "Diag_" + diag.Code;
        var template = LocalizationService.Tr(key);
        if (template != key)
        {
            try
            {
                if (template.Contains("{0}"))
                {
                    if (diag.Code == SimplePLC.Application.Logic.Compilation.RuleDependencyGraph.ErrCircularDependency ||
                        diag.Code == SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrCycleDetected)
                    {
                        var cyclePath = diag.Message
                            .Replace("Cycle detected in logic graph: ", "")
                            .Replace("Graph contains a circular dependency: ", "");
                        return string.Format(template, cyclePath);
                    }

                    // Handle templates with {1} placeholder (e.g. Counter port name CU/CD)
                    if (template.Contains("{1}"))
                    {
                        var portName = diag.FieldName ?? "";
                        return string.Format(template, nodeLabel, portName);
                    }

                    return string.Format(template, nodeLabel);
                }
                return template;
            }
            catch
            {
                return template;
            }
        }

        // Fallback: If no localized template found, sanitize any raw GUIDs from the core message
        var fallbackMsg = diag.Message;
        if (!string.IsNullOrEmpty(diag.NodeId) && !string.IsNullOrEmpty(nodeLabel))
        {
            fallbackMsg = fallbackMsg.Replace(diag.NodeId, nodeLabel);
            if (diag.NodeId.Length >= 8)
            {
                fallbackMsg = fallbackMsg.Replace(diag.NodeId[..8], nodeLabel);
            }
        }
        return fallbackMsg;
    }

    private static void ValidateNodeEndpointAndStringLimits(
        IReadOnlyList<GraphNodeViewModel> nodeList,
        List<SimplePLC.Studio.Models.Diagnostic> studioDiagnostics,
        BlockProtocolLimits limits)
    {
        bool isVi = LocalizationService.Instance.IsVietnamese;

        foreach (var http in nodeList.OfType<HttpClientNodeViewModel>())
        {
            if (!SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateHttpUrl(http.Url, out string urlErr, limits.HttpUrlMaxChars, isVi))
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, $"[DTU HTTP] {urlErr}", NodeId: http.Id, IsHardAuthoringError: true));
            }
            if (!SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateHttpHeaders(http.CustomHeaders, out string hdrErr, limits.HttpHeadersMaxChars, isVi))
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, $"[DTU HTTP] {hdrErr}", NodeId: http.Id, IsHardAuthoringError: true));
            }
            if (http.IsCustomTemplateVisible && !string.IsNullOrEmpty(http.CustomTemplate))
            {
                if (http.CustomTemplate.Contains("{unit}", StringComparison.Ordinal))
                {
                    string msg = isVi
                        ? $"[DTU HTTP] Mẫu Payload của '{http.DisplayTitle}' chứa token không được hỗ trợ: {{unit}}."
                        : $"[DTU HTTP] Payload template on '{http.DisplayTitle}' contains unsupported token: {{unit}}.";
                    studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                        SimplePLC.Studio.Models.DiagnosticSeverity.Error, msg, NodeId: http.Id, IsHardAuthoringError: true));
                }

                int httpTagCount = http.CustomConnectors.Count;
                var httpCalc = SimplePLC.Protocol.Utils.MqttPayloadLengthCalculator.Calculate(http.CustomTemplate, httpTagCount);
                if (System.Text.Encoding.UTF8.GetByteCount(http.CustomTemplate) > limits.HttpBodyMaxChars ||
                    httpCalc.WorstCaseLength > limits.HttpBodyMaxChars ||
                    httpCalc.IsExceeded)
                {
                    string msg = isVi
                        ? $"[DTU HTTP] Mẫu Payload của '{http.DisplayTitle}' vượt quá giới hạn tối đa {limits.HttpBodyMaxChars} bytes sau khi bung token (Xấu nhất: {httpCalc.WorstCaseLength} bytes)."
                        : $"[DTU HTTP] Payload template on '{http.DisplayTitle}' exceeds hardware limit of {limits.HttpBodyMaxChars} bytes after token expansion (Worst-case: {httpCalc.WorstCaseLength} bytes).";
                    studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                        SimplePLC.Studio.Models.DiagnosticSeverity.Error, msg, NodeId: http.Id, IsHardAuthoringError: true));
                }
            }
            if (http.Fields.Count > limits.MaxHttpFieldsPerSlot)
            {
                string msg = isVi
                    ? $"[DTU HTTP] Khối '{http.DisplayTitle}' có {http.Fields.Count} trường, vượt quá giới hạn {limits.MaxHttpFieldsPerSlot} trường của phần cứng."
                    : $"[DTU HTTP] Block '{http.DisplayTitle}' has {http.Fields.Count} fields, exceeding hardware limit of {limits.MaxHttpFieldsPerSlot}.";
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, msg, NodeId: http.Id, IsHardAuthoringError: true));
            }
            if (http.IsFieldsMode && http.Fields.Count > 1)
            {
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                var dupKeys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var f in http.Fields)
                {
                    string key = string.IsNullOrWhiteSpace(f.Key) ? (f.Tag?.Name ?? "field") : f.Key.Trim();
                    if (!seenKeys.Add(key))
                    {
                        dupKeys.Add(key);
                    }
                }
                if (dupKeys.Count > 0)
                {
                    string dupList = string.Join(", ", dupKeys.Select(k => $"'{k}'"));
                    string msg = isVi
                        ? $"[DTU HTTP] Khối '{http.DisplayTitle}' có JSON Field Key bị trùng: {dupList}."
                        : $"[DTU HTTP] Block '{http.DisplayTitle}' has duplicate JSON Field Key(s): {dupList}.";
                    studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                        SimplePLC.Studio.Models.DiagnosticSeverity.Error, msg, NodeId: http.Id, IsHardAuthoringError: true));
                }
            }
        }

        var tcpNodesList = nodeList.OfType<TcpClientNodeViewModel>().ToList();
        if (tcpNodesList.Count > limits.MaxTcpClientBlocks)
        {
            string msg = isVi
                ? $"Số lượng khối TCP Client ({tcpNodesList.Count}) vượt quá giới hạn tối đa {limits.MaxTcpClientBlocks} slot của phần cứng."
                : $"TCP Client count ({tcpNodesList.Count}) exceeds maximum hardware limit of {limits.MaxTcpClientBlocks} slots.";
            studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                msg,
                NodeId: tcpNodesList[limits.MaxTcpClientBlocks].Id,
                IsHardAuthoringError: true));
        }

        foreach (var tcp in tcpNodesList)
        {
            if (!SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpHost(tcp.RemoteHost, out string hostErr, isVi, limits.TcpHostMaxChars))
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, $"[DTU TCP] {hostErr}", NodeId: tcp.Id, IsHardAuthoringError: true));
            }
            if (!SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpHeartbeat(tcp.HeartbeatPayload, out string hbErr, isVi, limits.TcpHeartbeatMaxChars))
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, $"[DTU TCP] {hbErr}", NodeId: tcp.Id, IsHardAuthoringError: true));
            }
            if (!SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpRegistration(tcp.RegistrationPayload, out string regErr, isVi, limits.TcpRegistrationMaxChars))
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, $"[DTU TCP] {regErr}", NodeId: tcp.Id, IsHardAuthoringError: true));
            }
            if (!string.IsNullOrEmpty(tcp.CustomTemplate) &&
                System.Text.Encoding.UTF8.GetByteCount(tcp.CustomTemplate) > limits.TcpTemplateMaxChars)
            {
                string tplErr = isVi
                    ? $"Mẫu Payload của '{tcp.DisplayTitle}' vượt quá giới hạn tối đa {limits.TcpTemplateMaxChars} bytes."
                    : $"Payload template on '{tcp.DisplayTitle}' exceeds limit of {limits.TcpTemplateMaxChars} bytes.";
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, $"[DTU TCP] {tplErr}", NodeId: tcp.Id, IsHardAuthoringError: true));
            }
        }

        foreach (var mqttPub in nodeList.OfType<MqttPublishNodeViewModel>())
        {
            if (!SimplePLC.Domain.Validation.MqttTopicValidator.Validate(mqttPub.Topic, out string topicErr, limits.MqttPubTopicMaxChars))
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, topicErr, NodeId: mqttPub.Id, IsHardAuthoringError: true));
            }
            if (!string.IsNullOrEmpty(mqttPub.CustomTemplate) &&
                System.Text.Encoding.UTF8.GetByteCount(mqttPub.CustomTemplate) > limits.MqttTemplateMaxChars)
            {
                string msg = isVi
                    ? $"Mẫu Payload của '{mqttPub.DisplayTitle}' vượt quá giới hạn tối đa {limits.MqttTemplateMaxChars} bytes của phần cứng."
                    : $"Payload template on '{mqttPub.DisplayTitle}' exceeds hardware limit of {limits.MqttTemplateMaxChars} bytes.";
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, msg, NodeId: mqttPub.Id, IsHardAuthoringError: true));
            }
        }

        foreach (var mqttSub in nodeList.OfType<MqttSubscribeNodeViewModel>())
        {
            if (!SimplePLC.Domain.Validation.MqttTopicValidator.ValidateSubscribe(mqttSub.Topic, out string subTopicErr, limits.MqttSubTopicMaxChars))
            {
                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error, subTopicErr, NodeId: mqttSub.Id, IsHardAuthoringError: true));
            }
            foreach (var pin in mqttSub.Pins)
            {
                if (!string.IsNullOrEmpty(pin.JsonPath) &&
                    System.Text.Encoding.UTF8.GetByteCount(pin.JsonPath) > limits.MqttSubJsonKeyMaxChars)
                {
                    string msg = isVi
                        ? $"JSON Key '{pin.JsonPath}' trên '{mqttSub.DisplayTitle}' vượt quá giới hạn tối đa {limits.MqttSubJsonKeyMaxChars} ký tự của phần cứng."
                        : $"JSON Key '{pin.JsonPath}' on '{mqttSub.DisplayTitle}' exceeds hardware limit of {limits.MqttSubJsonKeyMaxChars} chars.";
                    studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                        SimplePLC.Studio.Models.DiagnosticSeverity.Error, msg, NodeId: mqttSub.Id, IsHardAuthoringError: true));
                }
            }
        }
    }

    private static void ValidateInputWireTypes(
        IReadOnlyList<GraphNodeViewModel> nodeList,
        IReadOnlyList<ConnectionViewModel> connectionList,
        List<SimplePLC.Studio.Models.Diagnostic> studioDiagnostics)
    {
        bool isVi = LocalizationService.Instance.IsVietnamese;

        foreach (var inp in nodeList.OfType<InputNodeViewModel>())
        {
            bool hasBoolPin = false;
            bool hasRegisterPin = false;

            var outgoing = connectionList
                .Where(c => c.Source?.Node == inp && c.Target?.Node != null)
                .ToList();

            foreach (var conn in outgoing)
            {
                var req = InputPinTypeContract.GetRequirement(conn.Target);
                if (req == PinTypeRequirement.BoolOnly) hasBoolPin = true;
                else if (req == PinTypeRequirement.RegisterOnly) hasRegisterPin = true;

                if (inp.Tag != null && inp.Tag.Kind != TagKind.None && !InputPinTypeContract.IsTagCompatible(inp.Tag, req))
                {
                    string expected = InputPinTypeContract.GetRequirementLabel(req, isVi);
                    string targetTitle = conn.Target!.Node!.DisplayTitle;
                    string pinTitle = conn.Target.Title;
                    string msg = isVi
                        ? $"Sai kiểu dây nối: Tag '{inp.Tag.Name}' ({inp.Tag.DataType}) không thể nối vào chân '{pinTitle}' của khối '{targetTitle}' (yêu cầu {expected})."
                        : $"Wire type mismatch: Tag '{inp.Tag.Name}' ({inp.Tag.DataType}) cannot connect to pin '{pinTitle}' on '{targetTitle}' (requires {expected}).";

                    studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                        SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                        msg,
                        NodeId: conn.Target.Node.Id,
                        FieldName: pinTitle,
                        IsHardAuthoringError: true));
                }
            }

            if (hasBoolPin && hasRegisterPin)
            {
                string conflictMsg = isVi
                    ? $"Xung đột kiểu dây nối trên '{inp.DisplayTitle}': khối Input đang nối đồng thời vào chân yêu cầu BOOL và chân yêu cầu Thanh ghi."
                    : $"Wire type conflict on '{inp.DisplayTitle}': Input node is wired to both BOOL-only and Register-only targets.";

                studioDiagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                    SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                    conflictMsg,
                    NodeId: inp.Id,
                    IsHardAuthoringError: true));
            }
        }
    }

    private static void AddCapacityOverflowDiagnostics<TNode>(
        List<SimplePLC.Studio.Models.Diagnostic> diagnostics,
        IReadOnlyList<TNode> nodes,
        int maxAllowed,
        string message)
        where TNode : GraphNodeViewModel
    {
        var overflow = nodes.Skip(maxAllowed).ToList();
        if (overflow.Count == 0)
        {
            diagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                message,
                IsHardAuthoringError: true));
            return;
        }

        var relatedIds = overflow.Select(n => n.Id).ToList();
        foreach (var node in overflow)
        {
            diagnostics.Add(new SimplePLC.Studio.Models.Diagnostic(
                SimplePLC.Studio.Models.DiagnosticSeverity.Error,
                message,
                NodeId: node.Id,
                RelatedNodeIds: relatedIds,
                IsHardAuthoringError: true));
        }
    }

    private static bool IsHardCoreErrorCode(string? code) => code is
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrGuardNotBoolean or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrCapacityExceeded or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrTagNotFound or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrMathNoScratch or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrMathDivZero or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrMathTypeMismatch or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrCircularDependency or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrConflictingWriters or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrUnsupportedWriterCombination or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrIndeterminateOrdering or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrModbusPortSlaveConflict or
        SimplePLC.Application.Logic.Compilation.RuleCompiler.ErrActionReadOnlyTarget or
        SimplePLC.Application.Logic.Compilation.CommunicationCapacityPolicy.ErrOutboundCapacityExceeded or
        SimplePLC.Application.Logic.Compilation.CommunicationCapacityPolicy.ErrMqttSubCapacityExceeded or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrSameNode or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrActionSource or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrInputTarget or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrInputToAction or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrInputToGuard or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrTriggerToTrigger or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrChainedGuards or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrGuardToTrigger or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrInvalidTransition or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrMultipleInputsOnPort or
        SimplePLC.Application.Logic.Graph.GraphGrammarV1.ErrCycleDetected;

    private static ushort ResolveTagIndex(TagModel? tag, ProductDefinition product)
    {
        if (tag == null || tag.Kind == TagKind.None) return 0;
        ushort idx = (ushort)tag.Index;
        var def = product.FindTagByIndex(idx);
        if (def != null && string.Equals(def.Name, tag.Name, StringComparison.OrdinalIgnoreCase))
            return idx;
        var byName = product.FindTagByName(tag.Name);
        return byName?.TagIndex ?? idx;
    }
}

