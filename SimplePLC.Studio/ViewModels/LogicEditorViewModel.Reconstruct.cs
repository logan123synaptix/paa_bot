namespace SimplePLC.Studio.ViewModels;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;

public partial class LogicEditorViewModel
{
    /// <summary>
    /// Tái dựng toàn bộ sơ đồ Function Block Diagram (FBD) và các mạch mạng Logic từ hình ảnh thiết bị (Full Device Image).
    /// Khôi phục chính xác: Khối MODBUS_READ (Slave, FC, Pins, Cổng), Khối MQTT_PUB (Topic, QoS, Payload Fields),
    /// Khối Action đèn báo Valid/Error và toàn bộ hệ thống dây nối tín hiệu (Connections).
    /// </summary>
    public void ReconstructFullGraphFromDevice(FullDeviceConfigurationDto config, IEnumerable<RuleItemModel> rules)
    {
        RecordSnapshot("Reconstruct Full Graph From Device");

        Connections.Clear();
        Nodes.Clear();
        SelectedNode = null;

        var ruleList = rules?.ToList() ?? new List<RuleItemModel>();
        CurrentDiagramId = Guid.NewGuid().ToString("N");
        foreach (var r in ruleList)
        {
            r.DiagramId = CurrentDiagramId;
        }

        if (ruleList.Count > 0)
        {
            EditingRuleId = ruleList.Count == 1 ? ruleList[0].Id : string.Join(", ", ruleList.Select(r => r.Id));
        }

        var consumedRuleIds = new HashSet<string>();

        double currentY = 80;

        // 1. Dựng lại các khối Modbus RTU Master Read
        if (config.ModbusMasterReads != null && config.ModbusMasterReads.Count > 0)
        {
            foreach (var mb in config.ModbusMasterReads)
            {
                var mbReadNode = new ModbusReadNodeViewModel
                {
                    PortIndex = mb.PortIndex,
                    SlaveId = mb.SlaveId,
                    FunctionCode = (ModbusMasterFunctionCode)mb.FunctionCode,
                    StartAddress = mb.StartAddress,
                    RegCount = mb.RegCount,
                    PollIntervalMs = mb.PollIntervalMs,
                    TimeoutMs = mb.TimeoutMs,
                    IsTimeoutCustomized = true,
                    ReadMode = (ModbusReadMode)mb.ReadMode,
                    Location = new Point(80, currentY)
                };

                if (mb.Pins != null)
                {
                    int pinIdx = 0;
                    foreach (var pin in mb.Pins)
                    {
                        var pinVm = ModbusPinBindingViewModel.FromDto(pin);
                        var targetTag = TagCatalog.AllTags.FirstOrDefault(t => t.Index == pin.TargetTagIndex);
                        pinVm.TargetTag = targetTag;
                        mbReadNode.Pins.Add(pinVm);

                        // Dựng Action đích trên Canvas cho thanh ghi nhận dữ liệu từ chân Modbus
                        if (targetTag != null)
                        {
                            var actTarget = new ActionNodeViewModel(targetTag)
                            {
                                CustomLabel = $"➔ {targetTag.Name}",
                                ActionType = ActionType.SET_TAG,
                                Location = new Point(520, currentY + 180 + pinIdx * 90)
                            };
                            Nodes.Add(actTarget);
                            if (pinVm.Connector != null && actTarget.InputConnectors.Count > 0)
                            {
                                Connect(pinVm.Connector, actTarget.InputConnectors[0]);
                            }

                            var matchedRule = ruleList.FirstOrDefault(r => r.ActionTag?.Index == targetTag.Index);
                            if (matchedRule != null) consumedRuleIds.Add(matchedRule.Id);
                        }
                        pinIdx++;
                    }
                }

                Nodes.Add(mbReadNode);

                // Dựng Action Đèn báo Valid nếu có ValidTagIndex
                if (mb.ValidTagIndex.HasValue)
                {
                    var validTag = TagCatalog.AllTags.FirstOrDefault(t => t.Index == mb.ValidTagIndex.Value);
                    if (validTag != null)
                    {
                        var actValid = new ActionNodeViewModel(validTag)
                        {
                            ActionType = ActionType.SET_TAG,
                            ActionParam = 1,
                            Location = new Point(520, currentY - 20)
                        };
                        Nodes.Add(actValid);
                        Connect(mbReadNode.ValidConnector, actValid.InputConnectors[0]);

                        var matchedRule = ruleList.FirstOrDefault(r => r.ActionTag?.Index == validTag.Index);
                        if (matchedRule != null) consumedRuleIds.Add(matchedRule.Id);
                    }
                }

                // Dựng Action Đèn báo Error nếu có ErrorTagIndex
                if (mb.ErrorTagIndex.HasValue)
                {
                    var errorTag = TagCatalog.AllTags.FirstOrDefault(t => t.Index == mb.ErrorTagIndex.Value);
                    if (errorTag != null)
                    {
                        var actError = new ActionNodeViewModel(errorTag)
                        {
                            ActionType = ActionType.SET_TAG,
                            ActionParam = 1,
                            Location = new Point(520, currentY + 80)
                        };
                        Nodes.Add(actError);
                        Connect(mbReadNode.ErrorConnector, actError.InputConnectors[0]);

                        var matchedRule = ruleList.FirstOrDefault(r => r.ActionTag?.Index == errorTag.Index);
                        if (matchedRule != null) consumedRuleIds.Add(matchedRule.Id);
                    }
                }

                currentY += 260;
            }
        }

        // 2. Dựng lại các khối Modbus RTU Master Write
        if (config.ModbusMasterWrites != null && config.ModbusMasterWrites.Count > 0)
        {
            foreach (var mw in config.ModbusMasterWrites)
            {
                var mbWriteNode = new ModbusWriteNodeViewModel(mw.SlaveId, mw.WriteMode)
                {
                    FunctionCode = mw.FunctionCode,
                    StartAddress = mw.StartAddress,
                    PointCount = mw.PointCount,
                    PortIndex = mw.PortIndex,
                    CyclicIntervalMs = mw.CyclicIntervalMs,
                    TimeoutMs = mw.TimeoutMs,
                    IsTimeoutCustomized = true,
                    TriggerMode = mw.TriggerMode,
                    Location = new Point(80, currentY)
                };

                if (mw.Pins != null)
                {
                    foreach (var pin in mw.Pins)
                    {
                        var pinVm = ModbusPinBindingViewModel.FromDto(pin);
                        pinVm.TargetTag = TagCatalog.AllTags.FirstOrDefault(t => t.Index == pin.TargetTagIndex);
                        mbWriteNode.Pins.Add(pinVm);
                    }
                }

                Nodes.Add(mbWriteNode);
                currentY += 260;
            }
        }

        // 3. Dựng lại các khối MQTT Telemetry Publish
        if (config.MqttTelemetries != null && config.MqttTelemetries.Count > 0)
        {
            foreach (var mq in config.MqttTelemetries)
            {
                var dataTag = mq.DataTagIndex.HasValue
                    ? TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && t.Index == mq.DataTagIndex.Value)
                    : null;
                var triggerTag = mq.EnTagIndex.HasValue
                    ? TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && t.Index == mq.EnTagIndex.Value)
                    : null;

                var mqTagIndices = (mq.Fields ?? new List<MqttPayloadFieldDto>()).Select(f => f.TagIndex).ToArray();
                SimplePLC.Protocol.Codec.ParsedTemplateFieldsResult? parsedMq = null;
                bool mqParsedToFields = string.Equals(mq.PayloadMode, "Custom", StringComparison.OrdinalIgnoreCase) &&
                    SimplePLC.Protocol.Codec.PayloadTemplateParser.TryParseToFields(mq.CustomTemplate, mqTagIndices, out parsedMq);

                var mqttPubNode = new MqttPublishNodeViewModel(dataTag, mq.Topic)
                {
                    Qos = mq.Qos,
                    PublishMode = string.Equals(mq.PublishMode, "Periodic", StringComparison.OrdinalIgnoreCase) ? "Cyclic" : mq.PublishMode,
                    IntervalMs = mq.IntervalMs,
                    PayloadMode = mqParsedToFields ? "JSON" : mq.PayloadMode,
                    Deadband = mq.Deadband,
                    Retain = mq.Retain,
                    CustomTemplate = mq.CustomTemplate,
                    IncludeDevice = mqParsedToFields ? parsedMq!.IncludeDevice : mq.IncludeDevice,
                    IncludeTimestamp = mqParsedToFields ? parsedMq!.IncludeTimestamp : mq.IncludeTimestamp,
                    WrapValues = mqParsedToFields && parsedMq!.WrapValues,
                    TriggerTag = triggerTag,
                    Location = new Point(520, currentY)
                };

                var mbReadsOnCanvas = Nodes.OfType<ModbusReadNodeViewModel>().ToList();

                if (mqParsedToFields && parsedMq != null)
                {
                    foreach (var pf in parsedMq.Fields)
                    {
                        var tag = TagCatalog.AllTags.FirstOrDefault(t => t.Index == pf.TagIndex);
                        mqttPubNode.AddFieldWithDetails(pf.Key, tag, string.Empty);
                    }
                }
                else if (mq.Fields != null)
                {
                    int fieldIdx = 0;
                    foreach (var f in mq.Fields)
                    {
                        var tag = TagCatalog.AllTags.FirstOrDefault(t => t.Index == f.TagIndex);
                        var matchingPin = mbReadsOnCanvas.SelectMany(m => m.Pins).FirstOrDefault(p => p.TargetTag?.Index == f.TagIndex);
                        string fieldKey = matchingPin != null
                            ? matchingPin.Label.ToLowerInvariant()
                            : (!string.IsNullOrWhiteSpace(f.Key) && !f.Key.StartsWith("tag_") ? f.Key : (tag != null ? tag.Name.ToLowerInvariant() : $"tag_{f.TagIndex}"));

                        mqttPubNode.AddFieldWithDetails(fieldKey, tag, f.Unit ?? "");
                        fieldIdx++;
                    }
                }

                Nodes.Add(mqttPubNode);
                currentY += Math.Max(260, (mq.Fields?.Count ?? 1) * 75 + 40);
            }
        }

        // 4. Dựng lại các khối MQTT Subscription
        if (config.MqttSubscriptions != null && config.MqttSubscriptions.Count > 0)
        {
            foreach (var ms in config.MqttSubscriptions)
            {
                var mqttSubNode = new MqttSubscribeNodeViewModel(ms.Topic);
                mqttSubNode.LoadFromDto(ms, TagCatalog);
                mqttSubNode.Location = new Point(80, currentY);

                Nodes.Add(mqttSubNode);
                currentY += 260;
            }
        }

        // 5. Dựng lại các khối DirectWrite / PULSE_OUT (SPX Sort-to-Light, UCS16703, PWM)
        if (config.DirectWrites != null && config.DirectWrites.Count > 0)
        {
            foreach (var dw in config.DirectWrites)
            {
                var dwNode = new DirectWriteNodeViewModel(dw.TargetPin, dw.Mode)
                {
                    ChannelCount = dw.ChannelCount,
                    IsExclusiveChannel = dw.IsExclusiveChannel,
                    PulseWidthUs = dw.PulseWidthUs,
                    PwmFrequencyHz = dw.PwmFrequencyHz,
                    TriggerMode = dw.TriggerMode,
                    TimeoutMs = dw.TimeoutMs,
                    Location = new Point(560, currentY)
                };

                Nodes.Add(dwNode);
                currentY += 260;
            }
        }

        // 5.1. Dựng lại các khối Function Block Timer (TON, TOF, TP)
        if (config.Timers != null && config.Timers.Count > 0)
        {
            foreach (var timer in config.Timers)
            {
                if (timer.Mode == SPLC_TimerMode.DISABLED) continue;

                TagModel? inTag = null;
                TagModel? qTag = null;
                if (timer.RuleRef > 0 && timer.RuleRef <= ruleList.Count)
                {
                    int refIdx = timer.RuleRef - 1;
                    var refRule = ruleList[refIdx];
                    inTag = refRule.TriggerTag;
                    qTag = refRule.ActionTag;
                    consumedRuleIds.Add(refRule.Id);

                    // Với TP Timer, rule tại RuleRef thường là _TP_EXPIRE (TriggerTag == qTag); tìm rule _TP_START liền trước để lấy inTag gốc
                    if (timer.Mode == SPLC_TimerMode.TP &&
                        inTag != null && qTag != null &&
                        inTag.Kind == qTag.Kind && inTag.Index == qTag.Index)
                    {
                        for (int k = refIdx - 1; k >= 0; k--)
                        {
                            var prev = ruleList[k];
                            if (prev.ActionTag != null &&
                                prev.ActionTag.Kind == qTag.Kind &&
                                prev.ActionTag.Index == qTag.Index &&
                                prev.TriggerTag != null &&
                                !(prev.TriggerTag.Kind == qTag.Kind && prev.TriggerTag.Index == qTag.Index))
                            {
                                inTag = prev.TriggerTag;
                                consumedRuleIds.Add(prev.Id);
                                break;
                            }
                        }
                    }

                    // Tiêu thụ các rule hạ tầng anh em (_TON_OFF, _CYCLE_*) có cùng qTag hoặc inTag liền kề
                    if (qTag != null && inTag != null)
                    {
                        foreach (var sibling in ruleList)
                        {
                            if (sibling.ActionTag != null &&
                                sibling.ActionTag.Kind == qTag.Kind &&
                                sibling.ActionTag.Index == qTag.Index &&
                                sibling.TriggerTag != null &&
                                sibling.TriggerTag.Kind == inTag.Kind &&
                                sibling.TriggerTag.Index == inTag.Index)
                            {
                                consumedRuleIds.Add(sibling.Id);
                            }
                        }
                    }
                }

                var timerNode = new TimerNodeViewModel(
                    mode: timer.Mode.ToString(),
                    inTag: inTag,
                    qTag: qTag,
                    presetMs: timer.PresetMs)
                {
                    Location = new Point(80, currentY)
                };
                Nodes.Add(timerNode);

                if (qTag != null)
                {
                    var timerActionNode = new ActionNodeViewModel(qTag)
                    {
                        Location = new Point(340, currentY)
                    };
                    Nodes.Add(timerActionNode);
                    Connect(timerNode.OutputConnectors[0], timerActionNode.InputConnectors[0]);
                }

                currentY += 220;
            }
        }

        // 5.2. Dựng lại các khối Function Block Counter (CTU, CTD, CTUD, HSC)
        if (config.Counters != null && config.Counters.Count > 0)
        {
            foreach (var counter in config.Counters)
            {
                if (counter.Mode == SPLC_CounterMode.DISABLED) continue;

                var cvTag = counter.RetainTagIndex != ModbusRegisterMap.FbCounterRetainNone
                    ? TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && t.Index == counter.RetainTagIndex)
                    : null;

                var counterNode = new CounterNodeViewModel(
                    mode: counter.Mode.ToString(),
                    cvTag: cvTag,
                    presetValue: counter.PresetValue)
                {
                    Location = new Point(80, currentY)
                };
                Nodes.Add(counterNode);
                currentY += 220;
            }
        }

        // 5.3. Dựng lại các khối HTTP Client từ Option A Outbound Slots (BlockKind = 1)
        if (config.HttpClientConfigs != null && config.HttpClientConfigs.Count > 0)
        {
            foreach (var h in config.HttpClientConfigs)
            {
                var dataTag = h.DataTagIndex.HasValue
                    ? TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && t.Index == h.DataTagIndex.Value)
                    : null;

                var hTagIndices = (h.Fields ?? new List<HttpClientFieldSlotDto>()).Select(f => f.TagIndex).ToArray();
                SimplePLC.Protocol.Codec.ParsedTemplateFieldsResult? parsedHttp = null;
                bool httpParsedToFields = h.PayloadMode == DtuPayloadMode.Custom &&
                    SimplePLC.Protocol.Codec.PayloadTemplateParser.TryParseToFields(h.CustomTemplate, hTagIndices, out parsedHttp);

                string payloadMode = httpParsedToFields
                    ? "JSON"
                    : h.PayloadMode switch
                    {
                        DtuPayloadMode.Custom => "Custom",
                        _ => "JSON"
                    };

                var httpNode = new HttpClientNodeViewModel(
                    string.IsNullOrWhiteSpace(h.Url) ? "http://api.myserver.com/telemetry" : h.Url,
                    h.Method == DtuHttpMethod.Put ? "PUT" : "POST")
                {
                    CustomHeaders = h.CustomHeaders ?? string.Empty,
                    TimeoutSec = h.TimeoutSec > 0 ? h.TimeoutSec : (ushort)10,
                    PeriodicIntervalSec = h.PeriodicIntervalSec > 0 ? h.PeriodicIntervalSec : (ushort)5,
                    TriggerMode = h.TriggerMode == DtuHttpTriggerMode.Periodic ? "Cyclic" : "Event",
                    PayloadMode = payloadMode,
                    CustomTemplate = h.CustomTemplate ?? string.Empty,
                    DataTag = dataTag,
                    Location = new Point(560, currentY)
                };

                if (httpParsedToFields && parsedHttp != null)
                {
                    foreach (var pf in parsedHttp.Fields)
                    {
                        var tag = TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && t.Index == pf.TagIndex);
                        httpNode.Fields.Add(new HttpPayloadFieldViewModel
                        {
                            Key = pf.Key,
                            Unit = string.Empty,
                            Tag = tag
                        });
                    }
                }
                else if (h.Fields != null)
                {
                    foreach (var f in h.Fields)
                    {
                        var tag = TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && t.Index == f.TagIndex);
                        httpNode.Fields.Add(new HttpPayloadFieldViewModel
                        {
                            Key = f.Key ?? string.Empty,
                            Unit = f.Unit ?? string.Empty,
                            Tag = tag
                        });
                    }
                }

                Nodes.Add(httpNode);

                if (h.TrigTagIndex.HasValue)
                {
                    var trigTag = TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && t.Index == h.TrigTagIndex.Value);
                    if (trigTag != null)
                    {
                        var inTrig = new InputNodeViewModel(trigTag) { Location = new Point(260, currentY) };
                        Nodes.Add(inTrig);
                        Connect(inTrig.OutputConnectors[0], httpNode.TrigConnector);
                    }
                }

                void WireHttpOutput(ushort? tagIndex, ConnectorViewModel sourceConn, int yOffset)
                {
                    if (!tagIndex.HasValue) return;
                    var matchedRules = ruleList.Where(r => r.TriggerTag?.Index == tagIndex.Value).ToList();
                    foreach (var mr in matchedRules)
                    {
                        consumedRuleIds.Add(mr.Id);
                    }

                    var outTag = matchedRules.FirstOrDefault()?.ActionTag
                        ?? TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && t.Index == tagIndex.Value);
                    if (outTag == null) return;
                    var actOut = new ActionNodeViewModel(outTag)
                    {
                        ActionType = ActionType.SET_TAG,
                        ActionParam = 1,
                        Location = new Point(880, currentY + yOffset)
                    };
                    Nodes.Add(actOut);
                    Connect(sourceConn, actOut.InputConnectors[0]);
                }

                WireHttpOutput(h.BusyTagIndex, httpNode.BusyConnector, -40);
                WireHttpOutput(h.DoneTagIndex, httpNode.DoneConnector, 30);
                WireHttpOutput(h.ErrorTagIndex, httpNode.ErrorConnector, 100);
                WireHttpOutput(h.StatusCodeTagIndex, httpNode.StatusCodeConnector, 170);

                currentY += 260;
            }
        }

        // 5.4. Dựng lại tối đa 2 khối TCP Client độc lập từ 0x3C00..0x3D9F
        if (config.TcpClientConfigs != null && config.TcpClientConfigs.Count > 0)
        {
            foreach (var t in config.TcpClientConfigs)
            {
                var dataTag = t.DataTagIndex.HasValue
                    ? TagCatalog.AllTags.FirstOrDefault(tag => tag.Kind != TagKind.None && tag.Index == t.DataTagIndex.Value)
                    : null;

                var tcpNode = new TcpClientNodeViewModel(
                    string.IsNullOrWhiteSpace(t.RemoteHost) ? "192.168.1.100" : t.RemoteHost,
                    t.RemotePort > 0 ? t.RemotePort : (ushort)8888)
                {
                    ReconnectDelaySec = t.ReconnectDelaySec,
                    HeartbeatIntervalSec = t.HeartbeatIntervalSec,
                    HeartbeatPayload = t.HeartbeatPayload ?? string.Empty,
                    RegistrationType = t.RegistrationType.ToString(),
                    RegistrationPayload = t.RegistrationPayload ?? string.Empty,
                    TriggerMode = t.IsCyclicTrigger ? "Cyclic" : "Event",
                    PeriodicIntervalSec = t.IntervalSec > 0 ? t.IntervalSec : (ushort)5,
                    PayloadMode = "Custom",
                    CustomTemplate = t.CustomTemplate ?? string.Empty,
                    DataTag = dataTag,
                    Location = new Point(560, currentY)
                };
                Nodes.Add(tcpNode);

                if (t.SendTagIndex.HasValue)
                {
                    var sendTag = TagCatalog.AllTags.FirstOrDefault(tag => tag.Kind != TagKind.None && tag.Index == t.SendTagIndex.Value);
                    if (sendTag != null)
                    {
                        var inSend = new InputNodeViewModel(sendTag) { Location = new Point(260, currentY) };
                        Nodes.Add(inSend);
                        Connect(inSend.OutputConnectors[0], tcpNode.TrigConnector);
                    }
                }

                void WireTcpOutput(ushort? tagIndex, ConnectorViewModel sourceConn, int yOffset)
                {
                    if (!tagIndex.HasValue) return;
                    var matchedRules = ruleList.Where(r => r.TriggerTag?.Index == tagIndex.Value).ToList();
                    foreach (var mr in matchedRules)
                    {
                        consumedRuleIds.Add(mr.Id);
                    }

                    var outTag = matchedRules.FirstOrDefault()?.ActionTag
                        ?? TagCatalog.AllTags.FirstOrDefault(tag => tag.Kind != TagKind.None && tag.Index == tagIndex.Value);
                    if (outTag == null) return;
                    var actOut = new ActionNodeViewModel(outTag)
                    {
                        ActionType = ActionType.SET_TAG,
                        ActionParam = 1,
                        Location = new Point(880, currentY + yOffset)
                    };
                    Nodes.Add(actOut);
                    Connect(sourceConn, actOut.InputConnectors[0]);
                }

                WireTcpOutput(t.ConnectedTagIndex, tcpNode.ConnectedConnector, -40);
                WireTcpOutput(t.BusyTagIndex, tcpNode.BusyConnector, -10);
                WireTcpOutput(t.DoneTagIndex, tcpNode.DoneConnector, 30);
                WireTcpOutput(t.ErrorTagIndex, tcpNode.ErrorConnector, 100);

                currentY += 220;
            }
        }
        // 5.4b. Fallback Dựng lại khối DTU TCP Client từ DtuConfig nếu thiết bị đang bật DTU Serial Bridge
        else if (config.DtuConfig != null && config.DtuConfig.Enabled)
        {
            var dtu = config.DtuConfig;
            if (dtu.TcpConfig != null && (dtu.UplinkMode == DtuUplinkMode.TcpClient || dtu.UplinkMode == DtuUplinkMode.TcpServer || dtu.TcpConfig.Enabled))
            {
                var t = dtu.TcpConfig;
                var tcpNode = new TcpClientNodeViewModel(
                    string.IsNullOrWhiteSpace(t.RemoteHost) ? "192.168.1.100" : t.RemoteHost,
                    t.RemotePort > 0 ? t.RemotePort : (ushort)8888)
                {
                    ReconnectDelaySec = t.ReconnectDelaySec,
                    HeartbeatIntervalSec = t.HeartbeatIntervalSec > 0 ? t.HeartbeatIntervalSec : (ushort)30,
                    HeartbeatPayload = t.HeartbeatPayload ?? string.Empty,
                    RegistrationType = t.RegistrationType.ToString(),
                    RegistrationPayload = t.RegistrationPayload ?? string.Empty,
                    PayloadMode = dtu.PayloadMode == DtuPayloadMode.Raw ? "Raw" : "Custom",
                    Location = new Point(560, currentY)
                };
                Nodes.Add(tcpNode);
                currentY += 220;
            }
        }

        // 6. Các Rule logic chuẩn còn lại (không nằm trong macro của Modbus hay Subsystems)
        var remainingRules = ruleList.Where(r => !consumedRuleIds.Contains(r.Id)).ToList();
        if (remainingRules.Count > 0)
        {
            double startX = 60;
            foreach (var rule in remainingRules)
            {
                InputNodeViewModel? inpNode = null;
                if (rule.TriggerTag != null && rule.TriggerTag.Kind != TagKind.None)
                {
                    inpNode = new InputNodeViewModel(rule.TriggerTag)
                    {
                        Location = new Point(startX, currentY)
                    };
                    Nodes.Add(inpNode);
                }

                var trigNode = new TriggerNodeViewModel
                {
                    TriggerType = rule.TriggerType,
                    ForMs = rule.ForMs,
                    CompareOp = rule.CompareOp,
                    ThresholdLo = rule.ThresholdLo,
                    ThresholdHi = rule.ThresholdHi,
                    Location = new Point(startX + 240, currentY)
                };
                Nodes.Add(trigNode);

                if (inpNode != null)
                {
                    Connect(inpNode.OutputConnectors[0], trigNode.InputConnectors[0]);
                }

                ConnectorViewModel outConnector = trigNode.OutputConnectors[0];

                bool hasValidGuard = rule.GuardTag != null &&
                                     rule.GuardTag.Kind != TagKind.None &&
                                     !string.Equals(rule.GuardTag.Name, "NONE", StringComparison.OrdinalIgnoreCase);

                if (hasValidGuard && rule.GuardTag != null)
                {
                    var grdNode = new GuardNodeViewModel(rule.GuardTag)
                    {
                        Negate = rule.GuardNegated,
                        Location = new Point(startX + 480, currentY)
                    };
                    Nodes.Add(grdNode);
                    Connect(outConnector, grdNode.InputConnectors[0]);
                    outConnector = grdNode.OutputConnectors[0];
                }

                if (rule.ActionTag != null && rule.ActionTag.Kind != TagKind.None)
                {
                    double actionX = hasValidGuard ? (startX + 720) : (startX + 480);
                    var actNode = new ActionNodeViewModel(rule.ActionTag)
                    {
                        ActionType = rule.ActionType,
                        ActionParam = rule.ActionParam,
                        Location = new Point(actionX, currentY)
                    };
                    Nodes.Add(actNode);
                    Connect(outConnector, actNode.InputConnectors[0]);
                }

                currentY += 260;
            }
        }

        CompileAndSaveRules(true);
    }
}
