// The API of a model provider without a model. The name of the model in the request chooses the answer. GET /last returns the last request.
import http from 'node:http';

const answer = '{"schemaVersion":1,"candidates":[]}';
let last = {};

const responses = new Map(Object.entries({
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
    const scenario = responses.get(body.model);
    if (typeof scenario !== 'function') return json(response, 404, { error: { message: 'No such model.' } });
    scenario(response);
  });
}).listen(8080);
