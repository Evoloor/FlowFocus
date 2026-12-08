# Обзор матрицы домена (OVERVIEW)

> Автогенерируемая 2D-сводка. Не редактируйте вручную — источник правды находится в `pairs.md` и таблицах `## Матрица осей` в `engines/*.md`.
> Для обновления запустите:
> `$env:UPDATE_DOMAIN_OVERVIEW="1"; dotnet test FlowFocus.Tests/FlowFocus.Tests.csproj --filter "FullyQualifiedName~Overview_ShouldBeUpToDateWithTables" --no-restore; Remove-Item Env:UPDATE_DOMAIN_OVERVIEW`

## Покрытие

- Осей: **10**, движков: **8**, правил (`RULE-*`): **2**
- Пары (`Ось × Ось`): **45/45** разобрано (`0` tbd)
- Движки (`Движок × Ось`): **80/80** разобрано (`0` tbd)

## Оси × Оси (10×10)

Легенда: `·` `independent` · `✗` `forbidden` · `⚡` `interacts` · `?` `tbd` · `—` диагональ · надстрочная цифра (`¹`, `²`, …) — число привязанных `RULE-*` (кликабельно)

| Ось | status | date_source | recurrence | external_conditions | relations | priority | escalation | subtasks | daily_limits | todo_day |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| **status** | — | ⚡ | ⚡ | ⚡ | ⚡ | ⚡ | ⚡ | ⚡ | ⚡ | · |
| **date_source** | ⚡ | — | [⚡¹](rules/invariants.md#rule-val-rec-date) | ⚡ | ⚡ | ⚡ | · | · | ⚡ | ⚡ |
| **recurrence** | ⚡ | [⚡¹](rules/invariants.md#rule-val-rec-date) | — | ⚡ | [✗¹](rules/invariants.md#rule-val-rec-rel) | · | ⚡ | ⚡ | · | ⚡ |
| **external_conditions** | ⚡ | ⚡ | ⚡ | — | · | · | · | · | · | · |
| **relations** | ⚡ | ⚡ | [✗¹](rules/invariants.md#rule-val-rec-rel) | · | — | ⚡ | ⚡ | · | · | · |
| **priority** | ⚡ | ⚡ | · | · | ⚡ | — | ⚡ | · | ⚡ | · |
| **escalation** | ⚡ | · | ⚡ | · | ⚡ | ⚡ | — | · | · | ⚡ |
| **subtasks** | ⚡ | · | ⚡ | · | · | · | · | — | ⚡ | · |
| **daily_limits** | ⚡ | ⚡ | · | · | · | ⚡ | · | ⚡ | — | ⚡ |
| **todo_day** | · | ⚡ | ⚡ | · | · | · | ⚡ | · | ⚡ | — |

## Движки × Оси (8×10)

Порядок выполнения движков описан в [README.md](README.md#порядок-выполнения-execution-pipeline).

Легенда: `R` `reads` · `M` `mutates` · `·` `ignores` · `?` `tbd` · надстрочная цифра (`¹`, `²`, …) — число привязанных `RULE-*` (кликабельно)

| Движок | status | date_source | recurrence | external_conditions | relations | priority | escalation | subtasks | daily_limits | todo_day |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| **date_normalizer** | R | M | M | R | · | · | · | · | · | R |
| **distribution** | R | M | R | R | R | R | · | R | R | R |
| **priority_escalation** | M | · | R | R | R | M | M | · | · | R |
| **procrastination** | · | · | · | · | · | R | · | · | R | · |
| **recurrence_service** | M | M | R | R | · | R | R | M | · | R |
| **relation_normalizer** | M | · | · | R | M | · | M | M | · | · |
| **status_calculator** | R | · | · | R | R | · | · | · | · | · |
| **validation** | R | [R¹](rules/invariants.md#rule-val-rec-date) | [R²](engines/validation.md#матрица-осей) | · | [R¹](rules/invariants.md#rule-val-rec-rel) | R | R | R | R | · |
