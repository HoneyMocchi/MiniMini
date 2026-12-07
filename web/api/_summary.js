// 기록 사본 → 친구에게 보여 줄 요약. 화면(app.html)과 같은 계산(lib)을 씁니다. 몇 시 몇 분에 그렸는지 같은 시간표는 넣지 않습니다.
import '../lib/achievements.js';
import '../lib/stats.js';

const A = globalThis.MiniMiniAchievements, S = globalThis.MiniMiniStats;

export function cleanNick(s) {
  const t = String(s || '').replace(/[\u0000-\u001f\u007f<>]/g, '').replace(/\s+/g, ' ').trim();
  return t.slice(0, 20) || null;
}

export function summarize(data, nowMs = Date.now()) {
  const beats = data.beats.filter(a => Array.isArray(a) && a.length >= 2).map(a => ({ m: +a[0], s: +a[1], k: +a[2] || 0 }));
  const opt = { tzMin: data.tzMin | 0, goals: data.goals, nowMinute: Math.floor(nowMs / 60000) };
  const st = S.compute(beats, opt), res = A.evaluate(beats, opt);
  const curWk = Math.floor((st.today + 3) / 7);
  const streak = res.summary.lastGoalWeek != null && res.summary.lastGoalWeek >= curWk - 1 ? res.summary.streak : 0;
  const seen = new Set(), recent = [];
  for (let i = res.events.length - 1; i >= 0 && recent.length < 3; i--) {
    const e = res.events[i];
    if (seen.has(e.id)) continue;
    seen.add(e.id);
    const got = res.earned.get(e.id) || {};
    // 얻은 때는 날짜만 남깁니다(몇 시 몇 분인지는 친구에게 보이지 않게).
    recent.push({ def: res.defs.get(e.id), n: got.n || 1, stack: got.stack || 0, date: st.dateOf(st.dayOf(got.first || e.at)).toISOString().slice(0, 10) });
  }
  return {
    v: 1,
    nick: cleanNick(data.nick) || '이름 없음',
    at: +data.at || Math.floor(nowMs / 1000),
    version: String(data.version || ''),
    // 이 시각(유닉스 초)이 지나면 화면은 그날 · 그 주를 0으로 봅니다(그 뒤로 새로 올라온 기록이 없다는 뜻).
    day: { end: st.startOfDay(st.today + 1) * 60, sec: st.todaySec, goal: st.dailyGoal },
    week: { end: st.startOfDay(st.week.cells[0].di + 7) * 60, sec: st.week.sec, days: st.week.days, goal: st.week.goal },
    streak,
    level: res.level.level,
    total: st.total,
    recent,
  };
}
