# Словарь осей домена

Эталонный список ортогональных осей поведения задачи, на которые опираются матрица совместимости и контракты движков.

| Axis | Описание | Код |
|---|---|---|
| status | Жизненный статус задачи (не настроена, в плане, заблокирована, завершена, неактуальна) | `FlowFocus.Core/Enums/TaskStatus.cs`, `FlowFocus.Core/Models/WorkItemBase.cs` |
| date_source | Источник даты (гибкая авто-дата, фиксированная авто-дата, ручная дата) и запланированная дата | `FlowFocus.Core/Enums/DateSource.cs`, `FlowFocus.Core/Models/TaskItem.cs` |
| recurrence | Повторяемость задачи, расписание повторов и связь с серией | `FlowFocus.Core/Enums/RecurrenceType.cs`, `FlowFocus.Core/Models/TaskItem.cs` |
| external_conditions | Внешние условия, способные блокировать и разблокировать задачу | `FlowFocus.Core/Models/ExternalCondition.cs`, `FlowFocus.Core/Models/TaskCondition.cs` |
| relations | Связи между задачами (блокировки и прочие типы отношений, включая область действия серий) | `FlowFocus.Core/Models/TaskRelation.cs`, `FlowFocus.Core/Models/RecurringRelationRule.cs`, `FlowFocus.Core/Enums/RelationType.cs`, `FlowFocus.Core/Enums/RelationScope.cs` |
| priority | Уровень приоритета задачи | `FlowFocus.Core/Models/PriorityLevel.cs`, `FlowFocus.Core/Models/TaskItem.cs` |
| escalation | Отложенные правила автоматического повышения приоритета | `FlowFocus.Core/Models/PriorityEscalation.cs` |
| subtasks | Подзадачи и суммарные оценки времени и сложности | `FlowFocus.Core/Models/SubtaskItem.cs` |
| daily_limits | Дневные лимиты (время, сложность, число задач) и флаг авто-распределения | `FlowFocus.Core/Models/UserSettings.cs`, `FlowFocus.Core/Models/TaskItem.cs` |
| todo_day | Логический туду-день с учётом часа начала дня | `FlowFocus.Core/TodoDay.cs` |
| snooze | Отсрочка задачи: нижняя граница туду-дня, раньше которой задача не назначается и не показывается в плане; хранится и после снятия, чтобы отмена могла её вернуть | `FlowFocus.Core/Models/TaskItem.cs` |
| day_freeze | Фиксация плана туду-дня: запрет авто-добора из бэклога на этот день; хранится по туду-дню, а не в настройках пользователя | `FlowFocus.Core/Models/DayPlanState.cs`, `FlowFocus.Core/TodoDay.cs` |
