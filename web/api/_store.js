// 저장소 도우미입니다. 이름이 _로 시작해서 Vercel이 함수로 만들지 않습니다.
// 비공개 Vercel Blob에 이렇게 둡니다(k = 읽기 열쇠, _key.js).
//   v1/<k>.json.gz   기록 사본 전체(PC가 올린 그대로). 본인 아이폰 링크와 관리자만 봅니다.
//   v1/s/<k>.json    요약(별명 · 오늘 · 이번 주 · 연속 · 최근 업적). 친구에게는 이것만 보입니다.
//   v1/f/<k>.json    친구 목록(친구들의 k). 서버 안에서만 쓰고, 밖으로는 fid만 내보냅니다.
//   v1/i/<code>.json 초대 코드(만든 사람의 k, 만료 시각). 한 번 쓰면 지웁니다.
import * as blob from '@vercel/blob';
import { createHash } from 'node:crypto';
import { readKey } from './_key.js';

// 저장소 함수들. 시험(test/server.test.mjs)은 이것을 메모리 저장소로 바꿔 끼웁니다.
export const store = { put: blob.put, get: blob.get, del: blob.del, list: blob.list };

export const paths = {
  data: k => `v1/${k}.json.gz`,
  sum: k => `v1/s/${k}.json`,
  friends: k => `v1/f/${k}.json`,
  invite: c => `v1/i/${c}.json`,
};
export const READ = /^[a-z2-7]{32}$/;
export const FID = /^[a-z2-7]{16}$/;

export const json = (status, obj) => new Response(JSON.stringify(obj), { status, headers: { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' } });
export const fail = (status, error) => json(status, { error });

// 쓰기 열쇠(PC만 앎) → 읽기 열쇠. 머리글이 없거나 모양이 틀리면 null입니다.
export function writerK(request) {
  const key = request.headers.get('x-minimini-key') || '';
  return key.length >= 32 && key.length <= 128 ? readKey(key) : null;
}

// 친구에게 보여 주는 이름표. 읽기 열쇠를 알려 주면 전체 기록을 볼 수 있으므로 밖으로는 이것만 씁니다.
export function fid(k) {
  const h = createHash('sha256').update('friend:' + k, 'utf8').digest();
  const B32 = 'abcdefghijklmnopqrstuvwxyz234567';
  let out = '', bits = 0, acc = 0;
  for (const b of h) { acc = ((acc << 8) | b) & 0xffff; bits += 8; while (bits >= 5 && out.length < 16) { out += B32[(acc >>> (bits - 5)) & 31]; bits -= 5; } if (out.length >= 16) break; }
  return out;
}

export async function readJson(path) {
  const r = await store.get(path, { access: 'private', useCache: false });
  if (!r || r.statusCode !== 200) return null;
  try { return JSON.parse(await new Response(r.stream).text()); } catch { return null; }
}

export async function writeJson(path, obj) {
  await store.put(path, JSON.stringify(obj), { access: 'private', addRandomSuffix: false, allowOverwrite: true, contentType: 'application/json' });
}

export async function remove(...list) {
  const p = list.filter(Boolean);
  if (p.length) { try { await store.del(p); } catch { } }
}

export async function friendsOf(k) {
  const f = await readJson(paths.friends(k));
  return Array.isArray(f) ? f.filter(x => READ.test(x)) : [];
}

export async function setFriends(k, list) {
  const uniq = [...new Set(list)].filter(x => x !== k);
  if (uniq.length) await writeJson(paths.friends(k), uniq);
  else await remove(paths.friends(k));
}
