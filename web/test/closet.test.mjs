import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import '../lib/closet.js';
const C = globalThis.MiniMiniCloset;

test('옷장: 지갑은 모은 점수에서 산 값을 뺀 것이고, 산 때의 값을 씀', () => {
  const c = C.read({ owned: [['party', 100, 5]], wear: { hat: 'party' } });
  assert.equal(C.wallet(1000, c.owned), 900);
  assert.equal(c.wear.hat, 'party');
  assert.equal(C.wallet(50, c.owned), 0, '모자라도 음수가 되지 않음');
});
test('옷장: 갖지 않은 옷 · 다른 슬롯 · 모르는 이름은 걸치지 않음', () => {
  assert.deepEqual(C.read({ owned: [], wear: { hat: 'crown', face: 'bow', neck: 'x', ink: 'rainbow' } }).wear, C.START);
  assert.equal(C.read({ owned: [], wear: { hat: 'none' } }).wear.hat, 'none', '맨머리는 처음부터');
  assert.deepEqual(C.read(null, undefined, { owned: 'x', wear: 3 }).wear, C.START);
});
test('옷장: 두 PC에서 산 것은 합치고 같은 물건은 한 번만 셈', () => {
  const c = C.read({ owned: [['bow', 3000, 20]], wear: { neck: 'bow' } }, { owned: [['bow', 2000, 10], ['party', 4000, 30]], wear: { hat: 'party' } });
  assert.equal(C.spent(c.owned), 6000);
  assert.equal(c.wear.neck, 'bow'); assert.equal(c.wear.hat, 'beret', '걸친 것은 이 PC 기준');
});
test('옷장: 레벨 · 점수 · 이미 가진 것', () => {
  const none = new Map();
  assert.equal(C.blocked('crown', 1e6, 14, none), 'level');
  assert.equal(C.blocked('crown', 100, 15, none), 'points');
  assert.equal(C.blocked('crown', 45000, 15, none), '');
  assert.equal(C.blocked('beret', 0, 1, none), 'owned');
});
test('옷장: 잉크를 뺀 모든 파츠에 그림과 자리가 있음', () => {
  for (const i of C.ITEMS) {
    if (i.slot === 'ink' || i.id === 'none') continue;
    assert.equal(C.BOX[i.id]?.length, 4, i.id);
    for (const k of ['day', 'night', 'field']) assert.ok(fs.existsSync(new URL(`../poses/closet/${i.id}-${k}.webp`, import.meta.url)), i.id + ' ' + k);
  }
});
