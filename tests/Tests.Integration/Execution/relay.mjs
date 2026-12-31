// Holds the questions of agents until the test takes them. A test cannot be reached from a container on every machine, but it can reach this one.
// GET /next waits for a question. POST /answer/<id> gives the answer, with its status in the header x-status.
import http from 'node:http';

const questions = [];
const takers = [];
const open = new Map();
let last = 0;

function match() {
  while (questions.length > 0 && takers.length > 0) {
    const taker = takers.shift();
    if (taker.destroyed) continue;
    taker.writeHead(200, { 'content-type': 'application/json' });
    taker.end(JSON.stringify(questions.shift()));
  }
}

http.createServer((request, response) => {
  const parts = [];
  request.on('data', part => parts.push(part));
  request.on('end', () => {
    if (request.url === '/health') return response.end();
    if (request.url === '/next') {
      takers.push(response);
      return match();
    }
    const body = Buffer.concat(parts).toString();
    if (request.url.startsWith('/answer/')) {
      const id = Number(request.url.slice('/answer/'.length));
      const waiting = open.get(id);
      open.delete(id);
      if (waiting && !waiting.destroyed) {
        waiting.writeHead(Number(request.headers['x-status']), { 'content-type': request.headers['content-type'] });
        waiting.end(body);
      }
      return response.end();
    }
    last += 1;
    open.set(last, response);
    questions.push({ id: last, path: request.url, body });
    match();
  });
}).listen(8080);
