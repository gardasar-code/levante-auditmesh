**Русский** | [English](settings.md)

# Настройки

Что проверять, описано в одном файле YAML. [Пример](../examples/auditmesh.yaml). Путь задаёт `Settings__File`.

```bash
dotnet Levante.AuditMesh.Host.dll validate auditmesh.yaml
```

Host проверяет файл при запуске и **с неверным файлом не запускается**. В сообщении указаны строка и ключ. Неизвестный ключ — ошибка.
После изменения нужен перезапуск.

## Ключи

| Ключ | Значение |
|---|---|
| `schemaVersion` | `1` |
| `defaults` | `provider`, `branch`, `timeZone`, `profiles`, `exclude` для всего, что ниже. Такой же раздел можно задать в рабочем пространстве |
| `workspaces[].id` | Граница прав доступа |
| `workspaces[].limits` | `maxUnits` 40, `maxFiles` 20000, `maxFileBytes` 262144, `maxUnitBytes` 409600. Что не поместилось, попадает в отчёт как непроверенное |
| `repositories[].source` | `kind: local` с абсолютным `path` или `kind: remote` с `url` (https, ssh) и `credentialsRef` |
| `repositories[].branch` | По умолчанию `main` |
| `repositories[].profiles` | `correctness`, `reliability`, `contracts`, `security`. По умолчанию все |
| `repositories[].exclude` | Шаблоны, **добавляются** к унаследованным. `bin`, `obj`, `node_modules`, `dist` и `.next` исключены всегда |
| `groups[]` | Репозитории, которые проверяются вместе; `maxGraphDepth` от 1 до 5 |
| `relationships[]` | Известные зависимости: `provider`, `consumer`, `type` (`nuget`, `msbuildSdk`, `npm`, `http`, `grpc`, `kafka`, `configuration`), `contract` |
| `schedules[]` | `cron` в формате Quartz с секундами, `timeZone`, `mode` (`full`, `incremental`, `crossRepository`), `group` или `repositories`, `enabled` |

Единственный провайдер сейчас — `fake`: он не вызывает модель.

## Учётные данные и переменные

- Учётные данные указываются как `secret:name`. Само значение, в том числе внутри URL, отклоняется, и сообщение его не повторяет.
- `${AUDITMESH_VAR_NAME}` подставляется из окружения. Другие переменные отклоняются, чтобы файл не мог скопировать пароль процесса в
  сохранённые настройки.

## Удаление

Репозиторий, расписание или рабочее пространство, которых больше нет в файле, становятся неактивными. Находки и история остаются.
Расписание, приостановленное оператором, остаётся на паузе и после изменения файла.
