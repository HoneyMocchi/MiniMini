// 업적 배지를 SVG 문자열로 그립니다. 모양 · 재질 · 무늬 · 문양 · 숫자를 조합해서 배지마다 다른 얼굴을 만들고,
// 동전처럼 옆면 두께 · 빗각 · 지나가는 빛 · 반짝이를 더합니다. 움직임은 SVG 안의 SMIL이라 따로 스크립트가 돌지 않습니다.
(function (root) {
  'use strict';

  // 문양: 24 단위 상자, 선 그림. fill="currentColor"인 요소만 칠합니다.
  const ICON = {
    pencil: '<path d="M4 20l1.2-4.3L15.8 5.1a2 2 0 0 1 2.9 0l.2.2a2 2 0 0 1 0 2.9L8.3 18.8z"/><path d="M14 7l3 3"/>',
    brush: '<path d="M20 4c-3.5 1.4-7.4 5-9.4 7.6l1.8 1.8C15 11.4 18.6 7.5 20 4z"/><path d="M10 13c-2.2 0-3.6 1.4-3.6 3.4 0 1.4-.8 2.3-2.4 2.6 1.2 1 2.6 1.4 4 1.4 2.8 0 4.2-1.8 4.2-3.8z"/>',
    hourglass: '<path d="M7 3h10M7 21h10"/><path d="M8 3v2.5c0 2 4 4.5 4 6.5s-4 4.5-4 6.5V21M16 3v2.5c0 2-4 4.5-4 6.5s4 4.5 4 6.5V21"/>',
    target: '<circle cx="12" cy="12" r="8.5"/><circle cx="12" cy="12" r="4.5"/><circle cx="12" cy="12" r="1.2" fill="currentColor"/>',
    calendar: '<rect x="4" y="5.5" width="16" height="14.5" rx="2.5"/><path d="M4 10h16M8.5 3.5v4M15.5 3.5v4"/><circle cx="12" cy="15" r="1.3" fill="currentColor"/>',
    return: '<path d="M9 14L4.5 9.5 9 5"/><path d="M4.5 9.5H14a5.5 5.5 0 0 1 0 11h-3"/>',
    flame: '<path d="M12 3c.8 3 5.5 5.2 5.5 10.2a5.5 5.5 0 0 1-11 .3c0-2.2 1-3.7 2.2-4.8.1 2 1.1 3.1 2.3 3.3-.5-3 .2-6 1-9z"/>',
    crown: '<path d="M4 17.5L3 7.5l5 4 4-6.5 4 6.5 5-4-1 10z"/><path d="M4.5 20.5h15"/>',
    layers: '<path d="M12 3.5l8.5 4.5-8.5 4.5L3.5 8z"/><path d="M3.5 12l8.5 4.5 8.5-4.5"/><path d="M3.5 16l8.5 4.5 8.5-4.5"/>',
    bolt: '<path d="M13.5 2.5L5 13.5h6l-1 8 8.5-11h-6z"/>',
    sparkle: '<path d="M11 3l1.9 5.6 5.6 1.9-5.6 1.9L11 18l-1.9-5.6-5.6-1.9 5.6-1.9z"/><path d="M19 15v5M16.5 17.5h5"/>',
    star: '<path d="M12 3.2l2.7 5.6 6.1.9-4.4 4.3 1 6.1-5.4-2.9-5.4 2.9 1-6.1-4.4-4.3 6.1-.9z"/>',
    mountain: '<path d="M2.5 20l6.5-10.5 3.8 6 2.4-3.5 6.3 8z"/><path d="M9 9.5V3.5l4.5 1.6L9 6.8"/>',
    clock: '<circle cx="12" cy="12" r="8.5"/><path d="M12 7.5V12l3 2"/>',
    scribble: '<path d="M3 16.5c2.5-5 4.6-7.5 6.4-6.4 2 1.2-1.6 5.6.6 6.3 2.3.7 3.9-8.4 7-8.4 1.8 0 2.3 2 4 2"/>',
    sunrise: '<path d="M3 17h18M6 20.5h12"/><path d="M7 17a5 5 0 0 1 10 0"/><path d="M12 5.5v3M5.2 9.8l2 1.4M18.8 9.8l-2 1.4"/>',
    moon: '<path d="M19.5 14.5A8 8 0 1 1 9.5 4.5a6.5 6.5 0 0 0 10 10z"/><circle cx="17" cy="6" r=".9" fill="currentColor"/>',
    bowl: '<path d="M3.5 11.5h17a8.5 8.5 0 0 1-17 0z"/><path d="M8.5 8c0-1.2 1-1.3 1-2.5M12 8c0-1.2 1-1.3 1-2.5M15.5 8c0-1.2 1-1.3 1-2.5"/>',
    palette: '<path d="M12 3.5a8.5 8.5 0 1 0 0 17c1.4 0 1.9-.9 1.9-1.8 0-1.2-1-1.4-1-2.4 0-.9.8-1.4 1.8-1.4h1.8a4 4 0 0 0 4-4C20.5 6.7 16.7 3.5 12 3.5z"/><circle cx="7.8" cy="11" r="1.2" fill="currentColor"/><circle cx="10.5" cy="7.3" r="1.2" fill="currentColor"/><circle cx="15" cy="7.6" r="1.2" fill="currentColor"/>',
    gift: '<rect x="4" y="10" width="16" height="10" rx="1.5"/><path d="M3 7h18v3H3zM12 7v13"/><path d="M12 7c-1.5-3.6-5.5-3.4-5-.6M12 7c1.5-3.6 5.5-3.4 5-.6"/>',
    flower: '<circle cx="12" cy="12" r="2.2" fill="currentColor"/><path d="M12 9.8C9.6 7.5 10 3.5 12 3.5s2.4 4 0 6.3zM14.1 11.3c1.6-2.9 5.5-3.7 6.1-1.8s-2.8 4-6.1 1.8zM13.3 13.8c3.3.3 5.1 3.8 3.5 5s-4.4-1.8-3.5-5zM10.7 13.8c.9 3.2-1.9 6.2-3.5 5s.2-4.7 3.5-5zM9.9 11.3c-3.3 2.2-6.7.1-6.1-1.8s4.5-1.1 6.1 1.8z"/>',
    wave: '<path d="M2.5 10c2.4-2.6 4.6-2.6 7 0s4.6 2.6 7 0 3.6-2.2 5-2"/><path d="M2.5 15.5c2.4-2.6 4.6-2.6 7 0s4.6 2.6 7 0 3.6-2.2 5-2"/>',
    leaf: '<path d="M5 19C5 10.5 10.5 4.5 20 4.5c0 9.5-6 14.5-15 14.5z"/><path d="M5 19l8.5-8.5"/>',
    snowflake: '<path d="M12 2.5v19M3.8 7.2l16.4 9.6M3.8 16.8l16.4-9.6"/><path d="M9.3 4.2L12 6l2.7-1.8M9.3 19.8L12 18l2.7 1.8"/>',
    sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2.5V5M12 19v2.5M2.5 12H5M19 12h2.5M5.3 5.3l1.8 1.8M16.9 16.9l1.8 1.8M5.3 18.7l1.8-1.8M16.9 7.1l1.8-1.8"/>',
    heart: '<path d="M12 20s-8-5-8-11a4.5 4.5 0 0 1 8-2.8A4.5 4.5 0 0 1 20 9c0 6-8 11-8 11z"/>',
  };

  // 재질: 테두리 · 앞면 그라데이션, 옆면 색, 문양 색과 그 그림자 색, 후광 색(희귀 재질만)
  const METAL = {
    bronze: ['#F6D2AE', '#C9844F', '#7C4523', '#4A2913'],
    silver: ['#FFFFFF', '#C6CDD5', '#7A838E', '#3F454D'],
    gold: ['#FFF1BE', '#EBB64B', '#A5720F', '#5C3D05'],
    platinum: ['#FFFFFF', '#DDE9F2', '#95A9BB', '#4C5F70'],
  };
  const IRIS = ['#FF9AD5', '#8FD3FF', '#A6FFCB', '#FFE08A', '#FF9AD5'];
  function look(b) {
    if (b.mat === 'enamel') {
      const h = b.hue || 0;
      return { rim: [`hsl(${h} 30% 93%)`, `hsl(${h} 16% 62%)`, `hsl(${h} 24% 28%)`], face: [`hsl(${h} 92% 76%)`, `hsl(${h} 68% 53%)`, `hsl(${h} 62% 31%)`],
        edge: `hsl(${h} 26% 20%)`, ink: '#fff', hi: 'rgba(0,0,0,.32)', tail: [`hsl(${h} 70% 58%)`, `hsl(${h} 60% 38%)`] };
    }
    if (b.mat === 'obsidian') return { rim: IRIS, face: ['#646a80', '#2c2e3a', '#101117'], edge: '#3a3550', ink: '#fff', hi: 'rgba(0,0,0,.55)', glow: '#B79CFF', tail: ['#4a4e63', '#23252f'] };
    if (b.mat === 'iris') return { rim: IRIS, face: ['#FFD3EE', '#BDE5FF', '#CBFFE2', '#FFF1BC'], edge: '#8f7fc9', ink: '#5A4A9C', hi: 'rgba(255,255,255,.7)', linearFace: true, glow: '#FFC2EC', tail: ['#ffb3e2', '#9fd8ff'] };
    const m = METAL[b.mat] || METAL.silver;
    return { rim: [m[0], m[2], m[3]], face: [m[0], m[1], m[2]], edge: m[3], ink: m[3], hi: 'rgba(255,255,255,.65)', glow: b.mat === 'platinum' ? '#D8F0FF' : null, tail: [m[1], m[2]] };
  }

  const P = v => v.toFixed(2);
  function poly(n, r, rot, r2) {
    const pts = [], cnt = r2 ? n * 2 : n;
    for (let i = 0; i < cnt; i++) {
      const a = rot + i * Math.PI * 2 / cnt, rr = r2 && i % 2 ? r2 : r;
      pts.push(P(50 + rr * Math.cos(a)) + ' ' + P(50 + rr * Math.sin(a)));
    }
    return 'M' + pts.join('L') + 'Z';
  }
  function scallop(n, r) {
    const rin = r / 1.16, ar = 2 * rin * Math.sin(Math.PI / n) * 0.62;
    let d = '';
    for (let i = 0; i <= n; i++) {
      const a = -Math.PI / 2 + i * 2 * Math.PI / n, x = P(50 + rin * Math.cos(a)), y = P(50 + rin * Math.sin(a));
      d += i === 0 ? `M${x} ${y}` : `A${P(ar)} ${P(ar)} 0 0 1 ${x} ${y}`;
    }
    return d + 'Z';
  }
  const circle = r => `M${P(50 - r)} 50a${P(r)} ${P(r)} 0 1 0 ${P(2 * r)} 0a${P(r)} ${P(r)} 0 1 0 ${P(-2 * r)} 0Z`;
  // 단위 좌표(-1 ~ 1)로 쓴 경로를 반지름 r로 늘립니다.
  const unit = (r, src) => src.replace(/\{(-?[\d.]+)\}/g, (_, v) => P(50 + parseFloat(v) * r));
  function shapePath(shape, r) {
    switch (shape) {
      case 'hex': return poly(6, r, -Math.PI / 2);
      case 'octagon': return poly(8, r * 1.02, Math.PI / 8);
      case 'diamond': return poly(4, r * 1.04, -Math.PI / 2);
      case 'rosette': return scallop(10, r);
      case 'seal': return poly(20, r, -Math.PI / 2, r * 0.9);
      case 'star8': return poly(8, r, -Math.PI / 2, r * 0.8);
      case 'shield': return unit(r, 'M{-.86} {-.8}Q{0} {-1.04} {.86} {-.8}L{.86} {.06}Q{.86} {.62} {0} {1}Q{-.86} {.62} {-.86} {.06}Z');
      case 'drop': return unit(r, 'M{0} {-1}C{.5} {-.52} {.86} {-.12} {.86} {.24}C{.86} {.72} {.46} {1} {0} {1}C{-.46} {1} {-.86} {.72} {-.86} {.24}C{-.86} {-.12} {-.5} {-.52} {0} {-1}Z');
      default: return circle(r);
    }
  }
  const CENTER_Y = { drop: 55, shield: 47 };
  const R = 43, EDGE = 3.2;

  function hash(s) { let h = 2166136261; for (let i = 0; i < s.length; i++) h = Math.imul(h ^ s.charCodeAt(i), 16777619); return h >>> 0; }
  function rand(seed) { return () => (seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0) / 4294967296; }

  function pattern(p, seed) {
    if (p === 'rays') {
      let d = '';
      for (let i = 0; i < 24; i += 2) {
        const a1 = i * Math.PI / 12, a2 = (i + 1) * Math.PI / 12;
        d += `M50 50L${P(50 + 75 * Math.cos(a1))} ${P(50 + 75 * Math.sin(a1))}L${P(50 + 75 * Math.cos(a2))} ${P(50 + 75 * Math.sin(a2))}Z`;
      }
      return `<path d="${d}" fill="#fff" opacity=".1"/>`;
    }
    if (p === 'dots') {
      const r = rand(seed);
      let s = '';
      for (let i = 0; i < 26; i++) s += `<circle cx="${P(r() * 100)}" cy="${P(r() * 100)}" r="${P(0.6 + r() * 1.3)}"/>`;
      return `<g fill="#fff" opacity=".38">${s}</g>`;
    }
    if (p === 'stripes') {
      let d = '';
      for (let x = -100; x < 200; x += 9) d += `M${x} 0l100 100`;
      return `<path d="${d}" stroke="#fff" stroke-width="3" opacity=".1"/>`;
    }
    if (p === 'waves') {
      let d = '';
      for (let y = 8; y < 100; y += 11) d += `M-5 ${y}q12.5 -6 25 0t25 0 25 0 25 0 25 0`;
      return `<path d="${d}" fill="none" stroke="#fff" stroke-width="1.6" opacity=".16"/>`;
    }
    return '';
  }

  function grad(id, stops, radial) {
    const st = stops.map((c, i) => `<stop offset="${P(i / (stops.length - 1))}" stop-color="${c}"/>`).join('');
    return radial ? `<radialGradient id="${id}" cx=".36" cy=".28" r=".9">${st}</radialGradient>` : `<linearGradient id="${id}" x1="0" y1="0" x2="1" y2="1">${st}</linearGradient>`;
  }
  function icon(name, cx, cy, s, color) {
    if (!ICON[name]) return '';
    const k = s / 24, w = (s >= 34 ? 3 : 2.4) / k;
    return `<g transform="translate(${P(cx - s / 2)} ${P(cy - s / 2)}) scale(${k.toFixed(4)})" style="color:${color}" fill="none" stroke="currentColor" stroke-width="${P(w)}" stroke-linecap="round" stroke-linejoin="round">${ICON[name]}</g>`;
  }
  function text(t, x, y, size, color, weight) {
    return `<text x="${P(x)}" y="${P(y)}" font-size="${size}" fill="${color}" text-anchor="middle" font-family="system-ui,-apple-system,'Segoe UI','Malgun Gothic',sans-serif" font-weight="${weight || 800}" letter-spacing="-.4">${t}</text>`;
  }
  const esc = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

  // 반복 움직임: 몇 초에 한 번 지나가는 빛줄기와, 가장자리에서 돋았다 사라지는 반짝이 셋. 배지마다 박자를 엇갈립니다.
  function shine(id, seed) {
    const dur = 4.2 + (seed % 5) * 0.45, begin = (seed % 37) / 10;
    return `<g clip-path="url(#${id}o)"><g transform="rotate(24 50 50)"><rect x="-40" y="-30" width="20" height="160" fill="url(#${id}s)">`
      + `<animate attributeName="x" values="-40;140;140" keyTimes="0;.32;1" dur="${P(dur)}s" begin="${P(begin)}s" repeatCount="indefinite"/></rect></g></g>`;
  }
  function sparkles(seed) {
    const r = rand(seed ^ 0x9e3779b9);
    let s = '';
    for (let i = 0; i < 3; i++) {
      const a = -Math.PI * (0.15 + r() * 0.7) + (i === 2 ? Math.PI * 0.75 : 0), d = R * (0.82 + r() * 0.2);
      const x = 50 + d * Math.cos(a), y = 50 + d * Math.sin(a), size = 3.2 + r() * 2.6;
      const dur = 2.6 + r() * 2.2, begin = r() * 3;
      const anim = attr => `<animate attributeName="${attr}" values="0;1;0;0" keyTimes="0;.1;.24;1" dur="${P(dur)}s" begin="${P(begin)}s" repeatCount="indefinite"/>`;
      s += `<g transform="translate(${P(x)} ${P(y)})"><g opacity="0">${anim('opacity')}`
        + `<path d="M0 -${P(size)}Q0 0 ${P(size)} 0Q0 0 0 ${P(size)}Q0 0 -${P(size)} 0Q0 0 0 -${P(size)}Z" fill="#fff">`
        + `<animateTransform attributeName="transform" type="scale" values="0;1;.2;0" keyTimes="0;.1;.24;1" dur="${P(dur)}s" begin="${P(begin)}s" repeatCount="indefinite"/></path></g></g>`;
    }
    return s;
  }

  // 겹쳐 얻은 단계(×5 · ×10 · ×25 …)는 배지를 감싸는 테로 보입니다. 동 → 은 → 금 → 백금 → 무지개 → 흑요석,
  // 그 뒤(×500부터)로는 흑요석 테에 무지개 빛이 돌고 후광이 붙습니다.
  const TIER_MAT = ['bronze', 'silver', 'gold', 'platinum', 'iris', 'obsidian'];
  const tierLook = t => look({ mat: TIER_MAT[Math.min(t, TIER_MAT.length) - 1] });
  const OBSIDIAN = ['#646a80', '#2c2e3a', '#101117'];
  function bezel(coin, tier, id, anim) {
    const L = tierLook(tier), p = shapePath(coin, R * 1.13), dark = tier >= TIER_MAT.length, top = tier > TIER_MAT.length;
    const stops = (c, extra) => c.map((v, i, a) => `<stop offset="${P(i / (a.length - 1))}" stop-color="${v}"/>`).join('') + (extra || '');
    let defs = `<linearGradient id="${id}t" x1="0" y1="0" x2="1" y2="1">${stops(dark ? OBSIDIAN : L.rim)}</linearGradient>`;
    let g = `<path d="${p}" transform="translate(0 ${EDGE})" fill="${dark ? '#08080c' : L.edge}"/>`
      + `<path d="${p}" fill="url(#${id}t)" stroke="#000" stroke-opacity=".28" stroke-width=".8"/>`;
    if (top) {   // 무지개 빛이 테를 따라 돕니다
      const spin = anim ? `<animateTransform attributeName="gradientTransform" type="rotate" values="0 .5 .5;360 .5 .5" dur="6s" repeatCount="indefinite"/>` : '';
      defs += `<linearGradient id="${id}u" x1="0" y1="0" x2="1" y2="1">${stops(IRIS, spin)}</linearGradient>`;
      g += `<path d="${shapePath(coin, R * 1.09)}" fill="none" stroke="url(#${id}u)" stroke-width="1.5"/>`;
    }
    g += `<path d="${shapePath(coin, R * 1.035)}" fill="#000" opacity=".38"/>`;
    return { defs, g, glow: top ? '#C9B2FF' : null, ink: dark ? '#fff' : L.ink };
  }

  let uid = 0;
  // 앞면과 뒷면이 같이 쓰는 몸통: 그림자 · 리본 · 후광 · 단계 테 · 옆면 · 테두리 · 앞면 · 무늬 · 광택 · 빗각
  function body(def, st, id) {
    const b = def.badge, L = look(b), ring = b.shape === 'ring', coin = b.shape === 'ribbon' || ring ? 'circle' : b.shape;
    const outer = shapePath(coin, R), inner = ring ? circle(R * 0.86) + circle(R * 0.62) : shapePath(coin, R * 0.85);
    const seed = hash(def.id), anim = st.earned && st.anim !== false;
    const bz = st.earned && st.tier > 0 ? bezel(coin, st.tier, id, anim) : null;
    if (bz && bz.glow && !L.glow) L.glow = bz.glow;
    let defs = (bz ? bz.defs : '') + grad(id + 'r', L.rim) + grad(id + 'f', L.face, !L.linearFace)
      + `<linearGradient id="${id}b" x1="0" y1="0" x2=".7" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".75"/><stop offset=".5" stop-color="#fff" stop-opacity="0"/><stop offset="1" stop-color="#000" stop-opacity=".45"/></linearGradient>`
      + `<clipPath id="${id}c"><path d="${inner}" clip-rule="evenodd"/></clipPath><clipPath id="${id}o"><path d="${outer}"/></clipPath>`;
    let under = '';
    if (st.shadow !== false) {
      defs += `<filter id="${id}h" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="1.8"/></filter>`;
      under += `<ellipse cx="50" cy="${b.shape === 'ribbon' ? 97 : 96.5}" rx="${b.shape === 'ribbon' ? 20 : 29}" ry="2.6" fill="#000" opacity=".42" filter="url(#${id}h)"/>`;
    }
    if (L.glow && st.earned) {
      defs += `<radialGradient id="${id}g"><stop offset=".55" stop-color="${L.glow}" stop-opacity=".55"/><stop offset="1" stop-color="${L.glow}" stop-opacity="0"/></radialGradient>`;
      under += `<circle cx="50" cy="50" r="50" fill="url(#${id}g)" opacity=".6">${anim ? '<animate attributeName="opacity" values=".35;.8;.35" dur="3.6s" repeatCount="indefinite"/>' : ''}</circle>`;
    }
    if (b.shape === 'ribbon') {
      under += `<path d="M40 64L27 97L34.5 92.5L40.5 99L52 69Z" fill="${L.tail[1]}"/><path d="M60 64L73 97L65.5 92.5L59.5 99L48 69Z" fill="${L.tail[0]}"/>`;
    }
    let g = (bz ? bz.g : '') + `<path d="${outer}" transform="translate(0 ${EDGE})" fill="${L.edge}" stroke="${L.edge}" stroke-width="3" stroke-linejoin="round"/>`;
    g += `<path d="${outer}" fill="url(#${id}r)" stroke="url(#${id}r)" stroke-width="3" stroke-linejoin="round"/>`;
    g += `<path d="${inner}" fill="url(#${id}f)" fill-rule="evenodd"/>`;
    g += `<g clip-path="url(#${id}c)">${pattern(b.pat, seed)}<ellipse cx="50" cy="24" rx="40" ry="21" fill="#fff" opacity=".17"/></g>`;
    g += `<path d="${inner}" fill="none" stroke="url(#${id}b)" stroke-width="1.6"/>`;
    if (ring) g += `<circle cx="50" cy="50" r="${P(R * 0.56)}" fill="#1B1C22"/><circle cx="50" cy="50" r="${P(R * 0.56)}" fill="none" stroke="#000" stroke-opacity=".5" stroke-width="1.2"/>`;
    if (anim) defs += `<linearGradient id="${id}s" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#fff" stop-opacity="0"/><stop offset=".5" stop-color="#fff" stop-opacity=".55"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient>`;
    const frame = b.shape === 'ribbon' ? 'translate(6 1) scale(.88)' : '';
    return { b, L, ring, seed, anim, defs, under, g, frame, bz, cy: CENTER_Y[b.shape] || 50 };
  }

  function wrap(def, st, id, x) {
    let content = x.under + `<g${x.frame ? ` transform="${x.frame}"` : ''}>${x.g}${x.top || ''}</g>`;
    let defs = x.defs;
    if (!st.earned) {
      defs += `<filter id="${id}l"><feColorMatrix type="saturate" values="0"/></filter>`;
      content = `<g filter="url(#${id}l)" opacity=".34">${content}</g>`;
    }
    const size = st.size || 96;
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100" width="${size}" height="${size}" role="img" aria-label="${esc(def.name)}" overflow="visible"><defs>${defs}</defs>${content}</svg>`;
  }

  function svg(def, st) {
    st = st || {};
    const id = 'hb' + (++uid), x = body(def, st, id), b = x.b, L = x.L, cy = x.cy;
    // 문양과 숫자는 그림자를 한 번 깔고 그 위에 그려서 새긴 것처럼 보이게 합니다.
    const both = f => f(L.hi, 0.9) + f(L.ink, 0);
    let top = '';
    if (x.ring) {
      const t = b.text || '', fs = t.length <= 2 ? 24 : t.length === 3 ? 19 : 15;
      top += text(esc(t), 50, 50 + fs * 0.35, fs, '#fff');
    } else if (b.text) {
      const t = esc(b.text), fs = b.text.length <= 2 ? 27 : b.text.length === 3 ? 22 : 18;
      const ty = cy + (b.sub ? 13 : 16), subFs = b.sub && b.sub.length > 2 ? 7.5 : 8.5;
      top += both((c, o) => icon(b.icon, 50, cy - 17 + o, 22, c) + text(t, 50, ty + o, fs, c) + (b.sub ? text(esc(b.sub), 50, ty + 10.5 + o, subFs, c, 700) : ''));
    } else {
      top += both((c, o) => icon(b.icon, 50, cy + o, 40, c));
    }
    if (x.anim) top += shine(id, x.seed) + sparkles(x.seed);
    x.top = top;
    let out = wrap(def, st, id, x);
    if (st.earned && st.count > 1) {
      const n = count(st.count), fs = [11, 11, 9, 7.5, 6.5][Math.min(4, n.length)];
      // 단계가 있으면 횟수 칩도 테와 같은 재질입니다
      const chip = x.bz ? `<circle cx="85" cy="85" r="10.5" fill="url(#${id}t)" stroke="#000" stroke-opacity=".35"/>` : `<circle cx="85" cy="85" r="10.5" fill="#111216" stroke="#fff" stroke-opacity=".28"/>`;
      out = out.replace(/<\/svg>$/, chip + text(n, 85, 85 + fs * 0.36, fs, x.bz ? x.bz.ink : '#fff') + '</svg>');
    }
    return out;
  }
  const count = n => n < 1000 ? String(n) : n < 10000 ? (Math.floor(n / 100) / 10) + 'k' : Math.floor(n / 1000) + 'k';

  // 뒷면: 이름 · 처음 얻은 날 · 횟수를 새깁니다. 큰 화면에서 동전을 뒤집으면 보입니다.
  function back(def, st) {
    st = Object.assign({}, st || {}, { anim: false });
    const id = 'hb' + (++uid), x = body(def, st, id), L = x.L, cy = x.cy;
    const lines = [], words = String(def.name).split(' ');
    for (const w of words) { const last = lines[lines.length - 1]; if (last && (last + ' ' + w).length <= 6) lines[lines.length - 1] = last + ' ' + w; else lines.push(w); }
    const ink = x.ring ? '#fff' : L.ink, hi = x.ring ? 'rgba(0,0,0,.4)' : L.hi;
    const n = lines.length, fs = n > 2 ? 9 : 11, y0 = cy - (n - 1) * fs * 0.6 - (st.date ? 4 : 0);
    let top = '';
    for (const [c, o] of [[hi, 0.8], [ink, 0]]) {
      lines.forEach((l, i) => { top += text(esc(l), 50, y0 + i * fs * 1.15 + o, fs, c); });
      if (st.date) top += text(esc(st.date), 50, y0 + n * fs * 1.15 + 3 + o, 7, c, 600);
      if (st.count > 1) top += text('× ' + st.count, 50, y0 + n * fs * 1.15 + 12 + o, 7, c, 600);
    }
    x.top = top;
    return wrap(def, st, id, x);
  }

  root.MiniMiniBadge = { svg, back, ICON };
})(globalThis);
