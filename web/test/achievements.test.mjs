// 업적 · 목표 · 포인트 판정과 배지 그리기 시험입니다. node test/achievements.test.mjs
import assert from 'node:assert/strict';
import '../lib/achievements.js';
import '../lib/badge.js';
import '../lib/mock.js';

const A = globalThis.MiniMiniAchievements, B = globalThis.MiniMiniBadge, M = globalThis.MiniMiniMock;
const TZ = A.OPT.tzMin;
let failed = 0, passed = 0;
function test(name, fn) {
  try { fn(); passed++; console.log('통과  ' + name); }
  catch (e) { failed++; console.log('실패  ' + name + '\n      ' + e.message); }
}

// 현지 날짜 · 시각을 원장의 분으로
const minute = (date, time = '00:00') => {
  const [y, mo, d] = date.split('-').map(Number), [h, mi] = time.split(':').map(Number);
  return Date.UTC(y, mo - 1, d, h, mi) / 60000 - TZ;
};
// 현지 날짜 · 시각부터 minutes분 동안 그린 기록
const at = (date, time, minutes, s = 60, k = 5) => Array.from({ length: minutes }, (_, i) => ({ m: minute(date, time) + i, s, k }));
const days = (from, count, time, minutes) => {
  const out = [], base = minute(from) + TZ;
  for (let i = 0; i < count; i++) out.push(...at(new Date((base + i * 1440) * 60000).toISOString().slice(0, 10), time, minutes));
  return out;
};
// 하루 2시간 · 주 5일 목표로 둡니다(기본값은 따로 시험)
const ev = (...parts) => A.evaluate(parts.flat(), { goals: [{ from: 0, daily: 120, weekly: 5 }] });
const evg = (goals, ...parts) => A.evaluate(parts.flat(), { goals });
const n = (r, id) => (r.earned.get(id) || { n: 0 }).n;
const has = (r, id) => r.earned.has(id);
const dayStart = date => minute(date, '04:00');

// ── 업적 ──
test('60분 한 번: 첫 획 · 첫 한 시간 · 몰입 25 · 60 · 누적 1시간', () => {
  const r = ev(at('2026-03-02', '10:00', 60));
  for (const id of ['first_stroke', 'first_hour', 'focus_25', 'focus_60', 'hours_1']) assert.ok(has(r, id), id);
  for (const id of ['first_ring', 'focus_90', 'hours_10']) assert.ok(!has(r, id), id);
});

test('하루 목표(기본 120분)를 넘기면 첫 링, 240분이면 두 배', () => {
  assert.ok(has(ev(at('2026-03-02', '10:00', 130)), 'first_ring'));
  assert.ok(!has(ev(at('2026-03-02', '10:00', 119)), 'first_ring'));
  const r = ev(at('2026-03-02', '10:00', 240));
  assert.ok(has(r, 'ring_double') && has(r, 'focus_120') && !has(r, 'ring_triple'));
});

test('1분 비면 같은 몰입, 2분 비면 끊김', () => {
  assert.ok(has(ev(at('2026-03-02', '10:00', 20), at('2026-03-02', '10:21', 20)), 'focus_25'));
  assert.ok(!has(ev(at('2026-03-02', '10:00', 20), at('2026-03-02', '10:22', 20)), 'focus_25'));
});

test('7일 넘게 쉬고 돌아오면 다시 펜을', () => {
  assert.equal(n(ev(at('2026-03-02', '10:00', 30), at('2026-03-10', '10:00', 30)), 'comeback'), 1);
  assert.equal(n(ev(at('2026-03-02', '10:00', 30), at('2026-03-09', '10:00', 30)), 'comeback'), 0);
});

test('주 5일(하루 15분 이상)이면 첫 주, 다음 주도 채우면 2주 연속', () => {
  const r = ev(days('2026-03-02', 5, '10:00', 20), days('2026-03-09', 5, '10:00', 20));
  assert.ok(has(r, 'first_week') && has(r, 'streak_2') && !has(r, 'perfect_week'));
  assert.ok(!has(ev(days('2026-03-02', 5, '10:00', 14)), 'first_week'));
  assert.ok(!has(ev(days('2026-03-02', 5, '10:00', 20), days('2026-03-16', 5, '10:00', 20)), 'streak_2'), '한 주 건너뛰면 끊김');
  assert.ok(has(ev(days('2026-03-02', 7, '10:00', 20)), 'perfect_week'));
});

