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
    public void ResolveOrDraftTag_ReusesExisting_AndReturnsNegativeDraftWithoutPersisting()
    {
        var existing = TagRepo.GetOrCreate("Спорт");
        var sut = CreateUseCase();

        sut.ResolveOrDraftTag("   ").Should().BeNull();
        sut.ResolveOrDraftTag("  спорт ")!.Id.Should().Be(existing.Id);

        var draft1 = sut.ResolveOrDraftTag("  Хобби  ");
        draft1.Should().NotBeNull();
        draft1!.Id.Should().Be(-1);
        draft1.Name.Should().Be("Хобби");
        TagRepo.GetByName("Хобби").Should().BeNull("черновик не должен писаться в БД до Save");

        var draft2 = sut.ResolveOrDraftTag("Музыка", [draft1]);
        draft2.Should().NotBeNull();
        draft2!.Id.Should().Be(-2);
        TagRepo.GetByName("Музыка").Should().BeNull();

        sut.ResolveOrDraftTag(" хобби ", [draft1, draft2]).Should().BeSameAs(draft1);
    }

    [Fact]
    public void SearchAvailableAndResolveOrDraftConditions_DoesNotPersistNewCondition()
    {
        var home = ConditionRepo.GetOrCreate("Дома");
        var homeAlone = ConditionRepo.GetOrCreate("Дома один");
        var sut = CreateUseCase();

        sut.SearchAvailableConditions(null, new HashSet<int>()).Should().BeEmpty();
        sut.SearchAvailableConditions("дом", new HashSet<int> { home.Id })
            .Should().ContainSingle(c => c.Id == homeAlone.Id);

        sut.ResolveOrDraftCondition("  дома  ")!.Id.Should().Be(home.Id);

        var draft = sut.ResolveOrDraftCondition(" Офис ");
        draft.Should().NotBeNull();
        draft!.Id.Should().Be(-1);
        draft.Name.Should().Be("Офис");
        draft.IsActive.Should().BeFalse();
        ConditionRepo.GetByName("Офис").Should().BeNull("черновик условия не должен писаться в БД до Save");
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
