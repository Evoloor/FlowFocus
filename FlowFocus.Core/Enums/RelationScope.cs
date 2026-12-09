namespace FlowFocus.Core.Enums;

/// <summary>
/// Область действия связи при работе с повторяющимися задачами
/// </summary>
public enum RelationScope
{
    /// <summary>1:1 — связь только между конкретными экземплярами задач (не переносится при повторе)</summary>
    InstanceOnly = 0,
    /// <summary>M:1 — связь серии-источника с одним экземпляром цели (перепривязывается на новый повтор источника)</summary>
    SourceSeries = 1,
    /// <summary>1:M — связь одного экземпляра источника с серией-целью (перепривязывается на новый повтор цели)</summary>
    TargetSeries = 2,
    /// <summary>M:M — связь двух повторяющихся серий между собой</summary>
    BothSeries = 3
}