test('개인 기록은 처음 14일이 지난 뒤부터', () => {
  assert.ok(!has(ev(at('2026-03-01', '10:00', 30), at('2026-03-05', '10:00', 90)), 'rec_day'));
  assert.equal(n(ev(days('2026-03-01', 15, '10:00', 30), at('2026-03-20', '10:00', 60)), 'rec_day'), 1);
});

test('시간대: 올빼미 · 새벽 작가 · 점심 스케치 · 주말 화가', () => {
  assert.ok(has(ev(at('2026-03-03', '01:00', 30)), 'night_owl'));
  assert.ok(!has(ev(at('2026-03-03', '01:00', 29)), 'night_owl'));
  assert.ok(has(ev(at('2026-03-03', '05:30', 30)), 'early_bird'));
  assert.ok(has(ev(at('2026-03-03', '12:10', 20)), 'lunch_sketch'));
  assert.ok(has(ev(at('2026-03-07', '10:00', 60), at('2026-03-08', '10:00', 60)), 'weekend'));
  assert.ok(!has(ev(at('2026-03-07', '10:00', 60), at('2026-03-08', '10:00', 50)), 'weekend'));
});

test('한 번뿐인 업적은 한 번, 되풀이 업적은 셈', () => {
  const r = ev(at('2026-03-02', '10:00', 240), at('2026-03-03', '10:00', 240));
  assert.equal(n(r, 'first_hour'), 1);
  assert.equal(n(r, 'ring_double'), 2);
});

// ── 겹쳐 얻기 · 끝없는 단계 ──
test('단계: ×5 · ×10 · ×25 · ×50 · ×100 · ×250 … 끝없이', () => {
  assert.deepEqual([0, 1, 2, 3, 4, 5, 6, 7, 8, 9].map(A.stackAt), [1, 5, 10, 25, 50, 100, 250, 500, 1000, 2500]);
  assert.deepEqual([1, 4, 5, 9, 10, 24, 25, 999, 1000].map(A.stackOf), [0, 0, 1, 1, 2, 2, 3, 7, 8]);
});

test('몰입은 몰입할 때마다, 되풀이 점수는 처음의 1/5', () => {
  const r = ev(at('2026-03-02', '10:00', 30), at('2026-03-02', '14:00', 30), at('2026-03-03', '10:00', 30));
  assert.equal(n(r, 'focus_25'), 3);
  const pts = r.points.log.filter(l => l.why === 'focus_25').map(l => l.pts);
  assert.deepEqual(pts, [50, 10, 10]);
});

test('다섯 번째에 단계가 오르고 보너스(처음 점수 × 단계)', () => {
  const r = ev(days('2026-03-02', 5, '10:00', 240));
  const e = r.earned.get('ring_double');
  assert.equal(e.n, 5);
  assert.equal(e.stack, 1);
  assert.equal(r.events.filter(x => x.id === 'ring_double' && x.stack).length, 1);
  assert.deepEqual(r.points.log.filter(l => l.why === 'stack:ring_double').map(l => l.pts), [100]);
  assert.equal(ev(days('2026-03-02', 4, '10:00', 240)).earned.get('ring_double').stack, 0);
});

test('주 연속은 끊겼다가 다시 쌓아도 또 얻음', () => {
  const r = ev(days('2026-03-02', 5, '10:00', 20), days('2026-03-09', 5, '10:00', 20), days('2026-03-23', 5, '10:00', 20), days('2026-03-30', 5, '10:00', 20));
  assert.equal(n(r, 'streak_2'), 2);
  assert.equal(n(r, 'first_week'), 1, '처음 업적은 한 번');
});

test('단계 업적은 정해 둔 끝 뒤로도 이어짐', () => {
  const H = A.LADDER.hours, D = A.LADDER.days, S = A.LADDER.streak, K = A.LADDER.strokes;
  assert.deepEqual(H.crossed(3500, 4000), [4000]);
  assert.deepEqual(H.crossed(2999, 12000), [3000, 4000, 5000, 6000, 7000, 8000, 9000, 10000, 11000, 12000]);
  assert.equal(H.def(5000), A.LIST.find(d => d.id === 'hours_5000'), '정해 둔 단계는 그대로');
  assert.equal(H.def(11000).name, '1.1만 시간');
  assert.deepEqual(D.crossed(0, 1000), [30, 100, 250, 365, 500, 750, 1000]);
  assert.equal(D.next(1000), 1250);
  assert.equal(S.next(104), 156);
  assert.equal(S.def(156).name, '3년 내내');
  assert.ok(S.def(156).rep);
  assert.equal(K.def(3000000).name, '획 300만');
  assert.deepEqual(A.LADDER.ring.crossed(6, 7), [7]);
});

