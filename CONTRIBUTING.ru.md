**Русский** | [English](CONTRIBUTING.md)

# Участие в разработке

Нужны .NET SDK из [`global.json`](global.json), Node.js 26 и, для всей топологии, Docker.

```bash
dotnet restore Levante.AuditMesh.slnx
dotnet build Levante.AuditMesh.slnx -c Release
dotnet test --solution Levante.AuditMesh.Tests.slnf -c Release   # быстрые, без Docker
dotnet test --project tests/Tests.Aspire -c Release               # вся топология и портал в браузере, нужен Docker
dotnet format Levante.AuditMesh.slnx --verify-no-changes
```

У портала свои проверки в `src/AuditMesh.Portal`: `npm ci`, `npm run typecheck`, `npm run lint`, `npm test`. После изменения API выполните
`npm run api` и закоммитьте созданный клиент. Браузерным тестам один раз нужен `npx playwright install chromium`.

Запуск всего локально: PostgreSQL, Host, портал и синтетические репозитории. В консоли появится адрес панели Aspire с логами, трейсами и адресами
сервисов:

```bash
dotnet run --project src/AuditMesh.AppHost
```

Причины правил — в [ADR-001](docs/adr/adr-001-engineering-conventions.md).

## Правила

- Идентификаторы, комментарии в коде, XML docs, сообщения логов и исключений, CI, коммиты, issues и pull requests — на
  английском.
- Пользовательская документация — на английском, рядом русская копия в файле `*.ru.md`; изменение вносится в оба файла.
  Архитектурные решения, документы в `docs/development` и `AGENTS.md` — только на английском.
- Никогда не публикуйте закрытые данные: названия, пути, адреса, исходники и находки закрытых репозиториев, учётные
  данные, сырые диалоги с моделью. Примеры и фикстуры синтетические и написаны для этого проекта.
- Не копируйте код, промпты и тестовые наборы других проектов без проверки лицензии, записанной в pull request.
- Предупреждения считаются ошибками. Перед коммитом выполните `dotnet format Levante.AuditMesh.slnx`.
- Версии зависимостей задаются только в `Directory.Packages.props`. После изменения выполните `dotnet restore` и закоммитьте
  изменённые `packages.lock.json`: CI восстанавливает пакеты в режиме блокировки.
- Тесты: xUnit v3 с его собственными проверками, NSubstitute, имена `Should_X_When_Y`.
- На каждое новое поведение есть тест, включая то, как оно отказывает. Пропущенный тест называется пропущенным, а не
  пройденным.

## Ветки и pull requests

- Задача — это GitHub issue из [плана](docs/roadmap/README.ru.md). Ветка от `main`: `feature/<номер issue>-<кратко>`,
  например `feature/3-solution-scaffold`.
- Одна ограниченная задача на pull request. `Closes #N` — только когда выполнены все критерии приёмки, иначе `Refs #N`.
- Каждый коммит — законченный шаг, который собирается, с заголовком `type: what was done` (`feat`, `fix`, `test`, `docs`,
  `build`, `ci`) и без тела.
- Задача, зависящая от невлитого pull request, ставится поверх него: её pull request направлен в ветку предыдущего. См.
  [stacked pull requests](docs/development/github-workflow.md#stacked-pull-requests).
- Вливает, меняет настройки репозитория и создаёт теги `v*` только владелец.

## Список изменений

[`CHANGELOG.md`](CHANGELOG.md) и [`CHANGELOG.ru.md`](CHANGELOG.ru.md) ведутся по [Keep a
Changelog](https://keepachangelog.com/en/1.1.0/). Автор pull request добавляет запись в раздел «Не выпущено» обоих файлов,
если изменение заметит пользователь или оператор: `**Область:** что изменилось (#номер issue)`.
