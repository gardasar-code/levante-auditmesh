// The APIs of three kinds of model providers without a model. The name of the model in the request chooses the answer. GET /last returns the last request.
import http from 'node:http';

const answer = '{"schemaVersion":1,"considered":[],"candidates":[],"openQuestions":[],"notInspected":[]}';
let last = {};

const openai = new Map(Object.entries({
  answer: response => {
    stream(response, [
      { type: 'response.created', response: { id: 'r1' } },
      { type: 'response.output_item.done', item: { type: 'message', role: 'assistant', id: 'm1', content: [{ type: 'output_text', text: answer }] } },
      completed,
    ]);
  },
  refusal: response => {
    stream(response, [
      { type: 'response.created', response: { id: 'r1' } },
      { type: 'response.output_item.done', item: { type: 'message', role: 'assistant', id: 'm1', content: [{ type: 'refusal', refusal: 'No.' }] } },
      completed,
    ]);
  },
  filtered: response => {
    stream(response, [{ type: 'response.created', response: { id: 'r1' } }, { type: 'response.incomplete', response: { id: 'r1', incomplete_details: { reason: 'content_filter' } } }]);
  },
  account: response => json(response, 401, { error: { message: 'Incorrect API key provided.', type: 'invalid_request_error', code: 'invalid_api_key' } }),
  quota: response => json(response, 429, { error: { message: 'You exceeded your current quota.', type: 'insufficient_quota', code: 'insufficient_quota' } }),
  rate: response => json(response, 429, { error: { message: 'Rate limit reached.', type: 'tokens', code: 'rate_limit_exceeded' } }, { 'retry-after': '120' }),
  outage: response => json(response, 500, { error: { message: 'Something broke.' } }),
  cut: response => {
    stream(response, [{ type: 'response.created', response: { id: 'r1' } }], false);
    setTimeout(() => response.destroy(), 100);
  },
  silence: () => {},
}));

const anthropic = new Map(Object.entries({
  answer: response => message(response, { type: 'tool_use', id: 't1', name: 'StructuredOutput', input: {} }, { type: 'input_json_delta', partial_json: answer }, 'tool_use'),
  refusal: response => message(response, { type: 'text', text: '' }, { type: 'text_delta', text: 'No.' }, 'end_turn'),
  filtered: response => message(response, { type: 'text', text: '' }, { type: 'text_delta', text: 'No.' }, 'refusal'),
  account: response => json(response, 401, { type: 'error', error: { type: 'authentication_error', message: 'invalid x-api-key' } }),
  quota: response => json(response, 400, { type: 'error', error: { type: 'invalid_request_error', message: 'Your credit balance is too low to access the Anthropic API.' } }),
  rate: response => json(response, 429, { type: 'error', error: { type: 'rate_limit_error', message: 'Too many requests.' } }, { 'retry-after': '120' }),
  outage: response => json(response, 500, { type: 'error', error: { type: 'api_error', message: 'Something broke.' } }),
  cut: response => {
    stream(response, [started], false);
    setTimeout(() => response.destroy(), 100);
  },
  silence: () => {},
}));

// Servers of many authors use this API. The errors are those of vLLM.
const chat = new Map(Object.entries({
  answer: (response, streamed) => choice(response, { content: answer }, 'stop', streamed),
  refusal: (response, streamed) => choice(response, { content: null, refusal: 'No.' }, 'stop', streamed),
  filtered: (response, streamed) => choice(response, { content: '' }, 'content_filter', streamed),
  length: (response, streamed) => choice(response, { content: answer.slice(0, 20) }, 'length', streamed),
  account: response => json(response, 401, { error: 'Unauthorized' }),
  quota: response => json(response, 429, { error: { message: 'You exceeded your current quota.', type: 'insufficient_quota', code: 'insufficient_quota' } }),
  rate: response => json(response, 429, { error: { message: 'Too many requests.', type: 'requests', code: null } }, { 'retry-after': '120' }),
  long: response => json(response, 400, { error: { message: "This model's maximum context length is 4096 tokens.", type: 'BadRequestError', param: 'input_tokens', code: 400 } }),
  outage: response => json(response, 500, { error: { message: 'Something broke.' } }),
  cut: response => {
    response.writeHead(200, { 'content-type': 'application/json', 'content-length': '1000' });
    response.write('{"id":"c1",');
    setTimeout(() => response.destroy(), 100);
  },
  silence: () => {},
}));

function choice(response, content, reason, streamed) {
  if (streamed) {
    const chunk = { id: 'c1', object: 'chat.completion.chunk', model: 'real-model-1' };
    response.writeHead(200, { 'content-type': 'text/event-stream' });
    for (const event of [
      { ...chunk, choices: [{ index: 0, delta: { role: 'assistant', ...content }, finish_reason: null }] },
      { ...chunk, choices: [{ index: 0, delta: {}, finish_reason: reason }] },
      { ...chunk, choices: [], usage: { prompt_tokens: 100, prompt_tokens_details: { cached_tokens: 40 }, completion_tokens: 7, total_tokens: 107 } },
    ]) response.write(`data: ${JSON.stringify(event)}\n\n`);
    return response.end('data: [DONE]\n\n');
  }
  json(response, 200, {
    id: 'c1', object: 'chat.completion', model: 'real-model-1', choices: [{ index: 0, message: { role: 'assistant', ...content }, finish_reason: reason }],
    usage: { prompt_tokens: 100, prompt_tokens_details: { cached_tokens: 40 }, completion_tokens: 7, total_tokens: 107 },
  });
}

const started = {
  type: 'message_start',
  message: {
    id: 'm1', type: 'message', role: 'assistant', model: 'real-model-1', content: [], stop_reason: null, stop_sequence: null,
    usage: { input_tokens: 50, cache_read_input_tokens: 40, cache_creation_input_tokens: 10, output_tokens: 1 },
  },
};

function message(response, block, delta, reason) {
  stream(response, [
    started,
    { type: 'content_block_start', index: 0, content_block: block },
    { type: 'content_block_delta', index: 0, delta },
    { type: 'content_block_stop', index: 0 },
    { type: 'message_delta', delta: { stop_reason: reason, stop_sequence: null }, usage: { output_tokens: 7 } },
    { type: 'message_stop' },
  ]);
}

const completed = {
  type: 'response.completed',
  response: { id: 'r1', usage: { input_tokens: 100, input_tokens_details: { cached_tokens: 40 }, output_tokens: 7, output_tokens_details: { reasoning_tokens: 2 }, total_tokens: 107 } },
};

function json(response, status, body, headers = {}) {
  response.writeHead(status, { 'content-type': 'application/json', ...headers });
  response.end(JSON.stringify(body));
}

function stream(response, events, end = true) {
  response.writeHead(200, { 'content-type': 'text/event-stream' });
  for (const event of events) response.write(`event: ${event.type}\ndata: ${JSON.stringify(event)}\n\n`);
  if (end) response.end();
}

http.createServer((request, response) => {
  const parts = [];
  request.on('data', part => parts.push(part));
  request.on('end', () => {
    if (request.url === '/last') return json(response, 200, last);
    const body = JSON.parse(Buffer.concat(parts).toString());
    last = { calls: (last.calls ?? 0) + 1, path: request.url, headers: request.headers, body };
    const scenario = (request.url.startsWith('/v1/messages') ? anthropic : request.url === '/v1/chat/completions' ? chat : openai).get(body.model);
    if (typeof scenario !== 'function') return json(response, 404, { error: { message: 'No such model.' } });
    scenario(response, body.stream === true);
  });
}).listen(8080);
