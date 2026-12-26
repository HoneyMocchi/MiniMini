import { randomBytes } from 'node:crypto';
import { gzipSync, gunzipSync } from 'node:zlib';
import { readKey } from './_key.js';
import { store, paths, writerK, readJson, writeJson, json, fail } from './_store.js';
import { summarize, cleanNick } from './_summary.js';

const file = k => `sync/v1/device/${k}.gz`;
const ticket = id => `sync/v1/code/${id}`;
const phone = id => `sync/v1/phone/${id}`;
const token = () => readKey(randomBytes(32).toString('hex'));
const opts = { access: 'private', addRandomSuffix: false };
const seconds = () => Math.floor(Date.now() / 1000);

async function read(path) {
  const r = await store.get(path, { access: 'private', useCache: false });
  if (!r) return null;
  const bytes = await new Response(r.stream).arrayBuffer();
  return { value: JSON.parse(gunzipSync(Buffer.from(bytes))), etag: r.blob.etag };
}

// 원본 사본은 건드리지 않습니다. 같은 분은 초 단위 위치가 없으므로 합산하지 않습니다.
function merge(a, b) {
  const rows = new Map();
  for (const list of [a, b]) for (const row of list) {
    if (!Array.isArray(row)) throw Error('beat');
    const [m, s, n = 0] = row;
    if (!Number.isSafeInteger(m) || m <= 0 || !Number.isInteger(s) || s < 0 || s > 60 || !Number.isSafeInteger(n) || n < 0) throw Error('beat');
    const prev = rows.get(m);
    rows.set(m, prev ? [m, Math.max(s, prev[1]), Math.max(n, prev[2])] : [m, s, n]);
  }
  return [...rows.values()].sort((x, y) => x[0] - y[0]);
}

// 옷장도 합집합입니다. 같은 물건을 두 PC에서 샀으면 먼저 산 쪽만 남깁니다. 걸친 것은 마지막으로 올린 PC를 따릅니다.
function mergeCloset(a, b) {
  const owned = new Map();
  for (const c of [a, b]) for (const row of Array.isArray(c?.owned) ? c.owned.slice(0, 500) : []) {
    const [id, price, at] = Array.isArray(row) ? row : [];
    if (typeof id !== 'string' || !/^[a-z0-9-]{1,24}$/.test(id) || !Number.isSafeInteger(price) || price < 0 || !Number.isSafeInteger(at) || at < 0) continue;
    if (!owned.has(id) || at < owned.get(id)[2]) owned.set(id, [id, price, at]);
  }
  const wear = {};
  for (const slot of ['hat', 'face', 'neck', 'ink']) {
    const id = (b?.wear || a?.wear)?.[slot];
    if (id === null || (typeof id === 'string' && /^[a-z0-9-]{1,24}$/.test(id))) wear[slot] = id;
  }
  return { owned: [...owned.values()], wear };
}

// 같은 PC는 계정 또는 연결 정보 중 하나만 가집니다. 충돌 시 최신 사본에서 다시 병합합니다.
async function change(path, edit) {
  for (let i = 0; i < 5; i++) {
    const old = await read(path);
    const next = edit(old?.value);
    if (!next) return null;
    const body = gzipSync(JSON.stringify(next));
    if (body.length > 4 * 1024 * 1024) throw Error('capacity');
    if (old && !old.etag) throw Error('etag');
    try {
      await store.put(path, body, { ...opts, contentType: 'application/gzip', allowOverwrite: !!old, ifMatch: old?.etag });
      return next;
    } catch (e) {
      if (i === 4 || (old && !/Precondition|412/i.test(e.constructor.name + e.message))) throw e;
    }
  }
}

// 이전 PC 사본이 더 길거나 네트워크 재시도가 늦게 도착해도 이미 받은 분을 버리지 않습니다.
export function saveDevice(k, data) {
  return change(paths.data(k), old => ({
    ...(old?.at > data.at ? old : data),
    beats: merge(old?.beats || [], data.beats)
  }));
}

export async function account(k) {
  const entry = (await read(file(k)))?.value;
  if (!entry) return null;
  if (!entry.parent) return entry;
  const group = (await read(file(entry.parent)))?.value;
  return group?.devices?.[k]?.id === entry.id ? group : null;
}

export async function byPhone(key) {
  const owner = await readJson(phone(key));
  if (!owner) return null;
  const g = await account(owner);
  return g?.qr === key ? g : null;
}

function update(g, k, d) {
  const device = g.devices[k];
  if (!device) return null;
  device.at = Math.max(device.at, d.at);
  g.data.beats = merge(g.data.beats, d.beats);
  g.data.closet = mergeCloset(g.data.closet, d.closet);
  g.data.at = Math.max(seconds(), g.data.at + 1);
  g.summary = summarize(g.data);
  return g;
}

export async function ingest(k, d) {
  const g = await account(k);
  if (!g) return;
  await change(file(g.owner), x => {
    if (!x?.devices?.[k] || x.devices[k].id !== g.devices[k].id) return null;
    if (k === g.owner) {
      x.data.theme = d.theme;
      x.data.version = d.version;
    }
    return update(x, k, d);
  });
}

async function detach(g, k) {
  const qr = token();
  await writeJson(phone(qr), g.owner);
  const done = await change(file(g.owner), x => {
    if (!x?.devices?.[k] || x.devices[k].id !== g.devices[k].id) return null;
    delete x.devices[k];
    delete x.invite;
    x.qr = qr;
    return x;
  });
  if (done) {
    await store.del(file(k));
    await store.del(phone(g.qr));
  }
  return done;
}

