// 관리자: 공유를 켠 사람 목록과 요약을 봅니다. 각 사람의 전체 기록은 목록의 k로 /?k=를 열어 봅니다.
// Vercel 환경 변수 ADMIN_TOKEN과 같은 값을 X-MiniMini-Admin 머리글로 보내야 합니다. 없으면 관리자 기능은 꺼져 있습니다.
import { timingSafeEqual, createHash } from 'node:crypto';
import { store, readJson, friendsOf, json, fail } from './_store.js';

const digest = s => createHash('sha256').update(String(s), 'utf8').digest();

export async function GET(request) {
  const token = process.env.ADMIN_TOKEN;
  if (!token) return fail(503, 'admin off');
  if (!timingSafeEqual(digest(request.headers.get('x-minimini-admin') || ''), digest(token))) return fail(401, 'admin');
  const keys = [];
  let cursor;
  do {
    const r = await store.list({ prefix: 'v1/s/', cursor, limit: 1000 });
    for (const b of r.blobs) { const m = /^v1\/s\/([a-z2-7]{32})\.json$/.exec(b.pathname); if (m) keys.push(m[1]); }
    cursor = r.hasMore ? r.cursor : undefined;
  } while (cursor);
  const users = await Promise.all(keys.map(async k => {
    const s = await readJson(`v1/s/${k}.json`);
    if (!s) return null;
    return { k, nick: s.nick, at: s.at, version: s.version, day: s.day, week: s.week, streak: s.streak, level: s.level, total: s.total, friends: (await friendsOf(k)).length };
  }));
  return json(200, { users: users.filter(Boolean).sort((a, b) => b.at - a.at) });
}
