// app.html의 화면 다섯 개를 브라우저 없이 그려 봅니다. DOM은 무엇이든 받아 주는 가짜로 두고, 만들어진 HTML 문자열만 확인합니다.
import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
import test from 'node:test';

const dir = new URL('../', import.meta.url);
const read = p => readFileSync(new URL(p, dir), 'utf8');

// 아무 속성이나 읽고 부를 수 있는 가짜 객체입니다. 쓴 값은 기억하고, 같은 이름 · 같은 인자로 다시 부르면 같은 가짜를 돌려줍니다.
function fake() {
  const store = new Map(), calls = new Map();
  const target = function () {};
  return new Proxy(target, {
    get(_, k) {
      if (k === Symbol.toPrimitive) return () => '';
      if (store.has(k)) return store.get(k);
      const f = fake();
      store.set(k, f);
      return f;
    },
    set(_, k, v) { store.set(k, v); return true; },
    apply(_, __, args) {
      const key = typeof args[0] === 'string' ? args[0] : '';
      if (!calls.has(key)) calls.set(key, fake());
      return calls.get(key);
    },
  });
}

function boot() {
  const html = read('app.html');
  const inline = html.match(/<script>([\s\S]*?)<\/script>/)[1];
  const ctx = vm.createContext({
    console, Date, Math, Map, Set, Array, Object, JSON, Number, String, URLSearchParams, Promise, setTimeout, clearTimeout,
    location: { protocol: 'file:', search: '', hash: '' },
    document: fake(), matchMedia: () => ({ matches: false }), requestAnimationFrame: () => 0, cancelAnimationFrame: () => {},
    addEventListener: () => {}, setInterval: () => 0, innerWidth: 1200, performance: { now: () => 0 },
  });
  ctx.globalThis = ctx;
  for (const lib of ['lib/achievements.js', 'lib/stats.js', 'lib/badge.js', 'lib/mock.js']) vm.runInContext(read(lib), ctx, { filename: lib });
  vm.runInContext(inline, ctx, { filename: 'app.html' });
  return ctx;
}

test('화면 다섯 개가 예시 기록으로 그려짐', async () => {
  const ctx = boot();
  await new Promise(r => setTimeout(r, 0));   // load()가 끝나기를 기다립니다
  const views = { today: ['ring', '이번 주', '최근 업적', '점'], records: ['<svg', '날마다', '<table'], stats: ['최고 기록', '최근 12주', 'barmark'], badges: ['업적', 'class="b'], settings: ['목표', '측정', '작업 내역 로그', '내일부터 적용', 'GitHub 저장소', '데이터 폴더 열기'] };
  for (const [v, must] of Object.entries(views)) {
    const out = vm.runInContext(`location.hash = '#${v}'; render(); document.getElementById('main').innerHTML`, ctx);
    assert.equal(typeof out, 'string', v);
    for (const m of must) assert.ok(out.includes(m), `${v} 화면에 "${m}"이 없습니다`);
    const bad = out.match(/.{0,60}(undefined|NaN).{0,20}/);
    assert.ok(!bad, `${v} 화면에 ${bad && bad[0]}`);
  }
});

test('설정에서 목표를 바꾸면 내일부터 적용으로 남음(예시 모드)', async () => {
  const ctx = boot();
  await new Promise(r => setTimeout(r, 0));
  const before = vm.runInContext('state.goals.length', ctx);
  await vm.runInContext(`(async () => {
    state.goals = [...state.goals, Object.assign({ from: st.startOfDay(st.today + 1) }, { daily: 60, weekly: 3, monthly: 0, yearly: 0 })];
    await load();
  })()`, ctx);
  assert.equal(vm.runInContext('state.goals.length', ctx), before + 1);
  assert.equal(vm.runInContext('st.goalUpcoming && st.goalUpcoming.daily', ctx), 60);
  assert.equal(vm.runInContext('st.dailyGoal', ctx), 120 * 60, '오늘 목표는 그대로');
});

test('실제 기록: 이번 분(live)이 오늘에 더해지고, 측정 상태가 설정에 보임', async () => {
  const ctx = boot();
  await new Promise(r => setTimeout(r, 0));
  const out = await vm.runInContext(`(async () => {
    const now = Math.floor(Date.now() / 60000);
    state = Object.assign({}, state, { demo: false, mock: null, beats: [[now - 2, 60, 4], [now - 1, 60, 2]], live: [now, 30, 0],
      sense: { counting: true, pen: 'wacomMouse', penAgo: 3, history: 'C:\\\\Users\\\\a\\\\ps-history.txt', historyOpen: true, historyAgo: 125 } });
    await load();
    location.hash = '#today'; render();
    const today = document.getElementById('main').innerHTML;
    location.hash = '#settings'; render();
    return { sec: st.todaySec, today, settings: document.getElementById('main').innerHTML };
  })()`, ctx);
  assert.equal(out.sec, 150, '60 + 60 + 이번 분 30초');
  assert.ok(out.today.includes('class="live"'), '재는 중 표시');
  assert.ok(out.settings.includes('와콤(Wintab) · 방금'));
  assert.ok(out.settings.includes('ps-history.txt · 2분 전'));
  assert.ok(out.settings.includes('data-hist="clear"'));
});