test('업적 목록은 얻은 단계와 바로 다음 단계까지 보여 줌', () => {
  const ids = r => A.catalog(2026, r).find(g => g[0] === 'hours')[2].map(d => d.id);
  assert.equal(ids(null).at(-1), 'hours_10000');
  assert.ok(!ids(null).includes('hours_4000'));
  const fake = { earned: new Map([['hours_3000', {}]]), defs: new Map() };
  assert.ok(ids(fake).includes('hours_4000'));
  const days = r => A.catalog(2026, r).find(g => g[0] === 'streak')[2].map(d => d.id);
  assert.ok(!days(null).includes('days_250'), '아무것도 없으면 정해 둔 단계만');
  const d = days({ earned: new Map([['days_100', {}]]), defs: new Map() });
  assert.ok(d.includes('days_250') && !d.includes('days_500'), d.join(','));
});

test('달 배지는 2025년 12월 · 처음 그린 달부터만 목록에 나옴', () => {
  const months = (y, r, opt) => A.catalog(y, r, opt).find(g => g[0] === 'monthly')[2].filter(d => d.id.startsWith('month_')).map(d => d.id);
  assert.deepEqual(months(2025, null), ['month_2025_12'], '2025년은 12월만');
  assert.equal(months(2026, null).length, 12);
  assert.deepEqual(months(2026, null, { fromMonth: 2026 * 12 + 11 }), ['month_2026_12'], '12월에 시작했으면 그해는 12월만');
  const r = ev(days('2026-03-02', 3, '10:00', 120));
  assert.equal(r.summary.firstMonth, 2026 * 12 + 2);
  assert.equal(months(2026, r, { fromMonth: r.summary.firstMonth })[0], 'month_2026_03');
  const fake = { earned: new Map([['month_2026_01', {}]]), defs: new Map() };
  assert.ok(months(2026, fake, { fromMonth: 2026 * 12 + 5 }).includes('month_2026_01'), '얻은 달 배지는 언제나 보임');
});

test('월간 챌린지 세 번이면 챌린지 3번', () => {
  const r = evg([{ from: 0, monthly: 5 }], days('2026-03-02', 3, '10:00', 120), days('2026-04-06', 3, '10:00', 120), days('2026-05-04', 3, '10:00', 120));
  assert.ok(has(r, 'month_2026_03') && has(r, 'month_2026_05'));
  assert.ok(has(r, 'challenge_3') && !has(r, 'challenge_6'));
});

test('같은 분이 두 번 들어와도 한 번만 셈', () => {
  const r = ev(at('2026-03-02', '10:00', 60), at('2026-03-02', '10:00', 60));
  assert.equal(r.summary.total, 3600);
  assert.equal(n(r, 'hours_1'), 1);
});

// ── 해 넘김 · 장기 사용 ──
test('2026 → 2027: 기념일은 새벽 4시 경계를 따름', () => {
  assert.ok(has(ev(at('2027-01-01', '10:00', 15)), 'new_year'));
  assert.ok(!has(ev(at('2027-01-01', '02:00', 15)), 'new_year'), '1월 1일 새벽 2시는 12월 31일의 그림');
  assert.ok(has(ev(at('2026-12-25', '21:00', 15)), 'xmas'));
  const r = ev(at('2026-12-25', '21:00', 15), at('2027-12-25', '21:00', 15), at('2028-12-25', '21:00', 15));
  assert.equal(n(r, 'xmas'), 3, '해마다 다시 얻음');
});

test('2026 → 2027: 해를 넘기는 한 주(12/28 ~ 1/3)는 한 주로 셈', () => {
  const r = ev(days('2026-12-28', 5, '10:00', 20));
  assert.ok(has(r, 'first_week') && has(r, 'new_year'));
});

