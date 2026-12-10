using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimplePLC.Application.Abstractions;
using SimplePLC.Application.Services;
using SimplePLC.Domain.Models;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử TDD đảm bảo các thao tác Manual Control trên một dòng trong LiveWatch
/// không khóa (CanExecute = false) toàn bộ các dòng khác gây nháy bảng khi đang chờ I/O.
/// </summary>
public sealed class LiveWatchConcurrencyTests
{
    private sealed class PendingDiagnosticGateway : IDiagnosticGateway
    {
        public bool ShouldGate { get; set; } = true;
        public TaskCompletionSource<bool> WriteGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<(ushort TagIndex, int Value)> Writes { get; } = new();

        public Task<DiagnosticStatusDto> ReadDiagnosticStatusAsync(byte slaveId = 1, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DiagnosticStatusDto(SPLC_DiagState.DIAG_CONTROL, SPLC_DiagFlags.NONE, 5000, default));

        public Task<DiagnosticStatusDto> SendDiagnosticCommandAsync(byte slaveId, SPLC_DiagCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DiagnosticStatusDto(
                command == SPLC_DiagCommand.ENTER_DIAG ? SPLC_DiagState.DIAG_CONTROL : default,
                SPLC_DiagFlags.NONE,
                5000,
                default));

        public async Task WriteTagValueAsync(byte slaveId, ushort tagIndex, int rawValue, CancellationToken cancellationToken = default)
        {
            if (ShouldGate)
            {
                await WriteGate.Task.ConfigureAwait(false);
            }
            lock (Writes)
            {
                Writes.Add((tagIndex, rawValue));
            }
        }

        public Task WriteTagsBatchAsync(byte slaveId, ushort startTagIndex, IReadOnlyList<int> rawValues, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private static (LiveWatchViewModel vm, DiagnosticControlService diag, PendingDiagnosticGateway gateway) CreateSetup()
    {
        var store = new RuntimeStateStore();
        store.InitializeProduct(ProductDefinition.CreateRemoteIo8Di8Do4Ai());

        var gateway = new PendingDiagnosticGateway();
        var diag = new DiagnosticControlService(gateway);

        var vm = new LiveWatchViewModel(store, diag);
        vm.IsManualModeActive = true;

        return (vm, diag, gateway);
    }

    [Fact]
    public async Task ForceTagBooleanCommand_WhileInFlight_KeepsCanExecuteTrueForOtherRows()
    {
        // Arrange
        var (vm, _, gateway) = CreateSetup();
        using var _ = vm;

        var do0 = vm.AllTags.First(t => t.Name == "DO0");
        var do1 = vm.AllTags.First(t => t.Name == "DO1");

        // Act: Bắt đầu Force DO0 (đang treo chờ phản hồi COM/Modbus)
        var inFlightTask = vm.ForceTagBooleanCommand.ExecuteAsync(do0);

        // Assert: Trong lúc DO0 đang chờ, CanExecute cho các dòng khác (DO1) KHÔNG được biến thành false
        Assert.True(vm.ForceTagBooleanCommand.CanExecute(do1));

        var secondTask = vm.ForceTagBooleanCommand.ExecuteAsync(do1);

        // Release gate
        gateway.WriteGate.SetResult(true);
        await Task.WhenAll(inFlightTask, secondTask);

        Assert.Equal(1, do0.RawValue);
        Assert.True(do0.IsForced);
        Assert.Equal(1, do1.RawValue);
        Assert.True(do1.IsForced);
    }

    [Fact]
    public async Task ReleaseTagCommand_WhileInFlight_KeepsCanExecuteTrueForOtherRows()
    {
        // Arrange: Pre-force DO0 & DO1 trước khi bật gate
        var (vm, diag, gateway) = CreateSetup();
        using var _ = vm;

        var do0 = vm.AllTags.First(t => t.Name == "DO0");
        var do1 = vm.AllTags.First(t => t.Name == "DO1");

        gateway.ShouldGate = false;
        await diag.ForceTagAsync(do0.Index, 1);
        await diag.ForceTagAsync(do1.Index, 1);
        do0.ApplyManualOverride(1);
        do1.ApplyManualOverride(1);

        // Bật gate để mô phỏng ReleaseTagAsync đang chờ COM/Modbus
        gateway.ShouldGate = true;

        // Act
        var releaseTask0 = vm.ReleaseTagCommand.ExecuteAsync(do0);

        // Assert: ReleaseTagCommand trên DO1 vẫn phải CanExecute = true
        Assert.True(vm.ReleaseTagCommand.CanExecute(do1));

        var releaseTask1 = vm.ReleaseTagCommand.ExecuteAsync(do1);
        gateway.WriteGate.SetResult(true);
        await Task.WhenAll(releaseTask0, releaseTask1);

        Assert.False(do0.IsForced);
        Assert.False(do1.IsForced);
    }
}
