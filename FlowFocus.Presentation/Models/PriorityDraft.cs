namespace FlowFocus.Presentation.Models;

/// <summary>
/// Редактируемая модель приоритета на экране настроек.
/// </summary>
public sealed class PriorityDraft
{
    public int Id { get; set; }
    public int Order { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = "#808080";
}
