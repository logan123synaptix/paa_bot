using System.Net;
using System.Net.Sockets;
using System.Text;
using SimplePLC.Domain.Enums;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using Xunit;

namespace SimplePLC.Infrastructure.Tests;

/// <summary>
/// Kiểm thử End-to-End cho phân hệ DTU HTTP Client và TCP Client trong <see cref="McuReferenceSimulator"/>:
/// bao gồm cả giả lập tất định (<see cref="SimulatedDtuTransport"/>) và Loopback 127.0.0.1 thực tế (<see cref="LoopbackDtuTransport"/>).
/// Tuân thủ tam giác kiểm thử IEC 61508-3: Happy Path, Boundary, Fault Injection.
/// </summary>
public class DtuHttpTcpSimulatorE2ETests
{
    private static RuleRecordDto CreateOnRiseSetRule(ushort triggerTag, ushort actionTag, int value) => new()
    {
        Enabled = true,
        TriggerTag = triggerTag,
        TriggerType = SPLC_TriggerType.ON_RISE,
        GuardTag = ModbusRegisterMap.GuardTagNone,
        ActionType = SPLC_ActionType.SET_TAG,
        ActionTag = actionTag,
        ActionParam = value
    };

    private static int ReadRuntimeTag(McuReferenceSimulator sim, ushort tagIndex)
    {
        ushort addr = ModbusRegisterMap.GetRuntimeTagAddress(tagIndex);
        Span<ushort> regs = stackalloc ushort[2];
        regs[0] = sim.Memory.InternalRead(addr);
        regs[1] = sim.Memory.InternalRead((ushort)(addr + 1));
        return RegisterCodec.DecodeInt32(regs);
    }

    private static int GetFreeLoopbackPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    [Fact]
    public async Task HttpClient_LoopbackPeriodicPost_SendsRealHttpRequestAndFiresDoneRule()
    {
        int port = GetFreeLoopbackPort();
        using var server = new TcpListener(IPAddress.Loopback, port);
        server.Start();

        string? capturedRequest = null;
        var serverTask = Task.Run(async () =>
        {
            using var client = await server.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var buf = new byte[4096];
            int read = await stream.ReadAsync(buf);
            capturedRequest = Encoding.UTF8.GetString(buf, 0, read);
            byte[] resp = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
            await stream.WriteAsync(resp);
            await stream.FlushAsync();
        });

        using var loopback = new LoopbackDtuTransport();
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = loopback;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort doneVflag = layout.VflagBase;
        ushort errVflag = (ushort)(layout.VflagBase + 1);
        ushort do0 = layout.DoBase;
        ushort do1 = (ushort)(layout.DoBase + 1);

        var httpSlots = new[]
        {
            new HttpClientSlotConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                Url = $"http://127.0.0.1:{port}/ingest",
                CustomHeaders = "X-Api-Key: synx-e2e",
                TimeoutSec = 5,
                TriggerMode = DtuHttpTriggerMode.Periodic,
                PeriodicIntervalSec = 1,
                PayloadMode = DtuPayloadMode.Custom,
                CustomTemplate = "{\"ok\":true}",
                DoneTagIndex = doneVflag,
                ErrorTagIndex = errVflag
            }
        };

