using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Ports;
using System.Security.Cryptography;
using SimplePLC.Application.Models;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Sessions;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Security;

namespace SimplePLC.HardwareTest;

/// <summary>
/// Bộ kiểm thử phần cứng thực tế qua cặp cổng COM vật lý (VD: COM7 &lt;-&gt; COM9)
/// cho giao thức bảo mật SPLC-SPEC-SECURITY-001 v2.0 (10 kịch bản toàn diện).
/// </summary>
internal static class SecurityHardwareTestSuite
{
    private static readonly byte[] VendorSecret = Enumerable.Range(0x41, 32).Select(i => (byte)i).ToArray();

    public static async Task<int> RunAsync(string mcuPortName, string studioPortName, int baudRate, byte slaveId, CancellationToken ct)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("================================================================================");
        Console.WriteLine("   SYNAPTIX SECURITY HARDWARE TEST SUITE (SPLC-SPEC-SECURITY-001 v2.0)");
        Console.WriteLine($"   MCU Port: {mcuPortName}  <--->  Studio Port: {studioPortName}  ({baudRate} bps, 8-N-1)");
        Console.WriteLine("================================================================================");
        Console.ResetColor();

        using var mcuPort = OpenSerialPort(mcuPortName, baudRate);
        using var studioPort = OpenSerialPort(studioPortName, baudRate);

        // Drain any stale bytes
        mcuPort.DiscardInBuffer();
        mcuPort.DiscardOutBuffer();
        studioPort.DiscardInBuffer();
        studioPort.DiscardOutBuffer();

        var simulator = new McuReferenceSimulator();
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(VendorSecret);
        var server = new McuModbusRtuServer(simulator, slaveId) { SecurityModule = mcuSec };

        using var mcuLoopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task mcuLoopTask = RunMcuSerialLoopAsync(mcuPort, server, mcuLoopCts.Token);

        int passed = 0;
        int failed = 0;

