# Движок: ProcrastinationEngine (`procrastination`)

## Назначение

Подбор наиболее подходящей интересной задачи при прокрастинации (взятие на сегодня оформляется установкой ручной даты на сегодня без вытеснения других задач).

## Точки в коде

- `FlowFocus.Core/Services/ProcrastinationEngine.cs`
- `FlowFocus.Data/Repositories/TaskRepository.cs`

## Матрица осей

| Axis | Mode | Rules | Note |
|---|---|---|---|
| status | reads | | Выбирает только активные незаблокированные задачи (`TaskStatus.Planned`) |
| date_source | reads | | Выбирает только задачи с гибкой авто-датой (`DateSource.AutoFlexible`), без ручных дат и фиксированных повторов |
| recurrence | ignores | | Повторы не проверяет напрямую (фиксированные повторы исключаются через `DateSource.AutoFixed`) |
| external_conditions | ignores | | Условия не проверяет напрямую (заблокированные условиями исключаются через `status`) |
| relations | ignores | | Связи не учитывает напрямую (заблокированные связями исключаются через `status`) |
| priority | reads | | Балансирует интересность против приоритета и ищет наименее приоритетную задачу для замены |
| escalation | ignores | | Повышения не читает |
| subtasks | ignores | | Подзадачи не читает |
| daily_limits | ignores | | Лимиты не проверяет |
| todo_day | ignores | | От туду-дня не зависит |
| snooze | reads | RULE-SNOOZE-CORE | Подбор исключает отложенные задачи |
| day_freeze | ignores | | Явное взятие разрешено всегда |

## Открытые вопросы (TBD)

- Отбор кандидатов в `ProcrastinationEngine` и `TaskRepository.GetProcrastinationTask` согласованно ограничивается задачами `TaskStatus.Planned` + `DateSource.AutoFlexible` + не отложены + интересность не ниже `AppConfig.MinProcrastinationInterest`.
