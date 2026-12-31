**Русский** | [English](agents.md)

# Агенты

Настоящий агент — это консольная программа поставщика модели в песочнице [исполнителя](executor.ru.md). Она получает инструкции, вопрос и
схему ответа. У неё нет инструментов, репозитория и выхода наружу, кроме своего провайдера.

**Выбрать настоящего агента для аудита пока нельзя**: это появится в #28. Подготовить и проверить адаптеры можно уже сейчас.

| Агент | Версия | Учётная запись |
|---|---|---|
| Codex CLI | 0.180.0 | Ключ API платформы OpenAI |
| Claude Code | 2.1.358 | Ключ API платформы Claude |

Подписки ChatGPT и Claude не поддерживаются: их вход пришлось бы хранить внутри песочницы.

## Что покидает установку

Части исходного кода. С настоящим агентом они уходят провайдеру на условиях вашего с ним договора. Убедитесь, что это разрешено для каждого
репозитория, и задайте у провайдера предел расходов.

## Codex

1. Соберите образ. Версия и хеши содержимого зафиксированы в `build/agents/codex`:

   ```bash
   docker build -t auditmesh-agent-codex build/agents/codex
   docker image inspect auditmesh-agent-codex --format '{{.Id}}'
   ```

2. Положите ключ API, отдельный для AuditMesh, в файл, который может прочитать только исполнитель.
3. Добавьте рецепт в настройки исполнителя. Он должен называться `codex`:

   ```bash
   Executor__Recipes__codex__Image=sha256:…
   Executor__Recipes__codex__Command__0=run-agent
   Executor__Recipes__codex__Environment__PROVIDER_KEY={token}
   Executor__Recipes__codex__Provider__Url=https://api.openai.com
   Executor__Recipes__codex__Provider__Paths__0=/v1/responses
   Executor__Recipes__codex__Provider__CredentialFile=/run/secrets/codex
   ```

Ключ остаётся в шлюзе. Песочница получает другой, который действует одно задание.

## Claude Code

Те же шаги с папкой `build/agents/claude`. Рецепт должен называться `claude`:

```bash
Executor__Recipes__claude__Image=sha256:…
Executor__Recipes__claude__Command__0=run-agent
Executor__Recipes__claude__Environment__PROVIDER_KEY={token}
Executor__Recipes__claude__Provider__Url=https://api.anthropic.com
Executor__Recipes__claude__Provider__Paths__0=/v1/messages
Executor__Recipes__claude__Provider__Header=X-Api-Key
Executor__Recipes__claude__Provider__Prefix=
Executor__Recipes__claude__Provider__CredentialFile=/run/secrets/claude
```

## Что значит сбой

| Сбой | Что делает очередь |
|---|---|
| Исполнитель отказался запускать агента | Прогон заблокирован. Вне песочницы ничего не запускается |
| Учётная запись не принята | Прогон заблокирован |
| Квота исчерпана | Задача ждёт момента, который назвал провайдер, иначе — час |
| Слишком много вызовов | Задача ждёт столько, сколько попросил провайдер |
| Модель отказалась отвечать | Единица записана как непроверенная |
| Нет ответа, ответ испорчен, провайдер недоступен | Ограниченное число повторов |

После сбоя провайдера программы вызов не повторяют. Claude Code обращается к модели ещё раз, если ответ не соответствует схеме или остановлен
фильтром. Сообщения программ не сохраняются: по ним только выбирается строка этой таблицы.
