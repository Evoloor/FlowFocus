# Движок: RelationNormalizer (`relation_normalizer`)

## Назначение

Очистка ошибочных самоблокировок в графе связей и синхронизация дочерних элементов при сохранении задачи.

## Точки в коде

- `FlowFocus.Data/Services/RelationNormalizer.cs`
- `FlowFocus.Data/Repositories/Helpers/TaskGraphSyncHelper.cs`
- `FlowFocus.Data/Repositories/Helpers/RecurringSeriesHelper.cs`

## Матрица осей

| Axis | Mode | Rules | Note |
|---|---|---|---|
| status | mutates | | Снимает блокировку при удалении самоблокировки, только если не осталось других активных блокеров и блокирующих условий; новым подзадачам задаёт плановый статус |
| date_source | ignores | | Не касается дат |
| recurrence | mutates | RULE-REC-REL-SYNC | Синхронизирует правила серийных связей при сохранении и очищает их при отключении повторения |
| external_conditions | reads | | Подгружает и синхронизирует привязанные внешние условия |
| relations | mutates | RULE-REC-REL-SYNC | Удаляет самоблокировки, помечает задачу специальным тегом, синхронизирует связи и их область действия |
| priority | ignores | | Приоритеты не меняет |
| escalation | mutates | | Синхронизирует правила повышения при сохранении задачи |
| subtasks | mutates | | Синхронизирует порядок и привязку подзадач к родителю |
| daily_limits | ignores | | Лимиты не учитывает |
| todo_day | ignores | | От туду-дня не зависит |
| snooze | ignores | | Не касается дат |
| day_freeze | ignores | | Не касается дня |

## Открытые вопросы (TBD)

- Отсутствуют.
