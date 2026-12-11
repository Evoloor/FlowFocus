# Доменная документация FlowFocus

Этот каталог описывает бизнес-логику ядра задач (`FlowFocus.Core` + `FlowFocus.Data`) так, чтобы её можно было проверять глазами, использовать в работе с ИИ-агентом и контролировать на полноту автоматическим линтером в `FlowFocus.Tests`.

Аналитика дашборда и чисто визуальные настройки UI в этот контур не входят (контракт возможностей и поведения UI описан в [docs/ui/CAPABILITIES.md](../ui/CAPABILITIES.md)).

## Трёхслойная модель

Чтобы не пытаться описать все $2^N$ комбинаций настроек вручную, логика разложена на три слоя:

1. **Оси ([axes.md](file:///c:/Programming/FlowFocus/docs/domain/axes.md))** — ортогональные механизмы и измерения состояния задачи (`status`, `date_source`, `recurrence`, `external_conditions`, `relations`, `priority`, `escalation`, `subtasks`, `daily_limits`, `todo_day`).
2. **Матрица совместимости ([pairs.md](file:///c:/Programming/FlowFocus/docs/domain/pairs.md))** — попарные отношения между осями в виде Markdown-таблицы:
   - `independent` — механизмы ортогональны и не влияют друг на друга;
   - `forbidden` — совместное использование запрещено (нужна ссылка на `RULE-...` в `Rules`);
   - `interacts` — оси влияют друг на друга (нужна ссылка на `RULE-...` в `Rules`);
   - `tbd` — взаимодействие ещё не описано / не продумано.
3. **Контракты движков (`engines/*.md`)** — каждый `.md`-файл в `docs/domain/engines/` автоматически считается движком (ID = имя файла). Внутри него таблица `## Матрица осей` фиксирует режим по каждой оси:
   - `reads` — читает состояние оси (нужна ссылка на `RULE-...`);
   - `mutates` — изменяет состояние оси (нужна ссылка на `RULE-...`);
   - `ignores` — сознательно игнорирует ось (обязательно непустое `Note` с причиной);
   - `tbd` — влияние ещё не разобрано;
   плюс **иерархия приоритетов (Precedence)**, чтобы конфликты факторов решались порядком правил, а не перебором всех комбинаций.

## Структура файлов

- [axes.md](file:///c:/Programming/FlowFocus/docs/domain/axes.md) — словарь осей и привязки к файлам доменной модели.
- [pairs.md](file:///c:/Programming/FlowFocus/docs/domain/pairs.md) — таблица попарной совместимости осей (`ось × ось`).
- `engines/*.md` — контракты каждого движка (источник правды для `## Точки в коде`, таблицы `## Матрица осей`, Precedence и правил `### RULE-...`).
- `rules/` — общие инварианты и межосевые правила с заголовками вида `### RULE-...`.
- [OVERVIEW.md](file:///c:/Programming/FlowFocus/docs/domain/OVERVIEW.md) — автопроверяемая 2D-сводка (10×10 и 8×10), не редактируется вручную.

## Порядок выполнения (Execution Pipeline)

- **При сохранении / валидации:** `validation` + `TaskGraphSyncHelper`
- **Основной пересчёт (`PlannerService.RecalculateAll`):** `relation_normalizer` → `date_normalizer` → `priority_escalation` *(эскалации + приоритеты блокеров)* → `distribution` *(внутри вызывает `date_normalizer`)* → `priority_escalation` *(`UpdateBlockedStatuses` через `status_calculator`)*
- **Событийно / по запросу:** `recurrence_service` *(при завершении задачи)*, `procrastination` *(по запросу)*

## Стиль описаний (бизнес-язык, без тех-дайва)

- **Привязки к коду — только путями к файлам** в `axes.md` (колонка `Код`) и в секции `## Точки в коде` внутри `engines/*.md`. Актуальные имена классов и методов агент прочитает по этим путям сам.
- **Без C#-идентификаторов и магии в текстах:** в `Note`, `Precedence` и `RULE-*` не пишем имена методов, полей модели, LINQ-выражения и числовые константы. Используем единый доменный словарь: *ручная дата*, *гибкая авто-дата*, *фиксированная авто-дата*, *повтор*, *блокер*, *внешнее условие*, *высший приоритет*, *неактивная задача*, *дневной лимит*, *туду-день*.
- **Без воды в нейтральных ячейках:** для `ignores` и `independent` достаточно короткого маркера на 2–5 слов (например: *«Не касается дат»*, *«Независимы»*).

## Линтер полноты и обновление 2D-сводки

Полнота, ссылочная целостность и актуальность `OVERVIEW.md` проверяются тестами `DomainDocsLinterTests` в [DomainDocsLinterTests.cs](file:///c:/Programming/FlowFocus/FlowFocus.Tests/DomainDocs/DomainDocsLinterTests.cs) (там же задаются флаги строгости `StrictNoTbd` и `RequireRules`):

```powershell
dotnet test FlowFocus.Tests/FlowFocus.Tests.csproj --filter "FullyQualifiedName~DomainDocsLinterTests" --no-restore
```

Чтобы перегенерировать `OVERVIEW.md` после правки таблиц в `pairs.md` или `engines/*.md`:

```powershell
$env:UPDATE_DOMAIN_OVERVIEW="1"; dotnet test FlowFocus.Tests/FlowFocus.Tests.csproj --filter "FullyQualifiedName~Overview_ShouldBeUpToDateWithTables" --no-restore; Remove-Item Env:UPDATE_DOMAIN_OVERVIEW
```

Линтер проверяет:
- существование всех указанных файлов кода в `axes.md` и секциях `## Точки в коде` в `engines/*.md`;
- покрытие всех $\frac{N(N-1)}{2}$ неупорядоченных пар осей в `pairs.md`;
- покрытие всех $E \times N$ ячеек `движок × ось` в секциях `## Матрица осей` файлов `engines/*.md`;
- при `RequireRules = true` — обязательные ссылки на `RULE-...` для `interacts`, `forbidden`, `reads`, `mutates` (при `RequireRules = false` достаточно непустого `Note` на этапе снятия общей карты); для `ignores` `Note` обязателен всегда;
- существование каждого упомянутого `RULE-...` в Markdown-файлах `docs/domain/` и отсутствие дубликатов `RULE-ID`;
- совпадение `OVERVIEW.md` с таблицами;
- при `StrictNoTbd = true` — отсутствие неразобранных записей `tbd`.

## Воркфлоу при проектировании новой фичи или снятии запрета

1. **Новая ось:** добавь строку в `axes.md` и запусти `DomainDocsLinterTests` — тест сразу выдаст список недостающих строк для `pairs.md` и таблиц `## Матрица осей` в `engines/*.md`.
2. **Новый движок:** создай файл `docs/domain/engines/<id>.md` со ссылкой на код в `## Точки в коде` и таблицей `## Матрица осей` — линтер подхватит его автоматически.
3. **Снятие запрета (`forbidden` -> `interacts`):** поменяй статус нужной пары в `pairs.md`, посмотри по `OVERVIEW.md` все движки, у которых обе оси помечены как `R`/`M`, и обнови их `Precedence` и правила `RULE-...`.
4. **Снятие слепка `as-is`:** для очередного движка читай сервис, валидаторы и тесты, заполняй его таблицу `## Матрица осей` и правила прямо в `engines/<id>.md`, а сомнительные побочные эффекты фиксируй в `Открытые вопросы (TBD)`.
