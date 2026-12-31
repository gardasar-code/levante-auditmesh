**Русский** | [English](database.md)

# База данных

AuditMesh хранит состояние в одной базе PostgreSQL 18, в схеме `auditmesh`. Таблицы планировщика лежат в схеме `quartz`.

## Схема

Host не меняет схему сам. Перед запуском новой версии выполните миграцию отдельным шагом:

```bash
export ConnectionStrings__auditmesh="Host=...;Database=auditmesh;Username=...;Password=..."
dotnet Levante.AuditMesh.Host.dll migrate
```

Команду можно повторять; при ошибке код завершения не равен нулю. Пока схема старше или новее нужной, `/health/ready` отвечает 503,
а `/health/live` — 200.

## Резервная копия

```bash
pg_dump -Fc auditmesh > auditmesh.backup
pg_restore --exit-on-error -d auditmesh_new auditmesh.backup
```

Восстанавливайте в пустую базу. В копии есть находки с короткими фрагментами исходного кода: защищайте её так же, как сам код.
Учётных данных в ней нет. Файлы доказательств лежат вне базы, их нужно копировать вместе с ней.

Отката схемы нет. Чтобы вернуться к прежней версии, восстановите копию, сделанную до миграции.
