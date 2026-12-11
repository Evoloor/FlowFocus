using Bunit;
using FlowFocus.Blazor.Dialogs;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

public class TaskEditDialogRenderTests : IntegrationTestBase
{
    private (BunitContext Ctx, IRenderedComponent<MudDialogProvider> Provider, IDialogService DialogService, ISnackbar Snackbar)
        CreateDialogContext()
    {
        BunitContext ctx = new();
        ctx.Services.AddMudServices();
        ctx.Services.AddPresentationLayer();

        var tagSessionService = Substitute.For<ITagSessionService>();
        tagSessionService.GetSuggestedTags(Arg.Any<int>()).Returns([]);
        tagSessionService.GetSuggestedConditions(Arg.Any<int>()).Returns([]);

        var snackbar = Substitute.For<ISnackbar>();

        ctx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        ctx.Services.AddSingleton<ISettingsRepository>(SettingsRepo);
        ctx.Services.AddSingleton<IPriorityRepository>(PriorityRepo);
        ctx.Services.AddSingleton<ITagRepository>(TagRepo);
        ctx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        ctx.Services.AddSingleton(tagSessionService);
        ctx.Services.AddSingleton<IPlannerService>(PlannerService);
        ctx.Services.AddSingleton<INotificationService>(NotificationService);
        ctx.Services.AddSingleton(snackbar);

        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Render<MudPopoverProvider>();
        var provider = ctx.Render<MudDialogProvider>();
        var dialogService = ctx.Services.GetRequiredService<IDialogService>();

        return (ctx, provider, dialogService, snackbar);
    }

    [Fact]
    public async Task TaskEditDialog_RendersAndSavesNewTask_ViaPresentationLayer()
    {
        var (ctx, provider, dialogService, snackbar) = CreateDialogContext();
        await using var _ = ctx;

        DialogParameters<TaskEditDialog> parameters = new()
        {
            { x => x.InitialTitle, "Smoke задача" }
        };

        var dialogRef = await provider.InvokeAsync(() =>
            dialogService.ShowAsync<TaskEditDialog>("Новая задача", parameters));

        provider.Markup.Should().Contain("Новая задача");
        var saveButton = provider.FindAll("button").Single(b => b.TextContent.Contains("Создать"));
        await provider.InvokeAsync(() => saveButton.Click());

        var result = await dialogRef.Result;
        result.Should().NotBeNull();
        result!.Canceled.Should().BeFalse();

        var saved = TaskRepo.GetAll().SingleOrDefault(t => t.Title == "Smoke задача");
        saved.Should().NotBeNull();

        snackbar.Received().Add(
            "Задача создана",
            Severity.Success,
            Arg.Any<Action<SnackbarOptions>?>(),
            Arg.Any<string?>());
    }

    [Fact]
    public async Task TaskEditDialog_ValidatesBeforeConfirmation_AndForwardsConfirmationToDialogService()
    {
        var (ctx, provider, dialogService, snackbar) = CreateDialogContext();
        await using var _ = ctx;

        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];
        var medium = priorities[1];
        var low = priorities[2];

        var task = new TaskItemBuilder()
            .WithId(910)
            .WithTitle("Задача с эскалацией")
            .WithPriorityId(low.Id)
            .Build();

