using FlowFocus.Core.Models;
using FlowFocus.Presentation.UseCases;
using FluentAssertions;

namespace FlowFocus.Tests.Presentation;

public class LabelInputUseCaseTests : IntegrationTestBase
{
    private LabelInputUseCase CreateUseCase() => new(TagRepo, ConditionRepo);

    [Fact]
    public void SearchAvailableTags_IgnoresBlank_ExcludesSelected_AndDeduplicates()
    {
        var work = TagRepo.GetOrCreate("Работа");
        var workout = TagRepo.GetOrCreate("Работа дома");
        var sut = CreateUseCase();

        sut.SearchAvailableTags("   ", new HashSet<int>()).Should().BeEmpty();

        var results = sut.SearchAvailableTags("  раб  ", new HashSet<int> { work.Id });
        results.Should().ContainSingle(t => t.Id == workout.Id);

        var filtered = LabelInputUseCase.FilterAvailable(
            [work, work, workout],
            new HashSet<int> { work.Id });
        filtered.Should().ContainSingle(t => t.Id == workout.Id);
    }

    [Fact]
    public void ResolveOrCreateTag_TrimsAndReusesExistingCaseInsensitively()
    {
        var existing = TagRepo.GetOrCreate("Спорт");
        var sut = CreateUseCase();

        sut.ResolveOrCreateTag("   ").Should().BeNull();
        sut.ResolveOrCreateTag("  спорт ").Should().NotBeNull().And.Subject.As<Tag>().Id.Should().Be(existing.Id);

        var created = sut.ResolveOrCreateTag("  Хобби  ");
        created.Should().NotBeNull();
        created!.Name.Should().Be("Хобби");
        TagRepo.GetByName("Хобби").Should().NotBeNull();
    }

    [Fact]
    public void SearchAvailableAndResolveConditions_HandlesSelectionAndCreation()
    {
        var home = ConditionRepo.GetOrCreate("Дома");
        var homeAlone = ConditionRepo.GetOrCreate("Дома один");
        var sut = CreateUseCase();

        sut.SearchAvailableConditions(null, new HashSet<int>()).Should().BeEmpty();
        sut.SearchAvailableConditions("дом", new HashSet<int> { home.Id })
            .Should().ContainSingle(c => c.Id == homeAlone.Id);

        sut.ResolveOrCreateCondition("  дома  ")!.Id.Should().Be(home.Id);
        var created = sut.ResolveOrCreateCondition(" Офис ");
        created.Should().NotBeNull();
        created!.Name.Should().Be("Офис");
    }

    [Fact]
    public void TryAddAndRemoveLabel_AreIdempotent()
    {
        var tag = TagRepo.GetOrCreate("Дом");
        List<Tag> selected = [];
        HashSet<int> selectedIds = [];

        LabelInputUseCase.TryAddLabel(tag, selected, selectedIds).Should().BeTrue();
        LabelInputUseCase.TryAddLabel(tag, selected, selectedIds).Should().BeFalse();
        selected.Should().ContainSingle();

        LabelInputUseCase.RemoveLabel(tag, selected, selectedIds);
        selected.Should().BeEmpty();
        selectedIds.Should().BeEmpty();
    }
}
