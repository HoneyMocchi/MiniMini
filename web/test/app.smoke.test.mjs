// app.html의 화면 여섯 개를 브라우저 없이 그려 봅니다. DOM은 무엇이든 받아 주는 가짜로 두고, 만들어진 HTML 문자열만 확인합니다.
import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
import test from 'node:test';

const dir = new URL('../', import.meta.url);
const read = p => readFileSync(new URL(p, dir), 'utf8');
const WEB_VERSION = /const WEB_VERSION = '([^']+)'/.exec(read('app.html'))[1];

test('웹 버전 = PC 버전(pc/src/Program.cs)', () => {
  const pc = /AssemblyInformationalVersion\("([^"]+)"\)/.exec(read('../pc/src/Program.cs'))[1];
  assert.equal(WEB_VERSION, pc, 'app.html의 WEB_VERSION을 PC 버전과 같이 올려 주십시오');
});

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

function boot(extra) {
  const html = read('app.html');
  const inline = html.match(/<script>([\s\S]*?)<\/script>/)[1];
  const mem = new Map();
  const ctx = vm.createContext(Object.assign({
    console, Date, Math, Map, Set, Array, Object, JSON, Number, String, URLSearchParams, Promise, setTimeout, clearTimeout,
    TextEncoder, Response, Blob, DecompressionStream,
    location: { protocol: 'file:', hostname: '', search: '', hash: '' },
    localStorage: { getItem: k => mem.get(k) ?? null, setItem: (k, v) => mem.set(k, String(v)) },
    document: fake(), matchMedia: () => ({ matches: false }), requestAnimationFrame: () => 0, cancelAnimationFrame: () => {},
    addEventListener: () => {}, setInterval: () => 0, innerWidth: 1200, performance: { now: () => 0 },
  }, extra || {}));
  ctx.globalThis = ctx;
  for (const lib of ['lib/achievements.js', 'lib/stats.js', 'lib/badge.js', 'lib/mock.js', 'lib/qr.js']) vm.runInContext(read(lib), ctx, { filename: lib });
  vm.runInContext(inline, ctx, { filename: 'app.html' });
  return ctx;
}

