// 업적 · 목표 · 포인트 판정입니다. 원장(분 단위 기록과 목표 기록)만 보고 계산하므로 같은 원장이면 언제나 같은 결과가 나옵니다.
// 서버(Vercel 함수)와 브라우저가 같은 파일을 씁니다. 연도는 고정하지 않고 원장에서 읽습니다.
(function (root) {
  'use strict';

  const OPT = { tzMin: 540, dayStartHour: 4, drawDayMin: 15, recordAfterDays: 14 };

  // 목표는 사용자가 정합니다. 기본값은 하루 6시간씩 주 5일 작업하는 사람 기준이고, 한 달 · 한 해의 0은 "하루 × 주 목표에서 자동"입니다.
  // 바꾼 목표는 다음 날(주 목표는 다음 주, 달 · 해 목표는 다음 달 · 해)부터 적용되어, 그날 목표를 낮춰 채우는 일은 없습니다.
  const GOAL = { daily: 360, weekly: 5, monthly: 0, yearly: 0 };
  const GOAL_LIMIT = { daily: [10, 720], weekly: [1, 7], monthly: [5, 300], yearly: [50, 3000] };
  function clampGoal(g) {
    const out = {};
    for (const k of Object.keys(GOAL)) {
      let v = g && g[k] != null ? Math.round(+g[k]) : GOAL[k];
      if (!isFinite(v)) v = GOAL[k];
      const [lo, hi] = GOAL_LIMIT[k];
      out[k] = (k === 'monthly' || k === 'yearly') && v === 0 ? 0 : Math.min(hi, Math.max(lo, v));
    }
    return out;
  }

  // 0.5.0까지는 기본값이 하루 2시간이었습니다. 그때의 기록은 그때 기준으로 판정해서, 기본값을 올려도 이미 얻은 점수와 배지가 줄지 않습니다.
  const GOAL_FROM = Date.UTC(2026, 11, 27, 19) / 60000;   // 2026-12-28 새벽 4시(한국)
  const GOAL_BEFORE = { daily: 120, weekly: 5, monthly: 0, yearly: 0 };
  const sortGoals = goals => (goals || []).map(g => Object.assign(clampGoal(g), { from: +g.from || 0 })).sort((a, b) => a.from - b.from);
  // sorted = sortGoals()의 결과. 그 분에 적용되는 목표를 돌려주는 함수를 만듭니다.
  const goalReader = sorted => {
    const at = m => {
      let g = null;
      for (const x of sorted) { if (x.from <= m) g = x; else break; }
      return g || (m < GOAL_FROM ? GOAL_BEFORE : GOAL);
    };
    at.first = sorted.length ? sorted[0].from : Infinity;   // 처음으로 직접 정한 목표가 시작되는 분
    return at;
  };
  // 자동 목표(초): 한 달은 4주, 한 해는 50주를 그린다고 보고 하루 × 주 목표에서 구합니다. 남는 날은 쉬는 날 몫입니다.
  const monthGoal = g => Math.max(5, Math.round(g.daily * g.weekly * 4 / 60 / 5) * 5) * 3600;
  const yearGoal = g => Math.max(50, Math.round(g.daily * g.weekly * 50 / 60 / 50) * 50) * 3600;
  // 달 · 해 목표는 그 기간이 시작될 때의 값입니다. 다만 직접 정한 목표가 없던 때에 시작했다면, 처음 정한 목표가 시작되는 때(now 기준)부터 그것을 씁니다.
  // 그러지 않으면 1월 5일에 처음 정한 사람에게 기본값이 한 달 · 한 해 내내 남습니다.
  const periodGoal = (goalAt, start, now, key, auto) => {
    const g = goalAt(start < goalAt.first ? (goalAt.first <= now ? goalAt.first : Math.max(start, GOAL_FROM)) : start);
    return g[key] * 3600 || auto(g);
  };

  // 포인트: 인정 1분 = 10점이 기본이고, 줄어드는 일은 없습니다.
  const PTS = { perMin: 10, firstBonusMin: 10, flowAfterMin: 25, flowRate: 0.5, flowCapMin: 120, weekPerDay: 60 };
  const TITLES = ['연필 깎는 사람', '스케치북', '크로키', '습작', '화실', '작업실', '전시', '개인전', '화백', '거장', '전설'];
  const levelAt = l => 250 * l * (l - 1);
  function levelOf(p) {
    let l = Math.max(1, Math.floor((1 + Math.sqrt(1 + Math.max(0, p) / 62.5)) / 2));
    while (levelAt(l + 1) <= p) l++;
    while (l > 1 && levelAt(l) > p) l--;
    return { level: l, title: TITLES[Math.min(TITLES.length - 1, Math.floor(l / 10))], from: levelAt(l), to: levelAt(l + 1) };
  }

  const CATS = [
    ['first', '처음'], ['hours', '누적 시간'], ['ring', '링'], ['streak', '꾸준함'], ['focus', '몰입'],
    ['record', '개인 기록'], ['time', '시간대'], ['strokes', '획'], ['season', '계절 · 기념일'], ['monthly', '월간 챌린지'], ['year', '해마다'],
  ];

  // rep: 되풀이해서 얻는 업적. 처음엔 pts, 그 뒤로는 한 번에 again점을 받습니다.
  const LIST = [];
  const def = (id, name, desc, cat, badge, rep, pts, again) => ({ id, name, desc, cat, badge, rep: !!rep, pts: pts || 100, again: again != null ? again : pts || 100 });
  const add = (...a) => { const d = def(...a); LIST.push(d); return d; };

  // 겹쳐 얻은 단계: ×5 · ×10 · ×25 · ×50 · ×100 · ×250 … 끝없이 이어집니다. 단계가 오르면 처음 점수 × 단계만큼 더 받습니다.
  const stackAt = t => t <= 0 ? 1 : [5, 10, 25][(t - 1) % 3] * Math.pow(10, Math.floor((t - 1) / 3));
  const stackOf = n => { let t = 0; while (n >= stackAt(t + 1)) t++; return t; };

  // 단계 업적: 정해 둔 단계에 더해 base부터 step마다 끝없이 이어집니다. 정해 두지 않은 자리는 gen(n)이 배지를 만듭니다.
  const LADDER = {};
  function ladder(key, base, step, gen) {
    const L = { key, base, step, fixed: new Map() };
    L.def = n => L.fixed.get(n) || gen(n);
    L.fix = (n, d) => { d.ladder = key; L.fixed.set(n, d); };
    // before < n <= after인 단계(작은 것부터)
    L.crossed = (before, after) => {
      const out = [];
      if (after <= before) return out;
      for (const n of L.fixed.keys()) if (before < n && n <= after) out.push(n);
      for (let k = Math.max(1, Math.floor((before - base) / step) + 1); base + k * step <= after; k++) if (!L.fixed.has(base + k * step)) out.push(base + k * step);
      return out.sort((a, b) => a - b);
    };
    L.next = v => {
      let best = base + Math.max(1, Math.floor((v - base) / step) + 1) * step;
      for (const n of L.fixed.keys()) if (n > v && n < best) best = n;
      return best;
    };
    return (LADDER[key] = L);
  }
  const ALT = k => k % 2 ? 'iris' : 'obsidian';   // 끝없는 단계의 재질은 무지개와 흑요석이 번갈아 나옵니다

  // 처음
  add('first_stroke', '첫 획', '처음으로 1분', 'first', { shape: 'drop', mat: 'enamel', hue: 200, icon: 'pencil' }, false, 50);
  add('first_hour', '첫 한 시간', '하루 60분', 'first', { shape: 'drop', mat: 'enamel', hue: 265, icon: 'hourglass' }, false, 50);
  add('first_ring', '첫 링', '처음으로 하루 목표', 'first', { shape: 'drop', mat: 'enamel', hue: 12, icon: 'target' }, false, 50);
  add('first_week', '첫 주', '처음으로 주간 목표', 'first', { shape: 'drop', mat: 'enamel', hue: 150, icon: 'calendar' }, false, 50);
  add('comeback', '다시 펜을', '7일 넘게 쉰 뒤 다시', 'first', { shape: 'drop', mat: 'enamel', hue: 330, icon: 'return' }, true, 100);

  // 누적 시간: 정해 둔 1만 시간까지의 단계 사이와 그 뒤를 3000시간부터 1000시간마다 잇습니다.
  const manH = h => h >= 10000 ? h / 10000 + '만' : String(h);
  const HOURS = ladder('hours', 3000, 1000, h => def('hours_' + h, manH(h) + (h >= 10000 ? ' 시간' : '시간'), '누적 ' + h + '시간', 'hours',
    h < 10000 ? { shape: 'circle', mat: 'enamel', hue: (h / 1000 * 53) % 360, icon: 'brush', text: manH(h), sub: '시간', pat: 'rays' }
      : { shape: 'star8', mat: ALT(h / 1000), icon: 'crown', text: manH(h), sub: '시간', pat: 'rays' }, false, Math.round(h * 1.1 / 100) * 100));
  for (const [h, mat, pts, hue, icon] of [[1, 'bronze', 50], [10, 'bronze', 100], [25, 'silver', 200], [50, 'silver', 300], [100, 'gold', 500], [250, 'gold', 800], [500, 'platinum', 1200],
    [1000, 'obsidian', 2000], [2000, 'iris', 3000], [3000, 'enamel', 4000, 168], [5000, 'enamel', 6000, 352], [10000, 'iris', 10000, 0, 'crown']])
    HOURS.fix(h, add('hours_' + h, h >= 10000 ? '1만 시간' : h + '시간', '누적 ' + h + '시간', 'hours', { shape: h >= 10000 ? 'star8' : 'circle', mat, hue, icon: icon || 'brush', text: h >= 10000 ? '1만' : String(h), sub: '시간', pat: h >= 3000 ? 'rays' : undefined }, false, pts));

  // 링: 250번마다 이어집니다.
  const RINGS = ladder('ring', 0, 250, n => def('ring_' + n, '링 ' + n + '번', '하루 목표 ' + n + '번', 'ring',
    { shape: 'ring', mat: n < 1000 ? 'enamel' : ALT(n / 250), hue: n < 1000 ? (n * 0.37 + 120) % 360 : undefined, text: String(n) }, false, n * 4));
  for (const [n, mat, pts] of [[7, 'bronze', 100], [30, 'silver', 300], [100, 'gold', 800], [365, 'platinum', 2000], [1000, 'iris', 5000]])
    RINGS.fix(n, add('ring_' + n, '링 ' + n + '번', '하루 목표 ' + n + '번', 'ring', { shape: 'ring', mat, text: String(n) }, false, pts));
  add('ring_double', '두 배', '하루 목표의 2배 또는 2시간 더', 'ring', { shape: 'ring', mat: 'enamel', hue: 28, text: '2×' }, true, 100);
  add('ring_triple', '세 배', '하루 목표의 3배 또는 4시간 더', 'ring', { shape: 'ring', mat: 'enamel', hue: 340, text: '3×' }, true, 200);

  // 꾸준함: 그린 날은 250일마다, 주간 목표 연속은 두 해(104주) 뒤로 52주마다 이어집니다.
  // 연속은 끊겼다가 다시 쌓아도 또 얻습니다.
  const DAYS = ladder('days', 0, 250, n => def('days_' + n, '그린 날 ' + n + '일', '15분 넘게 그린 날 ' + n + '일', 'streak',
    { shape: 'shield', mat: n < 1000 ? 'platinum' : ALT(n / 250), icon: 'calendar', text: String(n) }, false, n * 4));
  for (const [n, mat, pts] of [[30, 'silver', 200], [100, 'gold', 600], [365, 'platinum', 2000], [1000, 'obsidian', 5000]])
    DAYS.fix(n, add('days_' + n, '그린 날 ' + n + '일', '15분 넘게 그린 날 ' + n + '일', 'streak', { shape: 'shield', mat, icon: 'calendar', text: String(n) }, false, pts));
  const STREAKS = ladder('streak', 104, 52, n => def('streak_' + n, n / 52 + '년 내내', '주간 목표 ' + n + '주 연속', 'streak',
    { shape: 'shield', mat: ALT(n / 52), hue: 0, icon: 'flame', text: String(n), sub: '주' }, true, n * 60, n * 30));
  for (const [n, hue, mat, pts] of [[2, 38, 'enamel', 100], [4, 22, 'enamel', 200], [12, 8, 'enamel', 600], [26, 300, 'enamel', 1500], [52, 0, 'iris', 3000], [104, 0, 'obsidian', 6000]])
    STREAKS.fix(n, add('streak_' + n, n === 52 ? '한 해 내내' : n === 104 ? '두 해 내내' : n + '주 연속', '주간 목표 ' + n + '주 연속', 'streak', { shape: 'shield', mat, hue, icon: 'flame', text: String(n) }, true, pts, pts / 2));
  add('perfect_week', '빈틈없는 주', '한 주 7일 모두', 'streak', { shape: 'shield', mat: 'gold', icon: 'crown' }, true, 300);
  add('month_20', '스무 날', '한 달에 그린 날 20일', 'streak', { shape: 'shield', mat: 'enamel', hue: 190, icon: 'layers' }, true, 300);

  // 몰입: 몰입할 때마다 다시 얻습니다(되풀이 점수는 처음의 1/5).
  const FOCUS = [[25, 52, 50], [60, 36, 100], [90, 275, 200], [120, 250, 300]];
  for (const [n, hue, pts] of FOCUS) add('focus_' + n, n + '분 몰입', '끊김 없이 ' + n + '분', 'focus', { shape: 'octagon', mat: 'enamel', hue, icon: 'bolt', text: String(n), sub: '분' }, true, pts, pts / 5);
  add('focus_triple', '세 번 몰입', '하루에 25분 몰입 3번', 'focus', { shape: 'octagon', mat: 'enamel', hue: 172, icon: 'sparkle' }, true, 150);

  // 개인 기록
  add('rec_day', '최고의 하루', '하루 기록 경신', 'record', { shape: 'hex', mat: 'enamel', hue: 46, icon: 'star', pat: 'rays' }, true, 150);
  add('rec_week', '최고의 주', '주간 기록 경신', 'record', { shape: 'hex', mat: 'enamel', hue: 205, icon: 'mountain', pat: 'rays' }, true, 150);
  add('rec_month', '최고의 달', '월간 기록 경신', 'record', { shape: 'hex', mat: 'enamel', hue: 282, icon: 'crown', pat: 'rays' }, true, 150);
  add('rec_session', '가장 긴 몰입', '몰입 기록 경신', 'record', { shape: 'hex', mat: 'enamel', hue: 160, icon: 'clock', pat: 'rays' }, true, 150);
  add('rec_strokes', '가장 많은 획', '하루 획 기록 경신', 'record', { shape: 'hex', mat: 'enamel', hue: 14, icon: 'scribble', pat: 'rays' }, true, 150);

  // 시간대
  add('early_bird', '새벽 작가', '5시 ~ 7시에 30분', 'time', { shape: 'circle', mat: 'enamel', hue: 32, icon: 'sunrise', pat: 'rays' }, true, 80);
  add('night_owl', '올빼미', '0시 ~ 4시에 30분', 'time', { shape: 'circle', mat: 'enamel', hue: 238, icon: 'moon', pat: 'dots' }, true, 80);
  add('lunch_sketch', '점심 스케치', '12시 ~ 13시에 20분', 'time', { shape: 'circle', mat: 'enamel', hue: 95, icon: 'bowl' }, true, 80);
  add('weekend', '주말 화가', '토 · 일 모두 60분', 'time', { shape: 'circle', mat: 'enamel', hue: 318, icon: 'palette', pat: 'stripes' }, true, 80);

  // 획(캔버스 변화 횟수)
  // 획(캔버스 변화 횟수): 100만 뒤로 100만마다 이어집니다.
  const STROKES = ladder('strokes', 0, 1000000, n => def('strokes_' + n, '획 ' + n / 10000 + '만', '캔버스 변화 ' + n / 10000 + '만 번', 'strokes',
    { shape: 'diamond', mat: ALT(n / 1000000), icon: 'scribble', text: n / 10000 + '만' }, false, 5000));
  for (const [n, label, mat, hue, pts] of [[1000, '1천', 'enamel', 175, 100], [10000, '1만', 'silver', 0, 300], [50000, '5만', 'gold', 0, 800], [100000, '10만', 'iris', 0, 1500], [1000000, '100만', 'obsidian', 0, 5000]])
    STROKES.fix(n, add('strokes_' + n, '획 ' + label, '캔버스 변화 ' + label + '번', 'strokes', { shape: 'diamond', mat, hue, icon: 'scribble', text: label }, false, pts));

  // 계절 · 기념일 (해마다 다시 얻습니다)
  add('new_year', '새해 첫 그림', '1월 1일에 15분', 'season', { shape: 'rosette', mat: 'gold', icon: 'sparkle' }, true, 200);
  add('xmas', '크리스마스', '12월 25일에 15분', 'season', { shape: 'rosette', mat: 'enamel', hue: 352, icon: 'gift', pat: 'dots' }, true, 200);
  add('season_spring', '봄', '3 ~ 5월에 30시간', 'season', { shape: 'rosette', mat: 'enamel', hue: 330, icon: 'flower', pat: 'dots' }, true, 500);
  add('season_summer', '여름', '6 ~ 8월에 30시간', 'season', { shape: 'rosette', mat: 'enamel', hue: 192, icon: 'wave', pat: 'waves' }, true, 500);
  add('season_autumn', '가을', '9 ~ 11월에 30시간', 'season', { shape: 'rosette', mat: 'enamel', hue: 24, icon: 'leaf', pat: 'stripes' }, true, 500);
  add('season_winter', '겨울', '12 ~ 2월에 30시간', 'season', { shape: 'rosette', mat: 'enamel', hue: 212, icon: 'snowflake', pat: 'dots' }, true, 500);

  // 달 · 해 · 주년 배지는 연도마다 새로 만듭니다. 같은 1월이라도 해마다 색 · 무늬가 다릅니다.
  const MONTH_ICON = ['snowflake', 'heart', 'flower', 'sparkle', 'sun', 'wave', 'star', 'flame', 'palette', 'leaf', 'moon', 'gift'];
  const PATS = ['rays', 'waves', 'dots', 'stripes'];
  const YEAR_ICON = ['star', 'crown', 'sparkle', 'sun', 'mountain', 'heart', 'palette'];
  // 0.5.0까지의 자동 목표입니다(지난 기록 × 1.1). GOAL_FROM 전의 기록을 판정할 때만 씁니다.
  const autoGoal = (prevSec, floorH, stepH) => Math.max(floorH * 3600, Math.ceil(prevSec * 1.1 / (stepH * 3600)) * stepH * 3600);
  const monthGoalBefore = prevSec => autoGoal(prevSec, 20, 5);
  const yearGoalBefore = prevSec => autoGoal(prevSec, 200, 50);
  function monthDef(mk, goalSec) {
    const y = Math.floor(mk / 12), m = mk % 12 + 1, h = goalSec ? Math.round(goalSec / 3600) : 0;
    return def('month_' + y + '_' + String(m).padStart(2, '0'), y + '년 ' + m + '월', h ? '한 달에 ' + h + '시간' : '그달의 목표', 'monthly',
      { shape: 'seal', mat: 'enamel', hue: ((m * 31 + 200 + (y - 2026) * 23) % 360 + 360) % 360, icon: MONTH_ICON[m - 1], pat: PATS[((m + y) % 4 + 4) % 4], text: String(m), sub: String(y) },
      false, Math.max(200, h * 40));
  }
  function yearDef(y, goalSec) {
    const h = goalSec ? Math.round(goalSec / 3600) : 0;
    return def('year_' + y, y + '년', h ? '한 해에 ' + h + '시간' : '그해의 목표', 'year',
      { shape: 'ribbon', mat: 'enamel', hue: ((y * 47 + 20) % 360 + 360) % 360, icon: YEAR_ICON[((y % 7) + 7) % 7], pat: 'rays', text: String(y), sub: '년' },
      false, Math.max(1000, h * 10));
  }
  const ANNIV_MAT = { 1: 'bronze', 2: 'silver', 3: 'gold', 5: 'platinum', 10: 'iris', 20: 'obsidian' };
  function annivDef(n) {
    return def('anniv_' + n, n + '주년', '첫 획부터 ' + n + '년', 'year',
      { shape: 'star8', mat: ANNIV_MAT[n] || 'enamel', hue: (n * 37 + 10) % 360, icon: 'heart', text: String(n), sub: '주년' },
      false, Math.min(5000, 1000 * n));
  }

  // 월간 챌린지를 모은 횟수: 2년(24번) 뒤로 12번마다 이어집니다.
  const CHALLENGE = ladder('challenge', 24, 12, n => def('challenge_' + n, '챌린지 ' + n + '번', '월간 챌린지 ' + n + '번', 'monthly',
    { shape: 'seal', mat: ALT(n / 12), icon: 'target', text: String(n), sub: '번' }, false, n * 100));
  for (const [n, mat] of [[3, 'bronze'], [6, 'silver'], [12, 'gold'], [24, 'platinum']])
    CHALLENGE.fix(n, add('challenge_' + n, '챌린지 ' + n + '번', '월간 챌린지 ' + n + '번', 'monthly', { shape: 'seal', mat, icon: 'target', text: String(n), sub: '번' }, false, n * 100));

  const BY_ID = new Map(LIST.map(d => [d.id, d]));
  const cross = (before, after, th) => before < th && after >= th;

  function evaluate(input, opt) {
    const o = Object.assign({}, OPT, opt || {});
    const beats = (input || []).filter(b => b && b.m > 0).slice().sort((a, b) => a.m - b.m);
    const goalAt = goalReader(sortGoals(o.goals));
    const startOfDay = di => di * 1440 + o.dayStartHour * 60 - o.tzMin;
    const dayOfDate = (y, mo, d) => Math.floor(Date.UTC(y, mo - 1, d) / 86400000);

    const defs = new Map(BY_ID), earned = new Map(), events = [];
    const points = { total: 0, byDay: new Map(), log: [] };
    let curDi = 0;
    const addPts = (v, at, why) => {
      points.total += v;
      points.byDay.set(curDi, (points.byDay.get(curDi) || 0) + v);
      if (why) points.log.push({ at, pts: v, why });
    };
    // 얻을 때마다 n이 늘고, n이 ×5 · ×10 · ×25 …에 닿으면 단계(stack)가 오릅니다.
    const emit = (id, at, d) => {
      if (d && !defs.has(id)) defs.set(id, d);
      const D = defs.get(id);
      let e = earned.get(id);
      if (e && !D.rep) return;
      if (!e) { e = { id, first: at, last: at, n: 0, stack: 0 }; earned.set(id, e); }
      e.n++; e.last = at;
      const ev = { id, at, n: e.n };
      addPts(e.n === 1 ? D.pts : D.again, at, id);
      if (e.n === stackAt(e.stack + 1)) { e.stack++; ev.stack = e.stack; addPts(D.pts * e.stack, at, 'stack:' + id); }
      events.push(ev);
    };
    const climb = (L, before, after, at) => { for (const n of L.crossed(before, after)) emit(L.key + '_' + n, at, L.def(n)); };

    const drawSec = o.drawDayMin * 60;
    const dayOf = m => Math.floor((m * 60 + o.tzMin * 60 - o.dayStartHour * 3600) / 86400);
    const hourOf = m => Math.floor((((m + o.tzMin) % 1440) + 1440) % 1440 / 60);

    let total = 0, strokes = 0, drawDays = 0, rings = 0, challenges = 0, firstDay = null, firstDate = null, nextAnniv = 1, lastActive = null, prevM = -1;
    let day = null, week = null, month = null, year = null, season = null, sess = null;
    let goalDay = null, bestDay = 0, bestWeek = 0, bestMonth = 0, bestSess = 0, bestStrokes = 0, streak = 0, lastGoalWeek = null;
    const monthTotals = new Map(), yearTotals = new Map();

    for (const b of beats) {
      if (b.m === prevM) continue;   // 같은 분은 한 번만
      prevM = b.m;
      const s = Math.max(0, Math.min(60, b.s | 0)), k = Math.max(0, b.k | 0);
      const di = dayOf(b.m), date = new Date(di * 86400000);
      const y = date.getUTCFullYear(), mo = date.getUTCMonth() + 1, dd = date.getUTCDate(), wd = date.getUTCDay();
      const wk = Math.floor((di + 3) / 7), mk = y * 12 + mo - 1;   // 주는 월요일부터, 해를 넘겨도 한 주
      const sname = mo >= 3 && mo <= 5 ? 'spring' : mo >= 6 && mo <= 8 ? 'summer' : mo >= 9 && mo <= 11 ? 'autumn' : 'winter';
      const sk = sname + (mo <= 2 ? y - 1 : y);   // 1 · 2월은 앞 해 겨울
      const recOn = firstDay !== null && di - firstDay >= o.recordAfterDays;
      curDi = di;

      if (!day || day.i !== di) {
        if (day) { bestDay = Math.max(bestDay, day.sec); bestStrokes = Math.max(bestStrokes, day.k); }
        day = { i: di, sec: 0, k: 0, flow: 0, hours: new Array(24).fill(0), focus: 0, goal: goalAt(startOfDay(di)) };
      }
      if (!week || week.i !== wk) {
        if (week) bestWeek = Math.max(bestWeek, week.sec);
        week = { i: wk, sec: 0, days: 0, sat: 0, sun: 0, goal: goalAt(startOfDay(wk * 7 - 3)) };
      }
      if (!month || month.i !== mk) {
        if (month) { bestMonth = Math.max(bestMonth, month.sec); monthTotals.set(month.i, month.sec); }
        const start = startOfDay(dayOfDate(y, mo, 1));
        month = { i: mk, sec: 0, days: 0, start, goal: 0, before: goalAt(start).monthly * 3600 || monthGoalBefore(monthTotals.get(mk - 1) || 0) };
      }
      if (!year || year.i !== y) {
        if (year) yearTotals.set(year.i, year.sec);
        const start = startOfDay(dayOfDate(y, 1, 1));
        year = { i: y, sec: 0, start, goal: 0, before: goalAt(start).yearly * 3600 || yearGoalBefore(yearTotals.get(y - 1) || 0) };
      }
      if (goalDay !== di) {   // 목표는 하루가 시작될 때만 바뀝니다
        goalDay = di;
        month.goal = periodGoal(goalAt, month.start, startOfDay(di), 'monthly', monthGoal);
        year.goal = periodGoal(goalAt, year.start, startOfDay(di), 'yearly', yearGoal);
      }
      if (!season || season.k !== sk) season = { k: sk, name: sname, sec: 0 };

      const d0 = day.sec, t0 = total, k0 = strokes, se0 = season.sec;
      let sess0 = 0;
      if (s > 0) {
        if (firstDay === null) { firstDay = di; firstDate = [y, mo, dd]; emit('first_stroke', b.m); }
        if (d0 === 0 && lastActive !== null && di - lastActive > 7) emit('comeback', b.m);
        while (firstDate && di >= dayOfDate(firstDate[0] + nextAnniv, firstDate[1], firstDate[2])) { const ad = annivDef(nextAnniv++); emit(ad.id, b.m, ad); }
        if (!sess || b.m - sess.end > 2) {   // 1분까지 비어도 같은 몰입
          if (sess) bestSess = Math.max(bestSess, sess.sec);
          sess = { end: b.m, sec: 0 };
        }
        sess.end = b.m;
        sess0 = sess.sec;
        sess.sec += s;
      }

      day.sec += s; day.k += k; day.hours[hourOf(b.m)] += s;
      total += s; strokes += k; week.sec += s; month.sec += s; year.sec += s; season.sec += s;
      if (wd === 6) week.sat += s;
      if (wd === 0) week.sun += s;

      // 분 포인트: 기본 + 하루 첫 10분 두 배 + 25분 넘게 이어 그린 부분 1.5배(하루 120분까지)
      if (s > 0) {
        let p = s * PTS.perMin / 60;
        p += Math.min(s, Math.max(0, PTS.firstBonusMin * 60 - d0)) * PTS.perMin / 60;
        const flow = Math.max(0, Math.min(sess.sec - Math.max(sess0, PTS.flowAfterMin * 60), PTS.flowCapMin * 60 - day.flow));
        day.flow += flow;
        p += flow * PTS.perMin * PTS.flowRate / 60;
        addPts(p);
        for (const [n] of FOCUS) if (cross(sess0, sess.sec, n * 60)) emit('focus_' + n, b.m);
        if (cross(sess0, sess.sec, 25 * 60) && ++day.focus === 3) emit('focus_triple', b.m);
        if (recOn && !sess.rec && bestSess > 0 && sess.sec > bestSess) { sess.rec = true; emit('rec_session', b.m); }
      }

      climb(HOURS, t0 / 3600, total / 3600, b.m);
      climb(STROKES, k0, strokes, b.m);
      if (cross(d0, day.sec, 3600)) emit('first_hour', b.m);

      if (cross(d0, day.sec, drawSec)) {
        drawDays++; week.days++; month.days++;
        climb(DAYS, drawDays - 1, drawDays, b.m);
        if (week.days === week.goal.weekly) {
          addPts(PTS.weekPerDay * week.goal.weekly, b.m, 'week');
          emit('first_week', b.m);
          streak = lastGoalWeek === wk - 1 ? streak + 1 : 1;
          lastGoalWeek = wk;
          climb(STREAKS, streak - 1, streak, b.m);
        }
        if (week.days === 7) emit('perfect_week', b.m);
        if (month.days === 20) emit('month_20', b.m);
        if (mo === 1 && dd === 1) emit('new_year', b.m);
        if (mo === 12 && dd === 25) emit('xmas', b.m);
      }

      const goal = day.goal.daily * 60;
      if (cross(d0, day.sec, goal)) {
        rings++;
        addPts(day.goal.daily, b.m, 'ring');   // 링 보너스는 목표 분만큼이라, 목표를 낮추면 보너스도 줄어듭니다
        emit('first_ring', b.m);
        climb(RINGS, rings - 1, rings, b.m);
      }
      // 목표가 6시간이면 2배 · 3배는 하루에 할 수 없는 양이라, 2시간 · 4시간을 더 그려도 인정합니다(목표가 2시간이면 두 기준이 같음).
      if (cross(d0, day.sec, Math.min(goal * 2, goal + 7200))) emit('ring_double', b.m);
      if (cross(d0, day.sec, Math.min(goal * 3, goal + 14400))) emit('ring_triple', b.m);

      if (recOn) {
        if (!day.rec && bestDay > 0 && day.sec > bestDay) { day.rec = true; emit('rec_day', b.m); }
        if (!day.recK && bestStrokes > 0 && day.k > bestStrokes) { day.recK = true; emit('rec_strokes', b.m); }
        if (!week.rec && bestWeek > 0 && week.sec > bestWeek) { week.rec = true; emit('rec_week', b.m); }
        if (!month.rec && bestMonth > 0 && month.sec > bestMonth) { month.rec = true; emit('rec_month', b.m); }
      }

      const hr = day.hours;
      if (!day.early && hr[5] + hr[6] >= 1800) { day.early = true; emit('early_bird', b.m); }
      if (!day.night && hr[0] + hr[1] + hr[2] + hr[3] >= 1800) { day.night = true; emit('night_owl', b.m); }
      if (!day.lunch && hr[12] >= 1200) { day.lunch = true; emit('lunch_sketch', b.m); }
      if (!week.weekend && week.sat >= 3600 && week.sun >= 3600) { week.weekend = true; emit('weekend', b.m); }

      if (cross(se0, season.sec, 30 * 3600)) emit('season_' + season.name, b.m);
      const mGoal = b.m < GOAL_FROM ? month.before : month.goal, yGoal = b.m < GOAL_FROM ? year.before : year.goal;
      if (!month.hit && month.sec >= mGoal) { month.hit = true; const md = monthDef(mk, mGoal); emit(md.id, b.m, md); challenges++; climb(CHALLENGE, challenges - 1, challenges, b.m); }
      if (!year.hit && year.sec >= yGoal) { year.hit = true; const yd = yearDef(y, yGoal); emit(yd.id, b.m, yd); }

      if (s > 0) lastActive = di;
    }

    const lastDay = day ? day.i : null;
    return {
      earned, events, defs, points,
      level: levelOf(points.total),
      summary: { total, strokes, drawDays, rings, streak, lastGoalWeek, firstDay, lastDay, firstYear: firstDate ? firstDate[0] : null, firstMonth: firstDate ? firstDate[0] * 12 + firstDate[1] - 1 : null },
    };
  }

  // 미리보기 · 아이폰 화면에서 쓰는 목록입니다. 그해의 달 · 해 배지와 주년 배지를 넣고, 얻은 배지는 실제 목표가 적힌 것으로 바꿉니다.
  // 단계 업적은 정해 둔 단계 + 얻은 단계 + 바로 다음 단계를 보여 줍니다(끝없는 단계를 미리 다 늘어놓지 않음).
  // 달 배지는 MiniMini가 나온 2025년 12월(MONTH_FLOOR)과 opt.fromMonth(처음 그린 달) 가운데 늦은 달부터만 넣습니다.
  // 그 전 달은 기록을 남길 수 없었으니 얻을 수 없는 배지입니다. 달 번호는 연 * 12 + (월 - 1)입니다.
  const MONTH_FLOOR = 2025 * 12 + 11;
  function catalog(year, res, opt) {
    const fromMonth = Math.max(MONTH_FLOOR, opt && opt.fromMonth != null ? opt.fromMonth : MONTH_FLOOR);
    const got = id => (res && res.defs.get(id)) || null;
    const steps = L => {
      const ns = new Set(L.fixed.keys());
      let top = 0;
      if (res) for (const id of res.earned.keys()) if (id.startsWith(L.key + '_')) { const n = +id.slice(L.key.length + 1); if (n > 0) { ns.add(n); top = Math.max(top, n); } }
      ns.add(L.next(top));
      return [...ns].sort((a, b) => a - b).map(n => got(L.key + '_' + n) || L.def(n));
    };
    const groups = [];
    for (const [cat, title] of CATS) {
      let defs = [];
      if (cat === 'monthly') for (let i = 0; i < 12; i++) { const mk = year * 12 + i, d = monthDef(mk); if (mk >= fromMonth || (res && res.earned.has(d.id))) defs.push(got(d.id) || d); }
      if (cat === 'year') {
        const yd = yearDef(year);
        const ns = new Set([1, 2, 3, 5, 10]);
        if (res) for (const id of res.earned.keys()) if (id.startsWith('anniv_')) ns.add(+id.slice(6));
        defs = [got(yd.id) || yd, ...[...ns].sort((a, b) => a - b).map(n => got('anniv_' + n) || annivDef(n))];
      }
      const shown = new Set();
      for (const d of LIST) {
        if (d.cat !== cat) continue;
        if (!d.ladder) defs.push(d);
        else if (!shown.has(d.ladder)) { shown.add(d.ladder); defs.push(...steps(LADDER[d.ladder])); }
      }
      groups.push([cat, title, defs]);
    }
    return groups;
  }

  root.MiniMiniAchievements = { MONTH_FLOOR, OPT, GOAL, GOAL_FROM, GOAL_LIMIT, sortGoals, goalReader, periodGoal, PTS, CATS, LIST, LADDER, clampGoal, levelOf, stackAt, stackOf, monthDef, yearDef, annivDef, monthGoal, yearGoal, evaluate, catalog };
})(globalThis);
