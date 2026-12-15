'use strict';
const http = require('node:http');
const { createHash, timingSafeEqual } = require('node:crypto');
const { mkdir, readdir, readFile, writeFile, unlink } = require('node:fs/promises');
const { join, resolve } = require('node:path');

const token = process.env.LANTERN_DIAGNOSTICS_ADMIN_TOKEN;
const directory = process.env.LANTERN_DIAGNOSTICS_DIRECTORY;
if (!token || token.length < 32 || !directory)
  throw new Error('Set a private data directory and a random administrator token of at least 32 characters.');
const root = resolve(directory);
const port = Number(process.env.LANTERN_DIAGNOSTICS_PORT || 8097);
const idPattern = /^[a-f0-9]{32}$/;
const stages = new Set(['connect', 'offer', 'read-source', 'send-content', 'verify-receipt',
  'manifest', 'approval', 'prepare-inbox', 'receive-content', 'publish']);
const platforms = new Set(['Android', 'Windows', 'iOS', 'iPadOS']);
const datePattern = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{7}\+00:00$/;
const maxBody = 24 * 1024;
const maxReports = 1000;
const retention = 14 * 24 * 60 * 60 * 1000;
let writes = Promise.resolve();
let windowStart = 0;
let attempts = 0;

function reply(response, status, payload) {
  response.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' });
  response.end(JSON.stringify(payload));
}

function permitted(value) {
  const digest = data => createHash('sha256').update(data).digest();
  return timingSafeEqual(digest(value || ''), digest('Bearer ' + token));
}

function validReport(report) {
  return report && typeof report.id === 'string' && idPattern.test(report.id) &&
    typeof report.version === 'string' && /^\d{1,4}\.\d{1,4}\.\d{1,4}$/.test(report.version) &&
    platforms.has(report.platform) && Array.isArray(report.entries) &&
    report.entries.length >= 1 && report.entries.length <= 64 && report.entries.every(entry =>
      entry && typeof entry.time === 'string' && datePattern.test(entry.time) &&
      ['send', 'receive'].includes(entry.direction) && stages.has(entry.stage) &&
      typeof entry.error === 'string' && /^[A-Za-z][A-Za-z0-9]{0,63}$/.test(entry.error) &&
      Number.isSafeInteger(entry.code) && Math.abs(entry.code) <= 2147483648 &&
      (entry.task == null || (typeof entry.task === 'string' && idPattern.test(entry.task))) &&
      Number.isSafeInteger(entry.completed) && entry.completed >= 0 && entry.completed <= 2 ** 38);
}

async function reports() {
  const files = (await readdir(root)).filter(name => /^\d{13}-[a-f0-9]{32}\.json$/.test(name)).sort().reverse();
  const cutoff = Date.now() - retention;
  await Promise.all(files.filter(name => Number(name.slice(0, 13)) < cutoff).map(name =>
    unlink(join(root, name)).catch(error => { if (error.code !== 'ENOENT') throw error; })));
  return files.filter(name => Number(name.slice(0, 13)) >= cutoff);
}

async function receive(request, response) {
  if (Date.now() - windowStart >= 60_000) { windowStart = Date.now(); attempts = 0; }
  if (++attempts > 30) return reply(response, 429, { error: 'rate-limit' });
  if (!/^application\/json\b/i.test(request.headers['content-type'] || ''))
    return reply(response, 415, { error: 'expected-json' });
  const parts = [];
  let bytes = 0;
  for await (const part of request.iterator({ destroyOnReturn: false })) {
    bytes += part.length;
    if (bytes > maxBody) {
      reply(response, 413, { error: 'report-too-large' });
      request.resume();
      return;
    }
    parts.push(part);
  }
  let report;
  try { report = JSON.parse(Buffer.concat(parts).toString('utf8')); }
  catch { return reply(response, 400, { error: 'invalid-json' }); }
  if (!validReport(report)) return reply(response, 400, { error: 'invalid-report' });
  const { id, version, platform } = report;
  const entries = report.entries.map(({ time, direction, stage, error, code, task, completed }) =>
    ({ time, direction, stage, error, code, task, completed }));
  const write = writes.then(async () => {
    const files = await reports();
    if (files.some(name => name.endsWith('-' + id + '.json'))) return 409;
    if (files.length >= maxReports) return 507;
    const now = Date.now();
    await writeFile(join(root, now + '-' + id + '.json'),
      JSON.stringify({ id, version, platform, received: new Date(now).toISOString(), entries }), { flag: 'wx', mode: 0o600 });
    return 201;
  });
  writes = write.catch(() => {});
  reply(response, await write, { id });
}

async function route(request, response) {
  const url = new URL(request.url, 'http://localhost');
  if (request.method === 'POST' && url.pathname === '/reports') return receive(request, response);
  if (request.method !== 'GET' || url.pathname !== '/admin/reports') return reply(response, 404, {});
  if (!permitted(request.headers.authorization)) return reply(response, 401, {});
  const id = url.searchParams.get('id');
  const task = url.searchParams.get('task');
  if ((id && !idPattern.test(id)) || (task && !idPattern.test(task))) return reply(response, 400, {});
  const files = await reports();
  const found = [];
  for (const name of files) {
    if (id && !name.endsWith('-' + id + '.json')) continue;
    const snapshot = JSON.parse(await readFile(join(root, name), 'utf8'));
    if (!task || snapshot.entries.some(entry => entry.task === task)) found.push(snapshot);
    if (found.length >= 50) break;
  }
  reply(response, 200, found);
}

mkdir(root, { recursive: true, mode: 0o700 }).then(() => {
  const server = http.createServer((request, response) => {
    route(request, response).catch(() => {
      if (!response.headersSent) reply(response, 500, { error: 'server-error' });
    });
  });
  server.requestTimeout = 15000;
  server.listen(port, '127.0.0.1', () => console.log('Lantern diagnostics listening on loopback'));
}).catch(() => { process.exitCode = 1; });
