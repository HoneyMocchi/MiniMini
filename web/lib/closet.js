// 미니밍의 옷장입니다. 모은 점수로 파츠를 사서 슬롯마다 하나씩 걸칩니다.
// 모은 점수(레벨)는 줄지 않습니다. 지갑 = 모은 점수 - 산 물건 값의 합이고, 지갑 숫자는 어디에도 저장하지 않습니다.
// 값은 살 때 적어 두므로, 나중에 정가를 바꿔도 이미 산 사람의 지갑은 달라지지 않습니다.
(function (root) {
  'use strict';
  const SLOTS = [['hat', '모자'], ['face', '얼굴'], ['neck', '목'], ['ink', '잉크']];
  // 하루 2시간 그리면 1,500점 안팎입니다. 색 바꾸기는 하루 이틀, 왕관은 한 달쯤 걸립니다. level = 그 레벨부터 살 수 있습니다.
  const it = (slot, id, name, price, level, extra) => Object.assign({ slot, id, name, price, level: level || 1 }, extra);
  const ITEMS = [
    it('hat', 'none', '맨머리', 0), it('hat', 'beret', '코랄 베레', 0),
    it('hat', 'beret-mint', '민트 베레', 1500), it('hat', 'beret-sky', '하늘 베레', 1500), it('hat', 'beret-lilac', '라일락 베레', 1500),
    it('hat', 'party', '무지개 고깔', 4000), it('hat', 'beanie', '방울 털모자', 7000, 5), it('hat', 'straw', '밀짚모자', 9000, 6),
    it('hat', 'headphone', '작업용 헤드폰', 15000, 8), it('hat', 'flowers', '꽃 화관', 22000, 10), it('hat', 'crown', '황금 왕관', 45000, 15),
    it('face', 'glasses', '동그란 안경', 3000), it('face', 'shades', '노을 선글라스', 12000, 7),
    it('neck', 'bow', '물방울 리본', 3000), it('neck', 'scarf', '줄무늬 목도리', 8000, 5),
    it('ink', 'coral', '코랄', 0, 1, { color: '#ed615a' }), it('ink', 'sky', '하늘', 1000, 1, { color: '#3d9be0' }), it('ink', 'violet', '보라', 1000, 1, { color: '#8b6af0' }),
    it('ink', 'rainbow', '무지개', 18000, 9, { color: null }),
  ];
  const BY = new Map(ITEMS.map(i => [i.id, i]));
  const START = { hat: 'beret', face: null, neck: null, ink: 'coral' };
  // 그림이 놓이는 자리 [너비, 높이, 왼쪽, 위](640px 원화 기준). art/pack.py가 적습니다.
  const BOX = {"party": [174, 176, 238, 11], "straw": [404, 185, 118, 49], "beanie": [360, 200, 144, 47], "headphone": [490, 288, 75, 88], "flowers": [319, 131, 151, 121], "crown": [194, 143, 235, 35], "glasses": [348, 98, 146, 286], "shades": [348, 88, 146, 291], "bow": [140, 74, 250, 375], "scarf": [482, 159, 79, 364], "beret": [356, 224, 189, 56], "beret-mint": [356, 224, 189, 56], "beret-sky": [356, 224, 189, 56], "beret-lilac": [356, 224, 189, 56], "leaf1": [144, 120, 70, 98], "leaf2": [144, 119, 426, 98]};

  // 저장된 옷장(파일 · 서버에서 온 값)을 다듬습니다. 여러 PC의 옷장은 합집합이고, 같은 물건을 두 번 샀으면 먼저 산 쪽만 셉니다.
  function read(...sources) {
    const owned = new Map(), wear = Object.assign({}, START);
    for (const s of sources) for (const row of (s && Array.isArray(s.owned) ? s.owned : [])) {
      if (!Array.isArray(row)) continue;
      const [id, price, at] = row, old = owned.get(id);
      if (typeof id !== 'string' || !(price >= 0) || !(at >= 0)) continue;
      if (!old || at < old.at) owned.set(id, { price: Math.floor(price), at });
    }
    const w = (sources.find(s => s && s.wear && Object.keys(s.wear).length) || {}).wear || {};
    for (const [slot] of SLOTS) {
      const i = BY.get(w[slot]);
      if (w[slot] === null && START[slot] === null) wear[slot] = null;
      else if (i && i.slot === slot && has(owned, i.id)) wear[slot] = i.id;
    }
    return { owned, wear };
  }
  const has = (owned, id) => owned.has(id) || (BY.has(id) && BY.get(id).price === 0);
  const spent = owned => { let s = 0; for (const o of owned.values()) s += o.price; return s; };
  const wallet = (total, owned) => Math.max(0, Math.floor(total) - spent(owned));
  // 살 수 없는 까닭. 빈 문자열이면 살 수 있습니다.
  function blocked(id, total, level, owned) {
    const i = BY.get(id);
    if (!i) return 'none';
    if (has(owned, id)) return 'owned';
    if (level < i.level) return 'level';
    return wallet(total, owned) < i.price ? 'points' : '';
  }
  root.MiniMiniCloset = { SLOTS, ITEMS, BOX, START, item: id => BY.get(id) || null, read, has, spent, wallet, blocked };
})(globalThis);
