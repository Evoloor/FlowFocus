using FlowFocus.Core.Models;

namespace FlowFocus.Blazor.EditDialogContents;

public class RelationDto
{
    public int? Id { get; set; }
    public Core.Enums.RelationType Type { get; set; }
    public TaskItem? TargetTask { get; set; }
    public Core.Enums.RelationScope Scope { get; set; } = Core.Enums.RelationScope.InstanceOnly;
    public int? RecurringRuleId { get; set; }
}
