using System.Security.Cryptography;
using SimplePLC.Application.Abstractions;
using SimplePLC.Application.Models;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Protocol.Security;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử độc lập toàn diện cho luồng nhập, thử lại, hủy bỏ và đổi/xóa mật khẩu thiết bị PLC
/// từ tầng <see cref="MainViewModel"/> xuyên suốt tới <see cref="SecureTunnelSession"/> và <see cref="McuSecurityModule"/>.
/// </summary>
public sealed class DevicePasswordFlowTests
{
    private sealed class StubLifecycleManager : IDeviceLifecycleManager
    {
        private readonly Func<DeviceEndpoint, CancellationToken, Task<(bool Success, string? Message, ConnectionFailureReason Reason)>> _connectHandler;

        public StubLifecycleManager(
            Func<DeviceEndpoint, CancellationToken, Task<(bool Success, string? Message, ConnectionFailureReason Reason)>> connectHandler)
        {
            _connectHandler = connectHandler;
        }

        public ConnectionLifecycleState CurrentState { get; private set; } = ConnectionLifecycleState.Disconnected;
        public ConnectionFailureReason FailureReason { get; private set; } = ConnectionFailureReason.None;
        public string? LastMessage { get; private set; }
        public DeviceEndpoint? CurrentEndpoint { get; private set; }
        public int RetryAttempt => 0;
        public bool IsPassiveWaiting => false;
        public int ConnectCalls { get; private set; }
        public List<string?> SeenPasswords { get; } = [];

        public event EventHandler<LifecycleStateChangedEventArgs>? StateChanged;

        public async Task<bool> ConnectAsync(DeviceEndpoint endpoint, byte slaveId = 1, CancellationToken ct = default)
        {
            ConnectCalls++;
            SeenPasswords.Add(endpoint switch
            {
                UsbCdcEndpoint u => u.PlcPassword,
                TcpEndpoint t => t.PlcPassword,
                SimulatorEndpoint s => s.PlcPassword,
                _ => null
            });

            var (success, message, reason) = await _connectHandler(endpoint, ct);
            CurrentEndpoint = endpoint;
            LastMessage = message;
            FailureReason = reason;
            CurrentState = success ? ConnectionLifecycleState.Connected : ConnectionLifecycleState.Disconnected;
            StateChanged?.Invoke(this, new LifecycleStateChangedEventArgs(
                ConnectionLifecycleState.Connecting,
                CurrentState,
                reason,
                endpoint));
            return success;
        }

        public Task DisconnectAsync(CancellationToken ct = default)
        {
            CurrentState = ConnectionLifecycleState.Disconnected;
            return Task.CompletedTask;
        }

