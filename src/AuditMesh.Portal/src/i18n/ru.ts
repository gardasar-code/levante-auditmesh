import type { Dictionary } from './en';

export const ru: Dictionary & { workspaces: { repositories_few: string; repositories_many: string } } = {
  app: { name: 'Levante.AuditMesh', skip: 'К содержимому', workspace: 'Рабочее пространство', overview: 'Обзор', repositories: 'Репозитории', runs: 'Аудиты', findings: 'Находки', signOut: 'Выйти', language: 'Язык', menu: 'Разделы' },
  signIn: {
    title: 'Вход', token: 'Токен доступа', help: 'Его выдаёт оператор этой установки.', submit: 'Войти', busy: 'Входим…',
    refused: 'Токен не принят. Проверьте, что он введён полностью и не истёк.', unavailable: 'API недоступен. Повторите попытку позже.',
    apiVersion: 'Версия API: {{version}}', apiDown: 'API недоступен.', required: 'Введите токен.',
  },
  common: {
    loading: 'Загружаем…', retry: 'Повторить', cancel: 'Отмена', close: 'Закрыть', none: 'Нет', unknown: 'неизвестно', copy: 'Скопировать', copied: 'Скопировано', next: 'Следующая страница', first: 'Первая страница', all: 'Все',
    line: 'строка {{line}}', lines: 'строки {{from}}–{{to}}',
  },
  error: {
    title: 'Не получилось', stale: 'Ниже показано состояние на {{time}}.', offline: 'Портал не отвечает. Проверьте соединение.', notFound: 'Такого объекта нет, или у вас нет к нему доступа.',
    forbidden: 'Ваша роль этого не позволяет.', conflict: 'За это время кто-то внёс изменения. Прочитайте новое состояние и решите ещё раз.', other: 'Запрос не выполнен (код {{status}}).',
  },
  workspaces: {
    title: 'Рабочие пространства', empty: 'Вам не доступно ни одно рабочее пространство. Попросите доступ у оператора.',
    repositories_one: '{{count}} репозиторий', repositories_few: '{{count}} репозитория', repositories_many: '{{count}} репозиториев', repositories_other: '{{count}} репозитория',
  },
  overview: {
    title: 'Обзор', period: 'Период', periods: { 7: '7 дней', 30: '30 дней', 90: '90 дней', 365: '365 дней' },
    complete: 'Репозитории, где последний аудит проверил всё запланированное: {{done}} из {{total}}.', gaps: 'Числа ничего не говорят о том, что не проверялось.', noProof: 'Это не значит, что в коде нет дефектов.', showRepositories: 'Показать репозитории',
    open: 'Открытые находки', changes: 'Изменения с {{time}}', new: 'Новые', resolved: 'Исправленные', regressed: 'Вернувшиеся', decided: 'Находки с решением', runs: 'Аудиты', noRuns: 'За этот период аудитов не было.',
    lastComplete: 'Последний полный аудит: {{time}}', neverComplete: 'Ещё ни один аудит не проверил всё запланированное.', units: 'Охват', unitsHelp: 'Единицы работы в последнем аудите каждого репозитория.', withResult: 'С результатом', usage: 'Вызовы агентов за период',
  },
  repositories: {
    title: 'Репозитории', help: 'Список задан в настройках рабочего пространства. Аудит только связей здесь не учитывается.', empty: 'Под этот фильтр не подходит ни один репозиторий.', coverage: 'Состояние', last: 'Последний аудит', lastOf: 'Последний аудит {{repository}}: {{time}}', files: 'Файлы без анализа',
    findings: 'Открытые находки', findingsOf: 'Открытые находки {{repository}}: {{count}}', links: 'Связи', linksOf: 'Показать связи {{repository}}', show: 'Показать', audit: 'Аудит', start: 'Запустить', startOf: 'Запустить аудит {{repository}}',
  },
  filter: { since: 'Созданы с {{time}}', newSince: 'Новые с {{time}}', changedSince: 'Изменились с {{time}}' },
  runs: {
    title: 'Аудиты', empty: 'Аудитов ещё не было.', emptyFilter: 'Под эти фильтры не подходит ни один аудит.', agent: 'Агент', leaves: 'Части исходного кода уходят агенту {{provider}}, и его вызовы могут стоить денег.', start: 'Запустить аудит', startTitle: 'Запуск аудита', startHelp: 'Аудит смотрит последний коммит каждой ветки. Исходный код не меняется.',
    mode: 'Режим', repositories: 'Репозитории', repositoriesRequired: 'Выберите хотя бы один репозиторий.', submit: 'Запустить', busy: 'Запускаем…', status: 'Состояние', created: 'Создан', by: 'Кто запустил', schedule: 'расписание {{id}}', open: 'Аудит от {{time}}',
  },
  run: {
    title: 'Аудит', cancel: 'Остановить аудит', cancelTitle: 'Остановить аудит?', cancelText: 'Уже сделанная работа сохранится. Продолжить аудит будет нельзя.', confirmCancel: 'Остановить', cancelling: 'Останавливаем…', cancelRequested: 'Аудит остановится после текущих шагов.',
    resume: 'Продолжить', keep: 'Не останавливать', finished: 'Завершён', notStarted: 'ещё нет', started: 'Начат', elapsed: 'Длительность', tabs: { overview: 'Обзор', work: 'Шаги', coverage: 'Охват', graph: 'Связи', usage: 'Расход' }, sections: 'Части аудита',
    progress: 'Ход работы', stageCount: '{{done}} из {{total}}', stageFailed: 'с ошибкой: {{count}}', stageWaiting: 'не начат', commits: 'Коммиты', repository: 'Репозиторий', branch: 'Ветка', commit: 'Коммит', compared: 'Сравнение с',
    results: 'Результаты', confirmed: 'Подтверждённые утверждения', undecided: 'Не решено', waiting: 'Ещё не проверено', refuted: 'Опровергнуто', rejected: 'Без настоящих доказательств', showFindings: 'Показать находки рабочего пространства',
    reports: 'Отчёты', reportMarkdown: 'Скачать Markdown', reportJson: 'Скачать JSON',
  },
  runMessage: {
    queued: 'Аудит ждёт своей очереди.', running: 'Аудит идёт. Результаты ещё не полные.', deferred: 'Аудит ждёт и продолжится сам.', blocked: 'Аудиту нужен оператор.',
    partial: 'Аудит завершён, но проверено не всё.', succeeded: 'Всё запланированное проверено. Это не значит, что в коде нет дефектов.', failed: 'Аудит завершился с ошибкой. Результата нет.', cancelled: 'Аудит остановлен. Результаты не полные.',
  },
  work: {
    title: 'Шаги', empty: 'Под этот фильтр не подходит ни один шаг.', stage: 'Этап', task: 'Часть', next: 'Следующая попытка', attempts: 'Попытки', open: 'Показать', show: 'Показать попытки: {{task}}', started: 'Начата', duration: 'Длительность', noEnd: 'Конец не записан',
    notStarted: 'Попыток ещё не было.', newest: 'Показаны только последние {{count}}.',
  },
  coverage: {
    units: 'Единицы работы', checked: 'Проверено', reused: 'Не изменилось с прошлой проверки', planned: 'Не завершено', deferred: 'Отложено', failed: 'С ошибкой', gaps: 'Файлы, которые не анализировались', noGaps: 'В анализ вошли все файлы.',
    reason: 'Причина', files: 'Файлы', kind: 'Вид', examples: 'Примеры', open: 'Единицы без результата', noOpen: 'Результат есть у каждой запланированной единицы.', unit: 'Единица', context: 'Внешние источники', source: 'Источник', question: 'Вопрос', result: 'Результат', more: 'Показаны только первые {{count}}.',
  },
  graph: {
    title: 'Связи между репозиториями', empty: 'Связей между репозиториями этого аудита не найдено.', pending: 'Связи станут известны после планирования.', picture: 'Схема связей. В таблице ниже те же данные.', consumer: 'Потребитель', provider: 'Поставщик', contract: 'Контракт', state: 'Состояние', versions: 'Версии', note: 'Примечание',
    type: 'Вид', direction: 'Направление', both: 'Оба', uses: 'Что использует', usedBy: 'Кто использует', shown: 'Связей: {{shown}} из {{total}}', evidence: 'Доказательства', show: 'Показать', showLink: 'Показать {{contract}}, {{consumer}}', origin: 'Известна из', origins: { declared: 'настроек', static: 'исходного кода', declaredAndStatic: 'настроек и исходного кода' },
    version: 'Версия', places: 'Места', noPlaces: 'Строка в исходном коде неизвестна.', impact: 'Кого затронет изменение', impactHelp: 'Репозитории, которые используют изменённый, в том числе через другие. Это подсказка, где смотреть, а не дефект. За неизвестной связью могут стоять и другие.', changed: 'Изменённый репозиторий', choose: 'Выберите…', noImpact: 'В этом аудите потребители неизвестны.', distance: 'Расстояние, 1 — напрямую',
    outside: 'вне аудита', cycles: 'Репозитории, зависящие друг от друга', tooLarge: 'Репозиториев слишком много для схемы. Смотрите таблицу.',
  },
  usage: {
    budget: 'Бюджет аудита', budgetHelp: 'Когда предел достигнут, аудит завершается частично. Вызовы без сведений учитываются по оценке. Цен нет.', agent: 'Агент', share: '{{used}} из {{limit}}', counted: 'Учтено токенов',
    title: 'Вызовы агентов', help: 'Только то, что сообщили провайдеры. Оценка — верхняя граница для ограничений, а не расход.', provider: 'Провайдер', model: 'Модель', stage: 'Этап', calls: 'Вызовы', failed: 'С ошибкой', input: 'Входные токены', output: 'Выходные токены', withoutUsage: 'Вызовы без сведений', estimate: 'Оценка для них', empty: 'Агенты не вызывались.',
  },
  findings: {
    title: 'Находки', text: 'Название или правило', search: 'Найти', sort: 'Порядок', sorts: { newest: 'Сначала новые', severity: 'Сначала серьёзные' }, empty: 'С этими фильтрами находок нет. О непроверенном коде это ничего не говорит.', status: 'Состояние', severity: 'Серьёзность', repository: 'Репозиторий', finding: 'Находка', repositories: 'Репозитории', verified: 'Последняя проверка', active: 'Открытые и вернувшиеся',
  },
  finding: {
    rule: 'Правило', confidence: 'Уверенность', firstSeen: 'Замечена впервые', lastChecked: 'Последняя проверка', expires: 'Действует до', cause: 'Причина', expected: 'Ожидается', observed: 'Наблюдается', trigger: 'Что приводит к дефекту', impact: 'Последствия', check: 'Независимая проверка', assumptions: 'Допущения', counter: 'Что говорит против',
    recommended: 'Как проверить', evidence: 'Доказательства', evidenceHelp: 'Строки в том виде, в каком они были в проверенном коммите. Учётные данные удалены.', evidenceMissing: 'Файл доказательств больше не доступен.', symbol: 'Символ',
    test: 'Регрессионный тест', testFile: 'Скачать тест и его результат',
    testOutcomes: { reproduced: 'Показывает дефект', notReproduced: 'Дефект не проявился', inconclusive: 'Нет результата' },
    history: 'История', run: 'аудит', runOf: 'Аудит версии {{version}}', version: 'Версия {{version}}', system: 'кто: {{actor}}',
    places: { statement: 'указано анализом', evidence: 'перечитано независимой проверкой', contradiction: 'говорит против' },
  },
  triage: {
    title: 'Решение', help: 'Оно записывается с вашим именем и не меняет код.', status: 'Решение', reason: 'Причина', reasonHelp: 'Напишите, что нужно знать следующему читателю.', reasonRequired: 'Укажите причину.', until: 'Действует до', untilHelp: 'После этого дня находка снова станет открытой.', submit: 'Сохранить решение', busy: 'Сохраняем…', saved: 'Решение сохранено.', choose: 'Выберите решение.',
    options: { acceptedRisk: 'Принять риск', falsePositive: 'Не дефект', suppressed: 'Скрыть', open: 'Открыть снова' },
  },
  recheck: {
    title: 'Проверить снова', help: 'Запустит полный аудит: {{repositories}}. Он заново проверит эту находку и потратит бюджет обычного аудита.', submit: 'Запустить аудит', busy: 'Запускаем…',
  },
  status: {
    run: { queued: 'В очереди', running: 'Выполняется', deferred: 'Отложен', blocked: 'Заблокирован', partial: 'Частично', succeeded: 'Выполнен', failed: 'Ошибка', cancelled: 'Остановлен' },
    finding: { open: 'Открыта', resolved: 'Исправлена', regressed: 'Вернулась', acceptedRisk: 'Риск принят', falsePositive: 'Не дефект', suppressed: 'Скрыта' },
    coverage: { unknown: 'Аудитов не видно', incomplete: 'Проверен не полностью', complete: 'Проверено всё запланированное' },
    context: { received: 'Получено', unavailable: 'Недоступно', denied: 'Отклонено', skipped: 'Пропущено' },
    task: { pending: 'Ждёт', leased: 'Выполняется', completed: 'Готов', blocked: 'Заблокирован', failed: 'Ошибка', cancelled: 'Остановлен' },
    unit: { planned: 'Не завершена', checked: 'Проверена', reused: 'Не изменилась', deferred: 'Отложена', failed: 'Ошибка' },
    gap: { excluded: 'Исключено', unsupported: 'Не поддерживается', deferred: 'Отложено' },
  },
  severity: { info: 'К сведению', low: 'Низкая', medium: 'Средняя', high: 'Высокая', critical: 'Критическая' },
  confidence: { low: 'Низкая', medium: 'Средняя', high: 'Высокая' },
  mode: { full: 'Полный', incremental: 'Только изменения', crossRepository: 'Связи между репозиториями' },
  role: { viewer: 'Наблюдатель', reviewer: 'Рецензент', operator: 'Оператор', admin: 'Администратор' },
  stage: { acquire: 'Чтение исходников', plan: 'Планирование', analyze: 'Анализ', verify: 'Независимая проверка', reconcile: 'Сверка с известными находками', report: 'Отчёт' },
  contract: { nuget: 'Пакет NuGet', msbuildSdk: 'MSBuild SDK', npm: 'Пакет npm', http: 'HTTP', grpc: 'gRPC', kafka: 'Kafka', configuration: 'Конфигурация' },
  link: { current: 'Текущая', consumerOlder: 'Старый пакет', weak: 'Совпал только маршрут', unknown: 'Неизвестно' },
};