test('2026 → 2027: 겨울은 12월 ~ 2월을 이어서 셈', () => {
  assert.ok(has(ev(days('2026-12-20', 20, '10:00', 95)), 'season_winter'));
  assert.ok(!has(ev(days('2026-11-20', 20, '10:00', 95)), 'season_autumn'));
  const r = ev(days('2026-12-20', 20, '10:00', 95), days('2027-12-20', 20, '10:00', 95));
  assert.equal(n(r, 'season_winter'), 2);
});

test('자동 목표: 하루 × 주 목표에서 한 달 4주, 한 해 50주', () => {
  assert.equal(A.monthGoal(A.GOAL), 120 * 3600);
  assert.equal(A.yearGoal(A.GOAL), 1500 * 3600);
  assert.equal(A.monthGoal({ daily: 120, weekly: 5 }), 40 * 3600);
  assert.equal(A.yearGoal({ daily: 10, weekly: 1 }), 50 * 3600);
  const jan = d => ev(days('2027-01-04', d, '10:00', 120));
  assert.ok(!has(jan(19), 'month_2027_01') && has(jan(20), 'month_2027_01'));
  assert.equal(jan(20).defs.get('month_2027_01').desc, '한 달에 40시간');
  assert.equal(jan(20).defs.get('month_2027_01').badge.sub, '2027');
});

test('목표를 정하지 않으면 하루 6시간', () => {
  const r = A.evaluate(at('2027-01-04', '10:00', 360));
  assert.equal(r.earned.get('first_ring').first, minute('2027-01-04', '15:59'));
});

test('기본값을 올리기 전에 얻은 것은 그대로: 하루 2시간, 달 20시간, 해 200시간', () => {
  const old = days('2026-08-01', 110, '10:00', 120), r = A.evaluate(old);
  assert.equal(r.summary.rings, 110);
  assert.equal(r.defs.get('month_2026_08').desc, '한 달에 20시간');
  assert.equal(r.defs.get('year_2026').desc, '한 해에 200시간');
  const later = A.evaluate([...old, ...at('2026-12-29', '10:00', 120)]);
  assert.equal(later.summary.rings, 110, '새 기준에서는 2시간이 하루 목표가 아님');
  assert.equal(n(later, 'year_2026'), 1);
  assert.ok(later.points.total > r.points.total);
});

test('직접 정한 목표가 있으면 기본값은 쓰이지 않음', () => {
  // 1월 5일부터 하루 2시간을 처음 정한 사람: 1월 목표는 120시간이 아니라 40시간
  const goals = [{ from: dayStart('2027-01-05'), daily: 120, weekly: 5 }];
  const r = evg(goals, days('2027-01-05', 20, '10:00', 120));
  assert.equal(r.summary.rings, 20);
  assert.equal(r.defs.get('month_2027_01').desc, '한 달에 40시간');
  // 달 목표까지 직접 정했으면 그 값, 두 번째부터의 변경은 다음 달부터
  const own = [{ from: dayStart('2027-01-05'), daily: 120, monthly: 10 }, { from: dayStart('2027-01-07'), daily: 120, monthly: 6 }];
  const o = evg(own, days('2027-01-05', 10, '10:00', 120));
  assert.equal(o.defs.get('month_2027_01').desc, '한 달에 10시간');
  // 업데이트 전에 정해 둔 사람은 기준이 바뀐 뒤에도 자기 값 그대로
  const old = evg([{ from: dayStart('2026-12-10'), daily: 90, weekly: 4 }], days('2026-12-28', 7, '10:00', 90));
  assert.equal(old.summary.rings, 7);
});

test('두 배 · 세 배: 목표가 길면 2시간 · 4시간 더', () => {
  const day = min => evg([{ from: 0, daily: 360 }], at('2027-01-04', '08:00', min));
  assert.ok(!has(day(479), 'ring_double') && has(day(480), 'ring_double'));
  assert.ok(!has(day(599), 'ring_triple') && has(day(600), 'ring_triple'));
  const short = min => evg([{ from: 0, daily: 30 }], at('2027-01-04', '08:00', min));
  assert.ok(has(short(60), 'ring_double') && !has(short(89), 'ring_triple') && has(short(90), 'ring_triple'));
});