        async Task RunCaseAsync(string name, Func<Task> testBody)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                await testBody();
                sw.Stop();
                passed++;
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"[PASS] {name} ({sw.ElapsedMilliseconds} ms)");
                Console.ResetColor();
            }
            catch (Exception ex)
            {
                sw.Stop();
                failed++;
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"[FAIL] {name} ({sw.ElapsedMilliseconds} ms): {ex.Message}");
                Console.ResetColor();
            }
        }

        Task<byte[]> StudioTransport(ReadOnlyMemory<byte> tx, CancellationToken token)
        {
            bool isHandshakeReq = tx.Length >= 3 &&
                                  tx.Span[1] == SecureWireConstants.ModbusFunctionSecure &&
                                  tx.Span[2] == SecureWireConstants.SubFcHandshakeReq;
            return SendAndReceiveSerialAsync(studioPort, tx.ToArray(), readTimeoutMs: isHandshakeReq ? 2500 : 450, token);
        }

        // CASE 1: 2-Step PKI Handshake over Physical COM
        await RunCaseAsync("Case 01: 2-Step PKI Handshake (GetCert 144B + ECDH/ECDSA 148B)", async () =>
        {
            using var crypto = new ManagedSecureCryptoEngine();
            var session = new SecureTunnelSession(crypto, rootCaPubXY, VendorSecret);
            await using var client = new SecureModbusRtuClient(StudioTransport, session, slaveId);
            await client.ConnectAsync(ct);
            AssertTrue(client.IsConnected, "Client should be connected.");
            AssertTrue(session.VerifiedCertificate is not null, "DeviceCertificate should be verified.");
        });

        // CASE 2: Encrypted Rule Staging & Readback + Zero Plaintext on Wire
        await RunCaseAsync("Case 02: Encrypted Rule Write/Read (FC 0x06 + 0x10 + 0x03) & Anti-Sniffing", async () =>
        {
            var wireFrames = new List<byte[]>();
            using var crypto = new ManagedSecureCryptoEngine();
            var session = new SecureTunnelSession(crypto, rootCaPubXY, VendorSecret);
            await using var client = new SecureModbusRtuClient(async (tx, token) =>
            {
                wireFrames.Add(tx.ToArray());
                byte[] rx = await StudioTransport(tx, token);
                wireFrames.Add(rx);
                return rx;
            }, session, slaveId);

            await client.ConnectAsync(ct);
            await client.WriteSingleRegisterAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 1, ct);
            ushort[] ruleRegs = Enumerable.Range(0, 16).Select(i => (ushort)(0xCAFE + i)).ToArray();
            await client.WriteMultipleRegistersAsync(slaveId, ModbusRegisterMap.StagingRuleTableBaseAddress, ruleRegs, ct);
            ushort[] readBack = await client.ReadHoldingRegistersAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 1, ct);

            AssertTrue(readBack.Length == 1 && readBack[0] == 1, "Readback value mismatch.");
            foreach (byte[] f in wireFrames)
            {
                AssertTrue(f.Length <= SecureWireConstants.MaxModbusRtuAduSize, $"Frame {f.Length}B exceeded 256B.");
                AssertTrue(f[1] == SecureWireConstants.ModbusFunctionSecure, "Wire frame must use FC 0x64.");
            }
            AssertTrue(!ContainsBytes(wireFrames[6], new byte[] { 0xCA, 0xFE }), "Plaintext 0xCAFE leaked on wire!");
        });

        // CASE 3: Dual-Mode Fieldbus Coexistence
        await RunCaseAsync("Case 03: Dual-Mode Fieldbus Coexistence (Plaintext FC 0x03 when Strict=false)", async () =>
        {
            mcuSec.StrictSecurityEnforced = false;
            byte[] plainFc03 = BuildPlainFc03(slaveId, 0x0000, 2);
            byte[] resp = await StudioTransport(plainFc03, ct);
            AssertTrue(resp.Length == 9 && resp[1] == 0x03, "Plaintext FC 0x03 should succeed in Dual-Mode.");
        });

        // CASE 4: Strict Security Mode Silent Drop
        await RunCaseAsync("Case 04: Strict Security Mode (Strict=true -> Silent Drop Plaintext FC 0x03)", async () =>
        {
            mcuSec.StrictSecurityEnforced = true;
            byte[] plainFc03 = BuildPlainFc03(slaveId, 0x0000, 2);
            byte[] resp = await StudioTransport(plainFc03, ct);
            AssertTrue(resp.Length == 0, $"Expected Silent Drop (0B), got {resp.Length}B.");
            mcuSec.StrictSecurityEnforced = false;
        });

        // CASE 5: Anti-Hardware Cloning (Rogue CA)
        await RunCaseAsync("Case 05: Anti-Hardware Cloning (Reject Cert Signed by Rogue CA)", async () =>
        {
            using var rogueCa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            byte[] rogueCaPubXY = ManagedSecureCryptoEngine.ExportPublicKeyXY(rogueCa.ExportParameters(false));
            using var crypto = new ManagedSecureCryptoEngine();
            var session = new SecureTunnelSession(crypto, rogueCaPubXY, VendorSecret);
            await using var client = new SecureModbusRtuClient(StudioTransport, session, slaveId);

            bool threw = false;
            try { await client.ConnectAsync(ct); }
            catch (CryptographicException) { threw = true; }
            AssertTrue(threw, "Expected CryptographicException for untrusted CA.");
        });

        // CASE 6: Anti-Replay Attack over Real Wire
        await RunCaseAsync("Case 06: Anti-Replay Attack (Replayed FC 0x64 Frame -> Silent Drop)", async () =>
        {
            byte[]? captured = null;
            using var crypto = new ManagedSecureCryptoEngine();
            var session = new SecureTunnelSession(crypto, rootCaPubXY, VendorSecret);
            await using var client = new SecureModbusRtuClient(async (tx, token) =>
            {
                if (tx.Span[2] == SecureWireConstants.SubFcSecureData) captured = tx.ToArray();
                return await StudioTransport(tx, token);
            }, session, slaveId);

            await client.ConnectAsync(ct);
            await client.WriteSingleRegisterAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 2, ct);
            AssertTrue(captured is not null, "Failed to capture encrypted frame.");

            byte[] replayResp = await StudioTransport(captured!, ct);
            AssertTrue(replayResp.Length == 0, $"Expected Silent Drop on replay, got {replayResp.Length}B.");
        });

        // CASE 7: Bit-Flip Tampering with Valid Outer CRC16
        await RunCaseAsync("Case 07: MITM Ciphertext Tamper (Valid CRC16, Bad Poly1305 -> Silent Drop)", async () =>
        {
            using var crypto = new ManagedSecureCryptoEngine();
            var session = new SecureTunnelSession(crypto, rootCaPubXY, VendorSecret);
            await using var client = new SecureModbusRtuClient(StudioTransport, session, slaveId);
            await client.ConnectAsync(ct);

            byte[] tampered = session.EncryptAndWrap(slaveId, BuildPlainFc03(slaveId, 0x0000, 1));
            tampered[20] ^= 0x01;
            ushort crc = Crc16Modbus.Compute(tampered.AsSpan(0, tampered.Length - 2));
            BinaryPrimitives.WriteUInt16LittleEndian(tampered.AsSpan(tampered.Length - 2, 2), crc);

            byte[] resp = await StudioTransport(tampered, ct);
            AssertTrue(resp.Length == 0, $"Expected Silent Drop on tampered frame, got {resp.Length}B.");
        });

        // CASE 8: Transparent Auto Re-keying
        await RunCaseAsync("Case 08: Transparent Auto Re-keying (SessionId Rotates Seamlessly)", async () =>
        {
            using var crypto = new ManagedSecureCryptoEngine();
            var session = new SecureTunnelSession(crypto, rootCaPubXY, VendorSecret) { RekeyThreshold = 2 };
            await using var client = new SecureModbusRtuClient(StudioTransport, session, slaveId);
            await client.ConnectAsync(ct);
            uint id1 = session.CurrentSessionId;

            await client.WriteSingleRegisterAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 5, ct);
            await client.WriteSingleRegisterAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 6, ct);
            ushort[] val = await client.ReadHoldingRegistersAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 1, ct);

            AssertTrue(val[0] == 6, "Value mismatch after re-key.");
            AssertTrue(session.CurrentSessionId != id1, "SessionId must rotate after RekeyThreshold.");
        });

        // CASE 9: PLC Access Password Lock & Unlock
        await RunCaseAsync("Case 09: PLC Access Password (Locked -> WrongPwd Fail -> CorrectPwd Unlock)", async () =>
        {
            mcuSec.SetPlcPassword("SynaptiX@COM");
            using var crypto = new ManagedSecureCryptoEngine();
            var session = new SecureTunnelSession(crypto, rootCaPubXY, VendorSecret);
            await using var client = new SecureModbusRtuClient(StudioTransport, session, slaveId);

            await client.ConnectAsync(ct);
            AssertTrue(session.IsPasswordRequired, "Expected PasswordRequired status.");

            bool blocked = false;
            try { await client.ReadHoldingRegistersAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 1, ct); }
            catch (InvalidOperationException) { blocked = true; }
            catch (SimplePLC.Protocol.Exceptions.ModbusProtocolException ex)
                when (ex.ExceptionCode == SimplePLC.Protocol.Enums.ModbusExceptionCode.SlaveDeviceFailure)
            {
                blocked = true;
            }
            AssertTrue(blocked, "Register read should be blocked while locked.");

            AssertTrue(!await client.UnlockPlcAsync("WrongPwd", ct), "Wrong password must fail.");
            AssertTrue(await client.UnlockPlcAsync("SynaptiX@COM", ct), "Correct password must unlock.");

            ushort[] val = await client.ReadHoldingRegistersAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 1, ct);
            AssertTrue(val.Length == 1, "Read after unlock should succeed.");
        });

        // CASE 10: Brute-Force Penalty Lockout (3 fails -> 5s lockout -> recovery)
        await RunCaseAsync("Case 10: Brute-Force Penalty Lockout (3 Wrong Tokens -> 5s Lock -> Auto Recover)", async () =>
        {
            byte[] wrongSecret = Enumerable.Repeat((byte)0x99, 32).ToArray();
            for (int i = 0; i < 3; i++)
            {
                using var badCrypto = new ManagedSecureCryptoEngine();
                var badSession = new SecureTunnelSession(badCrypto, rootCaPubXY, wrongSecret);
                await using var badClient = new SecureModbusRtuClient(StudioTransport, badSession, slaveId);
                try { await badClient.ConnectAsync(ct); } catch (CryptographicException) { }
            }

            // During 5s lockout, even genuine client is dropped
            using var goodCrypto = new ManagedSecureCryptoEngine();
            var goodSession = new SecureTunnelSession(goodCrypto, rootCaPubXY, VendorSecret);
            await using var goodClient = new SecureModbusRtuClient(StudioTransport, goodSession, slaveId);
            bool lockedOut = false;
            try { await goodClient.ConnectAsync(ct); } catch (InvalidOperationException) { lockedOut = true; }
            AssertTrue(lockedOut, "Genuine client should be locked out during 5s penalty.");

            Console.WriteLine("   -> Waiting 5.3s for real MCU Penalty Lockout expiration...");
            await Task.Delay(5300, ct);

            await goodClient.ConnectAsync(ct);
            AssertTrue(goodClient.IsConnected, "Genuine client should recover after 5s lockout.");
        });

        // CASE 11: Real C++20 SimplePLC.NativeSecurity.dll P/Invoke over Physical COM
        await RunCaseAsync("Case 11: Native C++20 DLL (P/Invoke + Poly1305) over Physical COM", async () =>
        {
            AssertTrue(NativeSecureChannelProvider.IsNativeLibraryAvailable(), "SimplePLC.NativeSecurity.dll must be present.");
            using var nativeProvider = new NativeSecureChannelProvider(flags: 1);
            var session = new SecureTunnelSession(nativeProvider, rootCaPubXY, VendorSecret);
            await using var client = new SecureModbusRtuClient(StudioTransport, session, slaveId);

            await client.ConnectAsync(ct);
            AssertTrue(client.IsConnected, "Native C++ client should connect.");
            AssertTrue(await client.UnlockPlcAsync("SynaptiX@COM", ct), "Native C++ client should unlock PLC password.");

            await client.WriteSingleRegisterAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 7, ct);
            ushort[] readBack = await client.ReadHoldingRegistersAsync(slaveId, ModbusRegisterMap.RuleCountStagedAddress, 1, ct);
            AssertTrue(readBack.Length == 1 && readBack[0] == 7, "Native C++ readback mismatch.");
        });

        // CASE 12: Phase 1 NotSupported (0x06) for SubCmd 0x10..0x12
        await RunCaseAsync("Case 12: Phase 1 Device Password SubCmd -> 0x06 NotSupported over COM", async () =>
        {
            mcuSec.SupportsPlcPasswordCommands = false;
            try
            {
                using var crypto = new ManagedSecureCryptoEngine();
                var session = new SecureTunnelSession(crypto, rootCaPubXY, VendorSecret);
                await using var client = new SecureModbusRtuClient(StudioTransport, session, slaveId);
                await client.ConnectAsync(ct);

                var gateway = new SecurityGateway(client);
                SecureStatusCode setRes = await gateway.SetPlcPasswordAsync("Phase1Test", ct);
                SecureStatusCode clearRes = await gateway.ClearPlcPasswordAsync("Phase1Test", ct);
                AssertTrue(setRes == SecureStatusCode.NotSupported, $"Expected NotSupported, got {setRes}.");
                AssertTrue(clearRes == SecureStatusCode.NotSupported, $"Expected NotSupported, got {clearRes}.");
            }
            finally
            {
                mcuSec.SupportsPlcPasswordCommands = true;
            }
        });

        // CASE 13: Phase 2 SecurityGateway Set / Unlock / Clear Password over COM
        await RunCaseAsync("Case 13: Phase 2 SecurityGateway Set -> Reconnect Unlock -> Clear over COM", async () =>
        {
            using var crypto = new ManagedSecureCryptoEngine();
            var session = new SecureTunnelSession(crypto, rootCaPubXY, VendorSecret);
            await using var client = new SecureModbusRtuClient(StudioTransport, session, slaveId);
            await client.ConnectAsync(ct);

            var gateway = new SecurityGateway(client);
            AssertTrue(await client.UnlockPlcAsync("SynaptiX@COM", ct), "Unlock existing password failed.");
            AssertTrue(await gateway.SetPlcPasswordAsync("NewPass#2026", ct) == SecureStatusCode.Ok, "SetPlcPasswordAsync failed.");
            AssertTrue(await client.UnlockPlcAsync("NewPass#2026", ct), "Unlock with new password failed.");
            AssertTrue(await gateway.ClearPlcPasswordAsync("NewPass#2026", ct) == SecureStatusCode.Ok, "ClearPlcPasswordAsync failed.");
        });

        // CASE 14: Full DeviceConnectionFactory.ConnectAsync over Physical COM7 <-> COM9
        await RunCaseAsync("Case 14: DeviceConnectionFactory (UsbCdcEndpoint UseSecureTunnel=true) over COM7", async () =>
        {
            studioPort.Close();
            try
            {
                var factory = new DeviceConnectionFactory();
                var endpoint = new UsbCdcEndpoint(
                    studioPortName,
                    UseSecureTunnel: true,
                    RootCaPublicKeyXY: rootCaPubXY,
                    VendorSecret: VendorSecret);

                DeviceConnectionResult res = await factory.ConnectAsync(endpoint, slaveId, ct);
                AssertTrue(res.IsSuccess && res.Session is not null, "DeviceConnectionFactory should connect securely over COM7.");
                await using var devSession = res.Session!;
                AssertTrue(devSession.Security.IsSecureTunnelActive, "ISecurityGateway should report active Secure Tunnel.");
                AssertTrue(await devSession.Security.SetPlcPasswordAsync("FactoryCom#1", ct) == SecureStatusCode.Ok, "Set password via IDeviceSession failed.");
                AssertTrue(await devSession.Security.ClearPlcPasswordAsync("FactoryCom#1", ct) == SecureStatusCode.Ok, "Clear password via IDeviceSession failed.");
            }
            finally
            {
                if (!studioPort.IsOpen)
                {
                    studioPort.Open();
                }
            }
        });

        mcuLoopCts.Cancel();
        try { await mcuLoopTask; } catch (OperationCanceledException) { }

        Console.WriteLine("--------------------------------------------------------------------------------");
        Console.ForegroundColor = failed == 0 ? ConsoleColor.Green : ConsoleColor.Red;
        Console.WriteLine($"SECURITY HARDWARE TEST SUMMARY: {passed} PASSED, {failed} FAILED (Total {passed + failed})");
        Console.ResetColor();
        return failed == 0 ? 0 : 1;
    }

    private static SerialPort OpenSerialPort(string portName, int baudRate)
    {
        var port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            DtrEnable = true,
            RtsEnable = true,
            ReadTimeout = 500,
            WriteTimeout = 500
        };
        port.Open();
        return port;
    }

    private static async Task RunMcuSerialLoopAsync(SerialPort mcuPort, McuModbusRtuServer server, CancellationToken ct)
    {
        byte[] rxBuf = new byte[512];
        while (!ct.IsCancellationRequested)
        {
            if (mcuPort.BytesToRead > 0)
            {
                await Task.Delay(12, ct); // Wait for full RTU frame inter-character gap
                int count = mcuPort.Read(rxBuf, 0, Math.Min(mcuPort.BytesToRead, rxBuf.Length));
                if (count > 0)
                {
                    byte[] resp = await server.ProcessFrameAsync(rxBuf.AsMemory(0, count), ct);
                    if (resp.Length > 0)
                    {
                        mcuPort.Write(resp, 0, resp.Length);
                    }
                }
            }
            else
            {
                await Task.Delay(2, ct);
            }
        }
    }

    private static async Task<byte[]> SendAndReceiveSerialAsync(SerialPort port, byte[] tx, int readTimeoutMs, CancellationToken ct)
    {
        port.DiscardInBuffer();
        port.Write(tx, 0, tx.Length);

        var sw = Stopwatch.StartNew();
        var buffer = new List<byte>(256);
        byte[] chunk = new byte[256];
        long lastRxMs = 0;

        while (sw.ElapsedMilliseconds < readTimeoutMs)
        {
            ct.ThrowIfCancellationRequested();
            if (port.BytesToRead > 0)
            {
                int read = port.Read(chunk, 0, Math.Min(port.BytesToRead, chunk.Length));
                for (int i = 0; i < read; i++) buffer.Add(chunk[i]);
                lastRxMs = sw.ElapsedMilliseconds;
            }
            else
            {
                if (buffer.Count > 0 && sw.ElapsedMilliseconds - lastRxMs >= 15)
                {
                    break; // RTU 3.5t silence reached
                }
                await Task.Delay(2, ct);
            }
        }

        return buffer.ToArray();
    }

    private static byte[] BuildPlainFc03(byte slaveId, ushort addr, ushort count)
    {
        var frame = new byte[8];
        frame[0] = slaveId;
        frame[1] = 0x03;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2, 2), addr);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4, 2), count);
        ushort crc = Crc16Modbus.Compute(frame.AsSpan(0, 6));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), crc);
        return frame;
    }

    private static bool ContainsBytes(byte[] haystack, byte[] needle)
    {
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle)) return true;
        }
        return false;
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
