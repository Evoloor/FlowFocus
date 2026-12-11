using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;

namespace FlowFocus.Presentation.Models;

public class RelationDto
{
    public int? Id { get; set; }
    public RelationType Type { get; set; }
    public TaskItem? TargetTask { get; set; }
    public RelationScope Scope { get; set; } = RelationScope.InstanceOnly;
    public int? RecurringRuleId { get; set; }
}
