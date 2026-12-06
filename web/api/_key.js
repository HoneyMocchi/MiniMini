// 쓰기 열쇠 → 읽기 열쇠(아이폰 링크의 k): sha256 앞 20바이트를 소문자 base32 32글자로. PC(pc/src/Phone.cs)와 같은 계산입니다.
// 이름이 _로 시작해서 Vercel이 함수로 만들지 않습니다.
import { createHash } from 'node:crypto';

const B32 = 'abcdefghijklmnopqrstuvwxyz234567';
export function readKey(key) {
  const h = createHash('sha256').update(key, 'utf8').digest().subarray(0, 20);
  let out = '', bits = 0, acc = 0;
  for (const b of h) { acc = ((acc << 8) | b) & 0xffff; bits += 8; while (bits >= 5) { out += B32[(acc >>> (bits - 5)) & 31]; bits -= 5; } }
  return out;
}
