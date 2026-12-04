using System.Linq;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử độc lập TDD cho cơ chế đồng bộ dây nối Input <-> Toàn bộ các khối FBD:
/// - Input mới kéo từ Toolbox mặc định là null (no tag selected).
/// - Cắm Input rỗng vào khối đã cấu hình sẵn -> Input nhận Tag của khối, không ghi đè mất cấu hình.
/// - Sau khi đã nối, đổi Input.Tag -> khối đích cập nhật theo Input (kèm DataType 1 chiều).
/// </summary>
public sealed class InputModbusMqttWireSyncTests
{
    private static (TagCatalogViewModel Catalog, LogicEditorViewModel Editor) CreateEditor()
    {
        var catalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(catalog, _ => { });
        var editor = new LogicEditorViewModel(catalog, ruleTable, uiDispatcher: a => a())
        {
            DebounceDelayMs = 0
        };
        editor.Nodes.Clear();
        return (catalog, editor);
    }

    [Fact]
    public void Toolbox_CreateInputNode_DefaultsToNoTagSelected()
    {
        var (_, editor) = CreateEditor();
        using (editor)
        {
            var input = Assert.IsType<InputNodeViewModel>(editor.CreateNodeInstance("Input"));
            Assert.Null(input.Tag);
        }
    }

    [Fact]
    public void Connect_EmptyInput_ToPreconfiguredModbusWritePin_PreservesPinTagAndPopulatesInput()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
            vreg0.DataType = TagDataType.Float32;
            var do0 = catalog.AllTags.First(t => t.Name == "DO0");