export async function forget(k) {
  const g = await account(k);
  if (!g) return;
  if (g.owner !== k) return detach(g, k);
  await store.del([phone(g.qr), ...Object.keys(g.devices).map(file)]);
}

export async function POST(request) {
  const k = writerK(request);
  if (!k) return fail(401, 'key');
  let req;
  try { req = await request.json(); } catch { return fail(400, 'json'); }
  const action = req?.action;
  const g = await account(k);
  if (action === 'sync') {
    if (g && req.version === g.data.at && req.qr === g.qr && req.expires === (g.invite?.exp || 0)) return json(200, { same: true });
    if (!g) return json(200, { linked: false });
    const devices = Object.entries(g.devices).map(([key, d]) => ({
      id: d.id, name: d.name, at: d.at, here: key === k, main: key === g.owner
    }));
    const data = gzipSync(JSON.stringify({ linked: true, pending: !g.joined, expires: g.invite?.exp || 0, devices, qr: g.qr, main: k === g.owner, data: g.data }));
    if (data.length > 4 * 1024 * 1024) return fail(413, 'capacity');
    return new Response(data, { headers: { 'Content-Type': 'application/octet-stream', 'Cache-Control': 'no-store' } });
  }

  if (action === 'invite' || action === 'join') {
    const d = (await read(paths.data(k)))?.value;
    if (!d) return fail(409, 'upload');
    const device = { id: token(), name: cleanNick(req.name) || '내 PC', at: d.at };
    if (action === 'invite') {
      if (g && g.owner !== k) return fail(403, 'owner');
      if (g && Object.keys(g.devices).length >= 12) return fail(409, 'full');
      const code = token().slice(0, 16), id = readKey(code), exp = seconds() + 600;
      const qr = g?.qr || token();
      await writeJson(phone(qr), k);
      await store.put(ticket(id), JSON.stringify({ k, exp }), { ...opts, allowOverwrite: false, ttlDays: 1 });
      const saved = await change(file(k), x => {
        if (x?.parent && x.exp <= seconds()) x = null;
        if (x?.parent) return null;
        if (!x) {
          const { v, at, version, theme, nick, tzMin, goals, beats } = d, closet = mergeCloset(null, d.closet);
          x = { owner: k, qr, devices: { [k]: device }, data: { v, at, version, theme, nick, tzMin, goals, beats, closet }, summary: summarize(d) };
        }
        x.invite = { id, exp };
        return x;
      });
      return saved ? json(200, { code, exp }) : fail(409, 'linked');
    }

    const code = String(req.code || '').replace(/[-\s]/g, '').toLowerCase();
    if (!/^[a-z2-7]{16}$/.test(code)) return fail(400, 'code');
    const id = readKey(code), inv = await readJson(ticket(id));
    if (!inv || inv.exp <= seconds()) return fail(409, 'code');
    if (g || inv.k === k) return fail(409, 'linked');
    const owner = await account(inv.k);
    if (owner?.invite?.id !== id) return fail(409, 'code');
    // 연결 도중 서버가 종료되어 남은 임시 연결은 코드 만료 후 다시 쓸 수 있습니다.
    const link = await change(file(k), x => {
      if (x && (!x.parent || x.exp > seconds())) return null;
      return { parent: inv.k, id: device.id, exp: inv.exp };
    });
    if (!link) return fail(409, 'linked');
    let saved;
    try {
      saved = await change(file(inv.k), x => {
        if (x?.invite?.id !== id || x.invite.exp <= seconds()) return null;
        delete x.invite;
        x.joined = true;
        x.devices[k] = device;
        return update(x, k, d);
      });
    } finally {
      if (!saved && !(await account(k))) await store.del(file(k));
    }
    if (!saved) return fail(409, 'code');
    await store.del(ticket(id));
    return json(200, { ok: true });
  }

  if (!g) return fail(409, 'missing');
  if (action === 'cancel' && g.owner === k && !g.joined) {
    const done = await change(file(k), x => x?.joined || x?.parent ? null : { ...x, invite: null });
    if (!done) return fail(409, 'linked');
    await store.del([phone(done.qr), file(k)]);
    return json(200, { ok: true });
  }
  if (action === 'detach') {
    const other = Object.keys(g.devices).find(key => g.devices[key].id === req.id);
    if (!other || other === g.owner || (k !== g.owner && other !== k)) return fail(403, 'owner');
    return await detach(g, other) ? json(200, { ok: true }) : fail(409, 'missing');
  }
  if (action === 'nick' || action === 'goal') {
    const saved = await change(file(g.owner), x => {
      if (!x?.devices?.[k] || x.devices[k].id !== g.devices[k].id) return null;
      if (action === 'nick') {
        const nick = cleanNick(req.nick);
        if (!nick) return null;
        x.data.nick = nick;
      } else {
        const st = globalThis.MiniMiniStats.compute([], { tzMin: x.data.tzMin });
        const from = st.startOfDay(st.today + 1);
        x.data.goals = x.data.goals.filter(a => a.from < from);
        x.data.goals.push({ from, ...globalThis.MiniMiniAchievements.clampGoal(req) });
      }
      x.data.at = Math.max(seconds(), x.data.at + 1);
      x.summary = summarize(x.data);
      return x;
    });
    return saved ? json(200, { ok: true }) : fail(409, 'missing');
  }
  return fail(400, 'action');
}
