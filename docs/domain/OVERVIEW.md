# Обзор матрицы домена (OVERVIEW)

> Автогенерируемая 2D-сводка. Не редактируйте вручную — источник правды находится в `pairs.md` и таблицах `## Матрица осей` в `engines/*.md`.
> Для обновления запустите:
> `$env:UPDATE_DOMAIN_OVERVIEW="1"; dotnet test FlowFocus.Tests/FlowFocus.Tests.csproj --filter "FullyQualifiedName~Overview_ShouldBeUpToDateWithTables" --no-restore; Remove-Item Env:UPDATE_DOMAIN_OVERVIEW`

## Покрытие

- Осей: **12**, движков: **8**, правил (`RULE-*`): **16**
- Пары (`Ось × Ось`): **66/66** разобрано (`0` tbd)
- Движки (`Движок × Ось`): **96/96** разобрано (`0` tbd)

## Оси × Оси (12×12)

Легенда: `·` `independent` · `✗` `forbidden` · `⚡` `interacts` · `?` `tbd` · `—` диагональ · надстрочная цифра (`¹`, `²`, …) — число привязанных `RULE-*` (кликабельно)

| Ось | status | date_source | recurrence | external_conditions | relations | priority | escalation | subtasks | daily_limits | todo_day | snooze | day_freeze |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| **status** | — | ⚡ | [⚡²](pairs.md) | [⚡¹](rules/invariants.md#rule-deactivation-unblock) | [⚡¹](rules/invariants.md#rule-deactivation-unblock) | ⚡ | ⚡ | [⚡²](pairs.md) | ⚡ | · | [⚡²](pairs.md) | · |
| **date_source** | ⚡ | — | [⚡¹](rules/invariants.md#rule-rec-doy-anchor) | ⚡ | ⚡ | ⚡ | · | [⚡¹](rules/invariants.md#rule-subtask-completion-date) | ⚡ | ⚡ | [⚡¹](rules/invariants.md#rule-snooze-core) | [⚡¹](rules/invariants.md#rule-day-freeze) |
| **recurrence** | [⚡²](pairs.md) | [⚡¹](rules/invariants.md#rule-rec-doy-anchor) | — | ⚡ | [⚡²](pairs.md) | [·¹](rules/invariants.md#rule-rec-base-priority) | [⚡²](pairs.md) | [⚡¹](rules/invariants.md#rule-subtask-irrelevant) | · | ⚡ | [⚡¹](rules/invariants.md#rule-snooze-recurrence) | [⚡¹](rules/invariants.md#rule-day-freeze) |
| **external_conditions** | [⚡¹](rules/invariants.md#rule-deactivation-unblock) | ⚡ | ⚡ | — | · | · | · | · | · | · | · | · |
| **relations** | [⚡¹](rules/invariants.md#rule-deactivation-unblock) | ⚡ | [⚡²](pairs.md) | · | — | ⚡ | ⚡ | · | · | · | [⚡¹](rules/invariants.md#rule-snooze-blocker) | [⚡¹](rules/invariants.md#rule-day-freeze) |
| **priority** | ⚡ | ⚡ | [·¹](rules/invariants.md#rule-rec-base-priority) | · | ⚡ | — | ⚡ | · | ⚡ | · | [⚡¹](rules/invariants.md#rule-snooze-core) | [⚡¹](rules/invariants.md#rule-day-freeze) |
| **escalation** | ⚡ | · | [⚡²](pairs.md) | · | ⚡ | ⚡ | — | · | · | ⚡ | [⚡¹](rules/invariants.md#rule-snooze-recurrence) | · |
| **subtasks** | [⚡²](pairs.md) | [⚡¹](rules/invariants.md#rule-subtask-completion-date) | [⚡¹](rules/invariants.md#rule-subtask-irrelevant) | · | · | · | · | — | [⚡¹](rules/invariants.md#rule-subtask-time-modes) | [⚡¹](rules/invariants.md#rule-subtask-completion-date) | · | · |
| **daily_limits** | ⚡ | ⚡ | · | · | · | ⚡ | · | [⚡¹](rules/invariants.md#rule-subtask-time-modes) | — | ⚡ | [⚡²](pairs.md) | [⚡¹](rules/invariants.md#rule-day-freeze) |
| **todo_day** | · | ⚡ | ⚡ | · | · | · | ⚡ | [⚡¹](rules/invariants.md#rule-subtask-completion-date) | ⚡ | — | [⚡¹](rules/invariants.md#rule-snooze-core) | [⚡¹](rules/invariants.md#rule-day-freeze) |
| **snooze** | [⚡²](pairs.md) | [⚡¹](rules/invariants.md#rule-snooze-core) | [⚡¹](rules/invariants.md#rule-snooze-recurrence) | · | [⚡¹](rules/invariants.md#rule-snooze-blocker) | [⚡¹](rules/invariants.md#rule-snooze-core) | [⚡¹](rules/invariants.md#rule-snooze-recurrence) | · | [⚡²](pairs.md) | [⚡¹](rules/invariants.md#rule-snooze-core) | — | [⚡¹](rules/invariants.md#rule-day-freeze) |
| **day_freeze** | · | [⚡¹](rules/invariants.md#rule-day-freeze) | [⚡¹](rules/invariants.md#rule-day-freeze) | · | [⚡¹](rules/invariants.md#rule-day-freeze) | [⚡¹](rules/invariants.md#rule-day-freeze) | · | · | [⚡¹](rules/invariants.md#rule-day-freeze) | [⚡¹](rules/invariants.md#rule-day-freeze) | [⚡¹](rules/invariants.md#rule-day-freeze) | — |

## Движки × Оси (8×12)

Порядок выполнения движков описан в [README.md](README.md#порядок-выполнения-execution-pipeline).

Легенда: `R` `reads` · `M` `mutates` · `·` `ignores` · `?` `tbd` · надстрочная цифра (`¹`, `²`, …) — число привязанных `RULE-*` (кликабельно)

| Движок | status | date_source | recurrence | external_conditions | relations | priority | escalation | subtasks | daily_limits | todo_day | snooze | day_freeze |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| **date_normalizer** | R | M | [M²](engines/date_normalizer.md#матрица-осей) | R | [M¹](rules/invariants.md#rule-rec-rel-sync) | · | [M¹](rules/invariants.md#rule-rec-esc-modes) | · | · | R | [M³](engines/date_normalizer.md#матрица-осей) | · |
| **distribution** | R | M | R | R | R | R | · | [R²](engines/distribution.md#матрица-осей) | R | R | [R²](engines/distribution.md#матрица-осей) | [R¹](rules/invariants.md#rule-day-freeze) |
| **priority_escalation** | M | · | [R¹](rules/invariants.md#rule-rec-esc-modes) | R | R | [M¹](rules/invariants.md#rule-rec-base-priority) | M | · | · | R | · | · |
| **procrastination** | R | R | · | · | · | R | · | · | · | · | [R¹](rules/invariants.md#rule-snooze-core) | · |
| **recurrence_service** | [M¹](rules/invariants.md#rule-rec-irrelevant-skip) | [M¹](rules/invariants.md#rule-rec-doy-anchor) | [R¹](rules/invariants.md#rule-rec-doy-anchor) | R | [M¹](rules/invariants.md#rule-rec-rel-sync) | [R¹](rules/invariants.md#rule-rec-base-priority) | [M¹](rules/invariants.md#rule-rec-esc-modes) | M | · | R | · | · |
| **relation_normalizer** | M | · | [M¹](rules/invariants.md#rule-rec-rel-sync) | R | [M¹](rules/invariants.md#rule-rec-rel-sync) | · | M | M | · | · | · | · |
| **status_calculator** | R | · | · | R | R | · | · | · | · | · | · | · |
| **validation** | R | R | [R²](engines/validation.md#матрица-осей) | · | [R¹](rules/invariants.md#rule-rec-rel-scopes) | R | [R¹](rules/invariants.md#rule-rec-esc-modes) | R | R | · | [R¹](rules/invariants.md#rule-snooze-core) | · |
