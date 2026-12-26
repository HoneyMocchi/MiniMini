// 기록 · 통계 계산(lib/stats.js) 시험입니다.
import assert from 'node:assert/strict';
import test from 'node:test';
import '../lib/achievements.js';
import '../lib/stats.js';
import '../lib/mock.js';

const A = globalThis.MiniMiniAchievements, S = globalThis.MiniMiniStats, M = globalThis.MiniMiniMock;
const TZ = 540;
const minute = (date, time = '00:00') => {
  const [y, mo, d] = date.split('-').map(Number), [h, mi] = time.split(':').map(Number);
  return Date.UTC(y, mo - 1, d, h, mi) / 60000 - TZ;
};
const draw = (date, time, minutes, s = 60) => Array.from({ length: minutes }, (_, i) => ({ m: minute(date, time) + i, s, k: 3 }));
const run = (beats, now, extra) => S.compute(beats, Object.assign({ tzMin: TZ, nowMinute: minute(...now) }, extra));

test('하루 합계 · 몰입 횟수 · 가장 긴 몰입', () => {
  const st = run([...draw('2027-03-10', '10:00', 50), ...draw('2027-03-10', '11:00', 30)], ['2027-03-10', '20:00']);
  const d = st.days.get(st.today);
  assert.equal(d.sec, 80 * 60);
  assert.equal(d.sessions, 2);
  assert.equal(d.longest, 50 * 60);
  assert.equal(st.todaySec, 80 * 60);
  assert.equal(st.longest.sec, 50 * 60);
});

test('새벽 4시 전은 전날', () => {
  const st = run(draw('2027-03-11', '03:00', 30), ['2027-03-11', '12:00']);
  assert.equal(st.todaySec, 0);
  assert.equal(st.days.get(st.today - 1).sec, 30 * 60);
});

test('링은 그날 목표로 판정하고, 바꾼 목표는 다음 날부터', () => {
  const goals = [{ from: minute('2027-03-11', '04:00'), daily: 30, weekly: 3 }];
  const st = run([...draw('2027-03-10', '10:00', 40), ...draw('2027-03-11', '10:00', 40)], ['2027-03-11', '20:00'], { goals });
  assert.equal(st.days.get(st.today - 1).ring, false, '전날은 기본 120분');
  assert.equal(st.days.get(st.today).ring, true, '오늘은 30분');
  assert.equal(st.dailyGoal, 30 * 60);
  assert.equal(st.week.goal, 5, '주간 목표는 그 주가 시작할 때의 값(바꾼 값은 다음 주부터)');
  assert.equal(st.goalUpcoming, null);
  const before = run([], ['2027-03-10', '20:00'], { goals });
  assert.equal(before.goalUpcoming.daily, 30, '아직 시작 전인 목표');
  assert.equal(before.dailyGoal, 360 * 60);
});

test('이번 주 칸은 월요일부터 일곱 칸', () => {
  // 2027-03-10은 수요일
  const st = run([...draw('2027-03-08', '10:00', 20), ...draw('2027-03-10', '10:00', 20)], ['2027-03-10', '20:00']);
  assert.equal(st.week.cells.length, 7);
  assert.equal(st.dateOf(st.week.cells[0].di).getUTCDay(), 1);
  assert.deepEqual(st.week.cells.map(c => c.drawn), [true, false, true, false, false, false, false]);
  assert.deepEqual(st.week.cells.map(c => c.future), [false, false, false, true, true, true, true]);
  assert.equal(st.week.days, 2);
});

test('최고 기록 · 첫해 · 자동 달 목표', () => {
  const beats = [...draw('2026-12-30', '10:00', 300), ...draw('2027-01-05', '10:00', 60)];
  const st = run(beats, ['2027-01-05', '20:00']);
  assert.equal(st.bestDay.sec, 300 * 60);
  assert.equal(st.dateOf(st.bestDay.key).toISOString().slice(0, 10), '2026-12-30');
  assert.equal(st.firstYear, 2026);
  assert.equal(st.year.key, 2027);
  assert.equal(st.month.goal, 120 * 3600, '하루 6시간 × 5일 × 4주');
  assert.equal(st.year.goal, 1500 * 3600);
});

test('해 도중에 처음 정한 목표는 그 달 · 그 해부터, 정하기 전날까지는 기본값', () => {
  const goals = [{ from: minute('2027-01-05', '04:00'), daily: 120, weekly: 5 }], h = 3600;
  const on = run([], ['2027-01-05', '20:00'], { goals }), eve = run([], ['2027-01-04', '20:00'], { goals });
  assert.deepEqual([on.dailyGoal, on.month.goal, on.year.goal], [2 * h, 40 * h, 500 * h]);
  assert.deepEqual([eve.dailyGoal, eve.month.goal, eve.year.goal], [6 * h, 120 * h, 1500 * h]);
});

test('페이스: 지난 28일 같은 시각까지 평균과 비교', () => {
  const beats = [];
  for (let i = 1; i <= 28; i++) {
    const d = new Date(Date.UTC(2027, 2, 31 - i));
    beats.push(...draw(d.toISOString().slice(0, 10), '09:00', 28));   // 날마다 9시에 28분
    beats.push(...draw(d.toISOString().slice(0, 10), '21:00', 60));   // 밤 9시에 60분(아직 오지 않은 시각)
  }
  beats.push(...draw('2027-03-31', '09:00', 10));
  const st = run(beats, ['2027-03-31', '12:00']);
  assert.equal(Math.round(st.pace.avg / 60), 28);
  assert.equal(Math.round(st.pace.delta / 60), -18);
});

test('10년치 예시 기록도 빠르게', () => {
  const beats = M.beats({ days: 3650, endUtcMs: Date.UTC(2036, 0, 1), tzMin: TZ });
  const t0 = performance.now();
  const st = S.compute(beats, { tzMin: TZ, nowMinute: Date.UTC(2036, 0, 1) / 60000 });
  const ms = performance.now() - t0;
  assert.ok(st.total > 0 && st.last12.length === 12 && st.hours90.length === 24);
  assert.ok(ms < 1500, ms + 'ms');
});

test('피치 홈: 새벽 4시 경계 · 분 중복 · 날짜별 목표 · 시간대 합계', () => {
  const st = run([...draw('2027-03-10','03:59',2), ...draw('2027-03-10','04:00',1),
    ...draw('2027-03-11','00:07',1,13)], ['2027-03-11','02:00'], { goals:[
    {from:1,daily:90,weekly:3},{from:minute('2027-03-10','04:00'),daily:120,weekly:4}]});
  assert.equal(st.hourly.get(st.today-1)[23],60);
  assert.equal(st.hourly.get(st.today)[0],60);
  assert.equal(st.hourly.get(st.today)[20],13);
  assert.equal(st.hourly.get(st.today).reduce((a,b)=>a+b),st.todaySec);
  assert.equal(st.dailyAt(st.today-1),5400);
  assert.equal(st.dailyAt(st.today),7200);
});