        public Task NotifyUnexpectedDisconnectAsync(Exception? exception = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyExpectedRestartAsync(CancellationToken ct = default)
            => Task.CompletedTask;

        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task ConnectWithPasswordPromptAsync_UnprotectedDevice_ConnectsWithoutPrompting()
    {
        var vm = new MainViewModel(uiDispatcher: a => a());
        int promptCalls = 0;
        vm.PasswordRetryPrompter = (_, _) =>
        {
            promptCalls++;
            return "unused";
        };

        var lifecycle = new StubLifecycleManager((_, _) =>
            Task.FromResult<(bool, string?, ConnectionFailureReason)>((true, "Connected", ConnectionFailureReason.None)));

        var endpoint = new UsbCdcEndpoint("COM7", UseSecureTunnel: true);
        var (success, cancelled, _) = await vm.ConnectWithPasswordPromptAsync(lifecycle, endpoint);

        Assert.True(success);
        Assert.False(cancelled);
        Assert.Equal(0, promptCalls);
        Assert.Equal(1, lifecycle.ConnectCalls);
    }

    [Fact]
    public async Task ConnectWithPasswordPromptAsync_PasswordRequiredAndCancelled_ReturnsCancelledAndStops()
    {
        var vm = new MainViewModel(uiDispatcher: a => a());
        int promptCalls = 0;
        vm.PasswordRetryPrompter = (_, _) =>
        {
            promptCalls++;
            return null;
        };

        var lifecycle = new StubLifecycleManager((_, _) =>
            Task.FromResult<(bool, string?, ConnectionFailureReason)>((false, "PLC_PASSWORD_REQUIRED", ConnectionFailureReason.None)));

        var endpoint = new UsbCdcEndpoint("COM7", UseSecureTunnel: true);
        var (success, cancelled, _) = await vm.ConnectWithPasswordPromptAsync(lifecycle, endpoint);

        Assert.False(success);
        Assert.True(cancelled);
        Assert.Equal(1, promptCalls);
        Assert.Equal(1, lifecycle.ConnectCalls);
    }

    [Fact]
    public async Task ConnectWithPasswordPromptAsync_WrongThenCorrectPassword_RetriesWithErrorHintAndConnects()
    {
        var vm = new MainViewModel(uiDispatcher: a => a());
        var observedErrors = new List<string?>();
        int promptIndex = 0;
        vm.PasswordRetryPrompter = (_, errorHint) =>
        {
            observedErrors.Add(errorHint);
            promptIndex++;
            return promptIndex == 1 ? "wrong-pass" : "secret-123";
        };

        var lifecycle = new StubLifecycleManager((ep, _) =>
        {
            string? pwd = (ep as TcpEndpoint)?.PlcPassword;
            if (pwd == "secret-123")
            {
                return Task.FromResult<(bool, string?, ConnectionFailureReason)>((true, null, ConnectionFailureReason.None));
            }
            return Task.FromResult<(bool, string?, ConnectionFailureReason)>((false, "PLC_PASSWORD_REQUIRED", ConnectionFailureReason.None));
        });

        var endpoint = new TcpEndpoint("192.168.1.50", 502, UseSecureTunnel: true);
        var (success, cancelled, finalEndpoint) = await vm.ConnectWithPasswordPromptAsync(lifecycle, endpoint);

        Assert.True(success);
        Assert.False(cancelled);
        Assert.Equal(2, observedErrors.Count);
        Assert.Null(observedErrors[0]);
        Assert.False(string.IsNullOrWhiteSpace(observedErrors[1]));
        Assert.Equal(new[] { null, "wrong-pass", "secret-123" }, lifecycle.SeenPasswords);
        Assert.Equal("secret-123", ((TcpEndpoint)finalEndpoint).PlcPassword);
    }

    [Fact]
    public async Task ConnectWithPasswordPromptAsync_RepeatedWrongPasswords_StopsAtMaxAttemptsAndReturnsFailed()
    {
        var vm = new MainViewModel(uiDispatcher: a => a());
        int promptCalls = 0;
        vm.PasswordRetryPrompter = (_, _) =>
        {
            promptCalls++;
            return $"wrong-{promptCalls}";
        };

        var lifecycle = new StubLifecycleManager((_, _) =>
            Task.FromResult<(bool, string?, ConnectionFailureReason)>((false, "PLC_PASSWORD_REQUIRED", ConnectionFailureReason.None)));

        var endpoint = new SimulatorEndpoint(UseSecureTunnel: true);
        var (success, cancelled, _) = await vm.ConnectWithPasswordPromptAsync(lifecycle, endpoint, maxAttempts: 3);

        Assert.False(success);
        Assert.False(cancelled);
        Assert.Equal(3, promptCalls);
        Assert.Equal(4, lifecycle.ConnectCalls); // 1 lần đầu + 3 lần nhập thử
    }

    [Fact]
    public async Task ConnectWithPasswordPromptAsync_NonPasswordErrorDuringRetry_StopsImmediatelyWithoutReprompting()
    {
        var vm = new MainViewModel(uiDispatcher: a => a());
        int promptCalls = 0;
        vm.PasswordRetryPrompter = (_, _) =>
        {
            promptCalls++;
            return "candidate";
        };

        int call = 0;
        var lifecycle = new StubLifecycleManager((_, _) =>
        {
            call++;
            if (call == 1)
            {
                return Task.FromResult<(bool, string?, ConnectionFailureReason)>((false, "PLC_PASSWORD_REQUIRED", ConnectionFailureReason.None));
            }
            return Task.FromResult<(bool, string?, ConnectionFailureReason)>((false, "Serial port timeout", ConnectionFailureReason.Timeout));
        });

        var endpoint = new UsbCdcEndpoint("COM9", UseSecureTunnel: true);
        var (success, cancelled, _) = await vm.ConnectWithPasswordPromptAsync(lifecycle, endpoint);

        Assert.False(success);
        Assert.False(cancelled);
        Assert.Equal(1, promptCalls);
        Assert.Equal(2, lifecycle.ConnectCalls);
        Assert.Equal(ConnectionFailureReason.Timeout, lifecycle.FailureReason);
    }

    [Theory]
    [InlineData("usb")]
    [InlineData("tcp")]
    [InlineData("sim")]
    public void PromptPasswordForEndpointIfNeeded_PreservesEndpointTypeAndAttachesPassword(string kind)
    {
        var vm = new MainViewModel(uiDispatcher: a => a())
        {
            PasswordRetryPrompter = (_, _) => "MyPlc#2026"
        };

        DeviceEndpoint original = kind switch
        {
            "usb" => new UsbCdcEndpoint("COM7", UseSecureTunnel: true),
            "tcp" => new TcpEndpoint("10.0.0.10", 502, UseSecureTunnel: true),
            _ => new SimulatorEndpoint(UseSecureTunnel: true)
        };

        DeviceEndpoint? updated = vm.PromptPasswordForEndpointIfNeeded(original);
        Assert.NotNull(updated);

        string? attached = updated switch
        {
            UsbCdcEndpoint u => u.PlcPassword,
            TcpEndpoint t => t.PlcPassword,
            SimulatorEndpoint s => s.PlcPassword,
            _ => null
        };
        Assert.Equal("MyPlc#2026", attached);
    }

    [Fact]
    public async Task FullSecureTunnelPasswordLifecycle_WrongPassword_Unlock_Change_Clear_WorksEndToEnd()
    {
        byte[] vendorSecret = Enumerable.Range(0x41, 32).Select(i => (byte)i).ToArray();
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(vendorSecret);
        mcuSec.SetPlcPassword("InitPass#1");

        var sim = new McuReferenceSimulator();
        var rtuServer = new McuModbusRtuServer(sim, slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        SecureModbusRtuClient? activeClient = null;
        var lifecycle = new StubLifecycleManager(async (ep, ct) =>
        {
            if (activeClient is not null)
            {
                await activeClient.DisposeAsync();
                activeClient = null;
            }

            var cryptoProvider = NativeSecureChannelProvider.CreateBestAvailable();
            var session = new SecureTunnelSession(cryptoProvider, rootCaPubXY, vendorSecret);
            var client = new SecureModbusRtuClient(
                (tx, token) => rtuServer.ProcessFrameAsync(tx, token),
                session,
                1);

            await client.ConnectAsync(ct);
            if (session.IsPasswordRequired)
            {
                string? pwd = (ep as UsbCdcEndpoint)?.PlcPassword;
                if (string.IsNullOrEmpty(pwd) || !await client.UnlockPlcAsync(pwd, ct))
                {
                    await client.DisposeAsync();
                    return (false, "PLC_PASSWORD_REQUIRED", ConnectionFailureReason.None);
                }
            }

            activeClient = client;
            return (true, null, ConnectionFailureReason.None);
        });

        try
        {
            // 1. Nhập sai 1 lần rồi nhập đúng "InitPass#1"
            var vm = new MainViewModel(uiDispatcher: a => a());
            int step = 0;
            vm.PasswordRetryPrompter = (_, _) => (++step == 1) ? "Wrong#0" : "InitPass#1";

            var (ok1, cancel1, _) = await vm.ConnectWithPasswordPromptAsync(
                lifecycle,
                new UsbCdcEndpoint("COM7", UseSecureTunnel: true, RootCaPublicKeyXY: rootCaPubXY, VendorSecret: vendorSecret));

            Assert.True(ok1);
            Assert.False(cancel1);
            Assert.NotNull(activeClient);

            // 2. Đổi mật khẩu sang "NewPass#2" qua đường hầm mã hóa
            SecureStatusCode setStatus = await activeClient!.SetPlcPasswordAsync("NewPass#2");
            Assert.Equal(SecureStatusCode.Ok, setStatus);

            // 3. Ngắt kết nối & kiểm tra mật khẩu cũ bị từ chối, mật khẩu mới mở khóa thành công
            int step2 = 0;
            vm.PasswordRetryPrompter = (_, _) => (++step2 == 1) ? "InitPass#1" : "NewPass#2";
            var (ok2, cancel2, _) = await vm.ConnectWithPasswordPromptAsync(
                lifecycle,
                new UsbCdcEndpoint("COM7", UseSecureTunnel: true, RootCaPublicKeyXY: rootCaPubXY, VendorSecret: vendorSecret));

            Assert.True(ok2);
            Assert.False(cancel2);
            Assert.Equal(2, step2);

            // 4. Xóa mật khẩu bằng "NewPass#2", sau đó kết nối lại không cần hỏi mật khẩu nữa
            SecureStatusCode clearStatus = await activeClient!.ClearPlcPasswordAsync("NewPass#2");
            Assert.Equal(SecureStatusCode.Ok, clearStatus);

            int step3 = 0;
            vm.PasswordRetryPrompter = (_, _) => { step3++; return "should-not-be-called"; };
            var (ok3, cancel3, _) = await vm.ConnectWithPasswordPromptAsync(
                lifecycle,
                new UsbCdcEndpoint("COM7", UseSecureTunnel: true, RootCaPublicKeyXY: rootCaPubXY, VendorSecret: vendorSecret));

            Assert.True(ok3);
            Assert.False(cancel3);
            Assert.Equal(0, step3);
        }
        finally
        {
            if (activeClient is not null)
            {
                await activeClient.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task SimulatorEndpoint_PersistsPasswordAcrossDisconnectAndReconnect_WithinSameFactory()
    {
        var factory = new SimplePLC.Infrastructure.Sessions.DeviceConnectionFactory();
        var simEndpoint = new SimulatorEndpoint(UseSecureTunnel: true);

        // 1. Lần đầu kết nối Simulator (chưa có mật khẩu) -> thành công và đặt mật khẩu
        DeviceConnectionResult first = await factory.ConnectAsync(simEndpoint);
        Assert.True(first.IsSuccess);
        Assert.NotNull(first.Session);
        await using (first.Session)
        {
            SecureStatusCode setRes = await first.Session.Security.SetPlcPasswordAsync("SimPass#2026");
            Assert.Equal(SecureStatusCode.Ok, setRes);
        }

        // 2. Kết nối lại vào Simulator trên cùng factory không truyền mật khẩu -> bị từ chối PLC_PASSWORD_REQUIRED
        DeviceConnectionResult noPwdReconnect = await factory.ConnectAsync(simEndpoint);
        Assert.False(noPwdReconnect.IsSuccess);
        Assert.Equal("PLC_PASSWORD_REQUIRED", noPwdReconnect.FailureReason);

        // 3. Kết nối lại với mật khẩu sai -> vẫn bị từ chối PLC_PASSWORD_REQUIRED
        DeviceConnectionResult wrongPwdReconnect = await factory.ConnectAsync(simEndpoint with { PlcPassword = "Wrong" });
        Assert.False(wrongPwdReconnect.IsSuccess);
        Assert.Equal("PLC_PASSWORD_REQUIRED", wrongPwdReconnect.FailureReason);

        // 4. Kết nối lại với mật khẩu đúng -> mở khóa thành công và xóa mật khẩu
        DeviceConnectionResult unlockedReconnect = await factory.ConnectAsync(simEndpoint with { PlcPassword = "SimPass#2026" });
        Assert.True(unlockedReconnect.IsSuccess);
        Assert.NotNull(unlockedReconnect.Session);
        await using (unlockedReconnect.Session)
        {
            SecureStatusCode clearRes = await unlockedReconnect.Session.Security.ClearPlcPasswordAsync("SimPass#2026");
            Assert.Equal(SecureStatusCode.Ok, clearRes);
        }

        // 5. Sau khi xóa mật khẩu -> kết nối lại không cần mật khẩu
        DeviceConnectionResult afterClear = await factory.ConnectAsync(simEndpoint);
        Assert.True(afterClear.IsSuccess);
        if (afterClear.Session is not null)
        {
            await afterClear.Session.DisposeAsync();
        }
    }
}
