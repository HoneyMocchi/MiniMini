// 아이폰 화면 미리보기입니다. 배포하지 않고 이 PC에서만, 아이폰 크기의 창 하나로 엽니다: npm run phone
// 이미 열려 있으면 아무것도 하지 않고, 창을 닫으면 서버도 함께 끝납니다.
// 기록은 켜져 있는 MiniMini의 것을 쓰고, 그린 기록이 아직 없으면 예시를 보여 줍니다.
import http from 'node:http';
import { createReadStream, existsSync, readFileSync } from 'node:fs';
import { spawn } from 'node:child_process';
import { gzipSync } from 'node:zlib';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const web = path.normalize(fileURLToPath(new URL('../', import.meta.url))), PORT = 47300;
await import('../lib/mock.js');
const TYPE = { '.js': 'text/javascript; charset=utf-8', '.webp': 'image/webp', '.png': 'image/png', '.webmanifest': 'application/manifest+json' };
const headers = JSON.parse(readFileSync(web + 'vercel.json', 'utf8')).headers[0].headers;   // 실제 서버와 같은 보안 머리글
const example = () => ({
  theme: 'peach', tzMin: 540, goals: [{ from: 0, daily: 360, weekly: 5, monthly: 0, yearly: 0 }],
  beats: globalThis.MiniMiniMock.worker({ endUtcMs: Date.now(), tzMin: 540 }).sort((a, b) => a.m - b.m).map(b => [b.m, b.s, b.k]),
});

async function data() {
  let s = {};
  try { s = await (await fetch('http://127.0.0.1:47215/api/state', { signal: AbortSignal.timeout(2000) })).json(); } catch { }
  const own = s.beats?.length ? { theme: s.theme, tzMin: s.tzMin, goals: s.goals, beats: s.beats } : { ...example(), theme: s.theme || 'peach' };
  return gzipSync(JSON.stringify({ v: 1, at: Math.floor(Date.now() / 1000), version: s.version || '', closet: s.closet, ...own }));
}

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url, 'http://x');
  for (const h of headers) res.setHeader(h.key, h.value);
  res.setHeader('cache-control', 'no-store');
  if (url.pathname === '/api/data') return res.end(await data());
  if (url.pathname === '/api/friends') return res.end('{"on":true,"me":{"fid":"aaaaaaaaaaaaaaaa","nick":"나"},"friends":[]}');
  if (url.pathname === '/') {
    res.setHeader('content-type', 'text/html; charset=utf-8');
    return res.end(readFileSync(web + 'app.html', 'utf8').replace(/<title>[^<]*/, '<title>MiniMini 아이폰'));
  }
  const file = path.join(web, decodeURIComponent(url.pathname)), type = TYPE[path.extname(file)];
  if (!file.startsWith(web) || !type || !existsSync(file)) { res.statusCode = 404; return res.end(); }
  res.setHeader('content-type', type);
  createReadStream(file).pipe(res);
});
server.on('error', e => { console.log(e.code === 'EADDRINUSE' ? '이미 열려 있습니다' : e.message); process.exit(e.code === 'EADDRINUSE' ? 0 : 1); });
server.listen(PORT, '127.0.0.1', () => {
  // 주소가 127.0.0.1이면 PC 화면이 되므로 phone.localhost로 엽니다(이 PC를 가리키는 이름입니다).
  const edge = [process.env['ProgramFiles(x86)'], process.env.ProgramFiles].map(d => d + '\\Microsoft\\Edge\\Application\\msedge.exe').find(existsSync);
  const win = spawn(edge, [`--app=http://phone.localhost:${PORT}/?k=${'a'.repeat(32)}`, '--user-data-dir=' + path.join(tmpdir(), 'minimini-phone'),
    '--window-size=410,880', '--no-first-run', '--no-default-browser-check', '--disable-sync', '--disable-extensions', '--disable-component-update', '--disable-background-networking'], { stdio: 'ignore' });
  win.on('exit', () => process.exit(0));
});
