namespace FlowFocus.Presentation.Models;

public class EscalationDto
{
    public int? Id { get; set; }
    public int TargetPriorityId { get; set; }
    public DateTime? EscalationDate { get; set; }
    public bool IsApplied { get; set; }
    public bool IsRecurring { get; set; }
}
