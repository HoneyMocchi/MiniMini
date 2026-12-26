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
const etag = path => createHash('sha256').update(mem.get(path)).digest('hex');
store.put = async (path, body, options) => {
  if (options.ifMatch && (!mem.has(path) || etag(path) !== options.ifMatch)) throw Error('412');
  if (!options.allowOverwrite && mem.has(path)) throw Error('exists');
  mem.set(path, Buffer.from(body)); return { pathname: path }; };
store.get = async path => mem.has(path) ? { statusCode: 200, stream: new Response(mem.get(path)).body, blob: { etag: etag(path) } } : null;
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
import { POST as accountPost } from '../api/account.js';
import { gunzipSync } from 'node:zlib';
import { createHash } from 'node:crypto';

const act = (key, action, extra = {}) => accountPost(req('POST', '/api/account', { key, body: { action, ...extra } }));
const unpack = async response => JSON.parse(gunzipSync(Buffer.from(await response.arrayBuffer())));
const sync = async key => unpack(await act(key, 'sync'));
const readPhone = k => data.GET(req('GET', '/api/data?k=' + k));

test('여러 PC: 원본 보존, 한 번만 연결, 동시 업로드, QR 격리, 해제', async () => {
  mem.clear();
  const left = [[now-5, 15, 3], [now-3, 40, 1]], right = [[now-4, 60, 9], [now-3, 20, 7]];
  await upload(KA, '기준', left);
  await upload(KB, '둘', right);
  await upload(KC, '셋', []);
  assert.equal((await act(readKey(KA), 'invite')).status, 409);
  const { code } = await (await act(KA, 'invite', { name: '집' })).json();
  assert.equal((await act(KB, 'join', { code, name: '회사' })).status, 200);
  assert.equal((await act(KC, 'join', { code })).status, 409);
  const a = await sync(KA), b = await sync(KB);
  assert.deepEqual(a.data, b.data);
  assert.equal(b.devices.find(d => d.here).name, '회사');
  assert.deepEqual(b.data.beats, [left[0], right[0], [now-3,40,7]]);
  assert.deepEqual((await unpack(await readPhone(readKey(KA)))).beats, left);
  assert.deepEqual((await unpack(await readPhone(readKey(KB)))).beats, right);
  assert.deepEqual(await unpack(await readPhone(a.qr)), a.data);
  assert.equal((await act(KB, 'invite')).status, 403);
  await Promise.all([upload(KA, '기준', [...left, [now-2, 35, 1]]), upload(KB, '둘', [...right, [now-1, 40, 2]])]);
  await upload(KB, '둘', right);
  assert.equal((await sync(KA)).data.beats.length, 5);
  await act(KB, 'nick', { nick: '우리' });
  await act(KA, 'goal', { daily: 180, weekly: 4 });
  assert.equal((await sync(KB)).data.goals.at(-1).daily, 180);
  const invite = await (await friends.POST(req('POST', '/api/friends', { key: KB, body: { action: 'invite' } }))).json();
  await friends.POST(req('POST', '/api/friends', { key: KC, body: { action: 'accept', code: invite.code } }));
  const cards = await (await friends.GET(req('GET', '/api/friends', { key: KC }))).json();
  assert.equal(cards.friends[0].nick, '우리');
  assert.equal(cards.friends[0].total, 190);
  assert.ok(!JSON.stringify(cards).includes(a.qr));
  assert.equal((await act(KA, 'detach', { id: b.devices.find(d => d.here).id })).status, 200);
  assert.equal((await readPhone(a.qr)).status, 404);
  assert.equal((await (await act(KB, 'sync')).json()).linked, false);
  await upload(KB, '둘', [[now, 60, 0]]);
  assert.equal((await sync(KA)).data.beats.length, 5);
  await data.DELETE(req('DELETE', '/api/data', { key: KA }));
  assert.equal((await readPhone(readKey(KB))).status, 200);
});

test('다른 두 PC가 같은 코드를 동시에 써도 하나만 연결', async () => {
  mem.clear();
  for (const key of [KA,KB,KC]) await upload(key, '기기', [[now, 30, 1]]);
  const { code } = await (await act(KA, 'invite')).json();
  const rs = await Promise.all([KB, KC].map(k => act(k, 'join', { code })));
  assert.deepEqual(rs.map(r => r.status).sort(), [200, 409]);
  assert.equal((await sync(KA)).devices.length, 2);
  assert.equal((await sync(KA)).data.beats.length, 1);
});

test('옷장: 두 PC에서 산 것이 합쳐지고, 같은 물건은 먼저 산 쪽만 남음', async () => {
  mem.clear();
  const put = (key, closet) => data.PUT(req('PUT', '/api/data', { key, body: gzipSync(JSON.stringify({
    v: 1, at: 1, version: '0.6.0', nick: '집', tzMin: 540, goals: [], beats: [[now, 30, 1]], closet })) }));
  await put(KA, { owned: [['party', 4000, 200], ['BAD<b>', 1, 1], ['bow', -5, 1], 'x'], wear: { hat: 'party', face: null, neck: '<i>' } });
  await put(KB, { owned: [['party', 4000, 100], ['bow', 3000, 300]], wear: { hat: 'beret' } });
  await upload(KC, '옛 버전', []);
  const { code } = await (await act(KA, 'invite')).json();
  await act(KB, 'join', { code });
  const { closet } = (await sync(KA)).data;
  assert.deepEqual(closet.owned.sort(), [['bow', 3000, 300], ['party', 4000, 100]]);
  assert.ok(!JSON.stringify(closet).includes('<'));
  await upload(KA, '집', [[now, 30, 1]]);   // 옷장을 모르는 옛 버전이 올려도 산 것은 남습니다
  assert.equal((await sync(KB)).data.closet.owned.length, 2);
});

test('오래된 사본, 잘못된 사본, 동시 재전송으로 기존 분을 잃지 않음', async () => {
  mem.clear();
  await upload(KA, '집', [[now-5, 42, 5]]);
  await Promise.all([upload(KA, '집', [[now-4, 24, 2]]), upload(KA, '집', [[now-3, 25, 3]])]);
  await upload(KA, '집', []);
  assert.equal((await upload(KA, '집', [[now, 61, 0]])).status, 400);
  const d = await unpack(await readPhone(readKey(KA)));
  assert.deepEqual(d.beats, [[now-5,42,5],[now-4,24,2],[now-3,25,3]]);
  await act(KA, 'invite');
  assert.deepEqual((await sync(KA)).data.beats, d.beats);
});

test('코드 재발급과 만료, 준비 취소는 기기 원본을 삭제하지 않음', async () => {
  mem.clear();
  await upload(KA, '집', [[now, 11, 3]]);
  await upload(KB, '회사', [[now, 22, 1]]);
  const first = await (await act(KA, 'invite')).json();
  const second = await (await act(KA, 'invite')).json();
  assert.equal((await act(KB, 'join', first)).status, 409);
  const realNow = Date.now;
  try {
    Date.now = () => realNow() + 601000;
    assert.equal((await act(KB, 'join', second)).status, 409);
  } finally { Date.now = realNow; }
  const { qr } = await sync(KA);
  assert.equal((await act(KA, 'cancel')).status, 200);
  assert.equal((await readPhone(qr)).status, 404);
  assert.deepEqual((await unpack(await readPhone(readKey(KA)))).beats, [[now,11,3]]);
  assert.deepEqual((await unpack(await readPhone(readKey(KB)))).beats, [[now,22,1]]);
});
