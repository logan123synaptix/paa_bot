using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using SimplePLC.Provisioning.Core.Models;

namespace SimplePLC.Provisioning.Core.Programmers;

/// <summary>
/// Trừu tượng hóa công cụ nạp phần cứng (ST-LINK / J-Link / Fake) phục vụ đọc UID,
/// nạp khối 256B, bật Write Protection và khóa <c>PRODUCT_STATE</c>.
/// </summary>
public interface IMcuProgrammer
{
    /// <summary>Đọc 96-bit Unique ID (12 bytes) từ thanh ghi <c>UID_BASE</c> của MCU.</summary>
    Task<byte[]> ReadUid96BitAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default);

    /// <summary>Ghi mảng byte nhị phân xuống địa chỉ Flash chỉ định.</summary>
    Task WriteBinaryAsync(uint address, byte[] data, CancellationToken cancellationToken = default);

    /// <summary>Đọc lại mảng byte từ địa chỉ Flash để kiểm chứng toàn vẹn.</summary>
    Task<byte[]> ReadBinaryAsync(uint address, int length, CancellationToken cancellationToken = default);

    /// <summary>Bật bảo vệ ghi (Write Protection) cho sector chứa phân vùng bảo mật.</summary>
    Task EnableSectorWriteProtectionAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default);

    /// <summary>Chuyển trạng thái bảo vệ chip sang <c>Closed</c> (khóa đọc/gỡ lỗi).</summary>
    Task LockProductStateAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default);
}

/// <summary>
/// Bộ điều hợp gọi <c>STM32_Programmer_CLI.exe</c> qua giao diện SWD (ST-LINK).
/// </summary>
public sealed class Stm32CubeProgrammerAdapter : IMcuProgrammer
{
    private static readonly Regex ValidSectorSpecRegex = new(@"^[0-9,\- ]+$", RegexOptions.Compiled);
    private readonly string _cliExecutablePath;

    /// <summary>
    /// Khởi tạo adapter với đường dẫn <c>STM32_Programmer_CLI.exe</c> tùy chọn.
    /// </summary>
    /// <param name="cliExecutablePath">Đường dẫn tệp thực thi; nếu bỏ trống sẽ tự dò từ biến môi trường hoặc thư mục cài đặt mặc định.</param>
    public Stm32CubeProgrammerAdapter(string? cliExecutablePath = null)
    {
        _cliExecutablePath = ResolveCliPath(cliExecutablePath);
    }

    /// <inheritdoc />
    public async Task<byte[]> ReadUid96BitAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string tempBin = Path.Combine(Path.GetTempPath(), $"splc_uid_{Guid.NewGuid():N}.bin");
        try
        {
            await RunCliAsync($"-c port=SWD mode=UR -u 0x{profile.UidBaseAddress:X8} 12 \"{tempBin}\"", cancellationToken).ConfigureAwait(false);
            if (!File.Exists(tempBin))
            {
                throw new InvalidOperationException("STM32_Programmer_CLI did not produce UID binary output.");
            }
            byte[] uid = await File.ReadAllBytesAsync(tempBin, cancellationToken).ConfigureAwait(false);
            if (uid.Length != 12)
            {
                throw new InvalidDataException($"Expected 12-byte UID, got {uid.Length} bytes.");
            }
            return uid;
        }
        finally
        {
            TryDeleteFile(tempBin);
        }
    }

    /// <inheritdoc />
    public async Task WriteBinaryAsync(uint address, byte[] data, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        string tempBin = Path.Combine(Path.GetTempPath(), $"splc_sec_{Guid.NewGuid():N}.bin");
        try
        {
            await File.WriteAllBytesAsync(tempBin, data, cancellationToken).ConfigureAwait(false);
            await RunCliAsync($"-c port=SWD mode=UR -w \"{tempBin}\" 0x{address:X8} -v", cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteFile(tempBin);
        }
    }

    /// <inheritdoc />
    public async Task<byte[]> ReadBinaryAsync(uint address, int length, CancellationToken cancellationToken = default)
    {
        string tempBin = Path.Combine(Path.GetTempPath(), $"splc_rb_{Guid.NewGuid():N}.bin");
        try
        {
            await RunCliAsync($"-c port=SWD mode=UR -u 0x{address:X8} {length.ToString(CultureInfo.InvariantCulture)} \"{tempBin}\"", cancellationToken).ConfigureAwait(false);
            return await File.ReadAllBytesAsync(tempBin, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteFile(tempBin);
        }
    }

    /// <inheritdoc />
    public Task EnableSectorWriteProtectionAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string safeSpec = ValidateWriteProtectSectorSpec(profile.WriteProtectSectorSpec);
        return RunCliAsync($"-c port=SWD mode=UR -ob WRP={safeSpec}", cancellationToken);
    }

    /// <summary>
    /// Kiểm tra tham số sector bảo vệ ghi (<c>WriteProtectSectorSpec</c>) theo danh sách ký tự cho phép nghiêm ngặt
    /// trước khi truyền vào dòng lệnh <c>STM32_Programmer_CLI.exe</c>.
    /// </summary>
    /// <param name="sectorSpec">Chuỗi đặc tả sector (ví dụ: <c>"25"</c>, <c>"0-3"</c>, <c>"0,1,2"</c>).</param>
    /// <returns>Chuỗi đặc tả đã được cắt khoảng trắng đầu/cuối nếu hợp lệ.</returns>
    /// <exception cref="ArgumentException">Ném ra khi chuỗi rỗng hoặc chứa ký tự không hợp lệ.</exception>
    public static string ValidateWriteProtectSectorSpec(string? sectorSpec)
    {
        if (string.IsNullOrWhiteSpace(sectorSpec) || !ValidSectorSpecRegex.IsMatch(sectorSpec))
        {
            throw new ArgumentException(
                "Invalid WriteProtectSectorSpec. Only digits, commas, hyphens, and spaces are allowed.",
                nameof(sectorSpec));
        }

        return sectorSpec.Trim();
    }

    /// <inheritdoc />
    public Task LockProductStateAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string obArg = profile.UsesProductState ? "PRODUCT_STATE=0xED" : "RDP=0xCC";
        return RunCliAsync($"-c port=SWD mode=UR -ob {obArg}", cancellationToken);
    }

    private async Task<string> RunCliAsync(string arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _cliExecutablePath,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {_cliExecutablePath}");

        string stdout = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        string stderr = await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            string details = FormatCliError(stdout, stderr);
            throw new InvalidOperationException(
                $"STM32_Programmer_CLI exited with code {process.ExitCode}.\n{details}");
        }

        return stdout;
    }

    private static string FormatCliError(string stdout, string stderr)
    {
        var lines = (stdout + "\n" + stderr)
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrEmpty(l) && !l.All(c => c == '-' || c == '='));
        return string.Join(Environment.NewLine, lines);
    }

    private static string ResolveCliPath(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return overridePath;
        }

        string? env = Environment.GetEnvironmentVariable("STM32_PROGRAMMER_CLI");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            return env;
        }

        string[] candidates =
        {
            @"C:\Program Files\STMicroelectronics\STM32Cube\STM32CubeProgrammer\bin\STM32_Programmer_CLI.exe",
            @"C:\Program Files (x86)\STMicroelectronics\STM32Cube\STM32CubeProgrammer\bin\STM32_Programmer_CLI.exe"
        };

        foreach (string c in candidates)
        {
            if (File.Exists(c))
            {
                return c;
            }
        }

        return "STM32_Programmer_CLI.exe";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // ARCH_ALLOW_SWALLOW: Best-effort temp file cleanup
        }
    }
}
