// 기록 공유: PC가 올린 기록 사본을 받아 두고(PUT), 본인 아이폰 링크와 관리자에게 내줍니다(GET). 지우기는 DELETE입니다.
//
// 열쇠는 두 개입니다.
//   쓰기 열쇠(key): PC만 압니다. X-MiniMini-Key 머리글로 보냅니다.
//   읽기 열쇠(k):   sha256(key) 앞 20바이트를 base32로 쓴 32글자입니다(_key.js). 아이폰 링크(?k=)에 들어갑니다.
// 저장 이름이 읽기 열쇠라서 링크만으로는 쓰기 열쇠를 알 수 없고, 다른 쓰기 열쇠로 올리면 다른 이름에 저장되어 남의 기록을 덮지 못합니다.
// 올릴 때 친구에게 보여 줄 요약(_summary.js)도 함께 만들어 둡니다. 저장 위치는 _store.js에 적었습니다.
import { byPhone, ingest, forget, saveDevice } from './account.js';
import { gzipSync, gunzipSync } from 'node:zlib';
import { store, paths, READ, writerK, writeJson, remove, friendsOf, setFriends, json } from './_store.js';
import { summarize } from './_summary.js';

const MAX = 4 * 1024 * 1024;            // 올리는 묶음(gzip) 크기 한도. 10년치가 1MB 안팎입니다.
const text = (status, body) => new Response(body, { status, headers: { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' } });

// 읽기: 풀지 않고 gzip 묶음 그대로 내줍니다(화면이 풉니다. 함수 응답 크기 한도 4.5MB 안쪽으로).
// 브라우저가 가진 것과 같으면(If-None-Match) 304로 끝냅니다.
export async function GET(request) {
  const k = new URL(request.url).searchParams.get('k') || '';
  if (!READ.test(k)) return text(400, 'k');
  const inm = request.headers.get('if-none-match') || undefined;
  const r = await store.get(paths.data(k), { access: 'private', useCache: false, ifNoneMatch: inm });
  if (!r) {
    const g = await byPhone(k);
    if (!g) return text(404, 'none');
    return new Response(gzipSync(JSON.stringify(g.data)), { headers: { 'Content-Type': 'application/octet-stream', 'Cache-Control': 'no-store' } });
  }
  const headers = { 'Cache-Control': 'private, no-cache', ETag: r.blob.etag };
  if (r.statusCode === 304) return new Response(null, { status: 304, headers });
  return new Response(r.stream, { headers: Object.assign({ 'Content-Type': 'application/octet-stream' }, headers) });
}

// 쓰기: gzip인지, 풀면 MiniMini 기록 모양인지 확인한 뒤 이전 분 기록과 합치고, 친구용 요약을 새로 만듭니다.
export async function PUT(request) {
  const k = writerK(request);
  if (!k) return text(401, 'key');
  const body = Buffer.from(await request.arrayBuffer());
  if (body.length > MAX) return text(413, 'too big');
  if (body.length < 18 || body[0] !== 0x1f || body[1] !== 0x8b) return text(400, 'gzip');
  let data;
  try { data = JSON.parse(gunzipSync(body, { maxOutputLength: 32 * 1024 * 1024 }).toString('utf8')); } catch { return text(400, 'json'); }
  if (!data || data.v !== 1 || !Array.isArray(data.beats) || !Array.isArray(data.goals)) return text(400, 'shape');
  try { data = await saveDevice(k, data); }
  catch (e) {
    if (e.message === 'capacity') return text(413, 'capacity');
    if (e.message === 'beat') return text(400, 'beat');
    throw e;
  }
  try { await writeJson(paths.sum(k), summarize(data)); }
  catch (e) { console.error('요약 실패', e); }   // 요약이 안 돼도 본인 기록 사본은 남깁니다
  await ingest(k, data);
  return json(200, { k });
}

// 지우기: PC에서 공유를 끄면 기록 사본 · 요약 · 친구 관계를 모두 지웁니다. 그 아이폰 링크도 더 열리지 않습니다.
export async function DELETE(request) {
  const k = writerK(request);
  if (!k) return text(401, 'key');
  await forget(k);
  for (const other of await friendsOf(k)) await setFriends(other, (await friendsOf(other)).filter(x => x !== k));
  await remove(paths.data(k), paths.sum(k), paths.friends(k));
  return text(200, 'ok');
}
