using SimplePLC.Studio.Services;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests kiểm thử chuẩn hóa và hoàn nguyên (Auto-Normalize / Auto-Revert) cho <see cref="NumericTextCommitHelper"/>.
/// </summary>
public class NumericTextCommitHelperTests
{
    [Fact]
    public void CommitBoundedUShort_NominalAndTolerantInputs_NormalizesAndCommits()
    {
        bool ok1 = NumericTextCommitHelper.CommitBoundedUShort("20", 10, 1, 30, out ushort val1, out string text1);
        Assert.True(ok1);
        Assert.Equal((ushort)20, val1);
        Assert.Equal("20", text1);

        bool ok2 = NumericTextCommitHelper.CommitBoundedUShort(" 15,0 ", 10, 1, 30, out ushort val2, out string text2);
        Assert.True(ok2);
        Assert.Equal((ushort)15, val2);
        Assert.Equal("15", text2);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("15.5")]
    [InlineData("0")]
    [InlineData("31")]
    [InlineData("-5")]
    public void CommitBoundedUShort_InvalidOrOutOfRange_RevertsToCurrentValue(string raw)
    {
        bool ok = NumericTextCommitHelper.CommitBoundedUShort(raw, 12, 1, 30, out ushort val, out string text);

        Assert.False(ok);
        Assert.Equal((ushort)12, val);
        Assert.Equal("12", text);
    }
}
