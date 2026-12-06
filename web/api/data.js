// 아이폰에서 보기: PC가 올린 기록 사본을 받아 두고(PUT), 링크를 가진 사람에게 내줍니다(GET). 지우기는 DELETE입니다.
//
// 열쇠는 두 개입니다.
//   쓰기 열쇠(key): PC만 압니다. X-MiniMini-Key 머리글로 보냅니다.
//   읽기 열쇠(k):   sha256(key) 앞 20바이트를 base32로 쓴 32글자입니다(_key.js). 아이폰 링크(?k=)에 들어갑니다.
// 저장 이름이 읽기 열쇠라서 링크만으로는 쓰기 열쇠를 알 수 없고, 다른 쓰기 열쇠로 올리면 다른 이름에 저장되어 남의 기록을 덮지 못합니다.
// 저장: 비공개 Vercel Blob의 v1/<k>.json.gz (PC가 gzip으로 묶은 JSON 그대로). 주소로 바로 열 수 없고 이 함수만 읽습니다.
import { put, get, del } from '@vercel/blob';
import { gunzipSync } from 'node:zlib';
import { readKey } from './_key.js';

const MAX = 4 * 1024 * 1024;            // 올리는 묶음(gzip) 크기 한도. 10년치가 1MB 안팎입니다.
const READ = /^[a-z2-7]{32}$/;
const pathOf = k => `v1/${k}.json.gz`;
const text = (status, body) => new Response(body, { status, headers: { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' } });
function writerKey(request) {
  const key = request.headers.get('x-minimini-key') || '';
  return key.length >= 32 && key.length <= 128 ? key : null;
}

// 읽기: 풀지 않고 gzip 묶음 그대로 내줍니다(화면이 풉니다. 함수 응답 크기 한도 4.5MB 안쪽으로).
// 브라우저가 가진 것과 같으면(If-None-Match) 304로 끝냅니다.
export async function GET(request) {
  const k = new URL(request.url).searchParams.get('k') || '';
  if (!READ.test(k)) return text(400, 'k');
  const inm = request.headers.get('if-none-match') || undefined;
  const r = await get(pathOf(k), { access: 'private', useCache: false, ifNoneMatch: inm });
  if (!r) return text(404, 'none');
  const headers = { 'Cache-Control': 'private, no-cache', ETag: r.blob.etag };
  if (r.statusCode === 304) return new Response(null, { status: 304, headers });
  return new Response(r.stream, { headers: Object.assign({ 'Content-Type': 'application/octet-stream' }, headers) });
}

// 쓰기: gzip인지, 풀면 MiniMini 기록 모양인지 확인한 뒤 덮어씁니다.
export async function PUT(request) {
  const key = writerKey(request);
  if (!key) return text(401, 'key');
  const body = Buffer.from(await request.arrayBuffer());
  if (body.length > MAX) return text(413, 'too big');
  if (body.length < 18 || body[0] !== 0x1f || body[1] !== 0x8b) return text(400, 'gzip');
  let data;
  try { data = JSON.parse(gunzipSync(body, { maxOutputLength: 32 * 1024 * 1024 }).toString('utf8')); } catch { return text(400, 'json'); }
  if (!data || data.v !== 1 || !Array.isArray(data.beats) || !Array.isArray(data.goals)) return text(400, 'shape');
  const k = readKey(key);
  await put(pathOf(k), body, { access: 'private', addRandomSuffix: false, allowOverwrite: true, contentType: 'application/gzip' });
  return new Response(JSON.stringify({ k }), { headers: { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' } });
}

// 지우기: PC에서 "아이폰에서 보기"를 끄면 사본을 지웁니다. 그 링크는 더 열리지 않습니다.
export async function DELETE(request) {
  const key = writerKey(request);
  if (!key) return text(401, 'key');
  await del(pathOf(readKey(key)));
  return text(200, 'ok');
}
