using SimplePLC.Domain.Validation;
using Xunit;

namespace SimplePLC.Domain.Tests;

/// <summary>
/// Unit tests cho <see cref="MqttTopicValidator"/> kiểm tra tách biệt giới hạn Topic PUB (64 ký tự)
/// và Topic SUB (32 ký tự, hỗ trợ wildcard).
/// </summary>
public class MqttTopicValidatorTests
{
    [Fact]
    public void Validate_PublishTopicUpTo64Chars_ReturnsTrue()
    {
        string topic64 = new string('a', 64);
        bool valid = MqttTopicValidator.Validate(topic64, out string err);

        Assert.True(valid);
        Assert.Equal(string.Empty, err);
    }

    [Fact]
    public void Validate_PublishTopicOver64Chars_ReturnsFalseWithError()
    {
        string topic65 = new string('a', 65);
        bool valid = MqttTopicValidator.Validate(topic65, out string err);

        Assert.False(valid);
        Assert.Contains("64", err);
    }

    [Fact]
    public void ValidateSubscribe_TopicUpTo32CharsWithWildcard_ReturnsTrue()
    {
        const string subTopic32 = "v1/devices/me/rpc/request/+/test";
        Assert.Equal(32, subTopic32.Length);

        bool valid = MqttTopicValidator.ValidateSubscribe(subTopic32, out string err);

        Assert.True(valid);
        Assert.Equal(string.Empty, err);
    }

    [Fact]
    public void ValidateSubscribe_TopicOver32Chars_ReturnsFalseWithError()
    {
        string subTopic33 = new string('b', 33);
        bool valid = MqttTopicValidator.ValidateSubscribe(subTopic33, out string err);

        Assert.False(valid);
        Assert.Contains("32", err);
    }

    [Theory]
    [InlineData("factory/+/telemetry")]
    [InlineData("factory/#")]
    public void Validate_PublishTopicWithWildcards_ReturnsFalse(string topic)
    {
        bool valid = MqttTopicValidator.Validate(topic, out string err);

        Assert.False(valid);
        Assert.NotEmpty(err);
    }

    [Theory]
    [InlineData("$SYS/broker/uptime")]
    [InlineData("$share/group/topic")]
    public void Validate_SystemDollarPrefix_ReturnsFalseForBothPubAndSub(string topic)
    {
        Assert.False(MqttTopicValidator.Validate(topic, out _));
        Assert.False(MqttTopicValidator.ValidateSubscribe(topic, out _));
    }

    [Theory]
    [InlineData("factory//telemetry")]
    [InlineData("/factory/telemetry")]
    [InlineData("factory/telemetry/")]
    public void Validate_EmptyLevelOrLeadingTrailingSlash_ReturnsFalse(string topic)
    {
        Assert.False(MqttTopicValidator.Validate(topic, out _));
        Assert.False(MqttTopicValidator.ValidateSubscribe(topic, out _));
    }

    [Theory]
    [InlineData("factory/my sensor/temp")]
    [InlineData("factory/sensor\ttemp")]
    [InlineData("factory/sensor\ntemp")]
    [InlineData("factory/sensor\0temp")]
    public void Validate_WhitespaceOrControlChars_ReturnsFalse(string topic)
    {
        Assert.False(MqttTopicValidator.Validate(topic, out _));
        Assert.False(MqttTopicValidator.ValidateSubscribe(topic, out _));
    }
}
