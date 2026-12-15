// 친구: 애플 피트니스처럼 초대 코드로 서로 맺은 사람끼리 요약만 봅니다. 공유를 끈 사람은 친구에게도 보이지 않습니다.
//   GET  (쓰기 열쇠 머리글, 또는 본인 아이폰의 ?k=)  → { me, friends: [요약 + fid] }
//   POST { action: 'invite' }                         → { code, exp }   한 번 쓰는 초대 코드(7일)
//   POST { action: 'accept', code }                   → { friend }      서로 친구가 됩니다
//   POST { action: 'remove', fid }                    → { ok }          양쪽에서 지웁니다
// POST는 PC(쓰기 열쇠)만 할 수 있습니다. 친구의 읽기 열쇠는 밖으로 내보내지 않고 fid로만 가리킵니다.
import { account, byPhone } from './account.js';
import { randomInt } from 'node:crypto';
import { paths, READ, writerK, fid, readJson, writeJson, remove, friendsOf, setFriends, json, fail } from './_store.js';

const MAX_FRIENDS = 50, INVITE_DAYS = 7;
const CODE_CHARS = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789';   // 헷갈리는 0 · O · 1 · I · L은 뺍니다
const CODE = /^[A-HJKMNP-Z2-9]{8}$/;
const normCode = s => String(s || '').toUpperCase().replace(/[^A-Z0-9]/g, '');

async function card(k) {
  const g = await account(k);
  if (g && g.owner !== k) return null;
  const s = g?.summary || await readJson(paths.sum(k));
  return s ? Object.assign({ fid: fid(k) }, s) : null;
}

export async function GET(request) {
  const q = new URL(request.url).searchParams.get('k') || '';
  const writer = writerK(request);
  const g = writer ? await account(writer) : READ.test(q) ? await byPhone(q) : null;
  const k = g?.owner || writer || (READ.test(q) ? q : null);
  if (!k) return fail(401, 'key');
  const me = await card(k);
  if (!me) return json(200, { on: false, friends: [] });
  const list = await friendsOf(k);
  const cards = (await Promise.all(list.map(card))).filter(Boolean);   // 공유를 끈 친구는 빠집니다
  return json(200, { on: true, me: { fid: me.fid, nick: me.nick }, friends: cards });
}

export async function POST(request) {
  const writer = writerK(request);
  const k = writer && ((await account(writer))?.owner || writer);
  if (!k) return fail(401, 'key');
  let req;
  try { req = await request.json(); } catch { return fail(400, 'json'); }
  if (!(await readJson(paths.sum(k)))) return fail(409, 'share off');   // 공유를 켜고 한 번 올린 뒤에 씁니다

  if (req.action === 'invite') {
    let code = '';
    for (let i = 0; i < 8; i++) code += CODE_CHARS[randomInt(CODE_CHARS.length)];
    const exp = Math.floor(Date.now() / 1000) + INVITE_DAYS * 86400;
    await writeJson(paths.invite(code), { k, exp });
    return json(200, { code, exp });
  }

  if (req.action === 'accept') {
    const code = normCode(req.code);
    if (!CODE.test(code)) return fail(400, 'code');
    const inv = await readJson(paths.invite(code));
    if (!inv || !READ.test(inv.k)) return fail(404, 'not found');
    if (inv.exp < Date.now() / 1000) { await remove(paths.invite(code)); return fail(404, 'expired'); }
    if (inv.k === k) return fail(400, 'self');
    const other = await card(inv.k);
    if (!other) { await remove(paths.invite(code)); return fail(404, 'gone'); }   // 초대한 사람이 공유를 껐습니다
    const mine = await friendsOf(k), theirs = await friendsOf(inv.k);
    if ((!mine.includes(inv.k) && mine.length >= MAX_FRIENDS) || (!theirs.includes(k) && theirs.length >= MAX_FRIENDS)) return fail(409, 'full');
    await setFriends(k, [...mine, inv.k]);
    await setFriends(inv.k, [...theirs, k]);
    await remove(paths.invite(code));
    return json(200, { friend: other });
  }

  if (req.action === 'remove') {
    const mine = await friendsOf(k);
    const other = mine.find(x => fid(x) === req.fid);
    if (!other) return fail(404, 'friend');
    await setFriends(k, mine.filter(x => x !== other));
    await setFriends(other, (await friendsOf(other)).filter(x => x !== k));
    return json(200, { ok: true });
  }

  return fail(400, 'action');
}