        var rules = new List<RuleRecordDto>
        {
            CreateOnRiseSetRule(doneVflag, do0, 1),
            CreateOnRiseSetRule(errVflag, do1, 1)
        };

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
            .DeployRulesAsync(1, rules, httpClientConfigs: httpSlots);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Advance 1000ms to trigger periodic HTTP POST
        client.Simulator.ExecuteScanPass(1000);
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(capturedRequest);
        Assert.Contains("POST /ingest HTTP/1.1", capturedRequest);
        Assert.Contains("X-Api-Key: synx-e2e", capturedRequest);
        Assert.Equal(200, client.Simulator.DtuHttpLastStatusCode);
        Assert.Equal(1u, client.Simulator.DtuHttpRequestCount);
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, do0));
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, do1));

        // Next scan clears the 1-scan Done pulse
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, doneVflag));
    }

    [Fact]
    public async Task HttpClient_LoopbackServer500_AssertsErrorTagAndFiresErrorRule()
    {
        int port = GetFreeLoopbackPort();
        using var server = new TcpListener(IPAddress.Loopback, port);
        server.Start();

        var serverTask = Task.Run(async () =>
        {
            using var client = await server.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var buf = new byte[2048];
            _ = await stream.ReadAsync(buf);
            byte[] resp = Encoding.ASCII.GetBytes("HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(resp);
            await stream.FlushAsync();
        });

        using var loopback = new LoopbackDtuTransport();
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = loopback;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort doneVflag = layout.VflagBase;
        ushort errVflag = (ushort)(layout.VflagBase + 1);
        ushort do0 = layout.DoBase;
        ushort do1 = (ushort)(layout.DoBase + 1);

        var httpSlots = new[]
        {
            new HttpClientSlotConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                Method = DtuHttpMethod.Put,
                Url = $"http://127.0.0.1:{port}/fail",
                TimeoutSec = 5,
                TriggerMode = DtuHttpTriggerMode.OnDataReceived,
                PayloadMode = DtuPayloadMode.Custom,
                CustomTemplate = "{\"ok\":false}",
                DoneTagIndex = doneVflag,
                ErrorTagIndex = errVflag
            }
        };

        var rules = new List<RuleRecordDto>
        {
            CreateOnRiseSetRule(doneVflag, do0, 1),
            CreateOnRiseSetRule(errVflag, do1, 1)
        };

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
            .DeployRulesAsync(1, rules, httpClientConfigs: httpSlots);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        client.Simulator.TriggerDtuHttp();
        client.Simulator.ExecuteScanPass(10);
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(500, client.Simulator.DtuHttpLastStatusCode);
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, do0));
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, do1));
    }

    [Fact]
    public async Task TcpClient_LoopbackOnConnectHeartbeatAndSend_TransmitsFramesAndFiresDoneRule()
    {
        int port = GetFreeLoopbackPort();
        using var server = new TcpListener(IPAddress.Loopback, port);
        server.Start();

        var receivedFrames = new StringBuilder();
        var serverTask = Task.Run(async () =>
        {
            using var tcp = await server.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buf = new byte[1024];
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline && !receivedFrames.ToString().Contains("BATCH_99"))
            {
                if (stream.DataAvailable)
                {
                    int n = await stream.ReadAsync(buf);
                    if (n > 0)
                    {
                        receivedFrames.Append(Encoding.UTF8.GetString(buf, 0, n));
                    }
                }
                else
                {
                    await Task.Delay(10);
                }
            }
        });

        using var loopback = new LoopbackDtuTransport();
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = loopback;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort tcpDoneVflag = layout.VflagBase;
        ushort tcpErrVflag = (ushort)(layout.VflagBase + 1);
        ushort do0 = layout.DoBase;
        ushort do1 = layout.DoBase + 1 > 0 ? (ushort)(layout.DoBase + 1) : layout.DoBase;

        var dtu = new DtuConfigDto
        {
            Enabled = true,
            UplinkMode = DtuUplinkMode.TcpClient,
            TcpDoneTagIndex = tcpDoneVflag,
            TcpErrorTagIndex = tcpErrVflag,
            TcpConfig = new DtuTcpConfigDto
            {
                Enabled = true,
                SocketMode = DtuTcpSocketMode.Client,
                RemoteHost = "127.0.0.1",
                RemotePort = (ushort)port,
                ReconnectDelaySec = 1,
                HeartbeatIntervalSec = 1,
                HeartbeatPayload = "PING",
                RegistrationType = DtuTcpRegistrationType.OnConnect,
                RegistrationPayload = "REG_GW01"
            }
        };

        var rules = new List<RuleRecordDto>
        {
            CreateOnRiseSetRule(tcpDoneVflag, do0, 1),
            CreateOnRiseSetRule(tcpErrVflag, do1, 1)
        };

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var deployRes = await writer.DeployRulesAsync(1, rules, null, null, null, null, null, dtuConfig: dtu);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Scan 1: connects + sends OnConnect registration
        client.Simulator.ExecuteScanPass(10);
        Assert.True(client.Simulator.DtuTcpConnected);

        // Scan 2: 1000ms triggers Heartbeat
        client.Simulator.ExecuteScanPass(1000);

        // Scan 3: manual data send
        client.Simulator.TriggerDtuTcp("BATCH_99");
        client.Simulator.ExecuteScanPass(10);

        await serverTask;

        string wire = receivedFrames.ToString();
        Assert.Contains("REG_GW01\r\n", wire);
        Assert.Contains("PING\r\n", wire);
        Assert.Contains("BATCH_99\r\n", wire);
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, do0));
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, do1));
    }

    [Fact]
    public async Task TcpClient_ConnectionRefused_AssertsErrorTagAndFiresErrorRule()
    {
        int closedPort = GetFreeLoopbackPort();
        using var loopback = new LoopbackDtuTransport();
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = loopback;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort tcpDoneVflag = layout.VflagBase;
        ushort tcpErrVflag = (ushort)(layout.VflagBase + 1);
        ushort do0 = layout.DoBase;
        ushort do1 = (ushort)(layout.DoBase + 1);

        var dtu = new DtuConfigDto
        {
            Enabled = true,
            UplinkMode = DtuUplinkMode.TcpClient,
            TcpDoneTagIndex = tcpDoneVflag,
            TcpErrorTagIndex = tcpErrVflag,
            TcpConfig = new DtuTcpConfigDto
            {
                Enabled = true,
                SocketMode = DtuTcpSocketMode.Client,
                RemoteHost = "127.0.0.1",
                RemotePort = (ushort)closedPort,
                ReconnectDelaySec = 5,
                HeartbeatIntervalSec = 0
            }
        };

        var rules = new List<RuleRecordDto>
        {
            CreateOnRiseSetRule(tcpDoneVflag, do0, 1),
            CreateOnRiseSetRule(tcpErrVflag, do1, 1)
        };

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var deployRes = await writer.DeployRulesAsync(1, rules, null, null, null, null, null, dtuConfig: dtu);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        client.Simulator.ExecuteScanPass(10);

        Assert.False(client.Simulator.DtuTcpConnected);
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, do0));
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, do1));
    }

    [Fact]
    public async Task HttpClient_HttpTrigTagRisingEdge_DispatchesOnceAndWritesStatusCode()
    {
        var simTransport = new SimulatedDtuTransport();
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = simTransport;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort trigTag = layout.VflagBase;
        ushort doneTag = (ushort)(layout.VflagBase + 1);
        ushort statusTag = layout.VregBase;

        var httpSlots = new[]
        {
            new HttpClientSlotConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                Url = "http://sim.local/api/event",
                TriggerMode = DtuHttpTriggerMode.OnDataReceived,
                PayloadMode = DtuPayloadMode.Custom,
                CustomTemplate = "{\"ev\":1}",
                TrigTagIndex = trigTag,
                DoneTagIndex = doneTag,
                StatusCodeTagIndex = statusTag
            }
        };

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
            .DeployRulesAsync(1, new List<RuleRecordDto>(), httpClientConfigs: httpSlots);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Scan 1: trig=0 -> no dispatch
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(0u, client.Simulator.DtuHttpRequestCount);
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, statusTag));

        // Scan 2: 0 -> 1 rising edge -> dispatches and writes status 200
        client.Simulator.Control.SetTagValue(trigTag, 1);
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(1u, client.Simulator.DtuHttpRequestCount);
        Assert.Equal(200, ReadRuntimeTag(client.Simulator, statusTag));
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, doneTag));

        // Scan 3: held at 1 -> no duplicate dispatch, done pulse clears
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(1u, client.Simulator.DtuHttpRequestCount);
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, doneTag));

        // Scan 4 & 5: 1 -> 0 -> 1 with fault injection -> second rising edge writes 503
        client.Simulator.Control.SetTagValue(trigTag, 0);
        client.Simulator.ExecuteScanPass(10);
        simTransport.InjectHttpFault = true;
        simTransport.InjectedHttpStatusCode = 503;
        client.Simulator.Control.SetTagValue(trigTag, 1);
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(2u, client.Simulator.DtuHttpRequestCount);
        Assert.Equal(503, ReadRuntimeTag(client.Simulator, statusTag));
    }

    [Fact]
    public async Task TcpClient_TcpSendTagRisingEdgeAndConnectedTag_TracksConnectionAndSendsOncePerEdge()
    {
        var simTransport = new SimulatedDtuTransport();
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = simTransport;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort sendTag = layout.VflagBase;
        ushort doneTag = (ushort)(layout.VflagBase + 1);
        ushort connectedTag = (ushort)(layout.VflagBase + 2);

        var dtu = new DtuConfigDto
        {
            Enabled = true,
            UplinkMode = DtuUplinkMode.TcpClient,
            TcpSendTagIndex = sendTag,
            TcpDoneTagIndex = doneTag,
            TcpConnectedTagIndex = connectedTag,
            TcpConfig = new DtuTcpConfigDto
            {
                Enabled = true,
                SocketMode = DtuTcpSocketMode.Client,
                RemoteHost = "127.0.0.1",
                RemotePort = 9000,
                ReconnectDelaySec = 5,
                HeartbeatIntervalSec = 0
            }
        };

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var deployRes = await writer.DeployRulesAsync(1, new List<RuleRecordDto>(), null, null, null, null, null, dtuConfig: dtu);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Scan 1: connects -> TcpConnectedTagIndex = 1, no send yet
        client.Simulator.ExecuteScanPass(10);
        Assert.True(client.Simulator.DtuTcpConnected);
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, connectedTag));
        Assert.Equal(0u, client.Simulator.DtuTcpSendCount);

        // Scan 2: 0 -> 1 rising edge -> sends TCP frame
        client.Simulator.Control.SetTagValue(sendTag, 1);
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(1u, client.Simulator.DtuTcpSendCount);
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, doneTag));

        // Scan 3: held at 1 -> no duplicate send
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(1u, client.Simulator.DtuTcpSendCount);

        // Scan 4 & 5: send failure drops connection and clears TcpConnectedTagIndex to 0
        client.Simulator.Control.SetTagValue(sendTag, 0);
        client.Simulator.ExecuteScanPass(10);
        simTransport.InjectTcpFault = true;
        client.Simulator.Control.SetTagValue(sendTag, 1);
        client.Simulator.ExecuteScanPass(10);
        Assert.False(client.Simulator.DtuTcpConnected);
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, connectedTag));
    }

    [Fact]
    public async Task HttpClient_PayloadInterpolation_FieldsAndTemplate_SendsLiveTagValuesOverLoopback()
    {
        int port = GetFreeLoopbackPort();
        using var server = new TcpListener(IPAddress.Loopback, port);
        server.Start();

        string? capturedBody = null;
        var serverTask = Task.Run(async () =>
        {
            using var tcp = await server.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buf = new byte[4096];
            int n = await stream.ReadAsync(buf);
            capturedBody = Encoding.UTF8.GetString(buf, 0, n);
            byte[] resp = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
            await stream.WriteAsync(resp);
            await stream.FlushAsync();
        });

        using var loopback = new LoopbackDtuTransport();
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = loopback;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort vreg0 = layout.VregBase;
        ushort ai0 = layout.AiBase;
        client.Simulator.Control.SetTagValue(vreg0, 42);
        client.Simulator.Control.SetTagValue(ai0, 275);

        client.Simulator.DtuPayloadSpec.HttpFields.Add(new DtuHttpFieldSpec("temp", ai0, "C"));
        client.Simulator.DtuPayloadSpec.HttpFields.Add(new DtuHttpFieldSpec("batch", vreg0));

        var httpSlots = new[]
        {
            new HttpClientSlotConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                Url = $"http://127.0.0.1:{port}/fields",
                TimeoutSec = 5,
                TriggerMode = DtuHttpTriggerMode.OnDataReceived,
                PayloadMode = DtuPayloadMode.Custom,
                CustomTemplate = "{\"temp\":{val1},\"batch\":{val2}}",
                Fields =
                {
                    new HttpClientFieldSlotDto("temp", "C", ai0),
                    new HttpClientFieldSlotDto("batch", string.Empty, vreg0)
                }
            }
        };

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
            .DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), httpClientConfigs: httpSlots);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        client.Simulator.TriggerDtuHttp();
        client.Simulator.ExecuteScanPass(10);
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(capturedBody);
        Assert.Contains("\"temp\":275", capturedBody);
        Assert.Contains("\"batch\":42", capturedBody);
    }

    [Fact]
    public async Task TcpClient_PayloadInterpolation_TemplateAndCustomDelimiter_SendsExactFrameOverLoopback()
    {
        int port = GetFreeLoopbackPort();
        using var server = new TcpListener(IPAddress.Loopback, port);
        server.Start();

        var received = new StringBuilder();
        var serverTask = Task.Run(async () =>
        {
            using var tcp = await server.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buf = new byte[1024];
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline && !received.ToString().Contains("VAL=123|"))
            {
                if (stream.DataAvailable)
                {
                    int n = await stream.ReadAsync(buf);
                    if (n > 0) received.Append(Encoding.UTF8.GetString(buf, 0, n));
                }
                else
                {
                    await Task.Delay(10);
                }
            }
        });

        using var loopback = new LoopbackDtuTransport();
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = loopback;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort vreg0 = layout.VregBase;
        ushort sendTag = layout.VflagBase;
        client.Simulator.Control.SetTagValue(vreg0, 123);

        client.Simulator.DtuPayloadSpec.TcpDataTagIndex = vreg0;
        client.Simulator.DtuPayloadSpec.TcpCustomTemplate = "VAL={val}";
        client.Simulator.DtuPayloadSpec.TcpFramingDelimiter = "Custom";
        client.Simulator.DtuPayloadSpec.TcpCustomDelimiterText = "|";

        var dtu = new DtuConfigDto
        {
            Enabled = true,
            UplinkMode = DtuUplinkMode.TcpClient,
            TcpSendTagIndex = sendTag,
            TcpConfig = new DtuTcpConfigDto
            {
                Enabled = true,
                SocketMode = DtuTcpSocketMode.Client,
                RemoteHost = "127.0.0.1",
                RemotePort = (ushort)port,
                ReconnectDelaySec = 1,
                HeartbeatIntervalSec = 0,
                RegistrationType = DtuTcpRegistrationType.PrependToEveryPacket,
                RegistrationPayload = "GW1:"
            }
        };

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var deployRes = await writer.DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), null, null, null, null, null, dtuConfig: dtu);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        client.Simulator.Control.SetTagValue(sendTag, 1);
        client.Simulator.ExecuteScanPass(10);
        await serverTask;

        Assert.Contains("GW1:VAL=123|", received.ToString());
    }

    [Fact]
    public async Task OptionA_MultiHttpAndMqttPub_Shared16Slots_ExecutesIndependentlyAndPreservesActivePubCount()
    {
        using var listener = new System.Net.HttpListener();
        int port1 = GetFreeLoopbackPort();
        int port2 = GetFreeLoopbackPort();
        string prefix1 = $"http://127.0.0.1:{port1}/";
        string prefix2 = $"http://127.0.0.1:{port2}/";
        listener.Prefixes.Add(prefix1);
        listener.Prefixes.Add(prefix2);
        listener.Start();

        var received = new List<(string Path, string Body)>();
        var serverTask = Task.Run(async () =>
        {
            for (int r = 0; r < 2; r++)
            {
                var ctx = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(5));
                using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                string body = await sr.ReadToEndAsync();
                received.Add((ctx.Request.Url!.AbsolutePath, body));
                ctx.Response.StatusCode = 200;
                ctx.Response.Close();
            }
        });

        using var loopback = new LoopbackDtuTransport();
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = loopback;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort vregTemp = layout.VregBase;
        ushort vregPress = (ushort)(layout.VregBase + 1);
        ushort trig1 = layout.VflagBase;
        ushort trig2 = (ushort)(layout.VflagBase + 1);
        ushort done1 = (ushort)(layout.VflagBase + 2);
        ushort done2 = (ushort)(layout.VflagBase + 3);

        client.Simulator.Control.SetTagValue(vregTemp, 42);
        client.Simulator.Control.SetTagValue(vregPress, 7);

        // 2 MQTT_PUB + 2 HTTP_CLIENT sharing 0x2000..0x33FF
        var mqttPubs = new List<MqttTelemetryConfigDto>
        {
            new() { Topic = "plant/pub0", PublishMode = "Periodic", IntervalMs = 5000, PayloadMode = "JSON" },
            new() { Topic = "plant/pub1", PublishMode = "Periodic", IntervalMs = 5000, PayloadMode = "JSON" }
        };

        var httpSlots = new List<HttpClientSlotConfigDto>
        {
            new()
            {
                BlockIndex = 2,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                TriggerMode = DtuHttpTriggerMode.OnDataReceived,
                PayloadMode = DtuPayloadMode.Custom,
                TimeoutSec = 5,
                Url = $"http://127.0.0.1:{port1}/hook1",
                CustomHeaders = "Content-Type: application/json",
                CustomTemplate = "{\"temp\":{val1}}",
                TrigTagIndex = trig1,
                DoneTagIndex = done1,
                Fields = new List<HttpClientFieldSlotDto> { new("temp", "C", vregTemp) }
            },
            new()
            {
                BlockIndex = 3,
                Enabled = true,
                Method = DtuHttpMethod.Put,
                TriggerMode = DtuHttpTriggerMode.OnDataReceived,
                PayloadMode = DtuPayloadMode.Custom,
                TimeoutSec = 5,
                Url = $"http://127.0.0.1:{port2}/hook2",
                CustomHeaders = "Authorization: Bearer tok_" + new string('z', 37),
                CustomTemplate = "{\"pressure\":{val}}",
                DataTagIndex = vregPress,
                TrigTagIndex = trig2,
                DoneTagIndex = done2
            }
        };

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
            slaveId: 1,
            rules: Array.Empty<RuleRecordDto>(),
            mqttConfigs: mqttPubs,
            brokerConfig: new MqttBrokerConfigDto { Enabled = true, Host = "127.0.0.1", Port = 1883 },
            httpClientConfigs: httpSlots);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // ActivePubCount must count ONLY BlockKind == 0 (2, not 4)
        var activePubRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActivePubCountAddress, 1);
        Assert.Equal((ushort)2, activePubRegs[0]);

        // Trigger both HTTP slots independently
        client.Simulator.Control.SetTagValue(trig1, 1);
        client.Simulator.Control.SetTagValue(trig2, 1);
        client.Simulator.ExecuteScanPass(10);

        await serverTask;

        Assert.Contains(received, x => x.Path == "/hook1" && x.Body.Contains("\"temp\":42"));
        Assert.Contains(received, x => x.Path == "/hook2" && x.Body == "{\"pressure\":7}");

        // Verify F6 readback splits BlockKind=0 and BlockKind=1 cleanly
        var reader = new RuleTableReader(client);
        var full = await reader.ReadFullDeviceConfigurationAsync(1);
        Assert.Equal(2, full.MqttTelemetries.Count);
        Assert.Equal(2, full.HttpClientConfigs.Count);
        Assert.Equal("{\"temp\":{val1}}", full.HttpClientConfigs[0].CustomTemplate);
        Assert.Equal(vregTemp, full.HttpClientConfigs[0].Fields[0].TagIndex);
        Assert.Equal("{\"pressure\":{val}}", full.HttpClientConfigs[1].CustomTemplate);
        Assert.Equal("Content-Type: application/json\nAuthorization: Bearer tok_" + new string('z', 37), full.HttpClientConfigs[1].CustomHeaders);
    }

    [Fact]
    public async Task DeployRulesAsync_WhenAllOutboundCleared_StillEmitsGlobalCommit0x38E0()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");
        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);

        var initialHttp = new[]
        {
            new HttpClientSlotConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                Url = "https://api.example.com/v1/push",
                TimeoutSec = 10
            }
        };

        var deploy1 = await writer.DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), httpClientConfigs: initialHttp);
        Assert.True(deploy1.IsSuccess, deploy1.ErrorMessage);
        var activeHttpBefore = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActiveHttpCountAddress, 1);
        Assert.Equal((ushort)1, activeHttpBefore[0]);

        // Delete all HTTP blocks -> must wipe slot 0 AND emit 0x38E0 commit so ActiveHttpCount becomes 0
        var deploy2 = await writer.DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), httpClientConfigs: Array.Empty<HttpClientSlotConfigDto>());
        Assert.True(deploy2.IsSuccess, deploy2.ErrorMessage);

        var activeHttpAfter = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActiveHttpCountAddress, 1);
        Assert.Equal((ushort)0, activeHttpAfter[0]);
        var slot0Ctrl = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.GetMqttBlockAddress(0), 1);
        Assert.Equal((ushort)0, slot0Ctrl[0]);
    }

    [Fact]
    public async Task DeployRulesAsync_WhenDtuDisabled_ClearsTcp0x1640AndRouting0x1680ToZero()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");
        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);

        var activeDtu = new DtuConfigDto
        {
            Enabled = true,
            UplinkMode = DtuUplinkMode.TcpClient,
            TcpConfig = new DtuTcpConfigDto
            {
                Enabled = true,
                SocketMode = DtuTcpSocketMode.Client,
                RemoteHost = "10.0.0.5",
                RemotePort = 5020
            }
        };

        var deploy1 = await writer.DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), dtuConfig: activeDtu);
        Assert.True(deploy1.IsSuccess, deploy1.ErrorMessage);
        Assert.NotEqual((ushort)0, (await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DtuTcpConfigBaseAddress, 1))[0]);
        Assert.NotEqual((ushort)0, (await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DtuRoutingConfigBaseAddress, 1))[0]);

        // Remove TCP / disable DTU -> 0x1640 and 0x1680 must be cleared to 0
        var deploy2 = await writer.DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), dtuConfig: null);
        Assert.True(deploy2.IsSuccess, deploy2.ErrorMessage);
        Assert.Equal((ushort)0, (await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DtuTcpConfigBaseAddress, 1))[0]);
        Assert.Equal((ushort)0, (await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DtuRoutingConfigBaseAddress, 1))[0]);
    }

    [Fact]
    public async Task ReadFullDeviceConfigurationAsync_WhenNoCommCaps_SkipsV3AndDtuPartitions()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");
        client.Simulator.SetHardwareCapabilities(SPLC_HardwareCapabilities.BASE_LOGIC);

        var reader = new RuleTableReader(client);
        var full = await reader.ReadFullDeviceConfigurationAsync(1);

        Assert.Empty(full.MqttTelemetries);
        Assert.Empty(full.HttpClientConfigs);
        Assert.Empty(full.MqttSubscriptions);
        Assert.Null(full.BrokerConfig);
        Assert.Null(full.DtuConfig);
    }

    [Fact]
    public async Task DeployRulesAsync_WhenCommitReturnsErrorCode8_ReportsUrlInvalidMessage()
    {
        var client = new CommitError8StubModbusClient();
        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);

        var httpSlots = new[]
        {
            new HttpClientSlotConfigDto { BlockIndex = 0, Enabled = true, Method = DtuHttpMethod.Post, Url = "https://valid.example.com" }
        };

        var result = await writer.DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), httpClientConfigs: httpSlots);
        Assert.False(result.IsSuccess);
        Assert.Equal((SPLC_ErrorCode)8, result.ErrorCode);
        Assert.Contains("URL_INVALID", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadFullDeviceConfigurationAsync_WhenTimeoutOccursOn0x0020_PropagatesTimeoutException()
    {
        var client = new TimeoutOnWireProfileStubModbusClient();
        var reader = new RuleTableReader(client);

        await Assert.ThrowsAsync<TimeoutException>(() => reader.ReadFullDeviceConfigurationAsync(1));
    }

    [Fact]
    public async Task DeployRulesAsync_HttpsOnlyWithPrivateRootCa_DeploysRootCaTo0x3880WithoutMqttBroker()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");
        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);

        var httpSlots = new[]
        {
            new HttpClientSlotConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                Url = "https://internal-ca.plant.local/telemetry",
                TimeoutSec = 10
            }
        };

        byte[] dummyRootCa = System.Text.Encoding.ASCII.GetBytes("-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----");
        var certs = new MqttTlsCertificatesDto { RootCaBytes = dummyRootCa };

        var result = await writer.DeployRulesAsync(
            1,
            Array.Empty<RuleRecordDto>(),
            tlsCertificates: certs,
            httpClientConfigs: httpSlots);
        Assert.True(result.IsSuccess, result.ErrorMessage);

        var certMask = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttCertActiveTypeMaskAddress, 1);
        Assert.Equal((ushort)ModbusRegisterMap.MqttCertTypeRootCa, certMask[0]);
    }

    [Fact]
    public async Task DeployRulesAsync_ClearingZeroOutboundSlotsOnWireProfileV2_AbortsBeforeWriting0x2000()
    {
        var client = new WireProfileV2StubModbusClient();
        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);

        var result = await writer.DeployRulesAsync(
            1,
            Array.Empty<RuleRecordDto>(),
            httpClientConfigs: Array.Empty<HttpClientSlotConfigDto>());

        Assert.False(result.IsSuccess);
        Assert.Equal(SPLC_ErrorCode.UNSUPPORTED, result.ErrorCode);
        Assert.Contains("WireProfile V2", result.ErrorMessage, StringComparison.Ordinal);
        Assert.False(client.WroteToOutboundRegion);
    }

    [Theory]
    [InlineData(0x0201)] // BlockKind = 2 (Reserved), Enabled = 1
    [InlineData(0x0101)] // Method = 0 (Invalid), BlockKind = 1, Enabled = 1
    [InlineData(0x0107)] // Method = 3 (Invalid), BlockKind = 1, Enabled = 1
    [InlineData(0x0133)] // PayloadMode = 3 (Invalid), Method = 1, BlockKind = 1, Enabled = 1
    [InlineData(0x0143)] // UseMtls = 1 (Phase 1 unsupported), Method = 1, BlockKind = 1, Enabled = 1
    [InlineData(0x0903)] // Bit 11 != 0, Method = 1, BlockKind = 1, Enabled = 1
    public async Task GlobalCommit_WhenEnabledSlotHasInvalidControlBits_RejectsCommitWithError(ushort invalidControlFlags)
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var slotRegs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        slotRegs[0] = invalidControlFlags;
        MqttTelemetryCodec.EncodePackedAscii(
            "http://valid.example.com/v1",
            slotRegs.AsSpan(20, 44),
            87);

        foreach (var (addr, mem) in ModbusChunkPlanner.PlanWriteChunks<ushort>(ModbusRegisterMap.GetMqttBlockAddress(0), slotRegs.AsMemory()))
        {
            await client.WriteMultipleRegistersAsync(1, addr, mem);
        }

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var statusRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);

        Assert.Equal((ushort)3, statusRegs[0]); // ERROR
        Assert.Equal((ushort)6, statusRegs[1]); // INVALID_FIELD
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://invalid.example.com/data")]
    public async Task GlobalCommit_WhenEnabledHttpSlotHasEmptyOrInvalidUrl_RejectsWithErrorCode8(string badUrl)
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var slotRegs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        slotRegs[0] = 0x0123; // Enabled=1, Method=POST(1), PayloadMode=Custom(2), BlockKind=1
        for (int t = 0; t < ModbusRegisterMap.MqttMaxTagsPerBlock; t++)
            slotRegs[7 + t] = ModbusRegisterMap.TagIndexNone;
        MqttTelemetryCodec.EncodePackedAscii(
            badUrl,
            slotRegs.AsSpan(20, 44),
            87);

        foreach (var (addr, mem) in ModbusChunkPlanner.PlanWriteChunks<ushort>(ModbusRegisterMap.GetMqttBlockAddress(0), slotRegs.AsMemory()))
        {
            await client.WriteMultipleRegistersAsync(1, addr, mem);
        }

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var statusRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);

        Assert.Equal((ushort)3, statusRegs[0]); // ERROR
        Assert.Equal((ushort)8, statusRegs[1]); // URL_INVALID
    }

    [Fact]
    public async Task GlobalCommit_WhenDisabledSlotClearedToZero_SkipsValidationAndSucceeds()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var zeroSlot = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        foreach (var (addr, mem) in ModbusChunkPlanner.PlanWriteChunks<ushort>(ModbusRegisterMap.GetMqttBlockAddress(0), zeroSlot.AsMemory()))
        {
            await client.WriteMultipleRegistersAsync(1, addr, mem);
        }

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var statusRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 4);

        Assert.Equal((ushort)2, statusRegs[0]); // SUCCESS
        Assert.Equal((ushort)0, statusRegs[1]); // ERROR_CODE = NONE
        Assert.Equal((ushort)0, statusRegs[3]); // ACTIVE_SUB_COUNT = 0
    }

    [Theory]
    [InlineData(3, 1, "TOPIC_EMPTY")]
    [InlineData(3, 2, "BROKER_INVALID")]
    [InlineData(3, 3, "JSON_SYNTAX")]
    [InlineData(3, 4, "TOO_LONG")]
    [InlineData(3, 5, "RESERVED_NONZERO")]
    [InlineData(3, 6, "INVALID_FIELD")]
    [InlineData(2, 7, "ERR_FLASH")] // Status == SUCCESS (2) with ErrorCode == 7 (FLASH) MUST still fail & alert user
    [InlineData(3, 8, "URL_INVALID")]
    public async Task DeployRulesAsync_GlobalCommitErrorCodes1To8_MapsExactFirmwareTableIncludingSuccessWithFlash7(
        ushort commitStatus,
        ushort commitErrorCode,
        string expectedToken)
    {
        var client = new CommitErrorStubModbusClient(commitStatus, commitErrorCode);
        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);

        var httpSlots = new[]
        {
            new HttpClientSlotConfigDto { BlockIndex = 0, Enabled = true, Method = DtuHttpMethod.Post, Url = "http://valid.example.com" }
        };

        var result = await writer.DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), httpClientConfigs: httpSlots);
        Assert.False(result.IsSuccess);
        Assert.Equal((SPLC_ErrorCode)commitErrorCode, result.ErrorCode);
        Assert.Contains(expectedToken, result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HttpSlot_PeriodicModeWithTrigTag_SendsOnlyWhenTrigNonZero_AndErrorPulsesOneScan()
    {
        var simTransport = new SimulatedDtuTransport { InjectHttpFault = true, InjectedHttpStatusCode = 502 };
        var client = new FakeModbusClient();
        client.Simulator.DtuTransport = simTransport;
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        var layout = client.Simulator.GetTagLayout();
        ushort trigTag = layout.VflagBase;
        ushort errTag = (ushort)(layout.VflagBase + 1);
        ushort statusTag = layout.VregBase;

        SimplePLC.Application.Abstractions.IRuleTableWriter writer = new RuleTableWriter(client);
        var slots = new[]
        {
            new HttpClientSlotConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                TriggerMode = DtuHttpTriggerMode.Periodic,
                PeriodicIntervalSec = 1,
                TimeoutSec = 5,
                TrigTagIndex = trigTag,
                ErrorTagIndex = errTag,
                StatusCodeTagIndex = statusTag,
                Url = "http://127.0.0.1:8080/cyclic"
            }
        };

        var deploy = await writer.DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), httpClientConfigs: slots);
        Assert.True(deploy.IsSuccess, deploy.ErrorMessage);

        // Trig == 0 -> Cyclic must NOT fire even after 1,500ms
        client.Simulator.Control.SetTagValue(trigTag, 0);
        client.Simulator.ExecuteScanPass(1500);
        Assert.Empty(simTransport.HttpHistory);

        // Trig == 1 -> Periodic fires after 1,000ms, sets Status=502 & Error=1 for 1 scan
        client.Simulator.Control.SetTagValue(trigTag, 1);
        client.Simulator.ExecuteScanPass(1000);
        Assert.Single(simTransport.HttpHistory);
        Assert.Equal(502, ReadRuntimeTag(client.Simulator, statusTag));
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, errTag));

        // Next scan (10ms) -> Error resets to 0 (1-scan pulse), Status stays 502
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, errTag));
        Assert.Equal(502, ReadRuntimeTag(client.Simulator, statusTag));
    }

    private sealed class WireProfileV2StubModbusClient : SimplePLC.Infrastructure.Abstractions.IModbusClient
    {
        public bool WroteToOutboundRegion { get; private set; }
        public bool IsConnected => true;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task ConnectAsync(string portName, int baudRate = 115200, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteSingleCoilAsync(byte slaveId, ushort coilAddress, bool value, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteMultipleCoilsAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<bool> values, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool[]> ReadDiscreteInputsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new bool[count]);
        public Task<bool[]> ReadCoilsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new bool[count]);
        public Task<ushort[]> ReadInputRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new ushort[count]);

        public Task WriteSingleRegisterAsync(byte slaveId, ushort registerAddress, ushort value, CancellationToken cancellationToken = default)
        {
            if (registerAddress >= ModbusRegisterMap.MqttTelemetryTableBaseAddress &&
                registerAddress < ModbusRegisterMap.MqttTelemetryTableBaseAddress + ModbusRegisterMap.MqttTableTotalLength)
            {
                WroteToOutboundRegion = true;
            }
            return Task.CompletedTask;
        }

        public Task WriteMultipleRegistersAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<ushort> values, CancellationToken cancellationToken = default)
        {
            if (startAddress >= ModbusRegisterMap.MqttTelemetryTableBaseAddress &&
                startAddress < ModbusRegisterMap.MqttTelemetryTableBaseAddress + ModbusRegisterMap.MqttTableTotalLength)
            {
                WroteToOutboundRegion = true;
            }
            return Task.CompletedTask;
        }

        public Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
        {
            if (startAddress == ModbusRegisterMap.HardwareCapabilitiesAddress)
            {
                var capsRegs = new ushort[ModbusRegisterMap.HardwareCapabilitiesLength];
                RegisterCodec.EncodeHardwareCapabilities(
                    SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.MQTT_PUB | SPLC_HardwareCapabilities.HTTP_CLIENT,
                    capsRegs);
                return Task.FromResult(capsRegs);
            }
            if (startAddress == ModbusRegisterMap.DeviceResourceInfoAddress)
            {
                var regs = new ushort[count];
                regs[0] = ModbusRegisterMap.WireProfileV2;
                return Task.FromResult(regs);
            }
            return Task.FromResult(new ushort[count]);
        }
    }

    private sealed class TimeoutOnWireProfileStubModbusClient : SimplePLC.Infrastructure.Abstractions.IModbusClient
    {
        public bool IsConnected => true;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task ConnectAsync(string portName, int baudRate = 115200, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteSingleCoilAsync(byte slaveId, ushort coilAddress, bool value, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteMultipleCoilsAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<bool> values, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteSingleRegisterAsync(byte slaveId, ushort registerAddress, ushort value, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteMultipleRegistersAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<ushort> values, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool[]> ReadDiscreteInputsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new bool[count]);
        public Task<bool[]> ReadCoilsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new bool[count]);
        public Task<ushort[]> ReadInputRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new ushort[count]);

        public Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
        {
            if (startAddress == ModbusRegisterMap.DeviceResourceInfoAddress)
            {
                throw new TimeoutException("Simulated USB-CDC timeout reading 0x0020");
            }
            return Task.FromResult(new ushort[count]);
        }
    }

    private sealed class CommitError8StubModbusClient : SimplePLC.Infrastructure.Abstractions.IModbusClient
    {
        public bool IsConnected => true;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task ConnectAsync(string portName, int baudRate = 115200, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteSingleCoilAsync(byte slaveId, ushort coilAddress, bool value, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteMultipleCoilsAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<bool> values, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteSingleRegisterAsync(byte slaveId, ushort registerAddress, ushort value, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteMultipleRegistersAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<ushort> values, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool[]> ReadDiscreteInputsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new bool[count]);
        public Task<bool[]> ReadCoilsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new bool[count]);
        public Task<ushort[]> ReadInputRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new ushort[count]);

        public Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
        {
            if (startAddress == ModbusRegisterMap.HardwareCapabilitiesAddress)
            {
                var capsRegs = new ushort[ModbusRegisterMap.HardwareCapabilitiesLength];
                RegisterCodec.EncodeHardwareCapabilities(
                    SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.HTTP_CLIENT,
                    capsRegs);
                return Task.FromResult(capsRegs);
            }
            if (startAddress == ModbusRegisterMap.DeviceResourceInfoAddress)
            {
                var regs = new ushort[count];
                regs[0] = ModbusRegisterMap.WireProfileV3;
                return Task.FromResult(regs);
            }
            if (startAddress == ModbusRegisterMap.MqttGlobalCommitStatusAddress)
            {
                return Task.FromResult(new ushort[] { (ushort)SPLC_CommandStatus.ERROR, 8 });
            }
            return Task.FromResult(new ushort[count]);
        }
    }

    private sealed class CommitErrorStubModbusClient : SimplePLC.Infrastructure.Abstractions.IModbusClient
    {
        private readonly ushort _status;
        private readonly ushort _errorCode;

        public CommitErrorStubModbusClient(ushort status, ushort errorCode)
        {
            _status = status;
            _errorCode = errorCode;
        }

        public bool IsConnected => true;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task ConnectAsync(string portName, int baudRate = 115200, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteSingleCoilAsync(byte slaveId, ushort coilAddress, bool value, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteMultipleCoilsAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<bool> values, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteSingleRegisterAsync(byte slaveId, ushort registerAddress, ushort value, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteMultipleRegistersAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<ushort> values, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool[]> ReadDiscreteInputsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new bool[count]);
        public Task<bool[]> ReadCoilsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new bool[count]);
        public Task<ushort[]> ReadInputRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default) => Task.FromResult(new ushort[count]);

        public Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
        {
            if (startAddress == ModbusRegisterMap.HardwareCapabilitiesAddress)
            {
                var capsRegs = new ushort[ModbusRegisterMap.HardwareCapabilitiesLength];
                RegisterCodec.EncodeHardwareCapabilities(
                    SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.HTTP_CLIENT,
                    capsRegs);
                return Task.FromResult(capsRegs);
            }
            if (startAddress == ModbusRegisterMap.DeviceResourceInfoAddress)
            {
                var regs = new ushort[count];
                regs[0] = ModbusRegisterMap.WireProfileV3;
                return Task.FromResult(regs);
            }
            if (startAddress == ModbusRegisterMap.MqttGlobalCommitStatusAddress)
            {
                return Task.FromResult(new ushort[] { _status, _errorCode });
            }
            return Task.FromResult(new ushort[count]);
        }
    }

    [Fact]
    public async Task DeployRulesAsync_WifiIoBoardWithHttpOnlyCap_0x00011FB3_DoesNotWriteDtu0x1640To0x16BF()
    {
        var innerClient = new FakeModbusClient();
        await innerClient.ConnectAsync("SIMULATOR");
        innerClient.Simulator.SetHardwareCapabilities((SPLC_HardwareCapabilities)0x00011FB3u);
        var guardedClient = new GuardedDtu0x1640To0x16BfModbusClient(innerClient);
        var writer = new RuleTableWriter(guardedClient);

        var httpSlot = new HttpClientSlotConfigDto
        {
            BlockIndex = 0,
            Enabled = true,
            Method = DtuHttpMethod.Post,
            TriggerMode = DtuHttpTriggerMode.OnDataReceived,
            PayloadMode = DtuPayloadMode.Standard,
            Url = "http://api.example.com/v1/telemetry",
            TimeoutSec = 10,
            PeriodicIntervalSec = 60
        };
        var dtuConfig = new DtuConfigDto
        {
            Enabled = true,
            SerialMode = DtuSerialMode.ModbusMaster,
            UplinkMode = DtuUplinkMode.Mqtt
        };

        var result = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
            1,
            Array.Empty<RuleRecordDto>(),
            dtuConfig: dtuConfig,
            httpClientConfigs: new[] { httpSlot });

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.False(guardedClient.TouchedDtuPartition);
    }

    private sealed class GuardedDtu0x1640To0x16BfModbusClient : SimplePLC.Infrastructure.Abstractions.IModbusClient
    {
        private readonly SimplePLC.Infrastructure.Abstractions.IModbusClient _inner;
        public bool TouchedDtuPartition { get; private set; }

        public GuardedDtu0x1640To0x16BfModbusClient(SimplePLC.Infrastructure.Abstractions.IModbusClient inner)
            => _inner = inner;

        public bool IsConnected => _inner.IsConnected;
        public ValueTask DisposeAsync() => _inner.DisposeAsync();
        public Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken cancellationToken = default)
            => _inner.ReadHoldingRegistersAsync(slaveId, startAddress, count, cancellationToken);

        public Task WriteSingleRegisterAsync(byte slaveId, ushort address, ushort value, CancellationToken cancellationToken = default)
        {
            if (address is >= 0x1640 and <= 0x16BF)
            {
                TouchedDtuPartition = true;
                throw new SimplePLC.Protocol.Exceptions.ModbusProtocolException(slaveId, 0x06, SimplePLC.Protocol.Enums.ModbusExceptionCode.IllegalDataAddress);
            }
            return _inner.WriteSingleRegisterAsync(slaveId, address, value, cancellationToken);
        }

        public Task WriteMultipleRegistersAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<ushort> values, CancellationToken cancellationToken = default)
        {
            if (startAddress is >= 0x1640 and <= 0x16BF)
            {
                TouchedDtuPartition = true;
                throw new SimplePLC.Protocol.Exceptions.ModbusProtocolException(slaveId, 0x10, SimplePLC.Protocol.Enums.ModbusExceptionCode.IllegalDataAddress);
            }
            return _inner.WriteMultipleRegistersAsync(slaveId, startAddress, values, cancellationToken);
        }
    }

    [Fact]
    public void TcpClientCodec_RoundTrip_EnforcesNulTerminatorsOnAllStringFields()
    {
        var dto = new TcpClientSlotConfigDto
        {
            BlockIndex = 2,
            Enabled = true,
            RemoteHost = new string('h', 64),
            RemotePort = 9001,
            ReconnectDelaySec = 7,
            HeartbeatIntervalSec = 45,
            HeartbeatPayload = new string('p', 16),
            RegistrationType = DtuTcpRegistrationType.PrependToEveryPacket,
            RegistrationPayload = new string('r', 32),
            PayloadMode = DtuPayloadMode.Custom,
            FramingDelimiterMode = 3,
            CustomDelimiterText = new string('d', 16),
            CustomTemplate = new string('t', 260),
            SendTagIndex = 10,
            ConnectedTagIndex = 11,
            BusyTagIndex = 15,
            DoneTagIndex = 12,
            ErrorTagIndex = 13,
            DataTagIndex = 14
        };

        var regs = new ushort[ModbusRegisterMap.TcpClientRegistersPerBlock];
        TcpClientCodec.Encode(dto, regs);

        Assert.Equal(0, regs[ModbusRegisterMap.TcpSlotRemoteHostOffsetRegisters + ModbusRegisterMap.TcpSlotRemoteHostRegisters - 1] & 0x00FF);
        Assert.Equal(0, regs[ModbusRegisterMap.TcpSlotHeartbeatOffsetRegisters + ModbusRegisterMap.TcpSlotHeartbeatRegisters - 1] & 0x00FF);
        Assert.Equal(0, regs[ModbusRegisterMap.TcpSlotRegistrationOffsetRegisters + ModbusRegisterMap.TcpSlotRegistrationRegisters - 1] & 0x00FF);
        Assert.Equal(0, regs[ModbusRegisterMap.TcpSlotTemplateOffsetRegisters + ModbusRegisterMap.TcpSlotTemplateRegisters - 1] & 0x00FF);

        var decoded = TcpClientCodec.Decode(regs, 1);
        Assert.Equal(63, decoded.RemoteHost.Length);
        Assert.Equal(15, decoded.HeartbeatPayload.Length);
        Assert.Equal(31, decoded.RegistrationPayload.Length);
        Assert.Equal(255, decoded.CustomTemplate.Length);
        Assert.Equal((ushort)9001, decoded.RemotePort);
        Assert.Equal((ushort?)10, decoded.SendTagIndex);
        Assert.Equal((ushort?)14, decoded.DataTagIndex);
        Assert.Equal((ushort?)15, decoded.BusyTagIndex);
    }

    [Fact]
    public async Task DeployRulesAsync_TwoIndependentTcpSlots_Writes0x3C00To0x3D9F_ExecutesBothOnSimulator_AndUploadsSymmetrically()
    {
        var innerClient = new FakeModbusClient();
        await innerClient.ConnectAsync("SIMULATOR");
        innerClient.Simulator.SetHardwareCapabilities(SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.TRANSPARENT_STREAM | SPLC_HardwareCapabilities.TCP_CLIENT);
        var simTransport = new SimulatedDtuTransport();
        innerClient.Simulator.DtuTransport = simTransport;
        var writer = new RuleTableWriter(innerClient);

        var tcpSlots = Enumerable.Range(0, 2).Select(i => new TcpClientSlotConfigDto
        {
            BlockIndex = (byte)i,
            Enabled = true,
            RemoteHost = $"10.0.0.{i + 10}",
            RemotePort = (ushort)(9100 + i),
            PayloadMode = DtuPayloadMode.Custom,
            CustomTemplate = $"CH{i}={{val}}",
            SendTagIndex = (ushort)(20 + i),
            TagIndices = new ushort[] { (ushort)(30 + i) },
            ConnectedTagIndex = (ushort)(40 + i),
            DoneTagIndex = (ushort)(50 + i),
            ErrorTagIndex = (ushort)(60 + i)
        }).ToList();

        var deployResult = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
            1,
            Array.Empty<RuleRecordDto>(),
            tcpClientConfigs: tcpSlots);

        Assert.True(deployResult.IsSuccess, deployResult.ErrorMessage);
        Assert.Equal((ushort)2, innerClient.Simulator.Memory.InternalRead(ModbusRegisterMap.MqttGlobalCommitActiveTcpCountAddress));

        // Seed data tags and trigger rising-edge Send on both slots
        for (int i = 0; i < 2; i++)
        {
            innerClient.Simulator.Control.SetTagValue((ushort)(30 + i), 100 + i);
            innerClient.Simulator.Control.SetTagValue((ushort)(20 + i), 1);
        }
        innerClient.Simulator.ExecuteScanPass(10);

        Assert.Equal(2, simTransport.TcpFrames.Count);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(1, ReadRuntimeTag(innerClient.Simulator, (ushort)(40 + i))); // Connected
            Assert.Equal(1, ReadRuntimeTag(innerClient.Simulator, (ushort)(50 + i))); // Done pulse
            Assert.Contains($"CH{i}={100 + i}", simTransport.TcpFrames);
        }

        // Next scan -> Done pulses reset to 0
        innerClient.Simulator.ExecuteScanPass(10);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(0, ReadRuntimeTag(innerClient.Simulator, (ushort)(50 + i)));
        }

        // Upload symmetry
        var reader = new RuleTableReader(innerClient);
        var fullConfig = await reader.ReadFullDeviceConfigurationAsync(1);
        Assert.Equal(2, fullConfig.TcpClientConfigs.Count);
        Assert.Equal("10.0.0.11", fullConfig.TcpClientConfigs[1].RemoteHost);
        Assert.Equal((ushort)9101, fullConfig.TcpClientConfigs[1].RemotePort);
    }

    [Fact]
    public async Task GlobalCommit_HttpClientV3_TagCount0StaticWebhookAndErrorCodes_EnforcedOnSimulator()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        // 1. Valid static webhook: tag_count = 0, tag_indices[0..7] = 0xFFFF, PayloadMode = 2
        var validRegs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        validRegs[0] = 0x0123; // Enabled=1, Method=POST(1), PayloadMode=2(Custom), BlockKind=1
        validRegs[6] = 0;      // tag_count = 0
        for (int t = 0; t < 8; t++) validRegs[7 + t] = 0xFFFF;
        MqttTelemetryCodec.EncodePackedAscii("http://api.local/hook", validRegs.AsSpan(20, 44), 87);
        MqttTelemetryCodec.EncodePackedAscii("{\"status\":\"online\"}", validRegs.AsSpan(64, 256), 512);

        foreach (var (addr, mem) in ModbusChunkPlanner.PlanWriteChunks<ushort>(ModbusRegisterMap.GetMqttBlockAddress(0), validRegs.AsMemory()))
            await client.WriteMultipleRegistersAsync(1, addr, mem);

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var okStatus = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);
        Assert.Equal((ushort)2, okStatus[0]); // SUCCESS

        // 2. tag_count = 0 with non-0xFFFF tag_indices[0] => error code 6
        await client.WriteSingleRegisterAsync(1, (ushort)(ModbusRegisterMap.GetMqttBlockAddress(0) + 7), 10);
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var err6TagStatus = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);
        Assert.Equal((ushort)3, err6TagStatus[0]);
        Assert.Equal((ushort)6, err6TagStatus[1]);

        // 3. Restore 0xFFFF, set PayloadMode = 0 => error code 6
        await client.WriteSingleRegisterAsync(1, (ushort)(ModbusRegisterMap.GetMqttBlockAddress(0) + 7), 0xFFFF);
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.GetMqttBlockAddress(0), 0x0103);
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var err6Status = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);
        Assert.Equal((ushort)3, err6Status[0]);
        Assert.Equal((ushort)6, err6Status[1]);

        // 4. Restore PayloadMode = 2, write worst-case > 512B template => error code 4
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.GetMqttBlockAddress(0), 0x0123);
        var bigTemplate = new ushort[256];
        string oversized = string.Join(",", Enumerable.Repeat("{val}", 45)); // 45*12 + 44 > 512
        MqttTelemetryCodec.EncodePackedAscii(oversized, bigTemplate, 512);
        foreach (var (addr, mem) in ModbusChunkPlanner.PlanWriteChunks<ushort>((ushort)(ModbusRegisterMap.GetMqttBlockAddress(0) + 64), bigTemplate.AsMemory()))
            await client.WriteMultipleRegistersAsync(1, addr, mem);

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var err4Status = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);
        Assert.Equal((ushort)3, err4Status[0]);
        Assert.Equal((ushort)4, err4Status[1]);

        // 5. Non-zero header on disabled slot 1 => error code 5 (RESERVED_NONZERO)
        await client.WriteSingleRegisterAsync(1, (ushort)(ModbusRegisterMap.GetMqttBlockAddress(0) + 64), 0x7B7D); // "{}"
        await client.WriteSingleRegisterAsync(1, (ushort)(ModbusRegisterMap.GetMqttBlockAddress(0) + 65), 0);
        await client.WriteSingleRegisterAsync(1, (ushort)(0x3900 + 48 + 5), 0x1234); // non-zero in disabled slot 1 header window
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var err5HdrStatus = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);
        Assert.Equal((ushort)3, err5HdrStatus[0]);
        Assert.Equal((ushort)5, err5HdrStatus[1]);
    }

    [Fact]
    public async Task GlobalCommit_HttpClientV3_Url87CharsAccepted_Url88CharsRejectedAndReservedAt18To19()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        // 1. Exact 87-char http:// URL at +20..+63 (44 regs) -> SUCCESS + F6 Upload round-trip
        string url87 = "http://192.168.100.55:8080/api/v1/telemetry/devices/0123456789abcdef0123456789abcdefxyz";
        Assert.Equal(87, url87.Length);

        var regs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        regs[0] = 0x0123; // Enabled=1, Method=POST(1), PayloadMode=2(Custom), BlockKind=1
        regs[6] = 0;      // tag_count = 0
        for (int t = 0; t < 8; t++) regs[7 + t] = 0xFFFF;
        MqttTelemetryCodec.EncodePackedAscii(url87, regs.AsSpan(20, 44), 87);
        MqttTelemetryCodec.EncodePackedAscii("{\"ok\":1}", regs.AsSpan(64, 256), 512);

        foreach (var (addr, mem) in ModbusChunkPlanner.PlanWriteChunks<ushort>(ModbusRegisterMap.GetMqttBlockAddress(0), regs.AsMemory()))
            await client.WriteMultipleRegistersAsync(1, addr, mem);

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var okStatus = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);
        Assert.Equal((ushort)2, okStatus[0]); // SUCCESS

        var reader = new RuleTableReader(client);
        var uploaded = await reader.ReadFullDeviceConfigurationAsync(1);
        Assert.Single(uploaded.HttpClientConfigs);
        Assert.Equal(url87, uploaded.HttpClientConfigs[0].Url);

        // 2. Non-zero at +18 (Reserved) -> ERROR = 5 (RESERVED_NONZERO)
        await client.WriteSingleRegisterAsync(1, (ushort)(ModbusRegisterMap.GetMqttBlockAddress(0) + 18), 0x0001);
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var err5Status = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);
        Assert.Equal((ushort)3, err5Status[0]);
        Assert.Equal((ushort)5, err5Status[1]);

        // 3. Restore +18 = 0, write 88-char URL (no NUL in 44 regs) -> ERROR = 8 (URL_INVALID)
        await client.WriteSingleRegisterAsync(1, (ushort)(ModbusRegisterMap.GetMqttBlockAddress(0) + 18), 0);
        string url88 = url87 + "z";
        Assert.Equal(88, url88.Length);
        var url88Regs = new ushort[44];
        for (int i = 0; i < 44; i++)
        {
            byte hi = (byte)url88[i * 2];
            byte lo = (byte)url88[i * 2 + 1];
            url88Regs[i] = (ushort)((hi << 8) | lo);
        }
        await client.WriteMultipleRegistersAsync(1, (ushort)(ModbusRegisterMap.GetMqttBlockAddress(0) + 20), url88Regs);
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        var err8Status = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);
        Assert.Equal((ushort)3, err8Status[0]);
        Assert.Equal((ushort)8, err8Status[1]);
    }

    [Fact]
    public async Task GlobalCommit_TcpClientV4_ErrorCodes1_4_5_6_8AndDisabledSlotSkip_EnforcedOnSimulator()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        // Helper to build a valid 208-reg TCP slot at 0x3C00
        ushort[] BuildValidTcpRegs()
        {
            var r = new ushort[ModbusRegisterMap.TcpClientRegistersPerBlock];
            var dto = new TcpClientSlotConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                RemoteHost = "192.168.1.100",
                RemotePort = 8888,
                ReconnectDelaySec = 5,
                HeartbeatIntervalSec = 30,
                HeartbeatPayload = "PING",
                RegistrationType = DtuTcpRegistrationType.OnConnect,
                RegistrationPayload = "GW_01",
                PayloadMode = DtuPayloadMode.Custom,
                CustomTemplate = "{\"v\":1}"
            };
            TcpClientCodec.Encode(dto, r);
            return r;
        }

        async Task<(ushort status, ushort errCode)> CommitTcpAsync(ushort[] regs)
        {
            foreach (var (addr, mem) in ModbusChunkPlanner.PlanWriteChunks<ushort>(ModbusRegisterMap.TcpClientTableBaseAddress, regs.AsMemory()))
                await client.WriteMultipleRegistersAsync(1, addr, mem);
            await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
            var st = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 2);
            return (st[0], st[1]);
        }

        // 1. Valid slot -> Status=2, Err=0, ActiveTcp=1
        var valid = BuildValidTcpRegs();
        Assert.Equal(((ushort)2, (ushort)0), await CommitTcpAsync(valid));
        var activeTcp = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActiveTcpCountAddress, 1);
        Assert.Equal((ushort)1, activeTcp[0]);

        // 2. Empty RemoteHost -> ErrorCode = 1
        var emptyHost = BuildValidTcpRegs();
        Array.Clear(emptyHost, 20, 32);
        Assert.Equal(((ushort)3, (ushort)1), await CommitTcpAsync(emptyHost));

        // 3. Invalid RemoteHost (contains ':') -> ErrorCode = 8
        var badHost = BuildValidTcpRegs();
        Array.Clear(badHost, 20, 32);
        MqttTelemetryCodec.EncodePackedAscii("10.0.0.1:8888", badHost.AsSpan(20, 32), 63);
        Assert.Equal(((ushort)3, (ushort)8), await CommitTcpAsync(badHost));

        // 4. Non-zero reserved_0 (+19) -> ErrorCode = 5
        var badRes = BuildValidTcpRegs();
        badRes[19] = 0x0001;
        Assert.Equal(((ushort)3, (ushort)5), await CommitTcpAsync(badRes));

        // 5. Cyclic with IntervalSec = 0 -> ErrorCode = 6
        var badCyclic = BuildValidTcpRegs();
        badCyclic[0] |= 0x0002; // TriggerMode = Cyclic
        badCyclic[4] = 0;       // IntervalSec = 0
        Assert.Equal(((ushort)3, (ushort)6), await CommitTcpAsync(badCyclic));

        // 6. OnConnect with empty RegistrationPayload -> ErrorCode = 6
        var badReg = BuildValidTcpRegs();
        Array.Clear(badReg, 60, 16);
        Assert.Equal(((ushort)3, (ushort)6), await CommitTcpAsync(badReg));

        // 7. HeartbeatIntervalSec > 0 with empty HeartbeatPayload -> ErrorCode = 6
        var badHb = BuildValidTcpRegs();
        Array.Clear(badHb, 52, 8);
        Assert.Equal(((ushort)3, (ushort)6), await CommitTcpAsync(badHb));

        // 8. Template > 255 bytes -> ErrorCode = 4
        var tooLong = BuildValidTcpRegs();
        MqttTelemetryCodec.EncodePackedAscii(new string('A', 250) + "{val}", tooLong.AsSpan(80, 128), 255);
        Assert.Equal(((ushort)3, (ushort)4), await CommitTcpAsync(tooLong));

        // 9. Disabled slot (Enable=0) with stale bad data -> skipped (Status=2, ActiveTcp=0)
        tooLong[0] = 0x0000;
        Assert.Equal(((ushort)2, (ushort)0), await CommitTcpAsync(tooLong));
        activeTcp = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActiveTcpCountAddress, 1);
        Assert.Equal((ushort)0, activeTcp[0]);
    }

    private sealed class CountingFailoverTcpTransport : IDtuNetworkTransport
    {
        public bool FailConnect { get; set; }
        public int ConnectAttempts { get; private set; }
        public List<string> SentFrames { get; } = new();

        public DtuHttpResponse SendHttp(HttpClientSlotConfigDto config, string payload) => new(true, 200);
        public DtuTcpResult EnsureTcpConnected(DtuTcpConfigDto config)
        {
            ConnectAttempts++;
            return FailConnect ? new DtuTcpResult(false, "Simulated connect failure") : new DtuTcpResult(true, null);
        }
        public DtuTcpResult SendTcp(DtuTcpConfigDto config, string payload)
        {
            SentFrames.Add(payload);
            return new DtuTcpResult(true, null);
        }
        public void DisconnectTcp() { }
    }

    [Fact]
    public async Task TcpClientV4_ReconnectDelayZero_FollowsFirmwareRulesForEventCyclicAndOnConnect()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");
        var transport = new CountingFailoverTcpTransport();
        client.Simulator.DtuTransport = transport;
        var writer = new RuleTableWriter(client);

        // Case (iii-a): Pure Event (delay=0, no OnConnect, no Heartbeat) -> waits for first Trig
        var eventOnly = new TcpClientSlotConfigDto
        {
            BlockIndex = 0,
            Enabled = true,
            RemoteHost = "10.0.0.5",
            RemotePort = 8888,
            ReconnectDelaySec = 0,
            HeartbeatIntervalSec = 0,
            RegistrationType = DtuTcpRegistrationType.None,
            PayloadMode = DtuPayloadMode.Custom,
            CustomTemplate = "EVT={val}",
            SendTagIndex = 20,
            TagIndices = new ushort[] { 30 },
            ConnectedTagIndex = 40,
            ErrorTagIndex = 60
        };
        var res1 = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
            1, Array.Empty<RuleRecordDto>(), tcpClientConfigs: new[] { eventOnly });
        Assert.True(res1.IsSuccess, res1.ErrorMessage);

        client.Simulator.Control.SetTagValue(30, 42);
        client.Simulator.ExecuteScanPass(500);
        client.Simulator.ExecuteScanPass(500);
        Assert.Equal(0, transport.ConnectAttempts);
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, 40));

        // First Trig rising edge -> connects and sends
        client.Simulator.Control.SetTagValue(20, 1);
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(1, transport.ConnectAttempts);
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, 40));
        Assert.Single(transport.SentFrames);

        // Case (iii-b): OnConnect with delay=0 -> connects once immediately after COMMIT
        var onConnectSlot = new TcpClientSlotConfigDto
        {
            BlockIndex = 0,
            Enabled = true,
            RemoteHost = "10.0.0.6",
            RemotePort = 8888,
            ReconnectDelaySec = 0,
            HeartbeatIntervalSec = 0,
            RegistrationType = DtuTcpRegistrationType.OnConnect,
            RegistrationPayload = "HELLO",
            PayloadMode = DtuPayloadMode.Custom,
            CustomTemplate = "DATA",
            ConnectedTagIndex = 40
        };
        transport.SentFrames.Clear();
        var res2 = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
            1, Array.Empty<RuleRecordDto>(), tcpClientConfigs: new[] { onConnectSlot });
        Assert.True(res2.IsSuccess, res2.ErrorMessage);
        client.Simulator.ExecuteScanPass(10);
        Assert.Equal(2, transport.ConnectAttempts);
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, 40));
        Assert.Contains("HELLO\r\n", transport.SentFrames);

        // Case (i) & (ii): Cyclic with delay=0 and failing connect -> retries only on interval_sec tick & pulses Err=1 for 1 scan
        transport.FailConnect = true;
        var cyclicSlot = new TcpClientSlotConfigDto
        {
            BlockIndex = 0,
            Enabled = true,
            RemoteHost = "10.0.0.7",
            RemotePort = 8888,
            ReconnectDelaySec = 0,
            HeartbeatIntervalSec = 0,
            IsCyclicTrigger = true,
            IntervalSec = 2,
            RegistrationType = DtuTcpRegistrationType.None,
            PayloadMode = DtuPayloadMode.Custom,
            CustomTemplate = "CYC",
            ConnectedTagIndex = 40,
            ErrorTagIndex = 60
        };
        var res3 = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
            1, Array.Empty<RuleRecordDto>(), tcpClientConfigs: new[] { cyclicSlot });
        Assert.True(res3.IsSuccess, res3.ErrorMessage);

        int attemptsBeforeCyclic = transport.ConnectAttempts;
        client.Simulator.ExecuteScanPass(500);
        client.Simulator.ExecuteScanPass(500);
        client.Simulator.ExecuteScanPass(500);
        Assert.Equal(attemptsBeforeCyclic, transport.ConnectAttempts); // Not yet 2000ms

        // Cross 2000ms boundary -> 1 connect attempt, fails -> Err=1 pulse
        client.Simulator.ExecuteScanPass(500);
        Assert.Equal(attemptsBeforeCyclic + 1, transport.ConnectAttempts);
        Assert.Equal(1, ReadRuntimeTag(client.Simulator, 60));

        // Next scan -> Err pulse resets to 0
        client.Simulator.ExecuteScanPass(100);
        Assert.Equal(0, ReadRuntimeTag(client.Simulator, 60));
    }
}
