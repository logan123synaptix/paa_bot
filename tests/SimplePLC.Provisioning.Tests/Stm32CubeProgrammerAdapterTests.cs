using SimplePLC.Provisioning.Core.Models;
using SimplePLC.Provisioning.Core.Programmers;

namespace SimplePLC.Provisioning.Tests;

/// <summary>
/// Hermetic unit tests for <see cref="Stm32CubeProgrammerAdapter"/> argument validation.
/// </summary>
public sealed class Stm32CubeProgrammerAdapterTests
{
    [Theory]
    [InlineData("25", "25")]
    [InlineData("0-3", "0-3")]
    [InlineData("0,1,2", "0,1,2")]
    [InlineData(" 0-3, 5 ", "0-3, 5")]
    [InlineData("0, 2, 4-7", "0, 2, 4-7")]
    public void ValidateWriteProtectSectorSpec_ValidSpecs_ReturnsTrimmedSpec(string input, string expected)
    {
        string result = Stm32CubeProgrammerAdapter.ValidateWriteProtectSectorSpec(input);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("\r\n")]
    public void ValidateWriteProtectSectorSpec_EmptyOrWhitespace_ThrowsArgumentException(string? input)
    {
        Assert.Throws<ArgumentException>(() => Stm32CubeProgrammerAdapter.ValidateWriteProtectSectorSpec(input));
    }

    [Theory]
    [InlineData("25; calc.exe")]
    [InlineData("25 && whoami")]
    [InlineData("25 | dir")]
    [InlineData("25\" -ob RDP=0xCC")]
    [InlineData("25\n-ob RDP=0xCC")]
    [InlineData("25\r-ob RDP=0xCC")]
    [InlineData("$(whoami)")]
    [InlineData("`id`")]
    [InlineData("sector25")]
    [InlineData("25/26")]
    public void ValidateWriteProtectSectorSpec_MaliciousOrInvalidSpecs_ThrowsArgumentException(string input)
    {
        Assert.Throws<ArgumentException>(() => Stm32CubeProgrammerAdapter.ValidateWriteProtectSectorSpec(input));
    }

    [Fact]
    public async Task EnableSectorWriteProtectionAsync_NullProfile_ThrowsArgumentNullException()
    {
        var adapter = new Stm32CubeProgrammerAdapter("nonexistent_cli_should_not_run.exe");

        await Assert.ThrowsAsync<ArgumentNullException>(() => adapter.EnableSectorWriteProtectionAsync(null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("25; calc.exe")]
    [InlineData("25 && whoami")]
    [InlineData("25\n-ob RDP=0xCC")]
    [InlineData("25\" -e")]
    public async Task EnableSectorWriteProtectionAsync_MaliciousSectorSpec_ThrowsArgumentExceptionBeforeSpawningCli(string maliciousSpec)
    {
        var adapter = new Stm32CubeProgrammerAdapter("nonexistent_cli_should_not_run.exe");
        var profile = new McuProvisioningProfile(
            Name: "test-mcu",
            UidBaseAddress: 0x08FFF800u,
            SecurityPartitionAddress: 0x08032000u,
            SectorSize: 8192,
            WriteProtectSectorSpec: maliciousSpec,
            UsesProductState: true);

        await Assert.ThrowsAsync<ArgumentException>(() => adapter.EnableSectorWriteProtectionAsync(profile));
    }
}