test('주년: 첫 획 날짜에서 해마다, 쉬다 돌아와도 받음', () => {
  const first = at('2026-12-06', '10:00', 20);
  assert.ok(has(ev(first, at('2027-12-06', '10:00', 20)), 'anniv_1'));
  assert.ok(!has(ev(first, at('2027-12-05', '10:00', 20)), 'anniv_1'));
  const r = ev(first, at('2029-01-10', '10:00', 20));
  assert.ok(has(r, 'anniv_1') && has(r, 'anniv_2') && !has(r, 'anniv_3'));
  assert.ok(has(ev(at('2028-02-29', '10:00', 20), at('2029-03-01', '10:00', 20)), 'anniv_1'), '윤일은 3월 1일');
});

test('장기 사용: 10년치 원장도 빠르게 계산', () => {
  const beats = [];
  for (let d = 0; d < 3650; d += 2) beats.push(...at(new Date(Date.UTC(2026, 11, 7) + d * 86400000).toISOString().slice(0, 10), '20:00', 90));
  const t0 = Date.now(), r = A.evaluate(beats), ms = Date.now() - t0;
  assert.ok(has(r, 'hours_2000') && has(r, 'anniv_9') && has(r, 'days_1000'), [...r.earned.keys()].filter(k => k.startsWith('hours') || k.startsWith('anniv')).join(','));
  assert.ok(ms < 3000, ms + 'ms');
  console.log(`      ${(r.summary.total / 3600) | 0}시간 · 레벨 ${r.level.level}(${r.level.title}) · ${ms}ms`);
});

// ── 목표 ──
test('목표 범위: 하루 10 ~ 720분, 주 1 ~ 7일, 달 · 해 0은 자동', () => {
  assert.deepEqual(A.clampGoal({ daily: 1, weekly: 9, monthly: 0, yearly: 99999 }), { daily: 10, weekly: 7, monthly: 0, yearly: 3000 });
  assert.deepEqual(A.clampGoal(null), A.GOAL);
});

test('바꾼 하루 목표는 다음 날부터', () => {
  const goals = [{ from: dayStart('2026-03-03'), daily: 60 }];
  const r = evg(goals, at('2026-03-02', '10:00', 70), at('2026-03-03', '10:00', 70));
  assert.equal(n(r, 'first_ring'), 1);
  assert.equal(r.earned.get('first_ring').first, minute('2026-03-03', '10:59'));
  const mid = evg([{ from: minute('2026-03-02', '10:30'), daily: 60 }], at('2026-03-02', '10:00', 70));
  assert.ok(!has(mid, 'first_ring'), '그날 중간에 낮춘 목표는 그날 적용되지 않음');
});

test('주 목표 3일 · 달 목표 10시간', () => {
  assert.ok(has(evg([{ from: 0, weekly: 3 }], days('2026-03-02', 3, '10:00', 20)), 'first_week'));
  const r = evg([{ from: 0, monthly: 10 }], days('2026-03-02', 5, '10:00', 120));
  assert.ok(has(r, 'month_2026_03'));
  assert.equal(r.defs.get('month_2026_03').desc, '한 달에 10시간');
  assert.equal(r.defs.get('month_2026_03').pts, 400);
});

// ── 포인트 ──
test('포인트: 60분 = 기본 600 + 첫 10분 100 + 25분 뒤 몰입 175 + 업적 300', () => {
  const r = ev(at('2026-03-02', '10:00', 60));
  assert.equal(Math.round(r.points.total), 1175);
});

test('포인트: 링 보너스는 목표 분만큼', () => {
  const ring = r => r.points.log.find(l => l.why === 'ring');
  assert.equal(ring(ev(at('2026-03-02', '10:00', 130))).pts, 120);
  assert.equal(ring(evg([{ from: 0, daily: 30 }], at('2026-03-02', '10:00', 40))).pts, 30);
});

test('포인트는 줄지 않음(원장이 늘면 총점도 늘거나 그대로)', () => {
  const beats = M.beats();
  let prev = -1;
  for (let cut = 0; cut <= beats.length; cut += Math.ceil(beats.length / 25)) {
    const t = A.evaluate(beats.slice(0, cut)).points.total;
    assert.ok(t >= prev, cut + ': ' + t + ' < ' + prev);
    prev = t;
  }
});

test('레벨: 0 → 1, 500 → 2, 1500 → 3, 오래 쌓으면 칭호가 오름', () => {
  assert.equal(A.levelOf(0).level, 1);
  assert.equal(A.levelOf(499).level, 1);
  assert.equal(A.levelOf(500).level, 2);
  assert.equal(A.levelOf(1500).level, 3);
  assert.equal(A.levelOf(2500000).title, '전설');
  for (let p = 0; p < 3e6; p += 7919) { const L = A.levelOf(p); assert.ok(L.from <= p && p < L.to, p); }
});

