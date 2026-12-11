using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;

namespace SimplePLC.Infrastructure.Simulator;

/// <summary>
/// Kết quả thực thi một yêu cầu HTTP Client từ trình giả lập DTU.
/// </summary>
/// <param name="IsSuccess">True nếu nhận được mã trạng thái HTTP 2xx.</param>
/// <param name="StatusCode">Mã trạng thái HTTP (ví dụ 200, 500, hoặc 0 nếu lỗi kết nối/timeout).</param>
/// <param name="ErrorMessage">Thông điệp lỗi nếu yêu cầu thất bại.</param>
public readonly record struct DtuHttpResponse(bool IsSuccess, int StatusCode, string? ErrorMessage = null);

/// <summary>
/// Kết quả thực thi một thao tác kết nối hoặc gửi dữ liệu TCP Client từ trình giả lập DTU.
/// </summary>
/// <param name="IsSuccess">True nếu kết nối/gửi thành công.</param>
/// <param name="ErrorMessage">Thông điệp lỗi socket nếu thất bại.</param>
public readonly record struct DtuTcpResult(bool IsSuccess, string? ErrorMessage = null);

/// <summary>
/// Bản ghi yêu cầu HTTP đã gửi qua <see cref="SimulatedDtuTransport"/> phục vụ kiểm thử.
/// </summary>
/// <param name="Method">Phương thức HTTP (POST/PUT).</param>
/// <param name="Url">URL đích.</param>
/// <param name="Headers">Chuỗi Custom Headers.</param>
/// <param name="Payload">Nội dung gói tin đã gửi.</param>
public sealed record SimulatedHttpRequestRecord(DtuHttpMethod Method, string Url, string Headers, string Payload);

/// <summary>
/// Đặc tả một trường dữ liệu JSON gắn với Tag trong chế độ mô phỏng HTTP Fields.
/// </summary>
/// <param name="Key">Tên khóa JSON.</param>
/// <param name="TagIndex">Chỉ số Tag nguồn đọc giá trị.</param>
/// <param name="Unit">Đơn vị đo tùy chọn.</param>
public sealed record DtuHttpFieldSpec(string Key, ushort TagIndex, string Unit = "");

/// <summary>
/// Đặc tả nội suy tải trọng (Payload Interpolation) và ký tự ngắt khung cho trình giả lập DTU.
/// </summary>
public sealed class DtuSimulationPayloadSpec
{
    /// <summary>
    /// Chỉ số Tag nguồn dữ liệu cho HTTP Client.
    /// </summary>
    public ushort? HttpDataTagIndex { get; set; }

    /// <summary>
    /// Mẫu chuỗi tùy biến cho HTTP Client (hỗ trợ {device}, {ts}, {val}, {tag}).
    /// </summary>
    public string? HttpCustomTemplate { get; set; }

    /// <summary>
    /// Danh sách trường JSON cho HTTP Client.
    /// </summary>
    public List<DtuHttpFieldSpec> HttpFields { get; } = new();

    /// <summary>
    /// Chỉ số Tag nguồn dữ liệu cho TCP Client.
    /// </summary>
    public ushort? TcpDataTagIndex { get; set; }

    /// <summary>
    /// Mẫu chuỗi tùy biến cho TCP Client (hỗ trợ {device}, {ts}, {val}, {tag}).
    /// </summary>
    public string? TcpCustomTemplate { get; set; }

    /// <summary>
    /// Kiểu ký tự ngắt khung TCP ("CRLF", "LF", "None", "Custom").
    /// </summary>
    public string TcpFramingDelimiter { get; set; } = "CRLF";

    /// <summary>
    /// Ký tự ngắt khung tùy biến khi <see cref="TcpFramingDelimiter"/> là "Custom".
    /// </summary>
    public string TcpCustomDelimiterText { get; set; } = ";";
}