test('화면 여섯 개가 예시 기록으로 그려짐', async () => {
  const ctx = boot();
  await new Promise(r => setTimeout(r, 0));   // load()가 끝나기를 기다립니다
  const views = { today: ['ring', '이번 주', '최근 업적', '점'], records: ['<svg', '날마다', '<table'], stats: ['최고 기록', '최근 12주', 'barmark'], badges: ['업적', 'class="b'], friends: ['친구', 'class="card fr"', '<span class="fr-me">나</span>'], settings: ['목표', '측정', '작업 내역 로그', '내일부터 적용', 'GitHub 저장소', '데이터 폴더 열기', 'data-pick-theme="system"', 'data-pick-theme="pink"', '민트'] };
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

test('설정: 기록 공유를 켜면 별명 · 초대 코드 · 친구 · QR', async () => {
  const ctx = boot();
  await new Promise(r => setTimeout(r, 0));
  const out = vm.runInContext(`state = Object.assign({}, state, { share: { on: true, nick: '하<나>', link: 'https://minimini-view.vercel.app/?k=${'a'.repeat(32)}', at: Date.now() / 1000 - 130, error: false } });
    friendsData = { on: true, me: { fid: 'x', nick: '하나' }, friends: [{ fid: 'abcdefghijklmnop', nick: '둘', at: Date.now() / 1000 - 60, day: { end: 0, sec: 99, goal: 60 } }] }; friendsAt = Date.now();
    location.hash = '#settings'; render(); document.getElementById('main').innerHTML`, ctx);
  assert.ok(out.includes('기록 공유') && out.includes('id="share" checked'));
  assert.ok(out.includes('id="nick"') && out.includes('value="하&lt;나&gt;"'), '별명 칸(이스케이프)');
  assert.ok(out.includes('id="invite"') && out.includes('id="accept"') && out.includes('data-unfriend="abcdefghijklmnop"'));
  assert.ok(out.includes('aria-label="QR"') && out.includes('링크 복사') && out.includes('2분 전 보냄'));
  const fr = vm.runInContext(`location.hash = '#friends'; render(); document.getElementById('main').innerHTML`, ctx);
  assert.ok(fr.includes('둘') && fr.includes('1분 전 기록') && fr.includes('0분'), '지난날 요약은 0으로');
  vm.runInContext(`location.hash = '#settings'`, ctx);
  const off = vm.runInContext(`state.share = { on: false }; render(); document.getElementById('main').innerHTML`, ctx);
  assert.ok(off.includes('id="share" ') && !off.includes('aria-label="QR"'));
});

// 아이폰: PC가 올린 사본(gzip)을 받아 보기만 합니다
const K = 'abcdefghijklmnopqrstuvwxyz234567';
const phoneLoc = (search = '?k=' + K) => ({ location: { protocol: 'https:', hostname: 'minimini-view.vercel.app', search, hash: '' } });
test('아이폰: 사본을 받아 오늘 · 업적을 그리고, 설정은 없음', async () => {
  const { gzipSync } = await import('node:zlib');
  const now = Math.floor(Date.now() / 60000), at = Math.floor(Date.now() / 1000) - 300;
  const beats = Array.from({ length: 40 }, (_, i) => [now - 60 + i, 60, 3]);
  const body = gzipSync(JSON.stringify({ v: 1, at, version: '0.3.0', tzMin: 540, goals: [], beats }));
  const asked = [];
  const ctx = boot(Object.assign(phoneLoc(), { fetch: async url => { asked.push(url); return new Response(body, { status: 200 }); } }));
  await new Promise(r => setTimeout(r, 50));
  assert.deepEqual(asked, ['api/data?k=' + K]);
  const out = vm.runInContext(`location.hash = '#today'; render(); ({ main: document.getElementById('main').innerHTML, sec: st.todaySec, views: VIEWS.map(v => v[0]).join(','), saved: localStorage.getItem('minimini.k') })`, ctx);
  assert.equal(out.views, 'today,records,stats,badges,friends');
  assert.ok(out.main.includes('PC 기록 · 5분 전'), out.main.slice(0, 300));
  assert.ok(out.main.includes('MiniMini ' + WEB_VERSION + ' · PC 0.3.0'), '아이폰 화면 아래에 버전');
  assert.ok(out.sec >= 0);
  assert.equal(out.saved, K, '링크의 k를 기억');
  const badges = vm.runInContext(`location.hash = '#badges'; render(); document.getElementById('main').innerHTML`, ctx);
  assert.ok(badges.includes('첫 획'));
});

test('아이폰: k가 없거나 사본이 없으면 안내', async () => {
  const msg = async (loc, status) => {
    const ctx = boot(Object.assign(loc, { fetch: async () => new Response('none', { status }) }));
    await new Promise(r => setTimeout(r, 20));
    return vm.runInContext(`document.getElementById('main').innerHTML`, ctx);
  };
  assert.ok((await msg(phoneLoc(''), 200)).includes('아이폰 링크를 열어'));
  assert.ok((await msg(phoneLoc(), 404)).includes('아직 PC에서 보낸 기록이 없습니다'));
});

test('아이폰: 친구 화면은 링크의 k로 요약을 받아 그림', async () => {
  const { gzipSync } = await import('node:zlib');
  const now = Math.floor(Date.now() / 60000), at = Math.floor(Date.now() / 1000);
  const body = gzipSync(JSON.stringify({ v: 1, at, version: '0.3.2', tzMin: 540, goals: [], beats: [[now - 1, 60, 3]] }));
  const asked = [];
  const friends = { on: true, me: { fid: 'aaaaaaaaaaaaaaaa', nick: '나나' }, friends: [{ fid: 'bbbbbbbbbbbbbbbb', nick: '<i>셋</i>', at: at - 30, day: { end: at + 600, sec: 1800, goal: 3600 }, week: { end: at + 600, sec: 7200, days: 2, goal: 5 }, streak: 3, recent: [] }] };
  const ctx = boot(Object.assign(phoneLoc(), { fetch: async url => { asked.push(url); return url.startsWith('api/friends') ? new Response(JSON.stringify(friends), { status: 200 }) : new Response(body, { status: 200 }); } }));
  await new Promise(r => setTimeout(r, 50));
  vm.runInContext(`location.hash = '#friends'; render()`, ctx);
  await new Promise(r => setTimeout(r, 20));
  const out = vm.runInContext(`render(); document.getElementById('main').innerHTML`, ctx);
  assert.ok(asked.includes('api/friends?k=' + K));
  assert.ok(out.includes('&lt;i&gt;셋&lt;/i&gt;') && !out.includes('<i>셋'), '별명은 이스케이프');
  assert.ok(out.includes('30분') && out.includes('2 / 5일') && out.includes('3주') && out.includes('나나'));
});

// 앱을 실행하는 기기의 시간대가 달라도 통합 원장의 날짜와 취침 기준은 같아야 합니다.
test('미니미 생활일은 통합 시간대의 04시에 넘어가고 자정에 끊기지 않음', () => {
  const ctx = boot();
  const day = Date.UTC(2026,11,18)/86400000;
  for(const offset of [540,0,-480]){
    const midnight = (day+1)*86400000-offset*60000;
    const beats = [];
    for(let d=1;d<=28;d++){
      const m = midnight/60000-d*1440+120;
      for(let i=0;i<60;i++) beats.push({m:m+i,s:60,k:1});
    }
    const stats=ctx.MiniMiniStats.compute(beats,{tzMin:offset,nowMinute:midnight/60000});
    assert.equal(stats.today,day);
    assert.equal(ctx.buddyShift(stats,day),217);
    for(const min of [-1,0,1,60,239,240]){
      const time = midnight+min*60000;
      const plan=ctx.buddyRoutine(new Date(time),stats);
      assert.equal(plan.kind==='sleep',min>=239);
      assert.equal(plan.shift,ctx.buddyShift(stats,min>=240?day+1:day));
      assert.ok(plan.until>time);
      if(min===239)assert.equal(plan.until,midnight+240*60000);
    }
  }
});

test('미니미 리듬은 짧은 기록이 이어진 뒤 8주 전 기록이 빠져도 하루 20분 이내로 변함', () => {
  const ctx=boot();
  for(const [first,last] of [[8,2],[2,8]]){
    const stats={hourly:new Map(),startHour:4};
    for(let d=0;d<=56;d++){
      const bins=new Uint16Array(24);
      bins[((d===56?last:first)+20)%24]=d===0||d===56?3600:1;
      stats.hourly.set(d,bins);
    }
    const previous=ctx.buddyShift(stats,56),next=ctx.buddyShift(stats,57);
    assert.ok(Math.abs(next-previous)<=20);
    assert.ok(Math.abs(previous)<=2);
    assert.ok(Math.abs(next)>=7);
  }
});