// ── 결정성 · 가짜 원장 ──
test('입력 순서와 상관없이 같은 결과', () => {
  const beats = M.beats(), shuffled = beats.slice(), r = M.rng(3);
  for (let i = shuffled.length - 1; i > 0; i--) { const j = Math.floor(r() * (i + 1)); [shuffled[i], shuffled[j]] = [shuffled[j], shuffled[i]]; }
  const a = A.evaluate(shuffled), b = A.evaluate(beats);
  assert.equal(JSON.stringify(a.events), JSON.stringify(b.events));
  assert.equal(a.points.total, b.points.total);
});

test('가짜 원장 220일', () => {
  const r = A.evaluate(M.beats());
  for (let i = 1; i < r.events.length; i++) assert.ok(r.events[i].at >= r.events[i - 1].at);
  assert.ok(r.earned.size >= 30 && has(r, 'comeback'));
  console.log(`      ${(r.summary.total / 3600).toFixed(1)}시간 · 업적 ${r.earned.size}종 ${r.events.length}번 · ${Math.floor(r.points.total).toLocaleString()}점 · 레벨 ${r.level.level}`);
});

// ── 배지 ──
test('2026 ~ 2035년 배지까지 모두 깨지지 않고 겉모습이 서로 다름', () => {
  const defs = [...A.LIST];
  for (let y = 2026; y <= 2035; y++) {
    for (let m = 0; m < 12; m++) defs.push(A.monthDef(y * 12 + m, 25 * 3600));
    defs.push(A.yearDef(y, 200 * 3600));
  }
  for (let k = 1; k <= 20; k++) defs.push(A.annivDef(k));
  for (const [key, L] of Object.entries(A.LADDER)) {   // 끝없는 단계: 정해 둔 끝 뒤로 몇 칸
    let v = Math.max(...L.fixed.keys());
    for (let i = 0; i < 6; i++) { v = L.next(v); if (!L.fixed.has(v)) defs.push(L.def(v)); }
    for (const v2 of L.crossed(0, Math.max(...L.fixed.keys()))) if (!L.fixed.has(v2)) defs.push(L.def(v2));
    assert.ok(key);
  }
  for (const d of defs) for (const [earned, tier, count] of [[true, 0, 3], [false, 0, 3], [true, 1, 5], [true, 6, 250], [true, 9, 2500]]) {
    for (const s of [B.svg(d, { earned, count, tier }), B.back(d, { earned, count, tier, date: '2027. 1. 1.' })]) {
      assert.ok(s.startsWith('<svg') && s.endsWith('</svg>'), d.id);
      assert.ok(!/NaN|undefined|null/.test(s), d.id + ': ' + (s.match(/.{20}(NaN|undefined|null).{20}/) || [''])[0]);
    }
    if (d.badge.icon) assert.ok(B.ICON[d.badge.icon], d.id + ' 문양 ' + d.badge.icon);
  }
  const looks = new Map();
  for (const d of defs) { const k = JSON.stringify(d.badge); assert.ok(!looks.has(k), d.id + ' = ' + looks.get(k)); looks.set(k, d.id); }
  assert.ok(B.svg(A.LIST[0], { earned: true }).includes('<animate'), '얻은 배지는 반짝임');
  assert.ok(!B.svg(A.LIST[0], { earned: false }).includes('<animate'), '잠긴 배지는 가만히');
  const tiers = [0, 1, 2, 3, 4, 5, 6, 7].map(t => B.svg(A.LIST[0], { earned: true, count: 9, tier: t, anim: false }).replace(/hb\d+/g, 'hb'));
  assert.equal(new Set(tiers).size, 8, '단계마다 다른 테');
  assert.ok(B.svg(A.LIST[0], { earned: true, count: 1234, tier: 8 }).includes('>1.2k<'));
  console.log(`      배지 ${defs.length}개, 모양 ${new Set(defs.map(d => d.badge.shape)).size}가지, 문양 ${new Set(defs.map(d => d.badge.icon).filter(Boolean)).size}가지`);
});

console.log(failed === 0 ? `모두 통과 (${passed})` : `실패 ${failed}개 / ${passed + failed}`);
process.exit(failed);
