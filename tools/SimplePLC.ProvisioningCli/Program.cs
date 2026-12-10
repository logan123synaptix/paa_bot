using System.Globalization;
using System.Security.Cryptography;
using SimplePLC.Application.Models;
using SimplePLC.Provisioning.Core.Crypto;
using SimplePLC.Provisioning.Core.Models;
using SimplePLC.Provisioning.Core.Programmers;
using SimplePLC.Provisioning.Core.Services;

namespace SimplePLC.ProvisioningCli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        string command = args[0].ToLowerInvariant();
        var options = ParseOptions(args.AsSpan(1));

        try
        {
            return command switch
            {
                "init-dev-keys" => RunInitDevKeys(options),
                "init-ca" => RunInitCa(options),
                "gen-bin" => RunGenBin(options),
                "verify-bin" => RunVerifyBin(options),
                "provision" => await RunProvisionAsync(options).ConfigureAwait(false),
                "verify-device" => await RunVerifyDeviceAsync(options).ConfigureAwait(false),
                _ => UnknownCommand(command)
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ERROR] {ex.Message}");
            return 1;
        }
    }

    private static int RunInitDevKeys(Dictionary<string, string> opts)
    {
        string outDir = GetRequired(opts, "out-dir", "dev-keys");
        string privPem = SecurityPartitionBuilder.GenerateDevKeyBundle(outDir);
        Console.WriteLine($"[OK] Dev keys generated in: {Path.GetFullPath(outDir)}");
        Console.WriteLine($"     - Root CA PrivKey: {privPem}");
        Console.WriteLine($"     - C Header:        {Path.Combine(outDir, "dev_keys.h")}");
        Console.WriteLine($"     - C# Constants:    {Path.Combine(outDir, "DevKeys.cs")}");
        return 0;
    }

    private static int RunInitCa(Dictionary<string, string> opts)
    {
        string outPem = GetRequired(opts, "out");
        opts.TryGetValue("pass", out string? pass);
        using var signer = PemFileCaSigner.CreateNewAndSave(outPem, pass);
        string pubPem = Path.ChangeExtension(outPem, ".pub.pem");
        signer.ExportPublicPem(pubPem);
        Console.WriteLine($"[OK] Factory Root CA created: {Path.GetFullPath(outPem)}");
        Console.WriteLine($"     Public PEM:  {Path.GetFullPath(pubPem)}");
        Console.WriteLine($"     Public XY:   {Convert.ToHexString(signer.RootCaPublicKeyXY)}");
        return 0;
    }

    private static int RunGenBin(Dictionary<string, string> opts)
    {
        byte[] uid = Convert.FromHexString(GetRequired(opts, "uid").Replace(" ", string.Empty, StringComparison.Ordinal));
        string caPath = GetRequired(opts, "ca");
        string outBin = GetRequired(opts, "out");
        opts.TryGetValue("pass", out string? pass);
        ushort hwRev = ParseUShort(opts, "hw", 0x0200);
        ushort certFlags = ParseUShort(opts, "flags", 0x0001);
        bool strict = opts.TryGetValue("strict", out string? s) && s == "1";

        using var signer = PemFileCaSigner.LoadFromPemFile(caPath, pass);
        byte[] partition = SecurityPartitionBuilder.BuildPartition(
            new ProvisioningOptions(uid, hwRev, certFlags, strict),
            signer,
            out byte[] devPub);

        try
        {
            PartitionVerificationResult verify = SecurityPartitionBuilder.VerifyPartition(partition, signer.RootCaPublicKeyXY);
            if (!verify.IsValid)
            {
                throw new InvalidOperationException($"Self-verification failed: {verify.Error}");
            }

            string? dir = Path.GetDirectoryName(outBin);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllBytes(outBin, partition);

            Console.WriteLine($"[OK] Generated & verified 256-byte security partition: {Path.GetFullPath(outBin)}");
            Console.WriteLine($"     UID:         {Convert.ToHexString(uid)}");
            Console.WriteLine($"     DevicePubXY: {Convert.ToHexString(devPub)}");
            Console.WriteLine($"     StrictMode:  {(strict ? "1 (Production Silent Drop)" : "0 (Dev Dual-Mode)")}");
            return 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(partition);
        }
    }

    private static int RunVerifyBin(Dictionary<string, string> opts)
    {
        string binPath = GetRequired(opts, "bin");
        byte[] caPub = PemFileCaSigner.LoadRootCaPublicKeyXY(GetRequired(opts, "ca-pub"));
        byte[] partition = File.ReadAllBytes(binPath);

        PartitionVerificationResult res = SecurityPartitionBuilder.VerifyPartition(partition, caPub);
        if (!res.IsValid)
        {
            Console.Error.WriteLine($"[FAIL] {res.Error}");
            return 1;
        }

        Console.WriteLine("[PASS] 256-byte security partition is valid.");
        Console.WriteLine($"       UID:        {Convert.ToHexString(res.Uid96Bit)}");
        Console.WriteLine($"       HwRevision: 0x{res.HwRevision:X4}");
        Console.WriteLine($"       CertFlags:  0x{res.CertFlags:X4}");
        Console.WriteLine($"       StrictMode: {res.StrictSecurityEnforced}");
        return 0;
    }

    private static async Task<int> RunProvisionAsync(Dictionary<string, string> opts)
    {
        McuProvisioningProfile profile = opts.TryGetValue("profile", out string? p) && File.Exists(p)
            ? McuProvisioningProfile.LoadFromFile(p)
            : McuProvisioningProfile.Stm32H523Ccu6;

        string caPath = GetRequired(opts, "ca");
        opts.TryGetValue("pass", out string? pass);
        opts.TryGetValue("cli-path", out string? cliPath);
        opts.TryGetValue("audit", out string? auditPath);

        ushort hwRev = ParseUShort(opts, "hw", 0x0200);
        ushort certFlags = ParseUShort(opts, "flags", 0x0001);
        bool strict = opts.TryGetValue("strict", out string? s) && s == "1";
        bool lockChip = opts.ContainsKey("lock-chip");

        using var signer = PemFileCaSigner.LoadFromPemFile(caPath, pass);
        DeviceEndpoint? fatEndpoint = BuildEndpointFromOptions(opts, signer.RootCaPublicKeyXY);

        var service = new FactoryProvisioningService(new Stm32CubeProgrammerAdapter(cliPath));
        ProvisioningAuditRecord record = await service.ProvisionAsync(
            profile,
            signer,
            hwRev,
            certFlags,
            strict,
            fatEndpoint,
            lockChip,
            auditPath).ConfigureAwait(false);

        Console.WriteLine($"[OK] Provisioned {record.McuProfile} UID={record.UidHex} Strict={record.StrictSecurityEnforced} FAT={record.FatPassed} Locked={record.ChipLocked}");
        return 0;
    }

    private static async Task<int> RunVerifyDeviceAsync(Dictionary<string, string> opts)
    {
        byte[] caPub = PemFileCaSigner.LoadRootCaPublicKeyXY(GetRequired(opts, "ca-pub"));
        DeviceEndpoint endpoint = BuildEndpointFromOptions(opts, caPub)
            ?? throw new ArgumentException("Specify --tcp <host:port> or --com <COMx>.");

        var verifier = new DeviceVerificationService();
        DeviceVerificationReport report = await verifier.VerifyAsync(endpoint).ConfigureAwait(false);
        if (!report.IsSuccess)
        {
            Console.Error.WriteLine($"[FAIL] Verification failed in {report.ElapsedMs} ms: {report.ErrorMessage}");
            return 1;
        }

        Console.WriteLine($"[PASS] Device verified & authenticated in {report.ElapsedMs} ms.");
        Console.WriteLine($"       Class: {report.DeviceClass}, Firmware: {report.FirmwareVersion}");
        return 0;
    }

    private static DeviceEndpoint? BuildEndpointFromOptions(Dictionary<string, string> opts, byte[] caPub)
    {
        if (!opts.TryGetValue("tcp", out string? tcp) && !opts.TryGetValue("fat-tcp", out tcp) &&
            !opts.TryGetValue("com", out string? com) && !opts.TryGetValue("fat-com", out com))
        {
            return null;
        }

        byte[] vendorSecret = Convert.FromHexString(GetRequired(opts, "vendor-secret").Replace(" ", string.Empty, StringComparison.Ordinal));
        if (opts.TryGetValue("tcp", out string? tcpVal) || opts.TryGetValue("fat-tcp", out tcpVal))
        {
            string[] parts = tcpVal.Split(':');
            string host = parts[0];
            int port = parts.Length > 1 && int.TryParse(parts[1], out int p) ? p : 502;
            return new TcpEndpoint(host, port, UseSecureTunnel: true, RootCaPublicKeyXY: caPub, VendorSecret: vendorSecret);
        }

        string comPort = opts.TryGetValue("com", out string? cVal) ? cVal : opts["fat-com"];
        return new UsbCdcEndpoint(comPort, UseSecureTunnel: true, RootCaPublicKeyXY: caPub, VendorSecret: vendorSecret);
    }

    private static Dictionary<string, string> ParseOptions(ReadOnlySpan<string> args)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            string key = token[2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                dict[key] = args[++i];
            }
            else
            {
                dict[key] = "true";
            }
        }
        return dict;
    }

    private static string GetRequired(Dictionary<string, string> opts, string key, string? defaultValue = null)
    {
        if (opts.TryGetValue(key, out string? val) && !string.IsNullOrWhiteSpace(val))
        {
            return val;
        }
        if (defaultValue is not null)
        {
            return defaultValue;
        }
        throw new ArgumentException($"Missing required option --{key}");
    }

    private static ushort ParseUShort(Dictionary<string, string> opts, string key, ushort defaultValue)
    {
        if (!opts.TryGetValue(key, out string? val))
        {
            return defaultValue;
        }
        return val.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ushort.Parse(val[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : ushort.Parse(val, CultureInfo.InvariantCulture);
    }

    private static int UnknownCommand(string cmd)
    {
        Console.Error.WriteLine($"Unknown command: {cmd}");
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("SimplePLC Provisioning CLI (SPLC-SPEC-SECURITY-001 v2.0)");
        Console.WriteLine("Commands:");
        Console.WriteLine("  init-dev-keys  --out-dir <dir>");
        Console.WriteLine("  init-ca        --out <rootca.pem> [--pass <passphrase>]");
        Console.WriteLine("  gen-bin        --uid <24-hex> --ca <rootca.pem> --out <file.bin> [--hw 0x0200] [--flags 0x0001] [--strict 0|1]");
        Console.WriteLine("  verify-bin     --bin <file.bin> --ca-pub <pub.pem|hex>");
        Console.WriteLine("  provision      --ca <rootca.pem> [--strict 0|1] [--fat-tcp host:port | --fat-com COMx] [--vendor-secret <hex>] [--lock-chip] [--audit audit.jsonl]");
        Console.WriteLine("  verify-device  --tcp <host:port> | --com <COMx> --ca-pub <pub.pem|hex> --vendor-secret <hex>");
    }
}
