**Русский** | [English](README.md)

# План

Задачи и их зависимости ведутся в GitHub: [карта зависимостей](https://github.com/gardasar-code/levante-auditmesh/issues/52), [milestones](https://github.com/gardasar-code/levante-auditmesh/milestones). Здесь — краткий
обзор. Порядок задан зависимостями, сроков план не обещает.

| Этап | Issues | Содержание | Готово, когда |
|---|---|---|---|
| [P0-A — Foundation](https://github.com/gardasar-code/levante-auditmesh/milestone/1) | #1–7 | Правила, решения, детерминированная сборка, CI, топология Aspire, контракты безопасности, фикстуры | Чистая сборка, AppHost запускается, CI без учётных данных проходит |
| [P0-B — Synthetic vertical slice](https://github.com/gardasar-code/levante-auditmesh/milestone/2) | #8–21 | Хранение, расписание, снимки, фиктивный поиск и проверка, находки, граф, REST, портал, MCP | Воспроизводимый сквозной аудит без платного AI (#21) |
| [P0-C — Secure agent execution](https://github.com/gardasar-code/levante-auditmesh/milestone/3) | #22–28 | Доверенный исполнитель, песочницы, адаптеры Codex и Claude, версии, бюджеты | Изоляция и контракты адаптеров выдерживают враждебные тесты (#28) |
| [P0-D — Deployable MVP and pilot](https://github.com/gardasar-code/levante-auditmesh/milestone/4) | #29–37 | Полный портал и MCP, поставка через Compose, наблюдаемость, оценка качества, пробный выпуск | Владелец принимает пилот в режиме отчётов (#37) |
| [P1 — Integrations and quality](https://github.com/gardasar-code/levante-auditmesh/milestone/5) | #38–46 | SARIF, публикация issues, вебхуки, более глубокий семантический анализ | #46 |
| [P2 — Scale and controlled fixes](https://github.com/gardasar-code/levante-auditmesh/milestone/6) | #47–51 | Воркеры, новые среды исполнения, согласованные предложения исправлений | #51 |

Что доказано, а что нет: [Готов ли MVP?](mvp-readiness.ru.md), [Готовы ли интеграции?](p1-readiness.ru.md), [Готовы ли масштабирование и исправления?](p2-readiness.ru.md)

## Риски

- Изоляция настоящих агентов не доказана до P0-C. До этого работают только фиктивные агенты.
- Пройденный синтетический срез показывает, что конвейер работает, а не что модели находят дефекты. Качество измеряет [оценка](../development/evaluation.md). С одной локальной моделью цели [не достигнуты](../development/evaluation.md#results), коммерческие агенты не измерялись.
- Консольные агенты меняют формат вывода. Адаптеры опираются на контрактные тесты для каждой версии (#23, #24).