            var mbWriteReg = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters);
            var regPin = new ModbusPinBindingViewModel { Label = "Out1", TargetTag = vreg0 };
            mbWriteReg.Pins.Add(regPin);
            mbWriteReg.SyncConnectors();

            var mbWriteCoil = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters);
            mbWriteCoil.FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleCoils;
            var coilPin = new ModbusPinBindingViewModel { Label = "In_1", TargetTag = do0 };
            mbWriteCoil.Pins.Add(coilPin);
            mbWriteCoil.SyncConnectors();

            var emptyIn1 = new InputNodeViewModel();
            var emptyIn2 = new InputNodeViewModel();

            editor.Nodes.Add(mbWriteReg);
            editor.Nodes.Add(mbWriteCoil);
            editor.Nodes.Add(emptyIn1);
            editor.Nodes.Add(emptyIn2);

            // Act
            editor.Connect(emptyIn1.OutputConnectors[0], mbWriteReg.InputConnectors.First(c => c.Title == "Out1"));
            editor.Connect(emptyIn2.OutputConnectors[0], mbWriteCoil.InputConnectors.First(c => c.Title == "In_1"));

            // Assert: Giữ nguyên Tag đã config trên MB_WRITE và tự điền lên Input
            Assert.Same(vreg0, regPin.TargetTag);
            Assert.Equal(ModbusDataType.Real, regPin.DataType);
            Assert.Same(vreg0, emptyIn1.Tag);

            Assert.Same(do0, coilPin.TargetTag);
            Assert.Equal(ModbusDataType.Bool, coilPin.DataType);
            Assert.Same(do0, emptyIn2.Tag);
        }
    }

    [Fact]
    public void Connect_EmptyInput_ToPreconfiguredMqttPublish_PreservesNodeAndFieldTagsAndPopulatesInput()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
            var di0 = catalog.AllTags.First(t => t.Name == "DI0");
            var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");

            var mqttSingle = new MqttPublishNodeViewModel { DataTag = ai0, TriggerTag = di0 };
            var emptyValIn = new InputNodeViewModel();
            var emptyTrigIn = new InputNodeViewModel();

            var mqttFields = new MqttPublishNodeViewModel { PayloadMode = "JSON" };
            var field = new MqttPayloadFieldViewModel { Key = "temp", Tag = vreg1 };
            mqttFields.Fields.Add(field);
            mqttFields.SynchronizeConnectors();
            var emptyFieldIn = new InputNodeViewModel();

            editor.Nodes.Add(mqttSingle);
            editor.Nodes.Add(mqttFields);
            editor.Nodes.Add(emptyValIn);
            editor.Nodes.Add(emptyTrigIn);
            editor.Nodes.Add(emptyFieldIn);

            // Act
            editor.Connect(emptyValIn.OutputConnectors[0], mqttSingle.DefaultValConnector);
            editor.Connect(emptyTrigIn.OutputConnectors[0], mqttSingle.TriggerConnector);
            editor.Connect(emptyFieldIn.OutputConnectors[0], field.Connector!);

            // Assert
            Assert.Same(ai0, mqttSingle.DataTag);
            Assert.Same(ai0, emptyValIn.Tag);
            Assert.Same(di0, mqttSingle.TriggerTag);
            Assert.Same(di0, emptyTrigIn.Tag);
            Assert.Same(vreg1, field.Tag);
            Assert.Same(vreg1, emptyFieldIn.Tag);
        }
    }

    [Fact]
    public void Connect_EmptyInput_ToPreconfiguredHttpAndTcp_PreservesDataTagAndPopulatesInput()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");

            var http = new HttpClientNodeViewModel { DataTag = ai0 };
            var tcp = new TcpClientNodeViewModel { DataTag = vreg0 };
            var emptyHttpIn = new InputNodeViewModel();
            var emptyTcpIn = new InputNodeViewModel();

            editor.Nodes.Add(http);
            editor.Nodes.Add(tcp);
            editor.Nodes.Add(emptyHttpIn);
            editor.Nodes.Add(emptyTcpIn);

            // Act
            editor.Connect(emptyHttpIn.OutputConnectors[0], http.DataConnector);
            editor.Connect(emptyTcpIn.OutputConnectors[0], tcp.DataInConnector);

            // Assert
            Assert.Same(ai0, http.DataTag);
            Assert.Same(ai0, emptyHttpIn.Tag);
            Assert.Same(vreg0, tcp.DataTag);
            Assert.Same(vreg0, emptyTcpIn.Tag);
        }
    }

    [Fact]
    public void Connect_EmptyInput_ToPreconfiguredLogicBlocks_PreservesExistingTagAndPopulatesInput()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var di0 = catalog.AllTags.First(t => t.Name == "DI0");
            var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
            var vflag0 = catalog.AllTags.First(t => t.Name == "VFLAG0");

            var trig = new TriggerNodeViewModel { InputTag = di0 };
            var guard = new GuardNodeViewModel(vflag0);
            var cmp = new ComparatorNodeViewModel(ai0);
            var scale = new ScaleNodeViewModel(ai0, null);
            var math = new MathNodeViewModel();
            math.Pins[0].Tag = ai0;

            var inTrig = new InputNodeViewModel();
            var inGuard = new InputNodeViewModel();
            var inCmp = new InputNodeViewModel();
            var inScale = new InputNodeViewModel();
            var inMath = new InputNodeViewModel();

            editor.Nodes.Add(trig);
            editor.Nodes.Add(guard);
            editor.Nodes.Add(cmp);
            editor.Nodes.Add(scale);
            editor.Nodes.Add(math);
            editor.Nodes.Add(inTrig);
            editor.Nodes.Add(inGuard);
            editor.Nodes.Add(inCmp);
            editor.Nodes.Add(inScale);
            editor.Nodes.Add(inMath);

            // Act
            editor.Connect(inTrig.OutputConnectors[0], trig.InputConnectors[0]);
            editor.Connect(inGuard.OutputConnectors[0], guard.InputConnectors[0]);
            editor.Connect(inCmp.OutputConnectors[0], cmp.InputConnectors[0]);
            editor.Connect(inScale.OutputConnectors[0], scale.InputConnectors[0]);
            editor.Connect(inMath.OutputConnectors[0], math.InputConnectors[0]);

            // Assert
            Assert.Same(di0, trig.InputTag);
            Assert.Same(di0, inTrig.Tag);
            Assert.Same(vflag0, guard.GuardTag);
            Assert.Same(vflag0, inGuard.Tag);
            Assert.Same(ai0, cmp.InputTag);
            Assert.Same(ai0, inCmp.Tag);
            Assert.Same(ai0, scale.InputTag);
            Assert.Same(ai0, inScale.Tag);
            Assert.Same(ai0, math.Pins[0].Tag);
            Assert.Same(ai0, inMath.Tag);
        }
    }

    [Fact]
    public void AfterConnect_ChangingInputTag_UpdatesAllTargetBlocksAndDataType()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
            vreg0.DataType = TagDataType.Int32;
            var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");
            vreg1.DataType = TagDataType.Float32;
            var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
            var ai1 = catalog.AllTags.First(t => t.Name == "AI1");

            var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters);
            var pin = new ModbusPinBindingViewModel { Label = "Val", TargetTag = vreg0 };
            mbWrite.Pins.Add(pin);
            mbWrite.SyncConnectors();

            var mqtt = new MqttPublishNodeViewModel { DataTag = ai0 };
            var http = new HttpClientNodeViewModel { DataTag = ai0 };
            var tcp = new TcpClientNodeViewModel { DataTag = vreg0 };

            var inMb = new InputNodeViewModel();
            var inMqtt = new InputNodeViewModel();
            var inHttp = new InputNodeViewModel();
            var inTcp = new InputNodeViewModel();

            editor.Nodes.Add(mbWrite);
            editor.Nodes.Add(mqtt);
            editor.Nodes.Add(http);
            editor.Nodes.Add(tcp);
            editor.Nodes.Add(inMb);
            editor.Nodes.Add(inMqtt);
            editor.Nodes.Add(inHttp);
            editor.Nodes.Add(inTcp);

            editor.Connect(inMb.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "Val"));
            editor.Connect(inMqtt.OutputConnectors[0], mqtt.DefaultValConnector);
            editor.Connect(inHttp.OutputConnectors[0], http.DataConnector);
            editor.Connect(inTcp.OutputConnectors[0], tcp.DataInConnector);

            // Ban đầu Input rỗng đã nhận tag cấu hình sẵn
            Assert.Same(vreg0, inMb.Tag);
            Assert.Equal(ModbusDataType.Int16, pin.DataType);

            // Act: Người dùng chủ động đổi Tag trên Input -> các khối phải đổi theo
            inMb.Tag = vreg1;
            inMqtt.Tag = ai1;
            inHttp.Tag = ai1;
            inTcp.Tag = vreg1;

            // Assert
            Assert.Same(vreg1, pin.TargetTag);
            Assert.Equal(ModbusDataType.Real, pin.DataType);
            Assert.Same(ai1, mqtt.DataTag);
            Assert.Same(ai1, http.DataTag);
            Assert.Same(vreg1, tcp.DataTag);
        }
    }

    [Fact]
    public void Disconnect_HttpAndTcpDataPins_ClearsDataTagCleanly()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");

            var http = new HttpClientNodeViewModel();
            var tcp = new TcpClientNodeViewModel();
            var inHttp = new InputNodeViewModel(ai0);
            var inTcp = new InputNodeViewModel(vreg0);

            editor.Nodes.Add(http);
            editor.Nodes.Add(tcp);
            editor.Nodes.Add(inHttp);
            editor.Nodes.Add(inTcp);

            editor.Connect(inHttp.OutputConnectors[0], http.DataConnector);
            editor.Connect(inTcp.OutputConnectors[0], tcp.DataInConnector);
            Assert.Same(ai0, http.DataTag);
            Assert.Same(vreg0, tcp.DataTag);

            var httpConn = editor.Connections.First(c => c.Target == http.DataConnector);
            var tcpConn = editor.Connections.First(c => c.Target == tcp.DataInConnector);
            editor.RemoveConnection(httpConn);
            editor.RemoveConnection(tcpConn);

            Assert.Null(http.DataTag);
            Assert.Null(tcp.DataTag);
        }
    }
}
