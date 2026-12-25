// What our icons are drawn with: grounds with light falling in from above, and panes of frosted glass on them.
let id = 0, defs = '';
const uid = () => 'i' + id++;
/** A gradient from top to bottom, or along (x1, y1, x2, y2) of the shape. */
const lin = (stops, at = [0, 0, 0, 1]) => { const n = uid(); defs += `<linearGradient id="${n}" x1="${at[0]}" y1="${at[1]}" x2="${at[2]}" y2="${at[3]}">${stops.map((s, i) => { const [c, o = 1, p = i / (stops.length - 1)] = [].concat(s); return `<stop offset="${p}" stop-color="${c}" stop-opacity="${o}"/>` }).join('')}</linearGradient>`; return `url(#${n})` };
const rad = (stops, cx = .5, cy = .5, r = .5) => { const n = uid(); defs += `<radialGradient id="${n}" cx="${cx}" cy="${cy}" r="${r}">${stops.map((s, i) => { const [c, o = 1, p = i / (stops.length - 1)] = [].concat(s); return `<stop offset="${p}" stop-color="${c}" stop-opacity="${o}"/>` }).join('')}</radialGradient>`; return `url(#${n})` };
const soft = s => { const n = uid(); defs += `<filter id="${n}" x="-60%" y="-60%" width="220%" height="220%"><feGaussianBlur stdDeviation="${s}"/></filter>`; return `url(#${n})` };
const clip = d => { const n = uid(); defs += `<clipPath id="${n}"><path d="${d}" clip-rule="evenodd"/></clipPath>`; return `url(#${n})` };
// The outline: rounder than a rounded square, without a point where the curve begins.
const squircle = (c, r, n = 5) => { let d = ''; for (let i = 0; i <= 240; i++) { const a = i / 240 * 2 * Math.PI, x = Math.cos(a), y = Math.sin(a); d += (i ? 'L' : 'M') + (c + r * Math.sign(x) * Math.abs(x) ** (2 / n)).toFixed(2) + ' ' + (c + r * Math.sign(y) * Math.abs(y) ** (2 / n)).toFixed(2) } return d + 'Z' };
const BOX = squircle(50, 44.5);
const rr = (x, y, w, h, r) => { r = Math.min(r, w / 2, h / 2); return `M${x + r} ${y}h${w - 2 * r}a${r} ${r} 0 0 1 ${r} ${r}v${h - 2 * r}a${r} ${r} 0 0 1 ${-r} ${r}h${2 * r - w}a${r} ${r} 0 0 1 ${-r} ${-r}v${2 * r - h}a${r} ${r} 0 0 1 ${r} ${-r}z` };
const ci = (x, y, r) => `M${x - r} ${y}a${r} ${r} 0 1 0 ${2 * r} 0a${r} ${r} 0 1 0 ${-2 * r} 0z`;
/** A pane of frosted glass: a shadow in the colour of the ground, milky inside, light along its upper edge. */
const G = (d, { tone = '#fff', to = tone, a = 1, b = .74, dark = '#000', shade = .3, lift = 1.6, spread = 2, edge = .95, turn = '' } = {}) => `<g ${turn && `transform="${turn}"`}>
  <path d="${d}" fill-rule="evenodd" fill="${dark}" opacity="${shade}" transform="translate(0 ${lift})" filter="${soft(spread)}"/>
  <path d="${d}" fill-rule="evenodd" fill="${lin([[tone, a], [to, b]])}"/>
  <g clip-path="${clip(d)}"><path d="${d}" fill="none" stroke="${lin([['#fff', edge], ['#fff', .1, .5], ['#fff', .35]], [.15, 0, .85, 1])}" stroke-width="1.5"/></g></g>`;
const line = (d, c, w, o = 1, more = '') => `<path d="${d}" fill="none" stroke="${c}" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round" opacity="${o}" ${more}/>`;
const fill = (d, c, o = 1, more = '') => `<path d="${d}" fill-rule="evenodd" fill="${c}" opacity="${o}" ${more}/>`;
/** The ground: a deep colour with light falling in from above, and what lies on it. */
const icon = (tones, inside, { light = .34, rim = .75 } = {}) => {
  const ground = Array.isArray(tones) ? lin(tones) : tones;
  return `<path d="${BOX}" fill="#000" opacity=".34" transform="translate(0 1.5)" filter="${soft(1.5)}"/><path d="${BOX}" fill="${ground}"/>
  <g clip-path="${clip(BOX)}"><rect width="100" height="100" fill="${rad([['#fff', light], ['#fff', 0]], .32, -.06, .85)}"/>${inside}
  <path d="${BOX}" fill="none" stroke="${lin([['#fff', rim], ['#fff', .08, .45], ['#fff', .05, .7], ['#fff', rim * .42]], [.25, 0, .75, 1])}" stroke-width="1.9"/></g>`;
};
const bubble = (x, y, w, h, r, left = true) => { const X = u => (left ? x + u : x + w - u).toFixed(2), b = y + h, arc = `A${r} ${r} 0 0 ${left ? 1 : 0} `; return `M${X(r)} ${y}L${X(w - r)} ${y}${arc}${X(w)} ${y + r}L${X(w)} ${b - r}${arc}${X(w - r)} ${b}L${X(18)} ${b}C${X(14)} ${b + 4} ${X(9)} ${b + 6.8} ${X(3.4)} ${b + 7}C${X(5.8)} ${b + 4} ${X(6.6)} ${b + .5} ${X(5.6)} ${b - 3.2}C${X(1.8)} ${b - 5.6} ${X(0)} ${b - 8} ${X(0)} ${b - r}L${X(0)} ${y + r}${arc}${X(r)} ${y}z` };
const cloud = (x, y, k) => { const p = (a, b) => `${(x + a * k).toFixed(2)} ${(y + b * k).toFixed(2)}`, r = v => (v * k).toFixed(2); return `M${p(12, 36)}A${r(12)} ${r(12)} 0 0 1 ${p(12.5, 12.2)}A${r(16)} ${r(16)} 0 0 1 ${p(43, 9)}A${r(13.6)} ${r(13.6)} 0 0 1 ${p(45, 36)}z` };
const gear = (r1, r2, teeth, hole) => { let d = ''; for (let i = 0; i < teeth; i++) for (const [k, r] of [[.0, r1], [.16, r2], [.42, r2], [.58, r1]]) { const a = (i + k) / teeth * 2 * Math.PI; d += (d ? 'L' : 'M') + (50 + r * Math.cos(a)).toFixed(2) + ' ' + (50 + r * Math.sin(a)).toFixed(2) } return d + 'Z' + ci(50, 50, hole) };
const letter = (s, x, y, size, c, w = 700) => `<text x="${x}" y="${y}" font-family="Segoe UI Variable Display, Segoe UI, Yu Gothic UI" font-size="${size}" font-weight="${w}" text-anchor="middle" fill="${c}">${s}</text>`;
/** Puts all of them on the page, one after the other. */
const show = all => document.getElementById('all').innerHTML = all.map(f => { defs = ''; const s = f(); return `<svg viewBox="0 0 100 100"><defs>${defs}</defs>${s}</svg>` }).join('');