/// <summary>
/// Cổng trừu tượng thực thi giao tiếp mạng HTTP/TCP cho phân hệ DTU trong <see cref="McuReferenceSimulator"/>.
/// Cho phép chuyển đổi linh hoạt giữa giả lập tất định trong bộ nhớ và Loopback TCP/HTTP thực tế.
/// </summary>
public interface IDtuNetworkTransport
{
    /// <summary>
    /// Gửi một yêu cầu HTTP theo cấu hình <paramref name="config"/>.
    /// </summary>
    /// <param name="config">Cấu hình HTTP Client.</param>
    /// <param name="payload">Nội dung payload cần gửi.</param>
    /// <returns>Kết quả phản hồi HTTP.</returns>
    DtuHttpResponse SendHttp(HttpClientSlotConfigDto config, string payload);

    /// <summary>
    /// Đảm bảo kết nối TCP Client tới máy chủ đích đang mở.
    /// </summary>
    /// <param name="config">Cấu hình TCP Client.</param>
    /// <returns>Kết quả thiết lập kết nối.</returns>
    DtuTcpResult EnsureTcpConnected(DtuTcpConfigDto config);

    /// <summary>
    /// Gửi một khung dữ liệu qua kết nối TCP hiện tại.
    /// </summary>
    /// <param name="config">Cấu hình TCP Client.</param>
    /// <param name="payload">Khung dữ liệu cần truyền.</param>
    /// <returns>Kết quả truyền dữ liệu.</returns>
    DtuTcpResult SendTcp(DtuTcpConfigDto config, string payload);

    /// <summary>
    /// Ngắt kết nối TCP hiện tại (nếu có).
    /// </summary>
    void DisconnectTcp();
}

/// <summary>
/// Trình vận chuyển DTU giả lập tất định hoàn toàn trong bộ nhớ (không chạm mạng thật).
/// Hỗ trợ tiêm lỗi chủ động phục vụ kiểm thử IEC 61508-3.
/// </summary>
public sealed class SimulatedDtuTransport : IDtuNetworkTransport
{
    private readonly List<SimulatedHttpRequestRecord> _httpHistory = new();
    private readonly List<string> _tcpFrames = new();

    /// <summary>
    /// Danh sách các yêu cầu HTTP đã được ghi nhận.
    /// </summary>
    public IReadOnlyList<SimulatedHttpRequestRecord> HttpHistory => _httpHistory;

    /// <summary>
    /// Danh sách các khung dữ liệu TCP đã được gửi.
    /// </summary>
    public IReadOnlyList<string> TcpFrames => _tcpFrames;

    /// <summary>
    /// Cho biết kết nối TCP giả lập hiện có đang mở hay không.
    /// </summary>
    public bool IsTcpConnected { get; private set; }

    /// <summary>
    /// Nếu bật, mọi yêu cầu HTTP sẽ trả về mã lỗi <see cref="InjectedHttpStatusCode"/>.
    /// </summary>
    public bool InjectHttpFault { get; set; }

    /// <summary>
    /// Mã trạng thái HTTP trả về khi <see cref="InjectHttpFault"/> được bật (mặc định 500).
    /// </summary>
    public int InjectedHttpStatusCode { get; set; } = 500;

    /// <summary>
    /// Nếu bật, kết nối và gửi TCP sẽ trả về lỗi socket.
    /// </summary>
    public bool InjectTcpFault { get; set; }

    /// <inheritdoc />
    public DtuHttpResponse SendHttp(HttpClientSlotConfigDto config, string payload)
    {
        ArgumentNullException.ThrowIfNull(config);
        _httpHistory.Add(new SimulatedHttpRequestRecord(config.Method, config.Url, config.CustomHeaders, payload));

        if (InjectHttpFault)
        {
            return new DtuHttpResponse(false, InjectedHttpStatusCode, $"Simulated HTTP {InjectedHttpStatusCode}");
        }

        return new DtuHttpResponse(true, 200);
    }

    /// <inheritdoc />
    public DtuTcpResult EnsureTcpConnected(DtuTcpConfigDto config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (InjectTcpFault)
        {
            IsTcpConnected = false;
            return new DtuTcpResult(false, "Simulated TCP connection refused");
        }

        IsTcpConnected = true;
        return new DtuTcpResult(true);
    }

