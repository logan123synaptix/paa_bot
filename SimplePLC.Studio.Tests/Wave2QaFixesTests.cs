using System.Buffers.Binary;
using System.IO;
using System.Windows;
using SimplePLC.Domain.Enums;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Protocol.Security;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử hồi quy TDD cho toàn bộ các lỗi Đợt 2 (Wave 2):
/// RuleBinaryEncoder, RuntimeEngine NaN, MqttSubscribe 32-char wildcard, TagCsvService multiline,
/// ProjectEncryptionCodec iteration cap, ProjectFileService null Metadata, TcpClient 0s Save/Load, và Brute-Force reconnect.
/// </summary>
public sealed class Wave2QaFixesTests
{
    [Fact]
    public void RuleBinaryEncoder_NonFiniteInt32Thresholds_ClampsSafelyWithoutWrappingToIntMin()
    {
        var rule = new RuleItemModel
        {
            ThresholdLo = double.NaN,
            ThresholdHi = double.PositiveInfinity
        };

        byte[] buffer = new byte[RuleBinaryEncoder.RuleRecordSize];
        RuleBinaryEncoder.EncodeRule(rule, buffer);

        int encodedLo = BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(0, 4));
        int encodedHi = BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(4, 4));
        Assert.Equal(0, encodedLo);
        Assert.Equal(0, encodedHi);
    }

    [Fact]
    public void RuntimeEngine_CompareFloatNeqWithNaN_ReturnsTrue()
    {
        var catalog = new TagCatalogViewModel();
        var aiTag = catalog.AllTags.First(t => t.Kind == TagKind.AnalogInput);
        aiTag.DataType = TagDataType.Float32;
        aiTag.Value = BitConverter.SingleToInt32Bits(float.NaN);

        var doTag = catalog.AllTags.First(t => t.Kind == TagKind.DiscreteOutput);
        var rule = new RuleItemModel
        {
            Enabled = true,
            TriggerTag = aiTag,
            TriggerType = TriggerType.ON_CHANGE,
            CompareOp = CompareOp.NEQ,
            ThresholdLo = 10.0,
            ActionTag = doTag,
            ActionType = ActionType.SET_TAG,
            ActionParam = 1
        };

        var engine = new RuntimeEngine(catalog.AllTags.ToList());
        engine.Scan(new[] { rule }, 100);

        Assert.Equal(1, doTag.Value);
    }

    [Fact]
    public void MqttSubscribeNode_ValidWildcardAndOver32Chars_FollowsSubscribeRules()
    {
        var sub = new MqttSubscribeNodeViewModel("spx/station/+/cmd");
        Assert.False(sub.HasTopicError);

        sub.SanitizeTopic();
        Assert.Equal("spx/station/+/cmd", sub.Topic);

        sub.Topic = "spx/factory/station_01/line_02/long_topic_name";
        Assert.True(sub.HasTopicError);
        sub.SanitizeTopic();
        Assert.True(sub.Topic.Length <= 32);
    }

    [Fact]
    public void TagCsvService_MultilineAliasAndCommaName_RoundTripsWithoutSplittingRows()
    {
        var catalog = new TagCatalogViewModel();
        var tag = catalog.AllTags.First(t => t.Kind == TagKind.VirtualRegister);
        string originalAlias = "Line 1\nLine 2 \"Quoted\"";
        tag.Alias = originalAlias;

        string csvPath = Path.Combine(Path.GetTempPath(), $"wave2_csv_{Guid.NewGuid():N}.csv");
        try
        {
            TagCsvService.ExportCsv(csvPath, new[] { tag });
            tag.Alias = "ResetBeforeImport";

            var (_, _, errors) = TagCsvService.ImportCsv(csvPath, catalog);
            Assert.Empty(errors);
            Assert.Equal(originalAlias, tag.Alias);
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    [Fact]
    public void ProjectEncryptionCodec_ExcessiveIterationsHeader_ThrowsImmediatelyWithoutHang()
    {
        byte[] crafted = new byte[64];
        System.Text.Encoding.ASCII.GetBytes("SPLCENC1").CopyTo(crafted, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(crafted.AsSpan(8, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(crafted.AsSpan(10, 2), 1);
        BinaryPrimitives.WriteInt32LittleEndian(crafted.AsSpan(12, 4), int.MaxValue);

        Assert.Throws<InvalidDataException>(() => ProjectEncryptionCodec.Decrypt(crafted, "secret"));
    }

    [Fact]
    public void ProjectFileService_SaveWithNullMetadata_DoesNotThrowNullReference()
    {
        string path = Path.Combine(Path.GetTempPath(), $"wave2_nullmeta_{Guid.NewGuid():N}.synx");
        try
        {
            var model = new ProjectModel { Metadata = null! };
            ProjectFileService.SaveProject(path, model, allowEmptyOverwrite: true);
            Assert.True(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void TcpClientNode_ZeroHeartbeatAndZeroReconnect_PreservedAcrossSaveAndLoad()
    {
        var vm = new MainViewModel(uiDispatcher: a => a()) { MessageBoxHandler = (_, _, _, _) => { } };
        vm.NewProject();

        var tcp = new TcpClientNodeViewModel("10.0.0.5", 9000)
        {
            HeartbeatIntervalSec = 0,
            ReconnectDelaySec = 0,
            Location = new Point(100, 100)
        };
        vm.LogicEditorVM.Nodes.Add(tcp);

        string path = Path.Combine(Path.GetTempPath(), $"wave2_tcp_{Guid.NewGuid():N}.synx");
        try
        {
            vm.CurrentProjectPath = path;
            vm.SaveProject();
            vm.NewProject();
            vm.LoadProjectFile(path);

            var reloaded = vm.LogicEditorVM.Nodes.OfType<TcpClientNodeViewModel>().Single();
            Assert.Equal((ushort)0, reloaded.HeartbeatIntervalSec);
            Assert.Equal((ushort)0, reloaded.ReconnectDelaySec);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task McuSecurityModule_WrongPasswordAcrossReconnects_StillTriggersBruteForceLockout()
    {
        byte[] vendorSecret = Enumerable.Range(0x41, 32).Select(i => (byte)i).ToArray();
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(vendorSecret);
        mcuSec.SetPlcPassword("RealPass#99");

        var sim = new McuReferenceSimulator();
        var rtuServer = new McuModbusRtuServer(sim, slaveId: 1) { SecurityModule = mcuSec };

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            var session = new SecureTunnelSession(NativeSecureChannelProvider.CreateBestAvailable(), rootCaPubXY, vendorSecret);
            await using var client = new SecureModbusRtuClient((tx, ct) => rtuServer.ProcessFrameAsync(tx, ct), session, 1);
            await client.ConnectAsync();
            bool unlocked = await client.UnlockPlcAsync($"WrongPass{attempt}");
            Assert.False(unlocked);
        }

        var lockedSession = new SecureTunnelSession(NativeSecureChannelProvider.CreateBestAvailable(), rootCaPubXY, vendorSecret);
        await using var lockedClient = new SecureModbusRtuClient((tx, ct) => rtuServer.ProcessFrameAsync(tx, ct), lockedSession, 1);
        await lockedClient.ConnectAsync();
        bool unlocked6 = await lockedClient.UnlockPlcAsync("RealPass#99");
        Assert.False(unlocked6);
    }
}
