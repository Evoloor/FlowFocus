# Матрица совместимости осей

Попарные отношения между ортогональными осями задачи.

Статусы:
- `independent` — ортогональны и не влияют друг на друга;
- `forbidden` — совместное использование запрещено (нужна ссылка на `RULE-...`);
- `interacts` — влияют друг на друга (нужна ссылка на `RULE-...`);
- `tbd` — взаимодействие ещё не разобрано.

| A | B | Status | Rules | Note |
|---|---|---|---|---|
| status | date_source | interacts | | Неактивные задачи не нормализуются и не распределяются; завершение с датой питает расчёт повторов |
| status | recurrence | interacts | RULE-REC-IRRELEVANT-SKIP, RULE-IRRELEVANT-RESTORE | Завершение или пометка неактуальной для повтора порождает следующий экземпляр серии; неактивные не обрабатываются нормализатором; возврат неактуального повтора отменяет пропуск |
| status | external_conditions | interacts | RULE-DEACTIVATION-UNBLOCK | Невыполненное внешнее условие переводит активную задачу в блокировку, а снятие — возвращает в план с уведомлением |
| status | relations | interacts | RULE-DEACTIVATION-UNBLOCK | Незавершённые блокеры переводят цель в блокировку; неактивные задачи исключены из каскадных проверок; выключение блокера уведомляет о разблокировке |
| status | priority | interacts | | Повышения и каскад приоритета блокеров работают только для активных задач |
| status | escalation | interacts | | Отложенные повышения срабатывают только на активных задачах |
| status | subtasks | interacts | RULE-SUBTASK-TIME-MODES, RULE-SUBTASK-IRRELEVANT | Новые и клонируемые при повторе подзадачи создаются в плановом статусе; при завершении основной задачи открытые подзадачи автоматически становятся неактуальными, а при переоткрытии возвращаются только автоматически неактуализированные |
| status | daily_limits | interacts | | Завершённые за день и активные задачи с заданной датой занимают лимит; распределяются только активные |
| status | todo_day | independent | | Вычисление блокировки не зависит от туду-дня |
| date_source | recurrence | interacts | RULE-REC-DOY-ANCHOR | Повтор не использует гибкую авто-дату; календарный повтор сохраняет якорные день и месяц при подтягивании просрочки; при отключении повторения возвращается в гибкую |
| date_source | external_conditions | interacts | | Невыполненное условие снимает дату у авто-повторов и исключает задачу из авто-распределения |
| date_source | relations | interacts | | Цепочка гибких блокеров сначала распределяется по стандартному флоу и фиксируется к дате цели только при дефиците времени (с пересчётом и освобождением при снятии связи); заблокированные гибкие задачи не распределяются; срок блокера не позже цели |
| date_source | priority | interacts | | Гибкие задачи распределяются по приоритету; высший приоритет обходит дневные лимиты |
| date_source | escalation | independent | | Повышения зависят от даты срабатывания, не от даты задачи |
| date_source | subtasks | interacts | RULE-SUBTASK-COMPLETION-DATE | При завершении подзадачи у просроченной или завершённой в прошлом родительской задачи подзадача получает её дату |
| date_source | daily_limits | interacts | | Ручные и фиксированные авто-даты занимают лимит дня, гибкие добирают остаток |
| date_source | todo_day | interacts | | По туду-дню определяются просрочка ручных дат, горизонт распределения и целевая дата повторов |
| recurrence | external_conditions | interacts | | Невыполненное условие сбрасывает дату у авто-повтора и при завершении создаёт блокированный повтор без даты |
| recurrence | relations | interacts | RULE-REC-REL-SCOPES, RULE-REC-REL-SYNC | Связи с повторами делятся на связи экземпляров, связь серии с задачей и связь двух серий; блокеры не стирают дату повтора, а перенос и авто-связывание учитывают активность и сроки |
| recurrence | priority | independent | RULE-REC-BASE-PRIORITY | В следующий повтор переносится базовый приоритет серии, без временных повышений цикла |
| recurrence | escalation | interacts | RULE-REC-ESC-MODES, RULE-REC-BASE-PRIORITY | Разовые повышения срабатывают на экземпляре без копирования, календарные ежегодные переносятся на следующий год; базовый приоритет серии не залипает |
| recurrence | subtasks | interacts | RULE-SUBTASK-IRRELEVANT | При завершении повтора все подзадачи (включая неактуальные) клонируются в новый экземпляр в плановом статусе |
| recurrence | daily_limits | independent | | Повторы не авто-распределяются и создаются без проверки лимитов |
| recurrence | todo_day | interacts | | Следующий повтор строится на будущий туду-день, а просроченные подтягиваются на текущий |
| external_conditions | relations | independent | | Механизмы блокируют независимо и сходятся лишь в статусе блокировки |
| external_conditions | priority | independent | | Внешние условия не влияют на приоритет |
| external_conditions | escalation | independent | | Повышения срабатывают независимо от внешних условий |
| external_conditions | subtasks | independent | | Внешние условия не зависят от подзадач |
| external_conditions | daily_limits | independent | | Условия лимиты не меняют (лишь убирают заблокированную задачу из распределения) |
| external_conditions | todo_day | independent | | Состояние внешнего условия не зависит от туду-дня |
| relations | priority | interacts | | Приоритет блокера не может быть слабее блокируемой задачи (валидация и каскадное повышение) |
| relations | escalation | interacts | | Каскадное повышение блокера гасит его избыточные отложенные повышения |
| relations | subtasks | independent | | Связи соединяют только основные задачи |
| relations | daily_limits | independent | | Связи не меняют дневные лимиты |
| relations | todo_day | independent | | Проверка графа связей и каскад приоритетов не зависят от туду-дня |
| priority | escalation | interacts | | Сработавшие повышения поднимают приоритет на более высокий уровень |
| priority | subtasks | independent | | Приоритет задаётся только задаче |
| priority | daily_limits | interacts | | Задачи с высшим приоритетом обходят дневные лимиты при распределении |
| priority | todo_day | independent | | Сам приоритет и его каскад по блокерам не зависят от туду-дня |
| escalation | subtasks | independent | | Повышения относятся только к основной задаче |
| escalation | daily_limits | independent | | Повышения не зависят от лимитов |
| escalation | todo_day | interacts | | Повышение срабатывает при наступлении его даты по туду-дню |
| subtasks | daily_limits | interacts | RULE-SUBTASK-TIME-MODES | Режим времени задачи определяется наличием времени у подзадач; выполненные за день подзадачи занимают лимит независимо от назначения родителя, а сам родитель занимает только остаток; сложность считается суммой родителя и подзадач |
| subtasks | todo_day | interacts | RULE-SUBTASK-COMPLETION-DATE | Завершённая подзадача фиксируется по логическому туду-дню (или дате просроченного/завершённого родителя) |
| daily_limits | todo_day | interacts | | Лимиты и занятость считаются отдельно для каждого туду-дня |
| status | snooze | interacts | RULE-SNOOZE-LIFECYCLE, RULE-SNOOZE-CORE | Действует на активных, включая заблокированные; закрытие снимает с сохранением для отмены; ненастроенную не откладывают |
| date_source | snooze | interacts | RULE-SNOOZE-CORE | Взаимоисключающа с ручной датой; авто-даты не назначаются раньше конца отсрочки |
| recurrence | snooze | interacts | RULE-SNOOZE-RECURRENCE | Пауза серии: экземпляры не создаются, после паузы — первый допустимый день по расписанию |
| external_conditions | snooze | independent | | Независимы, отсрочка сохраняется |
| relations | snooze | interacts | RULE-SNOOZE-BLOCKER | Отсрочка блокера позже срока целей предупреждает и предлагает каскад; страховка дедлайна её не нарушает |
| priority | snooze | interacts | RULE-SNOOZE-CORE | Отсрочка важнее любого приоритета |
| escalation | snooze | interacts | RULE-SNOOZE-RECURRENCE | Повышения не отменяют отсрочку; календарные сдвигаются на пропавшие циклы |
| subtasks | snooze | independent | | Подзадачи не откладываются отдельно |
| daily_limits | snooze | interacts | RULE-SNOOZE-CORE, RULE-DAY-FREEZE | Отложенная задача не занимает лимит; освобождённое место добирается, если день не зафиксирован |
| todo_day | snooze | interacts | RULE-SNOOZE-CORE | Считается по туду-дням и истекает с туду-днём окончания |
| status | day_freeze | independent | | Независимы |
| date_source | day_freeze | interacts | RULE-DAY-FREEZE | Гибкие на сегодня закреплены, новые не добираются; ручные даты ставятся как обычно |
| recurrence | day_freeze | interacts | RULE-DAY-FREEZE | Подтянутые на сегодня повторы попадают и в зафиксированный день |
| external_conditions | day_freeze | independent | | Независимы |
| relations | day_freeze | interacts | RULE-DAY-FREEZE | Страховка дедлайна блокера ставит его и в зафиксированный день |
| priority | day_freeze | interacts | RULE-DAY-FREEZE | Высший приоритет не обходит фиксацию |
| escalation | day_freeze | independent | | Не меняют состав дня |
| subtasks | day_freeze | independent | | Независимы |
| daily_limits | day_freeze | interacts | RULE-DAY-FREEZE | Освободившееся место не добирается |
| todo_day | day_freeze | interacts | RULE-DAY-FREEZE | Привязана к туду-дню и истекает с его сменой |
| snooze | day_freeze | interacts | RULE-DAY-FREEZE | Истёкшая отсрочка и отсрочка из зафиксированного дня не вызывают добора |