    /// <inheritdoc />
    public DtuTcpResult SendTcp(DtuTcpConfigDto config, string payload)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (InjectTcpFault || !IsTcpConnected)
        {
            IsTcpConnected = false;
            return new DtuTcpResult(false, "Simulated TCP socket disconnected");
        }

        _tcpFrames.Add(payload);
        return new DtuTcpResult(true);
    }

    /// <inheritdoc />
    public void DisconnectTcp()
    {
        IsTcpConnected = false;
    }
}

/// <summary>
/// Trình vận chuyển DTU thực thi qua socket Loopback / mạng cục bộ thực tế bằng <see cref="HttpClient"/> và <see cref="TcpClient"/>.
/// </summary>
public sealed class LoopbackDtuTransport : IDtuNetworkTransport, IDisposable
{
    private readonly HttpClient _httpClient = new();
    private TcpClient? _tcpClient;

    /// <inheritdoc />
    public DtuHttpResponse SendHttp(HttpClientSlotConfigDto config, string payload)
    {
        ArgumentNullException.ThrowIfNull(config);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp((int)config.TimeoutSec, 1, 30)));
            var method = config.Method == DtuHttpMethod.Put ? HttpMethod.Put : HttpMethod.Post;
            using var request = new HttpRequestMessage(method, config.Url);

            string contentType = "application/json";
            if (!string.IsNullOrWhiteSpace(config.CustomHeaders))
            {
                foreach (var rawLine in config.CustomHeaders.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int colon = rawLine.IndexOf(':');
                    if (colon <= 0) continue;
                    string key = rawLine[..colon].Trim();
                    string val = rawLine[(colon + 1)..].Trim();
                    if (string.Equals(key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                    {
                        contentType = val;
                    }
                    else
                    {
                        request.Headers.TryAddWithoutValidation(key, val);
                    }
                }
            }

            request.Content = new StringContent(payload, Encoding.UTF8, contentType);
            using var response = _httpClient.Send(request, cts.Token);
            int code = (int)response.StatusCode;
            return response.IsSuccessStatusCode
                ? new DtuHttpResponse(true, code)
                : new DtuHttpResponse(false, code, $"HTTP {code}");
        }
        catch (Exception ex)
        {
            return new DtuHttpResponse(false, 0, ex.Message);
        }
    }

    /// <inheritdoc />
    public DtuTcpResult EnsureTcpConnected(DtuTcpConfigDto config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (_tcpClient is { Connected: true })
        {
            return new DtuTcpResult(true);
        }

        DisconnectTcp();
        try
        {
            var client = new TcpClient();
            if (!client.ConnectAsync(config.RemoteHost, config.RemotePort).Wait(TimeSpan.FromSeconds(2)))
            {
                client.Dispose();
                return new DtuTcpResult(false, "TCP connect timeout");
            }

            _tcpClient = client;
            return new DtuTcpResult(true);
        }
        catch (Exception ex)
        {
            DisconnectTcp();
            return new DtuTcpResult(false, ex.InnerException?.Message ?? ex.Message);
        }
    }

    /// <inheritdoc />
    public DtuTcpResult SendTcp(DtuTcpConfigDto config, string payload)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (_tcpClient is not { Connected: true })
        {
            return new DtuTcpResult(false, "TCP socket not connected");
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(payload);
            var stream = _tcpClient.GetStream();
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
            return new DtuTcpResult(true);
        }
        catch (Exception ex)
        {
            DisconnectTcp();
            return new DtuTcpResult(false, ex.Message);
        }
    }

    /// <inheritdoc />
    public void DisconnectTcp()
    {
        if (_tcpClient != null)
        {
            try
            {
                _tcpClient.Close();
                _tcpClient.Dispose();
            }
            catch
            {
                // Teardown cleanup: socket may already be closed/disposed by remote peer.
            }
            _tcpClient = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisconnectTcp();
        _httpClient.Dispose();
    }
}