        task.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 9101,
            TaskId = 910,
            TargetPriorityId = medium.Id,
            EscalationDate = TodoDay.Today.AddDays(3).ToDateTime(),
            IsApplied = false
        });
        TaskRepo.Add(task);

        DialogParameters<TaskEditDialog> parameters = new()
        {
            { x => x.ExistingTask, task }
        };

        var dialogRef = await provider.InvokeAsync(() =>
            dialogService.ShowAsync<TaskEditDialog>("Редактировать задачу", parameters));

        var dialogComponent = provider.FindComponent<TaskEditDialog>();
        dialogComponent.Instance.Editor.Task.PriorityId = high.Id;
        dialogComponent.Instance.Editor.Task.Title = "   ";

        await provider.InvokeAsync(() =>
            provider.FindAll("button").Single(b => b.TextContent.Contains("Сохранить")).Click());

        // При невалидном названии диалог подтверждения эскалаций не открывается
        provider.Markup.Should().NotContain("Удаление неактуальных повышений");
        snackbar.Received().Add(
            "Название обязательно",
            Severity.Warning,
            Arg.Any<Action<SnackbarOptions>?>(),
            Arg.Any<string?>());

        // Восстанавливаем валидное название: должно появиться окно подтверждения ShowMessageBox
        dialogComponent.Instance.Editor.Task.Title = "Задача с эскалацией";
        var saveTask = provider.InvokeAsync(() =>
            provider.FindAll("button").Single(b => b.TextContent.Contains("Сохранить")).Click());

        provider.WaitForAssertion(() =>
        {
            provider.Markup.Should().Contain("Удаление неактуальных повышений");
            provider.Markup.Should().Contain(medium.Name);
        });

        var confirmButton = provider.FindAll("button").Single(b => b.TextContent.Contains("Продолжить"));
        await provider.InvokeAsync(() => confirmButton.Click());
        await saveTask;

        var result = await dialogRef.Result;
        result.Should().NotBeNull();
        result!.Canceled.Should().BeFalse();

        var saved = TaskRepo.GetById(910)!;
        saved.PriorityId.Should().Be(high.Id);
        saved.PriorityEscalations.Should().BeEmpty();
    }

    [Fact]
    public async Task TaskEditDialog_WhenConfirmationCanceled_KeepsDialogOpenAndDoesNotSave()
    {
        var (ctx, provider, dialogService, _) = CreateDialogContext();
        await using var _ = ctx;

        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];
        var medium = priorities[1];
        var low = priorities[2];

        var task = new TaskItemBuilder()
            .WithId(920)
            .WithTitle("Задача с отменой")
            .WithPriorityId(low.Id)
            .Build();
        task.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 9201,
            TaskId = 920,
            TargetPriorityId = medium.Id,
            EscalationDate = TodoDay.Today.AddDays(3).ToDateTime(),
            IsApplied = false
        });
        TaskRepo.Add(task);

        var dialogRef = await provider.InvokeAsync(() =>
            dialogService.ShowAsync<TaskEditDialog>("Редактировать задачу", new DialogParameters<TaskEditDialog>
            {
                { x => x.ExistingTask, task }
            }));

        var dialogComponent = provider.FindComponent<TaskEditDialog>();
        dialogComponent.Instance.Editor.Task.PriorityId = high.Id;

        var saveTask = provider.InvokeAsync(() =>
            provider.FindAll("button").Single(b => b.TextContent.Contains("Сохранить")).Click());

        provider.WaitForAssertion(() => provider.Markup.Should().Contain("Удаление неактуальных повышений"));

        // Отменяем именно подтверждение в MessageBox (вторая кнопка "Отмена" после кнопки формы)
        var cancelButtons = provider.FindAll("button").Where(b => b.TextContent.Trim() == "Отмена").ToList();
        await provider.InvokeAsync(() => cancelButtons[^1].Click());
        await saveTask;

        dialogRef.Result.IsCompleted.Should().BeFalse("отмена подтверждения должна оставлять диалог открытым");
        var reloaded = TaskRepo.GetById(920)!;
        reloaded.PriorityId.Should().Be(low.Id);
        reloaded.PriorityEscalations.Should().ContainSingle();
    }

    [Fact]
    public async Task TaskEditDialog_PastDateConfirmation_CompletesTaskRetroactivelyWithSnackbar()
    {
        var (ctx, provider, dialogService, snackbar) = CreateDialogContext();
        await using var _ = ctx;

        var dialogRef = await provider.InvokeAsync(() =>
            dialogService.ShowAsync<TaskEditDialog>("Новая задача", new DialogParameters<TaskEditDialog>
            {
                { x => x.InitialTitle, "Ретроактивная задача" }
            }));

        var dialogComponent = provider.FindComponent<TaskEditDialog>();
        dialogComponent.Instance.Editor.SetScheduledDate(TodoDay.Today.AddDays(-2).ToDateTime());

        var saveTask = provider.InvokeAsync(() =>
            provider.FindAll("button").Single(b => b.TextContent.Contains("Создать")).Click());

        provider.WaitForAssertion(() => provider.Markup.Should().Contain("Завершение задачи"));

        var confirmBtn = provider.FindAll("button").Single(b => b.TextContent.Contains("Да, завершить"));
        await provider.InvokeAsync(() => confirmBtn.Click());
        await saveTask;

        var result = await dialogRef.Result;
        result.Should().NotBeNull();
        result!.Canceled.Should().BeFalse();

        var saved = TaskRepo.GetAll().Single(t => t.Title == "Ретроактивная задача");
        saved.Status.Should().Be(TaskStatus.Completed);

        snackbar.Received().Add(
            "Задача создана и завершена",
            Severity.Success,
            Arg.Any<Action<SnackbarOptions>?>(),
            Arg.Any<string?>());
    }
}
