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

        var dtu = new DtuConfigDto
        {
            Enabled = true,
            UplinkMode = DtuUplinkMode.Http,
            HttpDoneTagIndex = doneVflag,
            HttpErrorTagIndex = errVflag,
            HttpConfig = new DtuHttpConfigDto
            {
                Enabled = true,
                Method = DtuHttpMethod.Post,
                Url = $"http://127.0.0.1:{port}/ingest",
                CustomHeaders = "X-Api-Key: synx-e2e",
                TimeoutSec = 5,
                TriggerMode = DtuHttpTriggerMode.Periodic,
                PeriodicIntervalSec = 1
            }
        };

        var rules = new List<RuleRecordDto>
        {
            CreateOnRiseSetRule(doneVflag, do0, 1),
            CreateOnRiseSetRule(errVflag, do1, 1)
        };

        var writer = new RuleTableWriter(client);
        var deployRes = await writer.DeployRulesAsync(1, rules, null, null, null, null, null, dtuConfig: dtu);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Advance 1000ms to trigger periodic HTTP POST
        client.Simulator.ExecuteScanPass(1000);
        await serverTask;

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

        var dtu = new DtuConfigDto
        {
            Enabled = true,
            UplinkMode = DtuUplinkMode.Http,
            HttpDoneTagIndex = doneVflag,
            HttpErrorTagIndex = errVflag,
            HttpConfig = new DtuHttpConfigDto
            {
                Enabled = true,
                Method = DtuHttpMethod.Put,
                Url = $"http://127.0.0.1:{port}/fail",
                TimeoutSec = 5,
                TriggerMode = DtuHttpTriggerMode.OnDataReceived
            }
        };

        var rules = new List<RuleRecordDto>
        {
            CreateOnRiseSetRule(doneVflag, do0, 1),
            CreateOnRiseSetRule(errVflag, do1, 1)
        };

        var writer = new RuleTableWriter(client);
        var deployRes = await writer.DeployRulesAsync(1, rules, null, null, null, null, null, dtuConfig: dtu);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        client.Simulator.TriggerDtuHttp();
        client.Simulator.ExecuteScanPass(10);
        await serverTask;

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

        var writer = new RuleTableWriter(client);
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

        var writer = new RuleTableWriter(client);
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

        var dtu = new DtuConfigDto
        {
            Enabled = true,
            UplinkMode = DtuUplinkMode.Http,
            HttpTrigTagIndex = trigTag,
            HttpDoneTagIndex = doneTag,
            HttpStatusTagIndex = statusTag,
            HttpConfig = new DtuHttpConfigDto
            {
                Enabled = true,
                Method = DtuHttpMethod.Post,
                Url = "http://sim.local/api/event",
                TriggerMode = DtuHttpTriggerMode.OnDataReceived
            }
        };

        var writer = new RuleTableWriter(client);
        var deployRes = await writer.DeployRulesAsync(1, new List<RuleRecordDto>(), null, null, null, null, null, dtuConfig: dtu);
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

        var writer = new RuleTableWriter(client);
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

        var dtu = new DtuConfigDto
        {
            Enabled = true,
            UplinkMode = DtuUplinkMode.Http,
            HttpConfig = new DtuHttpConfigDto
            {
                Enabled = true,
                Method = DtuHttpMethod.Post,
                Url = $"http://127.0.0.1:{port}/fields",
                TimeoutSec = 5,
                TriggerMode = DtuHttpTriggerMode.OnDataReceived
            }
        };

        var writer = new RuleTableWriter(client);
        var deployRes = await writer.DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), null, null, null, null, null, dtuConfig: dtu);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        client.Simulator.TriggerDtuHttp();
        client.Simulator.ExecuteScanPass(10);
        await serverTask;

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

        var writer = new RuleTableWriter(client);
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
                PayloadMode = DtuPayloadMode.Standard,
                TimeoutSec = 5,
                Url = $"http://127.0.0.1:{port1}/hook1",
                CustomHeaders = "Content-Type: application/json",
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
                CustomHeaders = "Authorization: Bearer tok_" + new string('z', 80),
                CustomTemplate = "{\"pressure\":{val}}",
                DataTagIndex = vregPress,
                TrigTagIndex = trig2,
                DoneTagIndex = done2
            }
        };

        var writer = new RuleTableWriter(client);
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
        Assert.Equal("temp", full.HttpClientConfigs[0].Fields[0].Key);
        Assert.Equal("{\"pressure\":{val}}", full.HttpClientConfigs[1].CustomTemplate);
    }
}
