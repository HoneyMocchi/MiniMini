// 미리보기와 시험에 쓰는 가짜 원장입니다. 같은 seed면 언제나 같은 기록이 나옵니다.
(function (root) {
  'use strict';

  function rng(seed) {
    return function () {
      seed = seed + 0x6D2B79F5 | 0;
      let t = Math.imul(seed ^ seed >>> 15, 1 | seed);
      t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t;
      return ((t ^ t >>> 14) >>> 0) / 4294967296;
    };
  }

  function beats(opt) {
    const o = Object.assign({ seed: 7, days: 220, endUtcMs: Date.UTC(2026, 11, 6), tzMin: 540 }, opt);
    const r = rng(o.seed), out = [], used = new Set();
    const startDay = Math.floor(o.endUtcMs / 86400000) - o.days;
    const starts = [5.5, 10, 12, 15, 20, 22, 0.5];   // 현지 시각
    for (let d = 0; d < o.days; d++) {
      if (d >= 90 && d < 99) continue;   // 쉬어 간 9일
      if (r() < 0.2) continue;
      const di = startDay + d, n = 1 + Math.floor(r() * (r() < 0.3 ? 4 : 2));
      for (let i = 0; i < n; i++) {
        const h = starts[Math.floor(r() * starts.length)], len = 15 + Math.floor(r() * r() * 140);
        const m0 = di * 1440 + Math.round(h * 60) - o.tzMin + (h < 4 ? 1440 : 0);
        for (let j = 0; j < len; j++) {
          const m = m0 + j;
          if (used.has(m) || r() < 0.03) continue;
          used.add(m);
          out.push({ m, s: r() < 0.85 ? 60 : 30 + Math.floor(r() * 30), k: 2 + Math.floor(r() * 10) });
        }
      }
    }
    return out.sort((a, b) => a.m - b.m);
  }

  // 하루 6시간 안팎으로 작업하는 사람의 예시입니다(화면의 예시 기록). 오늘 것은 지금 시각까지만 넣습니다.
  function worker(opt) {
    const o = Object.assign({ seed: 11, days: 210, tzMin: 540 }, opt), r = rng(o.seed), out = [];
    const now = Math.floor(o.endUtcMs / 60000), today = Math.floor((now + o.tzMin - 240) / 1440);
    for (let di = today - o.days; di <= today; di++) {
      const wd = new Date(di * 86400000).getUTCDay(), off = wd === 0 ? .7 : wd === 6 ? .5 : .06;
      if (r() < off || (today - di > 100 && today - di < 107)) continue;   // 쉬는 날과 일주일 휴가
      const plan = wd % 6 ? [[9.5, 130], [13.2, 140], [16.2, 90], [21, 70]] : [[14, 100], [20, 60]];
      for (const [h, len] of plan) {
        if (r() < .14) continue;
        const from = di * 1440 + Math.round((h + r() * .6) * 60) - o.tzMin, n = Math.round(len * (.65 + r() * .6));
        for (let m = from; m < from + n && m < now; m++) if (r() > .03) out.push({ m, s: r() < .85 ? 60 : 30 + Math.floor(r() * 30), k: 2 + Math.floor(r() * 10) });
      }
    }
    return out;
  }

  root.MiniMiniMock = { beats, worker, rng };
})(globalThis);
