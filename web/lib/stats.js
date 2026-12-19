// 기록 · 통계 계산입니다. 업적 판정(achievements.js)과 같은 원장을 보고, 화면에 필요한 숫자를 한 번에 모읍니다.
(function (root) {
  'use strict';
  const A = root.MiniMiniAchievements;

  function compute(input, opt) {
    const o = Object.assign({}, A.OPT, opt || {});
    const now = o.nowMinute != null ? o.nowMinute : Math.floor(Date.now() / 60000);
    const goals = (o.goals || []).map(g => Object.assign(A.clampGoal(g), { from: +g.from || 0 })).sort((a, b) => a.from - b.from);
    const goalAt = m => { let g = null; for (const x of goals) { if (x.from <= m) g = x; else break; } return g || A.clampGoal(null); };
    const dayOf = m => Math.floor((m * 60 + o.tzMin * 60 - o.dayStartHour * 3600) / 86400);
    const startOfDay = di => di * 1440 + o.dayStartHour * 60 - o.tzMin;
    const hourOf = m => Math.floor((((m + o.tzMin) % 1440) + 1440) % 1440 / 60);
    const dateOf = di => new Date(di * 86400000);
    const weekOf = di => Math.floor((di + 3) / 7);
    const monthOf = di => { const d = dateOf(di); return d.getUTCFullYear() * 12 + d.getUTCMonth(); };

    const beats = (input || []).filter(b => b && b.m > 0).slice().sort((a, b) => a.m - b.m);
    // 중복 분을 거른 기존 집계 루프에서 하루당 48바이트의 시간대 표를 만듭니다.
    // 날짜 이동 때마다 전체 원장을 다시 조회하거나 서버에 데이터를 추가로 보낼 필요가 없습니다.
    const hourly = new Map();
    const days = new Map(), weeks = new Map(), months = new Map(), years = new Map();
    const today = dayOf(now), recentFrom = today - 90;
    const hours90 = new Array(24).fill(0), weekday90 = new Array(7).fill(0);
    const elapsed = now - startOfDay(today);
    let total = 0, strokes = 0, sess = null, longest = { sec: 0, di: null }, paceSum = 0, prevM = -1;

    for (const b of beats) {
      if (b.m === prevM) continue;
      prevM = b.m;
      const s = Math.max(0, Math.min(60, b.s | 0)), k = Math.max(0, b.k | 0), di = dayOf(b.m);
      let d = days.get(di);
      if (!d) { d = { di, sec: 0, k: 0, sessions: 0, longest: 0 }; days.set(di, d); }
      if (!hourly.has(di)) hourly.set(di, new Uint16Array(24));
      hourly.get(di)[Math.floor((b.m - startOfDay(di)) / 60)] += s;
      d.sec += s; d.k += k; total += s; strokes += k;
      const wk = weekOf(di), mk = monthOf(di), y = dateOf(di).getUTCFullYear();
      weeks.set(wk, (weeks.get(wk) || 0) + s);
      months.set(mk, (months.get(mk) || 0) + s);
      years.set(y, (years.get(y) || 0) + s);
      if (di >= recentFrom && di < today) { hours90[hourOf(b.m)] += s; weekday90[(dateOf(di).getUTCDay() + 6) % 7] += s; }
      if (di >= today - 28 && di < today && b.m - startOfDay(di) < elapsed) paceSum += s;
      if (s > 0) {
        if (!sess || b.m - sess.end > 2) { sess = { di, end: b.m, sec: 0 }; d.sessions++; }
        sess.end = b.m;
        sess.sec += s;
        const owner = days.get(sess.di);
        if (sess.sec > owner.longest) owner.longest = sess.sec;
        if (sess.sec > longest.sec) longest = { sec: sess.sec, di: sess.di };
      }
    }

    for (const d of days.values()) d.ring = d.sec >= goalAt(startOfDay(d.di)).daily * 60;
    const best = map => { let bk = null, bv = 0; for (const [key, v] of map) if (v > bv) { bk = key; bv = v; } return { key: bk, sec: bv }; };
    const dayMap = new Map([...days].map(([di, d]) => [di, d.sec]));
    const drawDays = [...days.values()].filter(d => d.sec >= o.drawDayMin * 60).length;

    // 오늘 · 이번 주 · 이번 달 · 올해와 그 목표
    const g = goalAt(startOfDay(today));
    // 날짜 이동 시 원본 기록을 다시 순회하지 않고 이미 집계한 기간별 합계를 사용합니다.
    // 주간 칸의 미래 여부는 선택 날짜가 아닌 실제 오늘을 기준으로 유지합니다.
    function periodAt(day) {
      const wk = weekOf(day), wkStart = wk * 7 - 3, wGoal = goalAt(startOfDay(wkStart));
      let weekDays = 0;
      const weekCells = [];
      for (let i = 0; i < 7; i++) { const sec = (days.get(wkStart + i) || { sec: 0 }).sec; const drawn = sec >= o.drawDayMin * 60; if (drawn) weekDays++; weekCells.push({ di: wkStart + i, sec, drawn, future: wkStart + i > today }); }
      const td = dateOf(day), y = td.getUTCFullYear(), mo = td.getUTCMonth(), mk = y * 12 + mo;
      const firstOfMonth = Math.floor(Date.UTC(y, mo, 1) / 86400000), firstOfYear = Math.floor(Date.UTC(y, 0, 1) / 86400000);
      const mCustom = goalAt(startOfDay(firstOfMonth)).monthly, yCustom = goalAt(startOfDay(firstOfYear)).yearly;
      const monthGoal = mCustom ? mCustom * 3600 : A.monthGoal(months.get(mk - 1) || 0);
      const yearGoal = yCustom ? yCustom * 3600 : A.yearGoal(years.get(y - 1) || 0);
      return {
        week: { sec: weeks.get(wk) || 0, days: weekDays, goal: wGoal.weekly, cells: weekCells },
        month: { key: mk, sec: months.get(mk) || 0, goal: monthGoal, custom: !!mCustom },
        year: { key: y, sec: years.get(y) || 0, goal: yearGoal, custom: !!yCustom },
      };
    }
    const wk = weekOf(today), y = dateOf(today).getUTCFullYear();
    const last12 = [];
    for (let w = wk - 11; w <= wk; w++) last12.push({ wk: w, start: w * 7 - 3, sec: weeks.get(w) || 0 });
    const weekdayCount = new Array(7).fill(0);
    for (let di = recentFrom; di < today; di++) weekdayCount[(dateOf(di).getUTCDay() + 6) % 7]++;

    return {
      today, now, total, strokes, drawDays, days,
      avgPerDrawDay: drawDays ? total / drawDays : 0,
      longest,
      bestDay: best(dayMap), bestWeek: best(weeks), bestMonth: best(months),
      todaySec: (days.get(today) || { sec: 0 }).sec, dailyGoal: g.daily * 60,
      ...periodAt(today), periodAt,
      pace: { avg: paceSum / 28, delta: (days.get(today) || { sec: 0 }).sec - paceSum / 28 },
      last12, hours90, weekdayAvg: weekday90.map((v, i) => weekdayCount[i] ? v / weekdayCount[i] : 0),
      goalNow: g, goalUpcoming: goals.length && goals[goals.length - 1].from > now ? goals[goals.length - 1] : null,
      firstYear: days.size ? dateOf(Math.min(...days.keys())).getUTCFullYear() : y,
      dateOf, startOfDay, dayOf, hourly, startHour: o.dayStartHour, dailyAt: di => goalAt(startOfDay(di)).daily * 60,
    };
  }

  root.MiniMiniStats = { compute };
})(globalThis);
