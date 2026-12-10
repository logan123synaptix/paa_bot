using SimplePLC.Application.Services;
using SimplePLC.Domain.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử hồi quy TDD cho Đợt 3 (Wave 3):
/// Counter lookup an toàn trên SimulatorViewModel và NormalizeManualInput trên LiveWatchViewModel.
/// </summary>
[Collection("AppServicesDeployTests")]
public sealed class Wave3QaFixesTests
{
    [Fact]
    public void SimulatorViewModel_CounterTagsLookup_ResolvesByKindWithoutOutOfBounds()
    {
        var catalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(catalog);
        using var simVm = new SimulatorViewModel(catalog, ruleTable);

        Assert.Equal(TagKind.Counter, simVm.Counter0Tag?.Kind);
        Assert.Equal(TagKind.Counter, simVm.Counter1Tag?.Kind);
        Assert.Equal(TagKind.Counter, simVm.Counter2Tag?.Kind);
    }

    [Fact]
    public void LiveWatchViewModel_NormalizeManualInput_NormalizesAndAutoRevertsInt32()
    {
        using var watchVm = new LiveWatchViewModel(new RuntimeStateStore());
        var item = new WatchTagItemModel
        {
            Name = "VREG0",
            Kind = TagKind.VirtualRegister,
            DataType = TagDataType.Int32,
            RawValue = 42,
            ManualInputValue = "100.0"
        };

        watchVm.NormalizeManualInput(item);
        Assert.Equal("100", item.ManualInputValue);

        item.ManualInputValue = "25.5";
        watchVm.NormalizeManualInput(item);
        Assert.Equal("42", item.ManualInputValue);

        item.ManualInputValue = "abc";
        watchVm.NormalizeManualInput(item);
        Assert.Equal("42", item.ManualInputValue);
    }
}
