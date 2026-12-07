// 서버 함수(api/*.js) 시험입니다. Vercel Blob 대신 메모리 저장소를 끼워서 공유 · 요약 · 친구 · 관리자를 돌려 봅니다.
import assert from 'node:assert/strict';
import test from 'node:test';
import { gzipSync } from 'node:zlib';
import { store } from '../api/_store.js';
import { readKey } from '../api/_key.js';
import * as data from '../api/data.js';
import * as friends from '../api/friends.js';
import * as admin from '../api/admin.js';

const mem = new Map();
store.put = async (path, body) => { mem.set(path, Buffer.from(body)); return { pathname: path }; };
store.get = async path => mem.has(path) ? { statusCode: 200, stream: new Response(mem.get(path)).body, blob: { etag: '"x"' } } : null;
store.del = async paths => { for (const p of [].concat(paths)) mem.delete(p); };
store.list = async ({ prefix }) => ({ blobs: [...mem.keys()].filter(p => p.startsWith(prefix)).map(pathname => ({ pathname })), hasMore: false });

const URL0 = 'https://x.test';
const req = (method, path, { key, body, headers } = {}) => new Request(URL0 + path, {
  method, body: body === undefined ? undefined : body instanceof Uint8Array ? body : JSON.stringify(body),
  headers: Object.assign({}, key ? { 'X-MiniMini-Key': key } : {}, headers || {}),
});
const now = Math.floor(Date.now() / 60000);
const upload = (key, nick, beats) => data.PUT(req('PUT', '/api/data', { key, body: gzipSync(JSON.stringify({
  v: 1, at: Math.floor(Date.now() / 1000), version: '0.3.2', nick, tzMin: 540, goals: [], beats,
})) }));
const KA = 'a'.repeat(43), KB = 'b'.repeat(43), KC = 'c'.repeat(43);

test('올리면 요약이 생기고, 요약에는 시간표가 없음', async () => {
  const r = await upload(KA, '  하나\u0000<b>  ', [[now - 3, 60, 4], [now - 2, 60, 2], [now - 1, 30, 1]]);
  assert.equal(r.status, 200);
  const s = JSON.parse(mem.get(`v1/s/${readKey(KA)}.json`));
  assert.equal(s.nick, '하나b');
  assert.equal(s.day.sec, 150);
  assert.ok(s.day.end > Date.now() / 1000 && s.week.end >= s.day.end);
  assert.ok(!('beats' in s) && !JSON.stringify(s).includes(String(now - 3)), '분 단위 기록이 요약에 들어가면 안 됨');
});

test('친구: 초대 → 수락 → 서로 보임, 읽기 열쇠는 밖으로 안 나감', async () => {
  await upload(KB, '둘', [[now - 1, 60, 1]]);
  const inv = await (await friends.POST(req('POST', '/api/friends', { key: KA, body: { action: 'invite' } }))).json();
  assert.match(inv.code, /^[A-HJKMNP-Z2-9]{8}$/);
  const self = await friends.POST(req('POST', '/api/friends', { key: KA, body: { action: 'accept', code: inv.code } }));
  assert.equal(self.status, 400, '자기 코드는 안 됨');
  const ok = await friends.POST(req('POST', '/api/friends', { key: KB, body: { action: 'accept', code: inv.code.slice(0, 4) + '-' + inv.code.slice(4).toLowerCase() } }));
  assert.equal(ok.status, 200);
  const again = await friends.POST(req('POST', '/api/friends', { key: KC, body: { action: 'accept', code: inv.code } }));
  assert.equal(again.status, 409, '공유 안 한 사람은 못 씀');
  const a = await (await friends.GET(req('GET', '/api/friends', { key: KA }))).json();
  assert.deepEqual(a.friends.map(f => f.nick), ['둘']);
  const b = await (await friends.GET(req('GET', `/api/friends?k=${readKey(KB)}`))).json();   // 아이폰(읽기 열쇠)
  assert.deepEqual(b.friends.map(f => f.nick), ['하나b']);
  const raw = JSON.stringify(a) + JSON.stringify(b);
  assert.ok(!raw.includes(readKey(KA)) && !raw.includes(readKey(KB)), '읽기 열쇠가 응답에 있으면 안 됨');
  await upload(KC, '셋', []);
  const used = await friends.POST(req('POST', '/api/friends', { key: KC, body: { action: 'accept', code: inv.code } }));
  assert.equal(used.status, 404, '한 번 쓴 코드는 끝');
});

test('친구 끊기 · 공유 끄기는 양쪽에서 지움', async () => {
  const inv = await (await friends.POST(req('POST', '/api/friends', { key: KC, body: { action: 'invite' } }))).json();
  await friends.POST(req('POST', '/api/friends', { key: KA, body: { action: 'accept', code: inv.code } }));
  let a = await (await friends.GET(req('GET', '/api/friends', { key: KA }))).json();
  assert.equal(a.friends.length, 2);
  const c = a.friends.find(f => f.nick === '셋');
  assert.equal((await friends.POST(req('POST', '/api/friends', { key: KA, body: { action: 'remove', fid: c.fid } }))).status, 200);
  const cv = await (await friends.GET(req('GET', '/api/friends', { key: KC }))).json();
  assert.equal(cv.friends.length, 0);
  assert.equal((await data.DELETE(req('DELETE', '/api/data', { key: KB }))).status, 200);
  a = await (await friends.GET(req('GET', '/api/friends', { key: KA }))).json();
  assert.equal(a.friends.length, 0, '공유를 끈 친구는 사라짐');
  assert.ok(![...mem.keys()].some(p => p.includes(readKey(KB))), '끈 사람의 저장물이 남으면 안 됨');
});

test('관리자: 토큰이 맞을 때만 목록', async () => {
  delete process.env.ADMIN_TOKEN;
  assert.equal((await admin.GET(req('GET', '/api/admin'))).status, 503);
  process.env.ADMIN_TOKEN = 'secret-token';
  assert.equal((await admin.GET(req('GET', '/api/admin', { headers: { 'X-MiniMini-Admin': 'nope' } }))).status, 401);
  const r = await (await admin.GET(req('GET', '/api/admin', { headers: { 'X-MiniMini-Admin': 'secret-token' } }))).json();
  assert.deepEqual(r.users.map(u => u.nick).sort(), ['셋', '하나b']);
  assert.ok(r.users.every(u => /^[a-z2-7]{32}$/.test(u.k)));
});
