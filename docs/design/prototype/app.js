/* NootBook redesign prototype — interaction logic */
(() => {
'use strict';

/* ---------- helpers ---------- */
const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const pad = n => String(Math.floor(n)).padStart(2, '0');
const fmt = s => { s = Math.max(0, s || 0); return pad(s / 60) + ':' + pad(s % 60); };
const fmtMs = s => { s = Math.max(0, s || 0); const ms = Math.round((s % 1) * 1000) % 1000; return `${pad(s / 3600)}:${pad((s / 60) % 60)}:${pad(s % 60)}.${String(ms).padStart(3, '0')}`; };
const parseT = str => { const m = String(str).trim().match(/^(\d{1,2}):(\d{2}):(\d{2})[.,](\d{1,3})$/); if (!m) return null; return (+m[1]) * 3600 + (+m[2]) * 60 + (+m[3]) + (+m[4].padEnd(3, '0')) / 1000; };
const RM = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

const P = {
  book: '<path d="M4 19.5V5a2 2 0 0 1 2-2h13v16H6.5A2.5 2.5 0 0 0 4 21.5v-2Z"/><path d="M4 19.5A2.5 2.5 0 0 1 6.5 17H19"/>',
  star: '<path d="m12 3 2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9Z"/>',
  cards: '<rect x="3" y="6" width="14" height="15" rx="2"/><path d="M7 3h12a2 2 0 0 1 2 2v12"/>',
  history: '<path d="M3 12a9 9 0 1 0 3-6.7L3 8"/><path d="M3 3v5h5"/><path d="M12 7v5l3 2"/>',
  gear: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1Z"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  chevDown: '<path d="m6 9 6 6 6-6"/>',
  chevUp: '<path d="m6 15 6-6 6 6"/>',
  chevRight: '<path d="m9 6 6 6-6 6"/>',
  chevLeft: '<path d="m15 6-6 6 6 6"/>',
  search: '<circle cx="11" cy="11" r="7"/><path d="m20 20-3.5-3.5"/>',
  filter: '<path d="M3 5h18l-7 8.5V19l-4 2v-7.5Z"/>',
  import: '<path d="M12 3v12M7 10l5 5 5-5M5 21h14"/>',
  export: '<path d="M12 15V3M7 8l5-5 5 5M5 21h14"/>',
  folder: '<path d="M3 6a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z"/>',
  play: '<path d="M7 4.5v15l12-7.5Z" fill="currentColor" stroke="none"/>',
  pause: '<rect x="6" y="4.5" width="4" height="15" rx="1" fill="currentColor" stroke="none"/><rect x="14" y="4.5" width="4" height="15" rx="1" fill="currentColor" stroke="none"/>',
  pauseLine: '<path d="M9 5v14M15 5v14"/>',
  prevLine: '<path d="M18 5v14L8 12Z"/><path d="M6 5v14"/>',
  nextLine: '<path d="M6 5v14l10-7Z"/><path d="M18 5v14"/>',
  vol: '<path d="M4 9h4l5-4v14l-5-4H4Z"/><path d="M16.5 8.5a5 5 0 0 1 0 7M19 6a8.5 8.5 0 0 1 0 12"/>',
  mute: '<path d="M4 9h4l5-4v14l-5-4H4Z"/><path d="m17 9 5 6M22 9l-5 6"/>',
  cc: '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M7 12h3M13 12h4M7 15.5h6M15 15.5h2"/>',
  full: '<path d="M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5"/>',
  repeat: '<path d="m17 2 4 4-4 4"/><path d="M3 11V9a3 3 0 0 1 3-3h15"/><path d="m7 22-4-4 4-4"/><path d="M21 13v2a3 3 0 0 1-3 3H3"/>',
  repeat1: '<path d="m17 2 4 4-4 4"/><path d="M3 11V9a3 3 0 0 1 3-3h15"/><path d="m7 22-4-4 4-4"/><path d="M21 13v2a3 3 0 0 1-3 3H3"/><path d="M11 10h1v4"/>',
  replay: '<path d="M3 12a9 9 0 1 0 3-6.7L3 8"/><path d="M3 3v5h5"/><path d="M10 9.5v5l4-2.5Z" fill="currentColor"/>',
  follow: '<circle cx="9" cy="8" r="4"/><path d="M2.5 21a6.5 6.5 0 0 1 13 0"/><path d="M17.5 6a4.5 4.5 0 0 1 0 6.5M20 3.5a8 8 0 0 1 0 11.5"/>',
  mic: '<rect x="9" y="3" width="6" height="11" rx="3"/><path d="M5 11a7 7 0 0 0 14 0M12 18v3"/>',
  compare: '<path d="M3 12h1M7 8v8M11 5v14M15 9v6M19 7v10M22 12h-1"/>',
  headphones: '<path d="M4 15v-3a8 8 0 0 1 16 0v3"/><rect x="3" y="14" width="4" height="7" rx="1.5"/><rect x="17" y="14" width="4" height="7" rx="1.5"/>',
  flag: '<path d="M5 21V4M5 4h11l-2 4 2 4H5"/>',
  cardPlus: '<rect x="3" y="4" width="13" height="16" rx="2"/><path d="M19.5 8v7M16 11.5h7"/>',
  sparkle: '<path d="m12 3 1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8Z"/><path d="m19 15 .7 2.3L22 18l-2.3.7L19 21l-.7-2.3L16 18l2.3-.7Z"/>',
  x: '<path d="M6 6l12 12M18 6 6 18"/>',
  arrowLeft: '<path d="M19 12H5M11 6l-6 6 6 6"/>',
  more: '<circle cx="5" cy="12" r="1.4" fill="currentColor"/><circle cx="12" cy="12" r="1.4" fill="currentColor"/><circle cx="19" cy="12" r="1.4" fill="currentColor"/>',
  edit: '<path d="M4 20h4L19 9l-4-4L4 16Z"/><path d="m13.5 6.5 4 4"/>',
  trash: '<path d="M4 7h16M10 11v6M14 11v6M6 7l1 13h10l1-13M9 7V4h6v3"/>',
  check: '<path d="m5 12 5 5 9-10"/>',
  undo: '<path d="M9 14 4 9l5-5"/><path d="M4 9h11a5 5 0 0 1 0 10h-3"/>',
  redo: '<path d="m15 14 5-5-5-5"/><path d="M20 9H9a5 5 0 0 0 0 10h3"/>',
  speaker: '<path d="M4 9h4l5-4v14l-5-4H4Z"/><path d="M16.5 8.5a5 5 0 0 1 0 7"/>',
  film: '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M7 4v16M17 4v16M3 9h4M3 15h4M17 9h4M17 15h4"/>',
  keyboard: '<rect x="2" y="6" width="20" height="12" rx="2"/><path d="M6 10h.01M10 10h.01M14 10h.01M18 10h.01M7 14h10"/>',
  scissors: '<circle cx="6" cy="6" r="3"/><circle cx="6" cy="18" r="3"/><path d="M8.1 8.1 20 20M8.1 15.9 20 4"/>',
  merge: '<path d="M6 3v4a6 6 0 0 0 6 6 6 6 0 0 1 6 6v2M18 3v4a6 6 0 0 1-6 6"/>',
  broom: '<path d="m14 4 6 6"/><path d="m11 7 6 6-5 7H5l-1-5Z"/><path d="m8 15 2 2"/>',
  replace: '<path d="M4 7h12l-3-3M20 17H8l3 3"/>',
  swap: '<path d="M7 4v16M3 8l4-4 4 4M17 20V4M13 16l4 4 4-4"/>',
  file: '<path d="M14 3H6a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9Z"/><path d="M14 3v6h6M8 13h8M8 17h5"/>',
  video: '<rect x="3" y="5" width="13" height="14" rx="2"/><path d="m16 10 5-3v10l-5-3"/>',
  target: '<circle cx="12" cy="12" r="8"/><circle cx="12" cy="12" r="3"/>',
  bulb: '<path d="M9 18h6M10 21h4M12 3a6 6 0 0 0-4 10.5c.8.8 1 1.5 1 2.5h6c0-1 .2-1.7 1-2.5A6 6 0 0 0 12 3Z"/>',
  info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v6M12 7.5h.01"/>',
  loader: '<path d="M12 3a9 9 0 1 0 9 9"/>',
  layers: '<path d="m12 3 9 5-9 5-9-5Z"/><path d="m3 13 9 5 9-5"/>',
  link: '<path d="M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1"/><path d="M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1"/>',
  ear: '<path d="M6 9a6 6 0 1 1 12 0c0 3-3 4-3 7a3 3 0 0 1-6 0"/><path d="M9.5 9a2.5 2.5 0 0 1 5 0"/>',
  type: '<path d="M4 7V5h16v2M9 19h6M12 5v14"/>',
  translate: '<path d="M4 5h9M8.5 3v2M6 5c.5 3 3 6 6 7M11 5c-.5 3-3 6-6 7"/><path d="m13 20 4-9 4 9M14.5 17h5"/>',
  blank: '<rect x="3" y="8" width="18" height="8" rx="2"/><path d="M8 12h8"/>',
  box: '<path d="M21 8 12 3 3 8v8l9 5 9-5Z"/><path d="m3 8 9 5 9-5M12 13v8"/>',
  refresh: '<path d="M20 11a8 8 0 0 0-14.9-3M4 4v4h4M4 13a8 8 0 0 0 14.9 3M20 20v-4h-4"/>'
};
const icon = (n, cls = '') => `<svg class="od-icon ${cls}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${P[n] || ''}</svg>`;
const ib = (action, ic, label, id, extra = '', cls = 'sm') => `<button type="button" class="icon-btn ${cls}" data-action="${action}" ${id != null ? `data-id="${esc(id)}"` : ''} ${extra} aria-label="${esc(label)}" data-tip="${esc(label)}">${icon(ic)}</button>`;
const menuItem = (action, ic, label, id = '', cls = '', sub = '') => `<button type="button" role="menuitem" class="${cls}" data-action="${action}" ${id ? `data-id="${esc(id)}"` : ''}>${icon(ic)}<span class="od-field"><span>${esc(label)}</span>${sub ? `<span class="menu-sub">${esc(sub)}</span>` : ''}</span></button>`;
const moreBtn = (id, label, cls = 'sm') => `<button type="button" class="icon-btn ${cls} more" data-action="pop" aria-haspopup="menu" aria-expanded="false" aria-controls="${id}" aria-label="${esc(label)}">${icon('more')}</button>`;

/* ---------- data ---------- */
const D = window.NB_DATA || { lines: [], cards: [] };
const KIND = { word: '單字', phrase: '片語', sentence: '句子' };
const LEVELS = ['A1', 'A2', 'B1', 'B2', 'C1', 'C2'];
const KINDS = [{ v: 'all', l: '所有類型' }, { v: '電影', l: '電影' }, { v: '影集', l: '影集' }, { v: '一般影片', l: '一般影片' }, { v: '課程', l: '課程' }, { v: '主題合集', l: '主題合集' }];
// 詞性：與 VocabularyDetails.PartOfSpeechOptions 相同的 12 個識別碼
const POS = { noun: '名詞', verb: '動詞', adjective: '形容詞', adverb: '副詞', pronoun: '代名詞', preposition: '介系詞', conjunction: '連接詞', interjection: '感嘆詞', determiner: '限定詞', numeral: '數詞', particle: '小品詞', auxiliary: '助動詞' };
// 詞彙細節欄位：字典形式、詞性之外的五項
const VOCAB = [['infl', '變化'], ['coll', '搭配'], ['syn', '近義'], ['ant', '反義']];
const VOCAB_KEYS = ['headword', 'pos', 'infl', 'coll', 'syn', 'ant', 'grammar'];
const hasVocab = c => VOCAB_KEYS.some(k => c[k]);
const vocabOf = c => Object.fromEntries(VOCAB_KEYS.filter(k => c && c[k]).map(k => [k, c[k]]));

D.cards.forEach(c => {
  const t = parseT(c.start) ?? 0;
  const i = D.lines.findIndex(x => Math.abs(x.s - t) < 0.6);
  const l = D.lines[i];
  c.lineId = l ? l.id : null; c.nb = 'tos';
  // 句子卡可以連到後面最多 2 句台詞（LearningCard.MaxFollowingCues）
  if (l) { const last = D.lines[Math.min(i + Math.min(c.follow || 0, 2), D.lines.length - 1)]; c.lineIds = D.lines.slice(i, D.lines.indexOf(last) + 1).map(x => x.id); c.clipS = l.s; c.clipE = last.e; }
});
if (D.lines[8]) D.lines[8].pending = true;
if (D.lines[13]) D.lines[13].pending = true;

const NB = [
  { id: 'tos', title: 'Tears of Steel', kind: '電影', cat: '科幻短片', cover: '../../../samples/tears-of-steel/cover.jpg', dur: '2 分鐘', lines: D.lines, cards: D.cards, src: 'en', tr: 'zh-Hant', video: 'tears-of-steel.mp4', pos: 26, status: '學習中', opened: 30 },
  { id: 'u1', group: 'daily', no: 1, chapter: '第 1 章', title: '第 1 單元・打招呼與寒暄', kind: '課程', dur: '14 分鐘', lines: [], cards: [], src: 'en', tr: 'zh-Hant', status: '已學完', progress: 1, opened: 10, color: '#1F4E79' },
  { id: 'u2', group: 'daily', no: 2, chapter: '第 1 章', title: '第 2 單元・在咖啡店點餐', kind: '課程', dur: '16 分鐘', lines: [], cards: [], src: 'en', tr: 'zh-Hant', status: '學習中', progress: 0.4, opened: 20, color: '#1F4E79' },
  { id: 'u3', group: 'daily', no: 3, chapter: '第 2 章', title: '第 3 單元・問路與交通', kind: '課程', dur: '12 分鐘', lines: [], cards: [], src: 'en', tr: 'zh-Hant', status: '未開始', progress: 0, opened: 0, color: '#1F4E79' },
  { id: 'u4', group: 'daily', no: 4, chapter: '第 2 章', title: '第 4 單元・電話與預約', kind: '課程', dur: '15 分鐘', lines: [], cards: [], src: 'en', tr: 'zh-Hant', status: '未開始', progress: 0, opened: 0, color: '#1F4E79' },
  { id: 'mine', title: '我的跟讀練習', kind: '一般影片', dur: '', lines: [], cards: [], src: 'en', tr: 'zh-Hant', status: '未開始', opened: 5, color: '#2E5E4E' }
];
const GROUPS = [{ id: 'daily', title: '日常英語聽說', kind: '課程', color: '#1F4E79' }];

const SUGG_SEED = [
  { id: 's1', kind: 'phrase', level: 'A2', text: "You're a jerk", meaning: '你真是個混蛋', usage: '口語中責備對方行為惡劣，語氣強烈，對熟人才會這樣說。', pattern: "You're a [noun]", example: "Don't be such a jerk about it.", lineId: 3 },
  { id: 's2', kind: 'phrase', level: 'A2', text: 'Two minutes left', meaning: '還剩兩分鐘', usage: '提醒時間所剩不多。', pattern: '[number] [time unit] left', example: 'Only five minutes left before the train leaves.', lineId: 10 },
  { id: 's3', kind: 'word', level: 'A2', text: 'awesome', meaning: '很棒的、極好的', usage: '口語中稱讚人事物非常好。', pattern: 'be awesome (at something)', example: 'The view from the top is awesome.', lineId: 8, headword: 'awesome', pos: 'adjective', infl: 'more awesome / most awesome', coll: 'awesome job；look awesome', syn: 'amazing, great', ant: 'awful, terrible', grammar: '形容詞，可放名詞前（an awesome view）或 be 動詞後（It is awesome）。' }
];

/* ---------- state ---------- */
const S = {
  view: 'library', stack: [], nbId: 'tos', groupId: 'daily', groupChapter: 'all', tab: 'cards',
  libQ: '', libSort: 'recent', libKind: 'all',
  cardSel: 'c1', cardF: { q: '', kind: 'all', level: 'all' }, mobileDetail: false,
  lineSel: 1, subF: { q: '', pending: false }, subHist: [], subFuture: [],
  sugg: SUGG_SEED.map(s => ({ ...s })),
  fav: new Set(['c1', 'c2', 'c5']), reviewOff: new Set(), notes: {}, favSel: 'c1', favQ: '',
  theme: 'dark', accent: '#C0392B',
  pr: { stage: 'setup', source: 'tos', type: 'meaning', count: 5, reveal: true, queue: [], i: 0, results: [], hinted: false, answer: '', saved: null },
  rv: { mode: 'listen', shown: false, done: new Set(), log: [] },
  nn: null,
  v: { mode: 'bi', loopLine: false, follow: false, multi: null, search: '', searchOpen: false, hitIdx: -1, recording: null, recT: 0, recs: new Set(), flags: new Set(), practiced: new Set([1, 2, 6]), explain: null, activeId: null, stopAt: null, afterStop: null, followDone: null, rate: 1, vol: 0.8, muted: false, userScrollT: 0 },
  ai: { active: 'p1', enabled: true, testing: false, testMsg: null },
  tools: { mpv: { s: 'ok' }, ffmpeg: { s: 'ok' }, whisper: { s: 'none', p: 0 }, piper: { s: 'ok' } },
  set: { lang: 'zh-Hant', rate: '1.0', subSize: 18, repeat: 1, gap: '0.5', ttsRate: '1.0', pad: 150, autoUpdate: true }
};
// seed a saved, unfinished practice session
S.pr.saved = { source: 'tos', type: 'meaning', queue: ['c1', 'c3', 'c2', 'c5', 'c4'], i: 2, results: [{ id: 'c1', r: 1 }, { id: 'c3', r: 2 }] };

const curNB = () => NB.find(n => n.id === S.nbId) || NB[0];
const nbOf = id => NB.find(n => n.id === id);
const allCards = () => NB.flatMap(n => n.cards);
const cardById = id => allCards().find(c => c.id === id);
const lineOf = c => { const n = nbOf(c.nb); return n ? n.lines.find(l => l.id === c.lineId) : null; };
const linesOf = c => { const n = nbOf(c.nb); if (!n) return []; const ids = c.lineIds && c.lineIds.length ? c.lineIds : [c.lineId]; return ids.map(id => n.lines.find(l => l.id === id)).filter(Boolean); };
const tosLines = () => nbOf('tos').lines;
const lineById = id => tosLines().find(l => l.id === id);
const cardForLine = id => nbOf('tos').cards.find(c => c.lineId === id || (c.lineIds && c.lineIds.includes(id)));
const favCards = () => allCards().filter(c => S.fav.has(c.id));
const dueCards = () => favCards().filter(c => !S.reviewOff.has(c.id) && !S.rv.done.has(c.id));
let uid = 100;
const newId = p => p + (++uid);

/* ---------- toast / dialog / speech ---------- */
function toast(msg, opt = {}) {
  const t = document.createElement('div');
  t.className = 'toast';
  t.innerHTML = `${icon(opt.icon || 'check')}<span>${esc(msg)}</span>${opt.action ? `<button type="button">${esc(opt.label || '復原')}</button>` : ''}`;
  const dismiss = () => { if (!t.isConnected) return; t.classList.add('out'); setTimeout(() => t.remove(), 160); };
  if (opt.action) t.querySelector('button').addEventListener('click', () => { opt.action(); dismiss(); });
  $('#toasts').append(t);
  setTimeout(dismiss, opt.action ? 6500 : (opt.ms || 3600));
}
const dlg = $('#dlg');
function openDialog({ title, body, foot = '', wide = false }) {
  if (dlg.open) dlg.close();
  S.dlgTrigger = document.activeElement;
  dlg.className = 'dlg' + (wide ? ' wide' : '');
  dlg.innerHTML = `<header class="dlg-head"><h2 id="dlgTitle">${esc(title)}</h2><button type="button" class="icon-btn" data-action="dlg-close" aria-label="關閉">${icon('x')}</button></header><div class="dlg-body">${body}</div><footer class="dlg-foot">${foot}</footer>`;
  dlg.showModal();
  requestAnimationFrame(() => {
    const f = dlg.querySelector('.dlg-body input:not([type=hidden]):not([type=checkbox]),.dlg-body textarea,.dlg-body select') || dlg.querySelector('.dlg-foot .btn-primary') || dlg.querySelector('.dlg-foot .btn');
    if (f) f.focus();
  });
}
dlg.addEventListener('close', () => {
  const t = S.dlgTrigger; S.dlgTrigger = null;
  if (t && t.isConnected) t.focus();
  else { const f = $('#vwin').hidden ? ($('#main .btn-primary') || $('#main h1')) : $('#playBtn'); if (f) f.focus(); }
});
function confirmDlg({ title, msg, ok, danger = false, onOk }) {
  S.dlgOk = onOk;
  openDialog({ title, body: `<p>${esc(msg)}</p>`, foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn ${danger ? 'btn-danger' : 'btn-primary'}" data-action="dlg-ok">${esc(ok)}</button>` });
}
function speak(text, rate = 1) {
  if (!('speechSynthesis' in window)) { toast('這個環境不支援朗讀', { icon: 'info' }); return; }
  try { speechSynthesis.cancel(); const u = new SpeechSynthesisUtterance(text); u.lang = 'en-US'; u.rate = rate; speechSynthesis.speak(u); } catch (e) { toast('無法朗讀', { icon: 'info' }); }
}

/* ---------- theme ---------- */
const hex2rgb = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16));
const mix = (h, w, t) => { const a = hex2rgb(h), b = hex2rgb(w); return '#' + a.map((v, i) => Math.round(v + (b[i] - v) * t).toString(16).padStart(2, '0')).join(''); };
const lum = h => { const c = hex2rgb(h).map(v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }); return 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2]; };
const contrastWhite = h => 1.05 / (lum(h) + 0.05);
function applyTheme() {
  const dark = S.theme === 'system' ? window.matchMedia('(prefers-color-scheme: dark)').matches : S.theme === 'dark';
  const r = document.documentElement;
  r.dataset.theme = dark ? 'dark' : 'light';
  const [cr, cg, cb] = hex2rgb(S.accent);
  r.style.setProperty('--accent', S.accent);
  r.style.setProperty('--accent-hover', mix(S.accent, '#000000', 0.14));
  r.style.setProperty('--accent-text', dark ? mix(S.accent, '#ffffff', 0.42) : mix(S.accent, '#000000', 0.12));
  r.style.setProperty('--accent-soft', `rgba(${cr},${cg},${cb},${dark ? 0.2 : 0.1})`);
  r.style.setProperty('--accent-line', dark ? mix(S.accent, '#ffffff', 0.3) : mix(S.accent, '#000000', 0.05));
}

/* ---------- navigation ---------- */
const main = $('#main');
function snap() { return { view: S.view, nbId: S.nbId, groupId: S.groupId, tab: S.tab }; }
function go(view, p = {}) { S.stack.push(snap()); Object.assign(S, { view }, p); S.mobileDetail = false; render(true); }
function render(focus) {
  closePops();
  renderNav();
  main.innerHTML = VIEWS[S.view]();
  if (AFTER[S.view]) AFTER[S.view]();
  if (focus) { const h = $('h1', main); if (h) { h.tabIndex = -1; h.focus({ preventScroll: true }); } }
}
function renderNav() {
  const sec = ['library', 'group', 'newnb', 'notebook'].includes(S.view) ? 'library' : S.view;
  const due = dueCards().length;
  const item = (id, label, ic, badge) => `<button type="button" class="nav-item" data-action="nav" data-view="${id}" title="${label}" ${sec === id ? 'aria-current="page"' : ''} aria-label="${label}${badge ? `，${badge} 張到期` : ''}">${icon(ic)}<span class="label">${label}</span>${badge ? `<span class="badge" aria-hidden="true">${badge}</span>` : ''}</button>`;
  $('#navItems').innerHTML = item('library', '書架', 'book') + item('fav', '我的收藏', 'star') + item('practice', '練習', 'cards') + item('review', '複習', 'history', due || '');
  $('#navBottom').innerHTML = item('settings', '設定', 'gear');
}
function closePops() {
  $$('.pop:not([hidden])').forEach(p => { p.hidden = true; const b = $(`[aria-controls="${p.id}"]`); if (b) b.setAttribute('aria-expanded', 'false'); });
}

/* =========================================================
   LIBRARY
   ========================================================= */
function sumDur(units) { const m = units.reduce((a, u) => a + (parseInt(u.dur, 10) || 0), 0); return m ? `${m} 分鐘` : ''; }
function coverHTML(o, { dur = '', stack = '' } = {}) {
  const inner = o.cover
    ? `<img src="${o.cover}" width="480" height="712" alt="">`
    : `<div class="gen-cover" style="background:${o.color || '#3A3A42'}"><small>${esc(o.kind)}</small><b class="od-keep">${esc(o.title)}</b><small>NootBook</small></div>`;
  return `<div class="cover">${inner}${stack ? `<span class="stack">${icon('layers')}<span>${esc(stack)}</span></span>` : ''}${dur ? `<span class="dur">${esc(dur)}</span>` : ''}</div>`;
}
function shelfItems() {
  let items = GROUPS.map(g => { const units = NB.filter(n => n.group === g.id); return { type: 'group', o: g, units, title: g.title, kind: g.kind, opened: Math.max(0, ...units.map(u => u.opened)) }; });
  NB.filter(n => !n.group).forEach(n => items.push({ type: 'nb', o: n, title: n.title, kind: n.kind, opened: n.opened }));
  const q = S.libQ.trim().toLowerCase();
  if (q) items = items.filter(i => i.title.toLowerCase().includes(q) || (i.units || []).some(u => u.title.toLowerCase().includes(q)));
  if (S.libKind !== 'all') items = items.filter(i => i.kind === S.libKind);
  if (S.libCat) items = items.filter(i => catOfItem(i) === S.libCat);
  if (S.libSort === 'title') items.sort((a, b) => a.title.localeCompare(b.title, 'zh-Hant'));
  else items.sort((a, b) => b.opened - a.opened);
  return items;
}
function bookTile(i) {
  const g = i.type === 'group', o = i.o;
  const sub = g ? `${o.kind} · ${i.units.length} 個單元` : `${o.kind} · ${o.status}`;
  return `<div class="book">
    <button type="button" class="book-hit" data-action="${g ? 'open-group' : 'open-nb'}" data-id="${o.id}" aria-label="開啟 ${esc(o.title)}"></button>
    ${coverHTML(o, { dur: g ? sumDur(i.units) : o.dur, stack: g ? `${i.units.length} 單元` : '' })}
    <div class="bt"><span class="od-truncate" title="${esc(o.title)}">${esc(o.title)}</span></div>
    <div class="bs">${esc(sub)}</div>
    <div class="pop-wrap more-wrap">${moreBtn('m-' + o.id, '更多操作：' + o.title)}<div class="pop menu" role="menu" id="m-${o.id}" hidden>${g ? groupMenu(o) : nbMenu(o)}</div></div>
  </div>`;
}
function continueRow(n) {
  const prog = Math.min(1, n.pos / 120);
  return `<section class="continue" aria-label="繼續學習">
    <div class="thumb">${n.cover ? `<img src="${n.cover}" width="480" height="712" alt="">` : `<div class="lib-thumb gen" style="width:100%;background:${n.color || '#3A3A42'}" aria-hidden="true"></div>`}</div>
    <div class="meta">
      <span class="faint" style="font-size:12px;font-weight:650">繼續學習</span>
      <span class="t od-truncate">${esc(n.title)}</span>
      <span class="muted" style="font-size:13px">${esc(n.kind)} · 上次看到 <span class="od-nowrap mono">${fmt(n.pos)} / 02:00</span> · ${n.cards.length} 張學習卡</span>
      <div class="progress" role="progressbar" aria-label="觀看進度" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${Math.round(prog * 100)}"><i style="transform:scaleX(${prog})"></i></div>
    </div>
    <div class="acts"><button type="button" class="btn" data-action="open-nb" data-id="${n.id}">開啟筆記本</button><button type="button" class="btn btn-primary" data-action="open-video" data-id="${n.id}">${icon('play')}繼續看</button></div>
  </section>`;
}

/* =========================================================
   GROUP (series / course)
   ========================================================= */
function vGroup() {
  const g = GROUPS.find(x => x.id === S.groupId) || GROUPS[0];
  const units = NB.filter(n => n.group === g.id).sort((a, b) => a.no - b.no);
  const chapters = [...new Set(units.map(u => u.chapter))];
  const shown = S.groupChapter === 'all' ? units : units.filter(u => u.chapter === S.groupChapter);
  const done = units.filter(u => u.status === '已學完').length;
  const next = units.find(u => u.status === '學習中') || units.find(u => u.status !== '已學完') || units[0];
  const prog = units.length ? done / units.length : 0;
  return `<div class="page">
  <header class="page-head">${ib('back', 'arrowLeft', '返回書架', null, '', 'tip-below')}<h1>${esc(g.title)}</h1>
    <div class="actions"><button type="button" class="btn btn-primary" data-action="group-add" data-id="${g.id}">${icon('plus')}新增一${g.kind === '課程' ? '課' : '集'}</button>${g.kind === '影集' ? `<button type="button" class="btn" data-action="batch-import" data-id="${g.id}">${icon('import')}批次匯入影集</button>` : ''}
      <div class="pop-wrap">${moreBtn('m-group-head', '更多操作', '')}<div class="pop menu" role="menu" id="m-group-head" hidden style="min-width:250px">${menuItem('rename-group', 'edit', '重新命名', g.id)}<hr>${coverItems(g.id, !!g.cover, false)}</div></div></div></header>
  <div class="page-scroll">
    <div class="group-hero">${coverHTML(g)}
      <div class="od-stack" style="--od-gap:8px">
        <p class="muted">${esc(g.kind)} · ${units.length} 個單元 · 共 ${sumDur(units)} · 已學完 ${done} / ${units.length}</p>
        <div class="progress" style="max-width:360px" role="progressbar" aria-label="完成進度" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${Math.round(prog * 100)}"><i style="transform:scaleX(${prog})"></i></div>
        ${next ? `<div class="od-cluster" style="margin-top:8px"><span>下一個：<b>${esc(next.title)}</b></span><button type="button" class="btn btn-primary" data-action="open-nb" data-id="${next.id}">${icon('book')}開啟筆記本</button></div>` : ''}
      </div></div>
    <div class="od-row" style="margin-bottom:12px"><div class="seg" role="group" aria-label="依章節篩選"><button type="button" aria-pressed="${S.groupChapter === 'all'}" data-action="group-ch" data-v="all">全部</button>${chapters.map(c => `<button type="button" aria-pressed="${S.groupChapter === c}" data-action="group-ch" data-v="${esc(c)}">${esc(c)}</button>`).join('')}</div></div>
    <div class="ep-list" role="list">${shown.map(u => `<div class="ep" role="listitem">
        <span class="no">${pad(u.no)}</span>
        <div class="od-field"><button type="button" class="link-btn" data-action="open-nb" data-id="${u.id}">${esc(u.title)}</button><span class="s">${esc(u.status)} · ${esc(u.dur)}</span></div>
        <div class="pcol"><div class="progress" role="progressbar" aria-label="${esc(u.title)} 進度" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${Math.round((u.progress || 0) * 100)}"><i style="transform:scaleX(${u.progress || 0})"></i></div></div>
        <div class="pop-wrap">${moreBtn('m-' + u.id, '更多操作：' + u.title)}<div class="pop menu" role="menu" id="m-${u.id}" hidden>${nbMenu(u)}</div></div>
      </div>`).join('')}</div>
  </div></div>`;
}

/* =========================================================
   NEW NOTEBOOK
   ========================================================= */
function langOpts(sel) { return [['en', '英文 en'], ['ja', '日文 ja'], ['ko', '韓文 ko'], ['fr', '法文 fr'], ['es', '西班牙文 es'], ['zh-Hant', '繁體中文 zh-Hant']].map(([v, l]) => `<option value="${v}" ${v === sel ? 'selected' : ''}>${l}</option>`).join(''); }
function parseSubs(text) {
  const blocks = text.replace(/\r/g, '').replace(/^WEBVTT[^\n]*\n/, '').trim().split(/\n\s*\n/);
  const out = [];
  blocks.forEach(b => {
    const ls = b.split('\n'); const ti = ls.findIndex(x => x.includes('-->')); if (ti < 0) return;
    const [a, z] = ls[ti].split('-->').map(x => x.trim().split(' ')[0]);
    const norm = t => { const p = t.replace(',', '.').split(':'); return p.length === 2 ? `00:${p[0]}:${p[1]}` : p.join(':'); };
    const s = parseT(norm(a)), e = parseT(norm(z));
    const txt = ls.slice(ti + 1).join(' ').replace(/<[^>]+>/g, '').trim();
    if (s != null && e != null && txt) out.push({ s, e, t: txt });
  });
  return out;
}

/* =========================================================
   NOTEBOOK
   ========================================================= */
function filteredCards(n) {
  const q = S.cardF.q.trim().toLowerCase();
  return n.cards.filter(c => (S.cardF.kind === 'all' || c.kind === S.cardF.kind) && (S.cardF.level === 'all' || c.level === S.cardF.level) && (!q || (c.text + c.meaning).toLowerCase().includes(q)));
}
function cardRows(list) {
  if (!list.length) return `<li class="empty" style="padding:32px 8px">${icon('filter')}<h3>沒有符合篩選條件的學習卡</h3><button type="button" class="btn btn-sm" data-action="card-clear">清除篩選</button></li>`;
  return list.map(c => `<li><button type="button" class="row" data-action="card-sel" data-id="${c.id}" ${c.id === S.cardSel ? 'aria-current="true"' : ''}>
    <span class="k"><span>${KIND[c.kind]}</span><span class="tag lvl">${c.level}</span>${c.pos && POS[c.pos] ? `<span>· ${POS[c.pos]}</span>` : ''}</span>
    <span class="o od-clamp-2">${esc(c.text)}</span><span class="tr od-truncate">${esc(c.meaning)}</span>
    ${S.fav.has(c.id) ? `<span class="star" aria-label="已收藏">${icon('star')}</span>` : ''}</button></li>`).join('');
}
function docSec(title, v, acts = '') { return `<div class="doc-sec"><h3>${title}</h3><div class="v">${v}</div><div class="sub-acts">${acts}</div></div>`; }
const normWord = t => (t || '').toLowerCase().replace(/[^a-z0-9' -]/g, '').trim();
// 近義／反義拆成可朗讀的小標籤；其他欄位維持一般文字
function wordChips(v) { return `<span class="chips">${v.split(/[,，、]/).map(w => w.trim()).filter(Boolean).map(w => `<button type="button" class="chip" data-action="speak" data-text="${esc(w)}" data-tip="朗讀">${esc(w)}</button>`).join('')}</span>`; }
function vocabSec(c) {
  const rows = VOCAB.filter(([k]) => c[k]).map(([k, l]) => `<div class="vocab-row"><dt>${l}</dt><dd>${k === 'syn' || k === 'ant' ? wordChips(c[k]) : esc(c[k])}</dd></div>`);
  return rows.length ? docSec('詞彙', `<dl class="vocab">${rows.join('')}</dl>`) : '';
}
function sourceSec(c, n, sfx = '') {
  const ls = linesOf(c);
  // 無字幕來源：手動建立、或來源台詞已不存在
  if (!ls.length || NBX.noSrc.has(c.id)) return docSec('來源台詞', `<span class="muted">${icon('info')} 這張學習卡沒有字幕來源。</span><span class="src-time">手動建立的學習卡不會連到字幕，也就沒有「回到原句」。</span>`, ib('play-clip', 'replay', '重聽原音', c.id));
  const a = ls[0], z = ls[ls.length - 1];
  const time = ls.length > 1 ? `${fmt(a.s)} – ${fmt(z.e)}` : fmt(a.s);
  const stale = NBX.stale.has(c.id);
  const warn = stale ? `<span class="nbx-stale"><span class="tag warn">來源待核對</span> 建立之後這句字幕被修改過，來源文字可能和學習卡不一致。</span>` : '';
  return docSec('來源台詞', `${esc(ls.map(l => l.o).join(' '))}<span class="src-time">${time} · ${esc(ls.map(l => l.tr).join(' '))}</span>${warn}<p class="inline-msg err nbx-srcmsg" id="srcMsg-${c.id}${sfx}" role="alert" hidden></p>`,
    ib('play-clip', 'replay', '重聽原音', c.id) + ib('card-range', 'trim', '調整音檔範圍', c.id) + ib('back-to-line', 'target', '回到原句', c.id) + (n && n.video ? ib('open-video-line', 'film', '在影片中開啟', a.id) : ''));
}
// 個人筆記：收藏後才出現；按「儲存筆記」才寫入
function noteSec(c, sfx = '') {
  const id = `note-${c.id}${sfx}`, saved = S.notes[c.id];
  return `<div class="doc-sec nbx-note"><h3><label for="${id}">個人筆記</label></h3><div class="v" style="grid-column:span 2"><textarea class="textarea" id="${id}" data-input="note" data-id="${c.id}" data-sfx="${sfx}" placeholder="寫下自己的例句或記憶方法">${esc(saved || '')}</textarea>
    <div class="od-row nbx-notebar"><button type="button" class="btn btn-sm" data-action="note-save" data-id="${c.id}" data-sfx="${sfx}">儲存筆記</button><span class="help" id="noteSaved${sfx}" role="status" aria-live="polite">${saved ? '筆記已儲存。' : '寫好後按「儲存筆記」。'}</span></div></div></div>`;
}
function cardDetail(c, ctx = 'nb') {
  if (!c) return `<div class="empty">${icon('cards')}<h3>選一張學習卡</h3><p>從左側清單選擇，就能查看意思、用法與來源台詞。</p></div>`;
  const fav = S.fav.has(c.id), n = nbOf(c.nb), sfx = ctx === 'pop' ? '-pop' : '';
  const showHead = c.headword && normWord(c.headword) !== normWord(c.text);
  return `<article class="detail" aria-label="學習卡詳情">
    <div class="detail-top">${ctx === 'pop' ? '' : `<button type="button" class="icon-btn sm back-mobile" data-action="detail-back" aria-label="返回清單">${icon('arrowLeft')}</button>`}<span class="tag">${KIND[c.kind]}</span><span class="tag lvl">${c.level}</span>${ctx !== 'nb' && n ? `<span class="faint" style="font-size:12px">來自《${esc(n.title)}》</span>` : ''}
      <div class="tools">${ctx === 'nb' ? ib('card-edit', 'edit', '編輯', c.id, '', 'sm tip-left') + ib('card-delete', 'trash', '刪除', c.id, '', 'sm tip-left') : ''}${ctx === 'pop' ? '' : ib('card-pop', 'expand', '開啟獨立預覽', c.id, '', 'sm tip-left')}</div></div>
    <h2 class="card-title"><span>${esc(c.text)}${c.pos && POS[c.pos] ? `<span class="tag pos" data-tip="詞性" tabindex="0">${POS[c.pos]}</span>` : ''}</span>${ib('speak', 'speaker', '朗讀原文', null, `data-text="${esc(c.text)}"`, '')}<button type="button" class="icon-btn star-btn" data-action="fav" data-id="${c.id}" aria-pressed="${fav}" aria-label="${fav ? '取消收藏' : '收藏並加入複習'}" data-tip="${fav ? '取消收藏' : '收藏並加入複習'}">${icon('star')}</button></h2>
    ${showHead ? `<p class="headword"><span class="faint">字典形式</span> ${esc(c.headword)}</p>` : ''}
    <p class="lead">${esc(c.meaning)}</p>
    ${c.example ? docSec('例句', esc(c.example), ib('speak', 'speaker', '朗讀例句', null, `data-text="${esc(c.example)}"`)) : ''}
    ${c.usage ? docSec('用法', esc(c.usage)) : ''}
    ${c.pattern ? docSec('句型', `<span class="mono" style="font-size:15px">${esc(c.pattern)}</span>`) : ''}
    ${vocabSec(c)}
    ${c.grammar ? docSec('文法', esc(c.grammar)) : ''}
    ${sourceSec(c, n, sfx)}
    ${ctx === 'fav' || ctx === 'pop' && fav ? docSec('定期複習', `<label class="switch"><input type="checkbox" data-change="fav-review" data-id="${c.id}" ${S.reviewOff.has(c.id) ? '' : 'checked'}><span>依到期日出現在「複習」</span></label>`) : ''}
    ${fav ? noteSec(c, sfx) : ''}
  </article>`;
}
function cardsTab(n) {
  if (!n.cards.length) return `<div class="empty">${icon('cards')}<h3>還沒有學習卡</h3><p>從字幕挑一句，或讓 AI 從整本筆記本建議。</p><div class="od-cluster" style="justify-content:center"><button type="button" class="btn btn-primary" data-action="card-new">${icon('plus')}新增第一張學習卡</button><button type="button" class="btn" data-action="nb-tab" data-tab="subs">從字幕挑一句</button><button type="button" class="btn" data-action="nb-settings" data-id="${n.id}">${icon('import')}匯入字幕</button><button type="button" class="btn" data-action="${n.id === 'tos' ? 'nb-tab" data-tab="ai' : 'ai-suggest'}">${icon('sparkle')}查看 AI 建議</button></div></div>`;
  if (!n.cards.find(c => c.id === S.cardSel)) S.cardSel = n.cards[0].id;
  const sel = n.cards.find(c => c.id === S.cardSel);
  return `<div class="md ${S.mobileDetail ? 'has-sel' : ''}">
    <div class="md-list">
      <div class="md-tools">
        <button type="button" class="btn btn-sm" data-action="card-new">${icon('plus')}新增</button>
        <label class="search"><span class="sr-only">搜尋學習卡</span>${icon('search')}<input class="input" style="height:30px" type="search" placeholder="搜尋" value="${esc(S.cardF.q)}" data-input="cardQ"></label>
        <div class="seg" role="group" aria-label="學習卡類型">${['all', 'word', 'phrase', 'sentence'].map(k => `<button type="button" aria-pressed="${S.cardF.kind === k}" data-action="card-kind" data-v="${k}">${k === 'all' ? '全部' : KIND[k]}</button>`).join('')}</div>
        <select class="select" style="height:30px;width:auto" aria-label="CEFR 程度" data-change="cardLevel"><option value="all">所有程度</option>${LEVELS.map(l => `<option ${S.cardF.level === l ? 'selected' : ''}>${l}</option>`).join('')}</select>
      </div>
      <ul class="list" id="cardList" aria-label="學習卡清單">${cardRows(filteredCards(n))}</ul>
    </div>
    <div class="md-detail" id="cardDetail">${cardDetail(sel)}</div></div>`;
}
function subRows(n) {
  const q = S.subF.q.trim().toLowerCase();
  const list = n.lines.filter(l => (!S.subF.pending || l.pending) && (!q || (l.o + ' ' + l.tr).toLowerCase().includes(q)));
  if (!list.length) return `<li class="empty" style="padding:32px 8px">${icon('filter')}<h3>沒有符合條件的台詞</h3><button type="button" class="btn btn-sm" data-action="sub-clear">清除篩選</button></li>`;
  return list.map(l => `<li class="nbx-subli"><label class="nbx-subchk"><input type="checkbox" data-change="sub-chk" data-id="${l.id}" ${NBX.sel.has(l.id) ? 'checked' : ''} aria-label="選取第 ${n.lines.indexOf(l) + 1} 句"></label><button type="button" class="sub-row" data-action="line-sel" data-id="${l.id}" ${l.id === S.lineSel ? 'aria-current="true"' : ''}><span class="tm">${fmt(l.s)}</span><span class="od-field"><span class="o">${esc(l.o)}${l.pending ? '<span class="tag warn">待審閱</span>' : ''}</span><span class="tr">${esc(l.tr) || '<span class="faint">（沒有譯文）</span>'}</span></span></button></li>`).join('');
}
function subEditor(n) {
  const l = n.lines.find(x => x.id === S.lineSel);
  if (!l) return `<div class="empty">${icon('edit')}<h3>選一句台詞即可編輯</h3><p>修改會自動儲存。</p></div>`;
  const idx = n.lines.indexOf(l), last = idx === n.lines.length - 1;
  return `<div class="detail">
    <div class="editor-bar"><button type="button" class="icon-btn sm back-mobile" data-action="detail-back" aria-label="返回清單">${icon('arrowLeft')}</button><h2>第 ${idx + 1} 句 ${l.pending ? '<span class="tag warn">待審閱</span>' : ''}</h2>
      ${ib('speak-line', 'speaker', '朗讀原文', l.id)}${ib('line-range', 'trim', '調整音檔範圍', l.id)}<span class="tb-sep"></span>${ib('line-split', 'scissors', '拆分台詞', l.id)}${ib('line-merge', 'merge', '與下一句合併', l.id, last ? 'disabled' : '')}${ib('line-delete', 'trash', '刪除台詞', l.id, '', 'sm tip-left')}</div>
    <div class="od-stack" style="--od-gap:16px">
      <div class="field"><label for="edO">原文</label><textarea class="textarea" id="edO" rows="2" data-input="line-o" data-id="${l.id}">${esc(l.o)}</textarea></div>
      <div class="field"><div class="od-row"><label for="edT" class="od-fill">翻譯</label>${alignPopHTML(n, l)}</div><textarea class="textarea" id="edT" rows="2" data-input="line-tr" data-id="${l.id}">${esc(l.tr)}</textarea></div>
      <div class="editor-grid">
        <div class="field"><label for="edS">開始</label><input class="input mono" id="edS" value="${fmtMs(l.s)}" data-change="line-time" data-k="s" data-id="${l.id}" aria-describedby="edSErr"><p class="help" id="edSErr" style="color:var(--danger)" hidden></p></div>
        <div class="field"><label for="edE">結束</label><input class="input mono" id="edE" value="${fmtMs(l.e)}" data-change="line-time" data-k="e" data-id="${l.id}" aria-describedby="edEErr"><p class="help" id="edEErr" style="color:var(--danger)" hidden></p></div>
      </div>
      <p class="help">修改會自動儲存。時間格式 hh:mm:ss.fff。</p>
      <div class="od-cluster">${l.pending ? `<button type="button" class="btn btn-primary" data-action="line-confirm" data-id="${l.id}">${icon('check')}標為已確認</button>` : '<span class="tag ok">已確認</span>'}
        <button type="button" class="btn" data-action="ai-suggest-line" data-id="${l.id}">${icon('sparkle')}分析這句</button>
        ${cardForLineIn(n, l.id) ? `<button type="button" class="btn" data-action="goto-card" data-id="${cardForLineIn(n, l.id).id}">${icon('cards')}查看學習卡</button>` : `<button type="button" class="btn" data-action="line-card" data-id="${l.id}">${icon('cardPlus')}新增學習卡</button>`}</div>
    </div></div>`;
}
const cardForLineIn = (n, id) => n.cards.find(c => c.lineId === id);
function subsTab(n) {
  if (!n.lines.find(l => l.id === S.lineSel) && n.lines[0]) S.lineSel = n.lines[0].id;
  const pend = n.lines.filter(l => l.pending).length;
  return `<div class="md ${S.mobileDetail ? 'has-sel' : ''}">
    <div class="md-list nbx-sublist">
      <div class="md-tools">
        <label class="search"><span class="sr-only">搜尋字幕</span>${icon('search')}<input class="input" style="height:30px" type="search" placeholder="搜尋原文或譯文" value="${esc(S.subF.q)}" data-input="subQ"></label>
        ${subFilterHTML(pend)}
        <span class="od-fill"></span>
        ${ib('sub-undo', 'undo', '復原', null, S.subHist.length ? '' : 'disabled')}${ib('sub-redo', 'redo', '重做', null, S.subFuture.length ? '' : 'disabled')}${ib('sub-clean', 'broom', '清理字幕', null)}${ib('sub-replace', 'replace', '尋找與取代', null)}
        <div class="pop-wrap">${moreBtn('m-subs', '更多字幕操作')}<div class="pop menu" role="menu" id="m-subs" hidden style="min-width:240px">${menuItem('ai-translate', 'sparkle', 'AI 整理翻譯…', '', '', '送出前先顯示預估用量')}${menuItem('sub-selall', 'check', '選取目前清單的全部台詞', '', '', '再批次確認、分析或另存')}${menuItem('save-as-nb', 'book', '另存為新筆記本…', '', '', '把已選的台詞複製成新筆記本')}</div></div>
      </div>
      <ul class="list" id="subList" aria-label="字幕清單">${subRows(n)}</ul>
      ${subSelBarHTML(n)}
    </div>
    <div class="md-detail" id="subEditor">${subEditor(n)}</div></div>`;
}
// AI 建議分頁：完整版型在 ext:notebook 的 aiTabHTML()（含空狀態、多選、批次採用）
function aiTab(n) { return aiTabHTML(n); }
function vNotebook() {
  const n = curNB();
  const pend = n.lines.filter(l => l.pending).length;
  const tabs = [['cards', '學習卡', n.cards.length], ['subs', '字幕編輯', pend ? `${pend} 待審閱` : ''], ['ai', 'AI 建議', S.sugg.length && n.id === 'tos' ? S.sugg.length : '']].filter(t => t[0] !== 'ai' || n.id === 'tos');
  if (!tabs.find(t => t[0] === S.tab)) S.tab = 'cards';
  let body;
  if (!n.lines.length) body = `<div class="empty">${icon('file')}<h3>這本筆記本還沒有字幕</h3><p>匯入原文字幕，或用 whisper.cpp 在自己的電腦上產生字幕。</p><div class="od-cluster" style="justify-content:center"><button type="button" class="btn btn-primary" data-action="nb-settings" data-id="${n.id}">${icon('import')}匯入字幕</button><button type="button" class="btn" data-action="gen-subs">${icon('sparkle')}產生字幕</button></div></div>`;
  else body = S.tab === 'cards' ? cardsTab(n) : S.tab === 'subs' ? subsTab(n) : aiTab(n);
  return `<div class="page" style="grid-template-rows:auto auto minmax(0,1fr)">
    <header class="nb-head">${ib('back', 'arrowLeft', '返回', null, '', 'tip-below')}
      <div class="od-stack" style="--od-gap:0"><h1 class="od-truncate">${esc(n.title)}</h1>
        <div class="nb-meta"><span class="mono">${esc(n.src)} → ${esc(n.tr)}</span><span class="sep">·</span><span>${n.lines.length} 句</span><span class="sep">·</span><span>${n.cards.length} 張學習卡</span>${pend ? `<span class="sep">·</span><span class="pending">${pend} 句待審閱</span>` : ''}<span class="sep">·</span><span>${esc(n.status)}</span></div></div>
      <div class="actions">
        ${n.cards.length ? `<button type="button" class="btn" data-action="practice-nb" data-id="${n.id}">${icon('cards')}練習</button>` : ''}
        ${n.video ? `<button type="button" class="btn btn-primary" data-action="open-video" data-id="${n.id}">${icon('film')}影片學習</button>` : `<button type="button" class="btn" data-action="add-media">${icon('video')}加入影片</button>`}
        <div class="pop-wrap">${moreBtn('m-nb', '更多筆記本操作', '')}<div class="pop menu" role="menu" id="m-nb" hidden style="min-width:260px">
          ${n.lines.length ? menuItem('ai-suggest', 'sparkle', 'AI 建議學習卡', '', '', '送出前先顯示預估用量') : ''}
          ${menuItem('add-media', 'video', '加入影音／擷取原聲', '', '', '沿用已完成的學習卡')}
          ${menuItem('export-pack', 'export', '匯出教材包', n.id)}
          <hr>${menuItem('mark-done', 'check', n.status === '已學完' ? '標為學習中' : '標記學完', n.id)}${menuItem('nb-settings', 'gear', '筆記本設定', n.id)}
        </div></div>
      </div>
    </header>
    ${n.lines.length ? `<div class="tabs" role="tablist" aria-label="筆記本內容">${tabs.map(([k, l, c]) => `<button type="button" role="tab" id="tab-${k}" aria-controls="panel" aria-selected="${S.tab === k}" tabindex="${S.tab === k ? 0 : -1}" data-action="nb-tab" data-tab="${k}">${l}${c !== '' && c != null ? `<span class="${k === 'subs' ? 'tag warn' : 'tag'}">${c}</span>` : ''}</button>`).join('')}</div>` : '<div></div>'}
    <div id="panel" role="tabpanel" aria-labelledby="tab-${S.tab}" style="min-height:0;overflow:hidden">${body}</div>
  </div>`;
}

/* =========================================================
   FAVORITES
   ========================================================= */
function vFav() {
  const q = S.favQ.trim().toLowerCase();
  const all = favCards();
  const list = all.filter(c => !q || (c.text + c.meaning).toLowerCase().includes(q));
  if (!list.find(c => c.id === S.favSel)) S.favSel = list[0] ? list[0].id : null;
  const head = `<header class="page-head"><h1>我的收藏</h1><p class="muted" style="width:100%;margin-top:-4px">收藏的卡片會依到期日出現在「複習」，也可以加上自己的筆記。</p></header>`;
  if (!all.length) return `<div class="page">${head}<div class="page-scroll"><div class="empty">${icon('star')}<h3>還沒有收藏</h3><p>打開任何一張學習卡並點星號，就會出現在這裡並加入複習。</p><button type="button" class="btn btn-primary" data-action="nav" data-view="library">前往書架</button></div></div></div>`;
  return `<div class="page">${head}
    <div style="min-height:0;border-top:1px solid var(--line)"><div class="md ${S.mobileDetail ? 'has-sel' : ''}">
      <div class="md-list"><div class="md-tools"><label class="search"><span class="sr-only">搜尋收藏</span>${icon('search')}<input class="input" style="height:30px" type="search" placeholder="搜尋收藏" value="${esc(S.favQ)}" data-input="favQ"></label><span class="faint num" style="font-size:12px">${all.length} 張</span></div>
        <ul class="list" id="favList">${list.length ? list.map(c => `<li><button type="button" class="row" data-action="fav-sel" data-id="${c.id}" ${c.id === S.favSel ? 'aria-current="true"' : ''}><span class="k"><span>${KIND[c.kind]}</span><span class="tag lvl">${c.level}</span>${S.reviewOff.has(c.id) ? '<span class="faint">· 不複習</span>' : ''}</span><span class="o od-clamp-2">${esc(c.text)}</span><span class="tr od-truncate">${esc(c.meaning)}</span></button></li>`).join('') : `<li class="empty" style="padding:32px 8px"><h3>沒有符合的收藏</h3></li>`}</ul></div>
      <div class="md-detail">${cardDetail(cardById(S.favSel), 'fav')}</div>
    </div></div></div>`;
}

/* =========================================================
   PRACTICE
   ========================================================= */
const PTYPES = [
  { v: 'meaning', l: '看原文回想詞義', d: '看到英文，說出意思', ic: 'type' },
  { v: 'recall', l: '看詞義回想原文', d: '看到中文，說出英文', ic: 'translate' },
  { v: 'cloze', l: '例句填空', d: '在例句中補上關鍵字', ic: 'blank' },
  { v: 'listen', l: '聽力', d: '聽句子，寫下聽到的內容', ic: 'ear' }
];
function poolCards(src) { if (src === 'fav') return favCards(); if (src === 'all') return allCards(); const n = nbOf(src); return n ? n.cards : []; }
function shuffle(a) { a = a.slice(); for (let i = a.length - 1; i > 0; i--) { const j = Math.floor(Math.random() * (i + 1)); [a[i], a[j]] = [a[j], a[i]]; } return a; }
function clozeOf(c) {
  const ex = c.example || c.text;
  const words = (c.text.match(/[A-Za-z']{3,}/g) || []).sort((a, b) => b.length - a.length);
  const key = words.find(w => new RegExp('\\b' + w + '\\b', 'i').test(ex)) || words[0] || c.text;
  const html = esc(ex).replace(new RegExp('\\b' + key.replace(/'/g, '&#39;') + '\\b', 'i'), '<span class="blank" role="img" aria-label="空格"></span>');
  return { html, answer: key };
}
function qOf(c, type) {
  if (type === 'recall') return { prompt: '用原文怎麼說？', html: esc(c.meaning), answer: c.text };
  if (type === 'cloze') { const z = clozeOf(c); return { prompt: `填入空格：${c.meaning}`, html: z.html, answer: z.answer }; }
  if (type === 'listen') return { prompt: '聽一聽，寫下你聽到的句子', html: '', answer: c.text, listen: true };
  return { prompt: '這句話是什麼意思？', html: esc(c.text), answer: c.meaning };
}
function hintOf(q, type) {
  if (type === 'meaning') return `開頭是「${q.answer.slice(0, 2)}…」`;
  return q.answer.split(/\s+/).map(w => w[0] + '·'.repeat(Math.max(0, w.length - 1))).join(' ');
}
function vPractice() {
  const pr = S.pr;
  if (pr.stage === 'setup') {
    const pool = poolCards(pr.source); const sv = pr.saved;
    const srcOpts = [['tos', `Tears of Steel（${nbOf('tos').cards.length} 張）`], ['fav', `我的收藏（${favCards().length} 張）`], ['all', `全部筆記本（${allCards().length} 張）`]];
    return `<div class="page"><header class="page-head"><div class="od-stack" style="--od-gap:2px"><h1>練習</h1><p class="muted">用一小輪，練熟一點。隨時可以儲存，下次接著練。</p></div></header>
    <div class="page-scroll"><div class="center-col setup-grid">
      ${sv ? `<div class="resume">${icon('history')}<p>上次《${esc(nbOf(sv.source) ? nbOf(sv.source).title : '我的收藏')}》練到第 <b class="num">${sv.i + 1} / ${sv.queue.length}</b> 題。</p><button type="button" class="btn btn-ghost btn-sm" data-action="pr-discard">捨棄</button><button type="button" class="btn btn-primary btn-sm" data-action="pr-resume">${icon('play')}繼續</button></div>` : ''}
      <div class="setup-sec"><label class="label" for="prSrc">教材</label><select class="select" id="prSrc" data-change="pr-src" style="max-width:360px">${srcOpts.map(([v, l]) => `<option value="${v}" ${v === pr.source ? 'selected' : ''}>${l}</option>`).join('')}</select></div>
      <div class="setup-sec"><span class="label" id="ptLbl">題型</span><div class="choice-grid" role="group" aria-labelledby="ptLbl">${PTYPES.map(t => `<button type="button" class="choice" aria-pressed="${pr.type === t.v}" data-action="pr-type" data-v="${t.v}">${icon(t.ic)}<span><b>${t.l}</b><small>${t.d}</small></span></button>`).join('')}</div></div>
      <div class="setup-sec"><span class="label" id="pcLbl">題數</span><div class="od-row"><div class="seg" role="group" aria-labelledby="pcLbl">${[5, 10, 20].map(c => `<button type="button" aria-pressed="${pr.count === c}" data-action="pr-count" data-v="${c}">${c} 題</button>`).join('')}</div><span class="help">目前有 ${pool.length} 張可用${pool.length < pr.count ? `，這輪會練 ${pool.length} 題` : ''}</span></div></div>
      <label class="switch"><input type="checkbox" data-change="pr-reveal" ${pr.reveal ? 'checked' : ''}><span>先作答再揭答 <span class="faint">（關閉可快速翻卡）</span></span></label>
      <div class="od-row" style="padding-top:8px;border-top:1px solid var(--line)"><span class="help od-fill">練習結果不會影響複習排程。</span><button type="button" class="btn btn-primary" data-action="pr-start" ${pool.length ? '' : 'disabled'}>${icon('play')}開始這輪練習</button></div>
      ${pool.length ? '' : `<p class="help" style="text-align:right">這裡還沒有卡片。請切換教材，或到書架建立學習卡。</p>`}
    </div></div></div>`;
  }
  if (pr.stage === 'done') {
    const c = r => pr.results.filter(x => x.r === r).length;
    const weak = c(3);
    return `<div class="page"><header class="page-head"><h1>練習</h1></header><div class="page-scroll"><div class="center-col setup-grid">
      <div class="od-stack" style="--od-gap:4px"><h2 style="font-size:var(--fs-xl)">這輪練習完成</h2><p class="muted">可以先休息，或只重練不熟的卡片。</p></div>
      <div class="stat-row"><div class="stat od-stat"><b>${c(1)}</b><span>想起來了</span></div><div class="stat od-stat"><b>${c(2)}</b><span>有點卡</span></div><div class="stat od-stat"><b>${weak}</b><span>還不熟</span></div></div>
      <div class="od-cluster" style="justify-content:flex-end"><button type="button" class="btn" data-action="pr-end">結束這輪</button><button type="button" class="btn btn-primary" data-action="pr-weak" ${weak ? '' : 'disabled'}>${icon('repeat')}只重練不熟的（${weak}）</button></div>
    </div></div></div>`;
  }
  const c = cardById(pr.queue[pr.i]);
  if (!c) { pr.stage = 'setup'; return vPractice(); }
  const q = qOf(c, pr.type), t = PTYPES.find(x => x.v === pr.type);
  const total = pr.queue.length, prog = (pr.i + (pr.stage === 'a' ? 1 : 0)) / total;
  const line = lineOf(c);
  return `<div class="page"><header class="page-head"><h1>練習</h1></header><div class="page-scroll"><div class="center-col">
    <section class="qcard" aria-label="練習題">
      <div class="qhead"><span>${t.l}</span><span class="count">第 ${pr.i + 1} / ${total} 題</span></div>
      <div class="progress qprogress" role="progressbar" aria-label="這輪練習進度" aria-valuemin="0" aria-valuemax="${total}" aria-valuenow="${pr.i}"><i style="transform:scaleX(${prog})"></i></div>
      <div class="qbody">
        <p class="qprompt">${esc(q.prompt)}</p>
        ${q.listen ? `<div class="od-row" style="--od-gap:12px"><button type="button" class="listen-big" data-action="speak" data-text="${esc(c.text)}" aria-label="播放句子">${icon('speaker')}</button><button type="button" class="btn btn-sm" data-action="speak" data-text="${esc(c.text)}" data-rate="0.7">慢速 0.7×</button></div>` : `<p class="qtext" lang="${pr.type === 'recall' ? 'zh-Hant' : 'en'}">${q.html}</p>`}
        ${pr.stage === 'q' ? `
          ${pr.reveal ? `<div class="field"><label for="prAns">你的作答</label><textarea class="textarea" id="prAns" rows="2" data-input="pr-ans" placeholder="用自己的話寫下來，也可以先說出口">${esc(pr.answer)}</textarea></div>` : ''}
          ${pr.hinted ? `<p class="inline-msg" style="color:var(--hit)">${icon('bulb')}提示：<span class="mono">${esc(hintOf(q, pr.type))}</span></p>` : ''}` : `
          ${pr.reveal && pr.answer.trim() ? `<div class="answer-box"><span class="lbl">你的答案</span><span>${esc(pr.answer)}</span></div>` : ''}
          <div class="answer-box"><span class="lbl">參考答案</span><span class="ans">${esc(q.answer)}</span>${line ? `<span class="muted" style="font-size:13px">出自 <span class="mono">${fmt(line.s)}</span> · ${esc(line.o)}</span>` : ''}
            <div class="od-row">${ib('speak', 'speaker', '朗讀', null, `data-text="${esc(c.text)}"`)}${line && nbOf(c.nb).video ? `<button type="button" class="btn btn-ghost btn-sm" data-action="open-video-line" data-id="${line.id}">${icon('film')}回到原句</button>` : ''}</div></div>
          <div class="od-stack" style="--od-gap:8px"><span class="label">這題你想起來了嗎？${pr.hinted ? '<span class="faint" style="font-weight:500">　看過提示，建議選「有點卡」</span>' : ''}</span>
          <div class="rate" style="--n:3"><button type="button" class="r-good" data-action="pr-rate" data-v="1">想起來了<small>很快答出</small><kbd>1</kbd></button><button type="button" data-action="pr-rate" data-v="2">有點卡<small>想很久或看了提示</small><kbd>2</kbd></button><button type="button" class="r-bad" data-action="pr-rate" data-v="3">還不熟<small>這張之後再練</small><kbd>3</kbd></button></div></div>`}
      </div>
      <div class="qfoot"><button type="button" class="btn btn-ghost" data-action="pr-pause">${icon('pauseLine')}儲存並暫停</button>
        ${pr.stage === 'q' ? `<div class="right"><button type="button" class="btn" data-action="pr-hint" ${pr.hinted ? 'disabled' : ''}>${icon('bulb')}給我提示</button><button type="button" class="btn btn-primary" data-action="pr-reveal-ans">${pr.reveal ? '對答案' : '翻面'}</button></div><span class="kbd-hint" style="width:100%;text-align:right"><kbd>Ctrl</kbd> + <kbd>Enter</kbd> 對答案</span>` : '<span class="kbd-hint right">按 <kbd>1</kbd> <kbd>2</kbd> <kbd>3</kbd> 快速評分</span>'}
      </div>
    </section></div></div></div>`;
}
function startPractice(queue, i = 0, results = []) {
  Object.assign(S.pr, { stage: 'q', queue, i, results, hinted: false, answer: '' });
  render(true);
  focusPractice();
}
function focusPractice() { requestAnimationFrame(() => { const a = $('#prAns') || $('.qfoot .btn-primary') || $('.rate button'); if (a) a.focus(); }); }

/* =========================================================
   REVIEW
   ========================================================= */
function vReview() {
  const rv = S.rv, due = dueCards(), c = due[0];
  const head = `<header class="page-head"><div class="od-stack" style="--od-gap:2px"><h1>複習</h1><p class="muted">收藏的卡片依到期日出現，依你的回想程度安排下次複習。</p></div>
    <div class="actions"><div class="seg" role="group" aria-label="複習模式"><button type="button" aria-pressed="${rv.mode === 'listen'}" data-action="rv-mode" data-v="listen">${'聽辨'}</button><button type="button" aria-pressed="${rv.mode === 'text'}" data-action="rv-mode" data-v="text">文字</button></div></div></header>`;
  if (!favCards().length) return `<div class="page">${head}<div class="page-scroll"><div class="empty">${icon('history')}<h3>還沒有要複習的卡片</h3><p>在學習卡上點星號收藏，卡片就會依到期日出現在這裡。</p><button type="button" class="btn btn-primary" data-action="nav" data-view="library">前往書架</button></div></div></div>`;
  if (!c) return `<div class="page">${head}<div class="page-scroll"><div class="center-col setup-grid">
    <div class="od-stack" style="--od-gap:4px"><h2 style="font-size:var(--fs-xl)">今天的複習完成了</h2><p class="muted">共複習 ${rv.log.length} 張。下一批卡片到期時，側欄會顯示數字。</p></div>
    ${rv.log.length ? `<ul class="list" style="padding:0">${rv.log.map(x => `<li class="od-row" style="padding:8px 0;border-top:1px solid var(--line)"><span class="od-fill">${esc(cardById(x.id) ? cardById(x.id).text : '')}</span><span class="muted od-nowrap">${esc(x.label)} · ${esc(x.next)}</span></li>`).join('')}</ul>` : ''}
    <div class="od-cluster" style="justify-content:flex-end"><button type="button" class="btn" data-action="rv-again">提前再複習一輪</button><button type="button" class="btn btn-primary" data-action="nav" data-view="library">返回書架</button></div></div></div></div>`;
  const done = rv.log.length, total = done + due.length;
  return `<div class="page">${head}<div class="page-scroll"><div class="center-col">
    <section class="qcard" aria-label="複習卡">
      <div class="qhead"><span>${rv.mode === 'listen' ? '聽原音，回想意思' : '看原文，回想意思'}</span><span class="count">剩 ${due.length} 張</span></div>
      <div class="progress qprogress" role="progressbar" aria-label="今日複習進度" aria-valuemin="0" aria-valuemax="${total}" aria-valuenow="${done}"><i style="transform:scaleX(${total ? done / total : 0})"></i></div>
      <div class="qbody">
        ${rv.mode === 'listen' && !rv.shown ? `<div class="od-row" style="--od-gap:12px"><button type="button" class="listen-big" data-action="speak" data-text="${esc(c.text)}" aria-label="重聽原音">${icon('speaker')}</button><p class="muted">按下播放，聽完後在心裡回想意思。</p></div>` : `<p class="qtext" lang="en">${esc(c.text)}</p>`}
        ${rv.shown ? `<div class="answer-box"><span class="lbl">意思</span><span class="ans">${esc(c.meaning)}</span>${c.example ? `<span class="muted">${esc(c.example)}</span>` : ''}</div>
          <div class="od-stack" style="--od-gap:8px"><span class="label">回想得如何？</span><div class="rate" style="--n:4">
            <button type="button" class="r-bad" data-action="rv-rate" data-v="0">重來<small>1 分鐘後</small><kbd>1</kbd></button>
            <button type="button" data-action="rv-rate" data-v="1">困難<small>1 天後</small><kbd>2</kbd></button>
            <button type="button" class="r-good" data-action="rv-rate" data-v="2">良好<small>3 天後</small><kbd>3</kbd></button>
            <button type="button" data-action="rv-rate" data-v="3">簡單<small>7 天後</small><kbd>4</kbd></button></div></div>` : ''}
      </div>
      <div class="qfoot"><span class="kbd-hint">${rv.shown ? '按 <kbd>1</kbd>–<kbd>4</kbd> 評分' : '按 <kbd>空白鍵</kbd> 顯示答案'}</span>${rv.shown ? '' : `<div class="right"><button type="button" class="btn btn-primary" data-action="rv-show">顯示答案</button></div>`}</div>
    </section></div></div></div>`;
}

/* =========================================================
   SETTINGS
   ========================================================= */
const SET_SECS = [['appearance', '外觀與語言'], ['video', '影片學習'], ['speech', '離線語音'], ['ai', 'AI'], ['audio', '字幕與音訊'], ['tools', '媒體工具'], ['backup', '個人備份'], ['about', '更新與關於']];
const ACCENTS = [['#C0392B', 'NootBook 紅'], ['#2563A8', '藍'], ['#2F7D4F', '綠'], ['#6B46C1', '紫'], ['#9A5B00', '琥珀']];
const PROFILES = [{ id: 'p1', name: '個人 Gemini', provider: 'Gemini', model: 'gemini-2.5-flash' }, { id: 'p2', name: '本機 Ollama', provider: 'Ollama', model: 'llama3.1:8b' }];
function setRow(title, help, ctl) { return `<div class="set-row"><div class="od-field"><b>${title}</b>${help ? `<small>${help}</small>` : ''}</div><div class="ctl">${ctl}</div></div>`; }
function vSettings() {
  const st = S.set;
  return `<div class="page"><header class="page-head"><div class="od-stack" style="--od-gap:2px"><h1>設定</h1><p class="muted">變更會立即套用。</p></div></header>
  <div class="page-scroll" id="setScroll">
    <nav class="set-nav" aria-label="設定分類"><div class="od-rail">${SET_SECS.map(([k, l], i) => `<a href="#sec-${k}" data-action="set-jump" data-id="${k}" ${i === 0 ? 'aria-current="true"' : ''}>${l}</a>`).join('')}</div></nav>
    <section class="set-sec" id="sec-appearance"><h2>外觀與語言</h2><p class="muted">介面語言、明暗主題與主色。</p>
      ${setRow('介面語言', '', `<select class="select" aria-label="介面語言" data-change="set" data-k="lang"><option value="zh-Hant" ${st.lang === 'zh-Hant' ? 'selected' : ''}>繁體中文</option><option value="en" ${st.lang === 'en' ? 'selected' : ''}>English</option></select>`)}
      ${setRow('佈景主題', '', `<div class="seg" role="group" aria-label="佈景主題">${[['system', '跟隨系統'], ['light', '淺色'], ['dark', '深色']].map(([v, l]) => `<button type="button" aria-pressed="${S.theme === v}" data-action="set-theme" data-v="${v}">${l}</button>`).join('')}</div>`)}
      ${setRow('主色', '用於主要按鈕、目前位置與重點標示。', `<div class="swatches" role="group" aria-label="主色">${ACCENTS.map(([c, l]) => `<button type="button" class="swatch" style="background:${c}" aria-pressed="${S.accent.toLowerCase() === c.toLowerCase()}" aria-label="${l}" data-action="set-accent" data-v="${c}"></button>`).join('')}</div><div class="field"><label class="sr-only" for="accHex">自訂色碼</label><input class="input mono" id="accHex" style="width:110px" placeholder="#RRGGBB" data-change="accent-hex" aria-describedby="accErr"></div>`)}
      <p class="help" id="accErr" style="color:var(--danger);text-align:right" hidden></p>
    </section>
    <section class="set-sec" id="sec-video"><h2>影片學習</h2><p class="muted">播放與跟讀的預設值。</p>
      ${setRow('預設播放倍率', '', `<select class="select" aria-label="預設播放倍率" data-change="set" data-k="rate">${['0.5', '0.75', '0.9', '1.0', '1.25'].map(v => `<option ${v === st.rate ? 'selected' : ''}>${v}</option>`).join('')}</select>`)}
      ${setRow('字幕字級', '影片上與字幕清單的原文大小。', `<input class="input" type="number" min="12" max="36" value="${st.subSize}" aria-label="字幕字級（px）" data-change="set" data-k="subSize" style="width:100px"><span class="muted">px</span>`)}
      ${setRow('單句播放次數', '跟讀時每句播放幾次後暫停。', `<input class="input" type="number" min="1" max="5" value="${st.repeat}" aria-label="單句播放次數" data-change="set" data-k="repeat" style="width:100px">`)}
      ${setRow('句尾暫停', '', `<select class="select" aria-label="句尾暫停" data-change="set" data-k="gap"><option value="0">不暫停</option><option value="0.5" ${st.gap === '0.5' ? 'selected' : ''}>0.5 秒</option><option value="1">1 秒</option><option value="auto">依句子長度</option></select>`)}
    </section>
    ${speechSection()}
    ${aiSection()}
    <section class="set-sec" id="sec-audio"><h2>字幕與音訊</h2>
      ${setRow('原聲留白（每側）', '擷取新學習卡原聲片段時，前後多留的長度。擷取時仍可另外微調。', `<input class="input" type="number" min="0" max="1000" step="50" value="${st.pad}" aria-label="原聲留白毫秒" data-change="set" data-k="pad" style="width:100px"><span class="muted">毫秒</span>`)}
    </section>
    ${toolsSection()}
    ${backupSection()}
    ${aboutSection()}
  </div></div>`;
}

/* ---------- views registry ---------- */
const VIEWS = { library: vLibrary, group: vGroup, newnb: vNew, notebook: vNotebook, fav: vFav, practice: vPractice, review: vReview, settings: vSettings };
function markSetNav(cur) { $$('.set-nav a').forEach(a => { if (a.dataset.id === cur) a.setAttribute('aria-current', 'true'); else a.removeAttribute('aria-current'); }); }
const AFTER = {
  settings() {
    const sc = $('#setScroll'); if (!sc) return;
    // 底部留白：讓最後幾個區塊也能捲到頂端，點分頁才會真的跳過去、標示也才會切換
    const last = $('#sec-' + SET_SECS[SET_SECS.length - 1][0]);
    const fit = () => { sc.style.paddingBottom = Math.max(48, sc.clientHeight - 64 - last.offsetHeight) + 'px'; };
    fit(); const ro = new ResizeObserver(fit); ro.observe(sc); ro.observe(last);
    sc.addEventListener('scroll', () => {
      if (sc.dataset.lock) return; // 點分頁後的平滑捲動期間，保持點選的分頁，不要一路閃過中間的分頁
      const top = sc.getBoundingClientRect().top + 80;
      let cur = SET_SECS[0][0];
      SET_SECS.forEach(([k]) => { const el = $('#sec-' + k); if (el && el.getBoundingClientRect().top <= top) cur = k; });
      markSetNav(cur);
    }, { passive: true });
    sc.addEventListener('scrollend', () => { delete sc.dataset.lock; });
  }
};

/* =========================================================
   DIALOGS: card editor, notebook settings, export, cleanup...
   ========================================================= */
function waveSVG() {
  let bars = ''; let seed = 7;
  for (let i = 0; i < 80; i++) { seed = (seed * 9301 + 49297) % 233280; const h = 8 + (seed / 233280) * 44 * (0.5 + 0.5 * Math.sin(i / 6)); bars += `<rect x="${i * 5 + 1}" y="${32 - h / 2}" width="3" height="${h.toFixed(1)}" rx="1.5"/>`; }
  return `<svg viewBox="0 0 400 64" preserveAspectRatio="none" aria-hidden="true" fill="currentColor" style="color:var(--text-3)">${bars}</svg>`;
}
function rangeEditorHTML() {
  const ce = S.ce; const lo = ce.base.s - 1, hi = ce.base.e + 1, span = hi - lo;
  const l = ((ce.s - lo) / span) * 100, w = ((ce.e - ce.s) / span) * 100;
  return `<div class="range-ed" id="rangeEd"><span class="label">原音範圍</span><div class="wave">${waveSVG()}<div class="sel" style="left:${l}%;width:${w}%"></div></div>
    <div class="range-row">
      <div class="od-row" style="--od-gap:6px"><span class="help">開始</span><div class="stepper">${ib('ce-step', 'chevLeft', '開始提早 0.1 秒', null, 'data-k="s" data-d="-0.1"')}<output class="num">${fmtMs(ce.s).slice(3)}</output>${ib('ce-step', 'chevRight', '開始延後 0.1 秒', null, 'data-k="s" data-d="0.1"')}</div></div>
      <div class="od-row" style="--od-gap:6px"><span class="help">結束</span><div class="stepper">${ib('ce-step', 'chevLeft', '結束提早 0.1 秒', null, 'data-k="e" data-d="-0.1"')}<output class="num">${fmtMs(ce.e).slice(3)}</output>${ib('ce-step', 'chevRight', '結束延後 0.1 秒', null, 'data-k="e" data-d="0.1"')}</div></div>
      <button type="button" class="btn btn-sm" data-action="ce-preview">${icon('play')}試聽</button>
    </div></div>`;
}
function openCardEditor(card, prefill, nbId) {
  const c = card || prefill || {};
  const n = nbOf(card ? card.nb : nbId || S.nbId);
  const srcLines = n && c.lineId ? linesOf({ ...c, nb: n.id }) : [];
  const line = srcLines[0] || null, lastLine = srcLines[srcLines.length - 1] || null;
  S.ce = { id: card ? card.id : null, nb: n ? n.id : 'tos', lineId: c.lineId || null, lineIds: c.lineIds || null, suggId: prefill && prefill.id && prefill.id.startsWith('s') ? prefill.id : null, base: line ? { s: line.s, e: lastLine.e } : null, s: c.clipS ?? (line ? line.s : 0), e: c.clipE ?? (line ? lastLine.e : 0) };
  S.ce.s0 = S.ce.s; S.ce.e0 = S.ce.e;
  const f = (id, label, val, req, ta, help) => `<div class="field"><label for="${id}">${label}${req ? '<span class="req" aria-hidden="true">*</span>' : ''}</label>${ta ? `<textarea class="textarea" id="${id}" rows="2" ${help ? `aria-describedby="${id}Help"` : ''}>${esc(val || '')}</textarea>` : `<input class="input" id="${id}" value="${esc(val || '')}" ${req ? 'aria-describedby="' + id + 'Err" required' : help ? `aria-describedby="${id}Help"` : ''}>`}${help ? `<p class="help" id="${id}Help">${help}</p>` : ''}${req ? `<p class="help" id="${id}Err" style="color:var(--danger)" hidden></p>` : ''}</div>`;
  // 詞彙細節：片語／句子卡多半用不到，預設收合；單字卡或已有內容時自動展開
  const vocabOpen = c.kind === 'word' || hasVocab(c);
  openDialog({
    title: card ? '編輯學習卡' : '新增學習卡', wide: true,
    body: `<div class="form-grid">
      <div class="field"><label for="ceKind">類型</label><select class="select" id="ceKind" data-change="ce-kind">${Object.entries(KIND).map(([k, l]) => `<option value="${k}" ${c.kind === k ? 'selected' : ''}>${l}</option>`).join('')}</select></div>
      <div class="field"><label for="ceLevel">CEFR 程度</label><select class="select" id="ceLevel">${LEVELS.map(l => `<option ${(c.level || 'B1') === l ? 'selected' : ''}>${l}</option>`).join('')}</select></div></div>
      ${f('ceText', '原文', c.text, true)}${card ? '' : ceAiHTML(n)}${f('ceMeaning', '意思', c.meaning)}${f('ceUsage', '用法', c.usage, false, true)}
      <div class="form-grid">${f('cePattern', '句型', c.pattern)}${f('ceExample', '例句', c.example)}</div>
      <details class="adv" id="ceVocab" ${vocabOpen ? 'open' : ''}><summary>${icon('chevRight')}詞彙細節<span class="faint" style="font-weight:400;font-size:var(--fs-sm)">字典形式、詞性、變化、搭配、近義、反義、文法</span></summary>
        <div class="od-stack" style="--od-gap:16px;margin-top:8px">
          <div class="form-grid" style="align-items:start">${f('ceHeadword', '字典形式', c.headword, false, false, '例如 freaked out 的字典形式是 freak out')}
            <div class="field"><label for="cePos">詞性</label><select class="select" id="cePos"><option value="">未指定</option>${Object.entries(POS).map(([k, l]) => `<option value="${k}" ${c.pos === k ? 'selected' : ''}>${l}</option>`).join('')}</select></div></div>
          <div class="form-grid">${f('ceInfl', '變化', c.infl, false, false, '時態、複數、比較級等')}${f('ceColl', '搭配', c.coll, false, false, '常一起出現的字，用「；」分隔')}</div>
          <div class="form-grid">${f('ceSyn', '近義', c.syn, false, false, '用逗號分隔')}${f('ceAnt', '反義', c.ant, false, false, '用逗號分隔')}</div>
          ${f('ceGrammar', '文法', c.grammar, false, true)}
        </div></details>
      ${ceClipHTML()}${ceSrcHTML(srcLines)}`,
    foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="ce-save">${icon('check')}${card ? '儲存' : '加入學習卡'}</button>`
  });
}
function saveCard() {
  const text = $('#ceText').value.trim();
  const err = $('#ceTextErr');
  if (!text) { err.textContent = '請輸入原文，這是學習卡的正面內容。'; err.hidden = false; $('#ceText').setAttribute('aria-invalid', 'true'); $('#ceText').focus(); return; }
  const ce = S.ce, n = nbOf(ce.nb);
  const data = { kind: $('#ceKind').value, level: $('#ceLevel').value, text, meaning: $('#ceMeaning').value.trim(), usage: $('#ceUsage').value.trim(), pattern: $('#cePattern').value.trim(), example: $('#ceExample').value.trim(), clipS: ce.s, clipE: ce.e,
    headword: $('#ceHeadword').value.trim(), pos: $('#cePos').value, infl: $('#ceInfl').value.trim(), coll: $('#ceColl').value.trim(), syn: $('#ceSyn').value.trim(), ant: $('#ceAnt').value.trim(), grammar: $('#ceGrammar').value.trim() };
  const keep = $('#ceKeepSrc'), noSrc = keep && !keep.checked, clipChanged = !!ce.base && (ce.s !== ce.s0 || ce.e !== ce.e0);
  if (noSrc && !(typeof NBX !== 'undefined' && NBX.noSrc)) { data.lineId = null; data.lineIds = null; }
  let card;
  if (ce.id) { card = cardById(ce.id); Object.assign(card, data); }
  else { card = { id: newId('c'), nb: n.id, lineId: ce.lineId, lineIds: ce.lineIds, ...data }; n.cards.unshift(card); }
  if (typeof NBX !== 'undefined' && NBX.noSrc) { if (noSrc) NBX.noSrc.add(card.id); else if (keep) NBX.noSrc.delete(card.id); }
  if (ce.suggId) S.sugg = S.sugg.filter(s => s.id !== ce.suggId);
  dlg.close();
  S.cardSel = card.id;
  if (S.view === 'notebook') { S.tab = ce.suggId ? 'ai' : 'cards'; render(); }
  toast(ce.id ? '已儲存學習卡' : '已加入學習卡');
  if (clipChanged) setTimeout(() => ffmpegGate(() => startJob({ label: '正在擷取原音片段…', total: 1, onDone: () => toast('已重新擷取原音片段', { icon: 'speaker' }) }), () => toast('原音片段尚未重新擷取。安裝 FFmpeg 後再儲存一次即可。', { icon: 'info' })), 60);
}
function cleanupRules() {
  return [
    ['bracket', '括號說明', /\s*[\[(（【][^\])）】]*[\])）】]\s*/g],
    ['speaker', '角色名稱', /^[A-Z][A-Z .'-]{1,20}:\s*/],
    ['music', '音樂符號', /[♪♫#]+/g],
    ['tags', '格式標籤', /<[^>]+>|\{\\[^}]+\}/g],
    ['dash', '對話破折號', /^\s*-\s*/]
  ];
}

/* =========================================================
   VIDEO STUDY WINDOW
   ========================================================= */
const V = S.v;
let recTimer = null;
function openVideo(lineId) {
  const n = nbOf('tos');
  S.vTrigger = document.activeElement;
  closePops();
  $('#vwin').hidden = false;
  V.activeId = null; V.explain = null; V.ps = null; V.recErr = false; V.noSubs = false;
  renderVideo();
  const vid = $('#vid');
  vid.src = '../../../samples/tears-of-steel/tears-of-steel.mp4';
  vid.volume = V.vol; vid.muted = V.muted; vid.playbackRate = V.rate;
  const start = lineId ? (lineById(lineId) || {}).s ?? n.pos : n.pos;
  vid.addEventListener('loadedmetadata', () => { try { vid.currentTime = start; } catch (e) { /* ignore */ } onTime(); }, { once: true });
  const l = lineAt(start); if (l) setActive(l.id, true);
  requestAnimationFrame(() => { const p = $('#playBtn'); if (p) p.focus(); });
}
function closeVideo() {
  const vid = $('#vid'); const n = nbOf('tos');
  if (vid) { n.pos = vid.currentTime || n.pos; vid.pause(); vid.removeAttribute('src'); vid.load(); }
  stopRec(false);
  if (document.fullscreenElement) document.exitFullscreen().catch(() => {});
  $('#vwin').hidden = true; $('#vbody').innerHTML = '';
  render();
  const t = S.vTrigger; S.vTrigger = null;
  const again = t && t.dataset && t.dataset.action ? $(`#main [data-action="${t.dataset.action}"]${t.dataset.id ? `[data-id="${t.dataset.id}"]` : ''}`) : null;
  (again || $('#main h1') || main).focus();
}
function lineAt(t) {
  const ls = tosLines(); let cur = null;
  for (const l of ls) { if (l.s <= t + 0.05) cur = l; else break; }
  return cur;
}
function renderVideo() {
  const n = nbOf('tos');
  $('#vbody').innerHTML = `
  <div class="player" id="player">
    <div class="stage"><video id="vid" preload="metadata" playsinline aria-label="影片：Tears of Steel"></video><div class="cap" id="cap" aria-hidden="true"></div><button type="button" class="big-play" id="bigPlay" data-action="v-toggle" aria-label="播放">${icon('play')}</button><div id="pstat"></div></div>
    <div class="controls">
      <div class="seek"><div class="loop-band" id="loopBand" hidden></div><input type="range" id="seek" min="0" max="1000" step="1" value="0" aria-label="播放位置" data-input="v-seek"></div>
      <div class="ctl-row">
        ${ib('v-prev', 'prevLine', '上一句（←）', null, '', '')}
        <button type="button" class="icon-btn" id="playBtn" data-action="v-toggle" aria-label="播放（空白鍵）" data-tip="播放（空白鍵）">${icon('play')}</button>
        ${ib('v-next', 'nextLine', '下一句（→）', null, '', '')}
        <span class="time" id="vtime">00:00 / 02:00</span>
        <span class="grow"></span>
        <button type="button" class="btn btn-ghost btn-sm" id="clearLoop" data-action="v-multi-clear" ${V.multi && V.multi.stage === 'on' ? '' : 'hidden'}>${icon('x')}清除區間</button>
        ${vLsBadge()}
        <div class="pop-wrap"><button type="button" class="icon-btn" data-action="pop" aria-haspopup="menu" aria-expanded="false" aria-controls="p-audio" aria-label="音軌" data-tip="音軌">${icon('headphones')}</button>
          ${vAudioMenu()}</div>
        <div class="pop-wrap"><button type="button" class="icon-btn speed-btn" id="speedBtn" data-action="pop" aria-haspopup="menu" aria-expanded="false" aria-controls="p-speed" aria-label="播放速度 ${V.rate}×">${V.rate.toFixed(2).replace(/0$/, '')}×</button>
          <div class="pop up menu radio-list" role="menu" id="p-speed" hidden style="min-width:140px"><div class="pop-title">播放速度</div>${VP_RATES.map(r => `<button type="button" role="menuitemradio" aria-checked="${V.rate === r}" data-action="v-rate" data-v="${r}">${r.toFixed(2).replace(/0$/, '')}×</button>`).join('')}</div></div>
        <div class="pop-wrap"><button type="button" class="icon-btn" data-action="pop" aria-haspopup="menu" aria-expanded="false" aria-controls="p-mode" aria-label="字幕顯示" data-tip="字幕顯示">${icon('cc')}</button>
          <div class="pop up menu radio-list" role="menu" id="p-mode" hidden style="min-width:160px"><div class="pop-title">字幕顯示</div>${[['orig', '原文'], ['bi', '雙語'], ['hide', '隱藏字幕']].map(([v, l]) => `<button type="button" role="menuitemradio" aria-checked="${V.mode === v}" data-action="v-mode" data-v="${v}">${l}</button>`).join('')}</div></div>
        <div class="pop-wrap"><button type="button" class="icon-btn" id="volBtn" data-action="pop" aria-haspopup="true" aria-expanded="false" aria-controls="p-vol" aria-label="音量" data-tip="音量">${icon(V.muted || V.vol === 0 ? 'mute' : 'vol')}</button>
          <div class="pop up vol-pop keep-open" id="p-vol" hidden><input type="range" min="0" max="100" value="${Math.round(V.vol * 100)}" aria-label="影片音量" data-input="v-vol" style="--p:${V.vol * 100}%"><span class="mono" id="volVal">${Math.round(V.vol * 100)}</span>${ib('v-mute', V.muted ? 'mute' : 'vol', V.muted ? '取消靜音' : '靜音', null, `aria-pressed="${V.muted}"`)}</div></div>
        <div class="pop-wrap"><button type="button" class="icon-btn" data-action="pop" aria-haspopup="menu" aria-expanded="false" aria-controls="p-vmore" aria-label="更多播放選項" data-tip="更多">${icon('more')}</button>
          <div class="pop up menu" role="menu" id="p-vmore" hidden style="min-width:230px">${menuItem('v-relink', 'link', '重新連結本機影片', '', '', '影片搬移後保留進度與卡片')}${menuItem('v-media', 'film', '影片與字幕', '', '', '更換影片、加入或更新字幕')}${menuItem('v-settings', 'gear', '影片學習設定')}<hr class="menu-hr">${menuItem('v-demo', 'layers', '原型：切換播放器狀態', '', '', '預覽錯誤、空狀態與載入中畫面')}</div></div>
        ${ib('v-full', 'full', '全螢幕（F11）', null, '', 'tip-left')}
      </div>
    </div>
  </div>
  <aside class="subs mode-${V.mode}" id="subs" aria-label="字幕">
    <div class="subs-head" id="subsHead"></div>
    <div id="subsExtra"></div>
    <ul class="sublist" id="sublist"></ul>
  </aside>`;
  const vid = $('#vid');
  vid.addEventListener('timeupdate', onTime);
  vid.addEventListener('seeked', onTime);
  vid.addEventListener('play', syncPlay);
  vid.addEventListener('pause', syncPlay);
  vid.addEventListener('error', () => toast('無法載入影片，請到「筆記本設定」重新連結。', { icon: 'info' }));
  vid.addEventListener('click', () => togglePlay());
  $('#sublist').addEventListener('wheel', () => { V.userScrollT = Date.now(); }, { passive: true });
  renderSubsHead(); renderExtra(); renderCues(); updateTitleProg(); renderPstat();
}
function updateTitleProg() {
  const total = tosLines().length, k = V.practiced.size;
  $('#vtProg').innerHTML = `<span>已練 <span class="num">${k} / ${total}</span> 句</span><span class="progress" aria-hidden="true"><i style="transform:scaleX(${k / total})"></i></span>`;
}
function markPracticed(id) { if (!V.practiced.has(id)) { V.practiced.add(id); updateTitleProg(); } }
function hl(text) {
  const q = V.searchOpen ? V.search.trim() : '';
  if (!q) return esc(text);
  const i = text.toLowerCase().indexOf(q.toLowerCase());
  if (i < 0) return esc(text);
  return esc(text.slice(0, i)) + '<mark>' + esc(text.slice(i, i + q.length)) + '</mark>' + esc(text.slice(i + q.length));
}
function hits() { const q = V.search.trim().toLowerCase(); if (!V.searchOpen || !q) return []; return tosLines().filter(l => (l.o + ' ' + l.tr).toLowerCase().includes(q)).map(l => l.id); }
function renderCues() {
  if (V.noSubs) { $('#sublist').innerHTML = vNoSubsHTML(); return; }
  const m = V.multi, hs = new Set(hits());
  const inLoop = l => m && m.stage === 'on' && l.id >= Math.min(m.a, m.b) && l.id <= Math.max(m.a, m.b);
  $('#sublist').innerHTML = tosLines().map(l => `<li class="cue ${l.id === V.activeId ? 'active' : ''} ${hs.has(l.id) ? 'hit' : ''} ${inLoop(l) ? 'in-loop' : ''} ${m && m.stage !== 'on' && (m.sel === l.id || (m.stage === 'b' && m.a === l.id)) ? 'loop-pick' : ''}" data-id="${l.id}">
    <div class="cue-btn" role="button" tabindex="0" data-action="v-jump" data-id="${l.id}" aria-label="${fmt(l.s)} ${esc(l.o)}"><span class="tm">${fmt(l.s)}</span><span class="od-field" style="--od-gap:2px"><span class="o" lang="en">${hl(l.o)}</span><span class="t">${hl(l.tr)}</span></span></div></li>`).join('');
  const li = $(`.cue[data-id="${V.activeId}"]`); if (li) placeTools(li);
}
function toolsHTML(id) {
  const rec = V.recording === id, has = V.recs.has(id), card = cardForLine(id), flag = V.flags.has(id);
  const tb = (a, ic, label, pressed, extra = '', cls = 'sm') => `<button type="button" class="icon-btn ${cls}" data-action="${a}" ${pressed != null ? `aria-pressed="${pressed}"` : ''} ${extra} aria-label="${esc(label)}" data-tip="${esc(label)}">${icon(ic)}</button>`;
  return `<div class="line-tools" role="toolbar" aria-label="本句工具">
    ${tb('v-replay', 'replay', '重聽原音（R）')}
    ${tb('v-loop', 'repeat1', '循環本句（L）', V.loopLine)}
    ${tb('v-follow', 'follow', '跟讀：播完本句後暫停（F）', V.follow)}
    <span class="tb-sep"></span>
    ${tb('v-rec', 'mic', rec ? '停止錄音（M）' : '錄音（M）', rec, '', 'sm rec')}
    ${tb('v-compare', 'compare', '原音對照：先播原音，再播我的錄音', null, has ? '' : 'disabled')}
    ${tb('v-myrec', 'headphones', '聽我的錄音', null, has ? '' : 'disabled')}
    ${has && !rec ? tb('v-rec-del', 'trash', '刪除錄音') : ''}
    ${rec ? `<span class="rec-state" id="recState" role="status">錄音中 ${fmt(V.recT)}</span>` : ''}
    <span class="tb-sep"></span>
    <button type="button" class="btn btn-ghost btn-sm" data-action="v-flag" aria-pressed="${flag}">${icon('flag')}${flag ? '已待練' : '待練'}</button>
    ${card ? `<span class="vp-carded" role="status">${icon('check')}已建卡</span><button type="button" class="btn btn-ghost btn-sm" data-action="v-card-edit" data-id="${card.id}">${icon('edit')}編輯</button><button type="button" class="btn btn-ghost btn-sm" data-action="v-card-undo" data-id="${card.id}">${icon('undo')}復原</button>` : `<button type="button" class="btn btn-ghost btn-sm" data-action="v-card">${icon('cardPlus')}建卡</button>`}
    <button type="button" class="btn btn-ghost btn-sm" data-action="v-explain">${icon('sparkle')}解釋</button>
  </div>`;
}
function placeTools(li, focusAction) {
  $$('.line-tools').forEach(t => t.remove());
  li.insertAdjacentHTML('beforeend', toolsHTML(+li.dataset.id));
  if (focusAction) { const b = $(`.line-tools [data-action="${focusAction}"]`); if (b && !b.disabled) b.focus(); }
}
function refreshTools(focusAction) { const li = $(`.cue[data-id="${V.activeId}"]`); if (li) placeTools(li, focusAction); }
function setActive(id, force) {
  if (!force && V.activeId === id) return;
  V.activeId = id; V.followDone = null;
  $$('.cue.active').forEach(e => e.classList.remove('active'));
  const li = $(`.cue[data-id="${id}"]`); if (!li) return;
  li.classList.add('active');
  const keep = document.activeElement && document.activeElement.closest('.line-tools') ? document.activeElement.dataset.action : null;
  placeTools(li, keep);
  if (!V.searchOpen && Date.now() - V.userScrollT > 2500) li.scrollIntoView({ block: 'center', behavior: RM ? 'auto' : 'smooth' });
}
function updateCaption(t) {
  const cap = $('#cap'); if (!cap) return;
  const l = V.noSubs ? null : lineAt(t); const show = l && t <= l.e + 0.1 && V.mode !== 'hide';
  cap.innerHTML = show ? `<span class="o">${esc(l.o)}</span>${V.mode === 'bi' && l.tr ? `<span class="t">${esc(l.tr)}</span>` : ''}` : '';
}
function onTime() {
  const vid = $('#vid'); if (!vid) return;
  const t = vid.currentTime, d = vid.duration || 120;
  const seek = $('#seek');
  if (seek && document.activeElement !== seek) { seek.value = Math.round(t / d * 1000); }
  if (seek) seek.style.setProperty('--p', (t / d * 100) + '%');
  $('#vtime').textContent = `${fmt(t)} / ${fmt(d)}`;
  const l = lineAt(t); if (l) setActive(l.id);
  updateCaption(t);
  if (V.stopAt != null && t >= V.stopAt) { vid.pause(); V.stopAt = null; const f = V.afterStop; V.afterStop = null; if (f) f(); return; }
  const m = V.multi;
  vLsTick(t, d);
  if (m && m.stage === 'on') { const A = lineById(Math.min(m.a, m.b)), B = lineById(Math.max(m.a, m.b)); if (V.follow && t >= B.e && !m.wait) { m.wait = true; vid.pause(); vRangeStatus(); return; } if (!m.wait && (t >= B.e || t < A.s - 0.6)) vid.currentTime = A.s; return; }
  const cur = lineById(V.activeId);
  if (V.loopLine && cur && t >= cur.e) { vid.currentTime = cur.s; markPracticed(cur.id); return; }
  if (V.follow && cur && t >= cur.e && V.followDone !== cur.id && !vid.paused) { V.followDone = cur.id; vid.pause(); markPracticed(cur.id); toast('換你說：跟著唸一次，再按空白鍵繼續', { icon: 'follow' }); }
}
function syncPlay() {
  const vid = $('#vid'); if (!vid) return;
  const playing = !vid.paused;
  if (playing && V.multi && V.multi.wait) vRangeResume();
  const b = $('#playBtn'); b.innerHTML = icon(playing ? 'pause' : 'play'); const lab = playing ? '暫停（空白鍵）' : '播放（空白鍵）'; b.setAttribute('aria-label', lab); b.dataset.tip = lab;
  $('#bigPlay').hidden = playing;
}
function togglePlay() { const vid = $('#vid'); if (!vid) return; if (vid.paused) { V.stopAt = null; vid.play().catch(() => toast('瀏覽器阻擋了自動播放，請再按一次播放', { icon: 'info' })); } else vid.pause(); }
function seekTo(t, play = true) { const vid = $('#vid'); if (!vid) return; vid.currentTime = Math.max(0, t); const l = lineAt(t + 0.01); if (l) setActive(l.id); if (play && vid.paused) vid.play().catch(() => {}); }
function renderSubsHead() {
  const head = $('#subsHead'); if (!head) return;
  if (V.searchOpen) {
    const h = hits();
    head.innerHTML = `<div class="subs-search"><label class="search"><span class="sr-only">搜尋字幕</span>${icon('search')}<input class="input" id="subSearch" type="search" placeholder="搜尋原文或譯文" value="${esc(V.search)}" data-input="v-search"></label><span class="hits" id="hits" aria-live="polite">${V.search.trim() ? `${h.length} 筆` : ''}</span></div>
      ${ib('v-hit', 'chevUp', '上一筆', null, 'data-d="-1"', 'sm tip-below')}${ib('v-hit', 'chevDown', '下一筆', null, 'data-d="1"', 'sm tip-below')}${ib('v-return', 'target', '回到播放位置', null, '', 'sm tip-below')}${ib('v-search-close', 'x', '關閉搜尋（Esc）', null, '', 'sm tip-below tip-left')}`;
  } else {
    head.innerHTML = `<h2>字幕<small>${V.noSubs ? 0 : tosLines().length} 句</small></h2>
      ${V.noSubs ? ib('v-media', 'film', '影片與字幕', null, '', 'tip-below') : `${ib('v-search-open', 'search', '搜尋字幕（Ctrl+F）', null, '', 'tip-below')}
      <button type="button" class="icon-btn tip-below" data-action="v-multi" aria-pressed="${!!V.multi}" aria-label="多句循環" data-tip="多句循環">${icon('repeat')}</button>${ib('v-media', 'film', '字幕管理：影片與字幕', null, '', 'tip-below')}`}
      ${ib('v-shortcuts', 'keyboard', '快捷鍵（?）', null, '', 'tip-below tip-left')}`;
  }
}
function renderExtra() {
  const box = $('#subsExtra'); if (!box) return;
  let h = '';
  const m = V.multi;
  if (m) h += vLoopBanner(m);
  if (V.recErr) h += vRecErrBanner();
  if (V.explain) h += vExplainHTML(V.explain);
  box.innerHTML = h;
  const cl = $('#clearLoop'); if (cl) cl.hidden = !(m && m.stage === 'on');
  const band = $('#loopBand'), vid = $('#vid');
  if (band) {
    if (m && m.stage === 'on') { const d = (vid && vid.duration) || 120; const A = lineById(Math.min(m.a, m.b)), B = lineById(Math.max(m.a, m.b)); band.style.left = (A.s / d * 100) + '%'; band.style.width = ((B.e - A.s) / d * 100) + '%'; band.hidden = false; }
    else band.hidden = true;
  }
}
function explainFor(lineId, sel) {
  const l = lineById(lineId); const card = cardForLine(lineId);
  const q = sel || l.o;
  const match = sel ? allCards().find(c => c.text.toLowerCase().includes(sel.toLowerCase()) || sel.toLowerCase().includes(c.text.toLowerCase())) : card;
  const head = match && (match.headword || match.pos) ? [match.headword, match.pos && POS[match.pos]].filter(Boolean).join('・') : '';
  const pos = match && match.pos && POS[match.pos] ? POS[match.pos] : '（AI 未標示）';
  if (match) return { q, sel: !!sel, lineId, rows: [['字典形式', match.headword || match.text], ['詞性', pos], ['意思', match.meaning], ['用法', match.usage], ['句型', match.pattern], ['搭配', match.coll], ['新例句', match.example], ['整句意思', l.tr]].filter(r => r[1]), card: match };
  return { q, sel: !!sel, lineId, demo: true, rows: [['字典形式', sel ? sel.toLowerCase() : '實際由 AI 判斷'], ['詞性', '實際由 AI 判斷'], ['意思', '實際由 AI 依這句的語境說明。'], ['用法', '實際內容由你設定的 AI 供應商產生：原形、詞性、用法、句型與新例句。'], ['整句意思', l.tr]] };
}
function startExplain(again) {
  const id = V.activeId; if (!id) return;
  const s = window.getSelection(); let sel = '';
  if (again && V.explain) sel = V.explain.sel ? V.explain.q : '';
  else if (s && s.toString().trim() && s.anchorNode && s.anchorNode.parentElement && s.anchorNode.parentElement.closest('.cue .o')) sel = s.toString().trim();
  const q = sel || lineById(id).o;
  if (V.aiOff) { V.explain = { noai: true, q, sel: !!sel }; renderExtra(); const b = $('.explain [data-action="v-ai-settings"]'); if (b) b.focus(); return; }
  V.explain = { loading: true, q, sel: !!sel };
  renderExtra();
  setTimeout(() => {
    if (!V.explain || !V.explain.loading) return;
    if (V.aiFail) { V.explain = { error: '連線逾時，AI 供應商沒有回應。', q, sel: !!sel }; renderExtra(); const b = $('.explain [data-action="v-explain-again"]'); if (b) b.focus(); return; }
    V.explain = explainFor(id, sel); renderExtra(); const b = $('.explain [data-action="v-explain-save"]'); if (b) b.focus();
  }, RM ? 50 : 650);
}
function guessKind(t) { const w = t.trim().split(/\s+/).length; return w <= 1 ? 'word' : w <= 4 ? 'phrase' : 'sentence'; }
function addCardFromLine(id, text, extra = {}) {
  const l = lineById(id); const n = nbOf('tos');
  const c = { id: newId('c'), nb: 'tos', lineId: id, kind: guessKind(text), level: 'B1', text, meaning: extra.meaning || l.tr, usage: extra.usage || '', pattern: extra.pattern || '', example: extra.example || '', ...vocabOf(extra), clipS: l.s, clipE: l.e };
  n.cards.unshift(c); return c;
}
function stopRec(save = true) {
  if (recTimer) { clearInterval(recTimer); recTimer = null; }
  if (V.recording != null) { const id = V.recording; V.recording = null; if (save) { V.recs.add(id); markPracticed(id); toast('錄音已保留在本機，不會加入教材包或備份', { icon: 'mic' }); } }
}

/* =========================================================
   ACTIONS
   ========================================================= */
const ACT = {
  nav: el => { S.stack = []; S.view = el.dataset.view; S.mobileDetail = false; if (S.view === 'practice' && S.pr.stage !== 'setup' && S.pr.stage !== 'q' && S.pr.stage !== 'a') S.pr.stage = 'setup'; render(true); },
  back: () => { const p = S.stack.pop() || { view: 'library' }; Object.assign(S, p); S.mobileDetail = false; render(true); },
  pop: el => {
    const p = document.getElementById(el.getAttribute('aria-controls')); if (!p) return;
    const open = p.hidden; closePops();
    if (open) { p.hidden = false; el.setAttribute('aria-expanded', 'true'); const f = p.querySelector('[aria-checked="true"],button:not([disabled]),input'); if (f) f.focus(); }
  },
  'dlg-close': () => dlg.close(),
  'dlg-ok': () => { const f = S.dlgOk; S.dlgOk = null; dlg.close(); if (f) f(); },
  'toast-demo': el => toast(el.dataset.msg || '原型示意：此動作在正式版中執行', { icon: 'info' }),
  speak: el => speak(el.dataset.text, +(el.dataset.rate || 1)),

  /* library */
  'go-new': () => { S.nn = freshNN(); go('newnb'); },
  'open-nb': el => { const n = nbOf(el.dataset.id); if (!n) return; n.opened = Date.now(); S.cardSel = n.cards[0] ? n.cards[0].id : null; S.lineSel = n.lines[0] ? n.lines[0].id : null; go('notebook', { nbId: n.id, tab: 'cards' }); },
  'open-group': el => go('group', { groupId: el.dataset.id, groupChapter: 'all' }),
  'open-video': el => { const id = el.dataset.id || S.nbId; if (id !== 'tos') { toast('這本筆記本還沒有影片', { icon: 'info' }); return; } openVideo(); },
  'open-video-line': el => openVideo(+el.dataset.id),
  'lib-kind': el => { S.libKind = el.dataset.v; render(); const f = $('[aria-controls="p-filter"]'); if (f) f.focus(); },
  'group-ch': el => { S.groupChapter = el.dataset.v; render(); },
  'remove-nb': el => {
    const n = nbOf(el.dataset.id);
    confirmDlg({ title: '從書架移除？', msg: `「${n.title}」會從書架移除，教材資料夾仍保留在電腦裡。`, ok: '移除', danger: true, onOk: () => { const i = NB.indexOf(n); NB.splice(i, 1); if (S.view !== 'library' && S.view !== 'group') { S.stack = []; S.view = 'library'; } render(); toast(`已移除「${n.title}」`, { action: () => { NB.splice(i, 0, n); render(); }, label: '復原' }); } });
  },

  /* notebook */
  'nb-tab': el => { S.tab = el.dataset.tab; S.mobileDetail = false; render(); const t = $(`#tab-${S.tab}`); if (t) t.focus(); },
  'nb-settings': el => openNbSettings(el.dataset.id || S.nbId),
  'mark-done': el => { const n = nbOf(el.dataset.id); n.status = n.status === '已學完' ? '學習中' : '已學完'; render(); toast(n.status === '已學完' ? '已標記學完' : '已標為學習中'); },
  'practice-nb': el => { S.pr.source = el.dataset.id; S.pr.stage = 'setup'; S.stack = []; S.view = 'practice'; render(true); },
  // ai-suggest / ai-go / ai-suggest-sel / ai-suggest-line、align-tr、ai-translate、save-as-nb、sugg-*：見 ext:notebook
  'card-sel': el => { S.cardSel = el.dataset.id; S.mobileDetail = true; const n = curNB(); $$('#cardList .row').forEach(r => { if (r.dataset.id === S.cardSel) r.setAttribute('aria-current', 'true'); else r.removeAttribute('aria-current'); }); $('#cardDetail').innerHTML = cardDetail(n.cards.find(c => c.id === S.cardSel)); $('#panel .md').classList.add('has-sel'); $('#cardDetail').scrollTop = 0; },
  'detail-back': () => { S.mobileDetail = false; const md = $('#panel .md') || $('.md'); if (md) md.classList.remove('has-sel'); },
  'card-kind': el => { S.cardF.kind = el.dataset.v; render(); const b = $(`[data-action="card-kind"][data-v="${S.cardF.kind}"]`); if (b) b.focus(); },
  'card-clear': () => { S.cardF = { q: '', kind: 'all', level: 'all' }; render(); },
  'card-new': () => openCardEditor(null, { kind: 'phrase', level: 'B1' }, S.nbId),
  'card-edit': el => openCardEditor(cardById(el.dataset.id)),
  'ce-save': () => saveCard(),
  'ce-step': el => { const ce = S.ce, k = el.dataset.k, d = +el.dataset.d; ce[k] = Math.round((ce[k] + d) * 10) / 10; if (ce.s < ce.base.s - 1) ce.s = ce.base.s - 1; if (ce.e > ce.base.e + 1) ce.e = ce.base.e + 1; if (ce.e - ce.s < 0.3) { if (k === 's') ce.s = ce.e - 0.3; else ce.e = ce.s + 0.3; } const box = $('#rangeEd'); const focusKey = `[data-action="ce-step"][data-k="${k}"][data-d="${el.dataset.d}"]`; box.outerHTML = rangeEditorHTML(); const b = $(focusKey); if (b) b.focus(); },
  'ce-preview': () => { const t = $('#ceText'); speak(t ? t.value : ''); const st = $('#ceClipStat'); if (st) st.textContent = S.ce.s !== S.ce.s0 || S.ce.e !== S.ce.e0 ? '正在試聽，調整尚未儲存。' : '正在試聽目前的原音片段（原型以朗讀代替）。'; },
  'card-delete': el => { const c = cardById(el.dataset.id); confirmDlg({ title: '刪除學習卡？', msg: `「${c.text}」會被刪除，收藏與複習紀錄也會一併移除。`, ok: '刪除', danger: true, onOk: () => { const n = nbOf(c.nb), i = n.cards.indexOf(c); n.cards.splice(i, 1); const wasFav = S.fav.delete(c.id); S.cardSel = (n.cards[i] || n.cards[i - 1] || {}).id || null; render(); toast('已刪除學習卡', { action: () => { n.cards.splice(i, 0, c); if (wasFav) S.fav.add(c.id); S.cardSel = c.id; render(); } }); } }); },
  fav: el => { const id = el.dataset.id; const on = !S.fav.has(id); if (on) S.fav.add(id); else S.fav.delete(id); el.setAttribute('aria-pressed', String(on)); const lab = on ? '取消收藏' : '收藏並加入複習'; el.setAttribute('aria-label', lab); el.dataset.tip = lab; renderNav(); if (S.view === 'notebook' && $('#cardList')) $('#cardList').innerHTML = cardRows(filteredCards(curNB())); favRefresh(id, on); toast(on ? '已收藏，會依到期日出現在「複習」' : '已取消收藏，個人筆記和複習紀錄已保留。', { icon: 'star' }); },
  'play-clip': el => { const c = cardById(el.dataset.id); if (!c) return; const n = nbOf(c.nb); if (!n || !n.video) { toast('這筆內容沒有可播放的原聲。', { icon: 'info' }); return; } ffmpegGate(() => speak(c.text)); },
  'goto-card': el => { S.cardSel = el.dataset.id; S.tab = 'cards'; render(); },

  /* subtitles */
  'line-sel': el => { S.lineSel = +el.dataset.id; S.mobileDetail = true; $$('#subList .sub-row').forEach(r => { if (+r.dataset.id === S.lineSel) r.setAttribute('aria-current', 'true'); else r.removeAttribute('aria-current'); }); $('#subEditor').innerHTML = subEditor(curNB()); $('#panel .md').classList.add('has-sel'); },
  'sub-clear': () => { S.subF = { q: '', pending: false }; render(); const b = $('#subFilterBtn'); if (b) b.focus(); },
  'speak-line': el => { const l = curNB().lines.find(x => x.id === +el.dataset.id); if (l) speak(l.o); },
  'line-confirm': el => { const l = curNB().lines.find(x => x.id === +el.dataset.id); pushHist(); l.pending = false; const n = curNB(); const nextP = n.lines.find(x => x.pending); render(); toast(nextP ? `已確認，還有 ${n.lines.filter(x => x.pending).length} 句待審閱` : '已確認，全部台詞都審閱完了'); },
  'line-card': el => { const n = curNB(); const l = n.lines.find(x => x.id === +el.dataset.id); openCardEditor(null, { kind: guessKind(l.o), level: 'B1', text: l.o, meaning: l.tr, lineId: l.id }, n.id); },
  'line-split': el => {
    const n = curNB(), l = n.lines.find(x => x.id === +el.dataset.id); const mid = (l.s + l.e) / 2;
    S.splitId = l.id;
    openDialog({ title: '拆分台詞', body: `<p class="muted">設定分割時間，把這句分成兩句。</p><div class="field"><label for="spT">分割時間</label><input class="input mono" id="spT" value="${fmtMs(mid)}" aria-describedby="spTErr"><p class="help" id="spTErr" style="color:var(--danger)" hidden></p></div>
      <div class="form-grid"><div class="field"><label for="sp1">第一句原文</label><textarea class="textarea" id="sp1" rows="2">${esc(l.o)}</textarea></div><div class="field"><label for="sp2">第二句原文</label><textarea class="textarea" id="sp2" rows="2"></textarea></div></div><p class="help">拆分後兩句都會標為待審閱。</p>`,
      foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="split-go">${icon('scissors')}確定拆分</button>` });
  },
  'split-go': () => {
    const n = curNB(), l = n.lines.find(x => x.id === S.splitId); const t = parseT($('#spT').value); const err = $('#spTErr');
    if (t == null || t <= l.s || t >= l.e) { err.textContent = `請輸入 ${fmtMs(l.s)} 到 ${fmtMs(l.e)} 之間的時間。`; err.hidden = false; $('#spT').focus(); return; }
    pushHist();
    const nl = { id: Math.max(...n.lines.map(x => x.id)) + 1, s: t, e: l.e, o: $('#sp2').value.trim() || '（待補）', tr: '', pending: true };
    l.e = t; l.o = $('#sp1').value.trim() || l.o; l.pending = true;
    n.lines.splice(n.lines.indexOf(l) + 1, 0, nl);
    dlg.close(); render(); toast('已拆分成兩句', { action: () => ACT['sub-undo'](), label: '復原' });
  },
  'line-merge': el => { const n = curNB(), l = n.lines.find(x => x.id === +el.dataset.id), nx = n.lines[n.lines.indexOf(l) + 1]; if (!nx) return; confirmDlg({ title: '與下一句合併？', msg: `「${l.o}」會和「${nx.o}」合併成一句，合併後需要重新審閱。`, ok: '合併', onOk: () => { pushHist(); l.o = `${l.o} ${nx.o}`; l.tr = [l.tr, nx.tr].filter(Boolean).join(''); l.e = nx.e; l.pending = true; n.lines.splice(n.lines.indexOf(nx), 1); render(); toast('已合併', { action: () => ACT['sub-undo'](), label: '復原' }); } }); },
  'line-delete': el => { const n = curNB(), l = n.lines.find(x => x.id === +el.dataset.id); confirmDlg({ title: '刪除這句字幕？', msg: `「${l.o}」會從筆記本刪除，原始字幕檔仍會保留。`, ok: '刪除', danger: true, onOk: () => { pushHist(); const i = n.lines.indexOf(l); n.lines.splice(i, 1); S.lineSel = (n.lines[i] || n.lines[i - 1] || {}).id; render(); toast('已刪除台詞', { action: () => ACT['sub-undo'](), label: '復原' }); } }); },
  'sub-undo': () => { const n = curNB(); if (!S.subHist.length) return; S.subFuture.push(JSON.stringify(n.lines)); restoreLines(n, S.subHist.pop()); render(); toast('已復原', { icon: 'undo' }); },
  'sub-redo': () => { const n = curNB(); if (!S.subFuture.length) return; S.subHist.push(JSON.stringify(n.lines)); restoreLines(n, S.subFuture.pop()); render(); toast('已重做', { icon: 'redo' }); },
  'sub-clean': () => {
    const rules = cleanupRules();
    openDialog({ title: '清理字幕', body: `<p class="muted">勾選要移除的內容，預覽後一次套用；套用後仍可復原。</p><div class="od-stack" style="--od-gap:10px">${rules.map(([k, l]) => `<label class="check"><input type="checkbox" data-change="clean-preview" value="${k}" ${k === 'tags' || k === 'music' ? 'checked' : ''}><span>${l}</span></label>`).join('')}</div><p class="inline-msg" id="cleanCount" role="status"></p>`,
      foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="clean-go">${icon('broom')}套用</button>` });
    cleanPreview();
  },
  'clean-go': () => { const { changed, apply } = cleanCompute(); if (!changed) { dlg.close(); toast('沒有需要清理的台詞', { icon: 'info' }); return; } pushHist(); apply(); dlg.close(); render(); toast(`已清理 ${changed} 句`, { action: () => ACT['sub-undo'](), label: '復原' }); },
  'sub-replace': () => openDialog({ title: '尋找與取代', body: `<div class="field"><label for="frFind">尋找</label><input class="input" id="frFind" data-input="fr-preview"></div><div class="field"><label for="frRep">取代為</label><input class="input" id="frRep"></div><label class="check"><input type="checkbox" id="frTr"><span>也在譯文中尋找</span></label><p class="inline-msg muted" id="frCount" role="status">輸入要尋找的文字</p>`, foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="fr-go">全部取代</button>` }),
  'fr-go': () => { const f = $('#frFind').value; if (!f) { $('#frFind').focus(); return; } const r = $('#frRep').value, tr = $('#frTr').checked, n = curNB(); let k = 0; const hit = s => s.split(f).length - 1; n.lines.forEach(l => { k += hit(l.o) + (tr ? hit(l.tr) : 0); }); if (!k) { $('#frCount').textContent = '找不到符合的文字'; return; } pushHist(); n.lines.forEach(l => { l.o = l.o.split(f).join(r); if (tr) l.tr = l.tr.split(f).join(r); }); dlg.close(); render(); toast(`已取代 ${k} 處`, { action: () => ACT['sub-undo'](), label: '復原' }); },

  /* AI suggestions */
  'sugg-all': () => { const k = S.sugg.length; [...S.sugg].forEach(s => { const n = nbOf('tos'); const l = n.lines.find(x => x.id === s.lineId); n.cards.unshift({ id: newId('c'), nb: 'tos', lineId: s.lineId, kind: s.kind, level: s.level, text: s.text, meaning: s.meaning, usage: s.usage, pattern: s.pattern, example: s.example, ...vocabOf(s), clipS: l ? l.s : 0, clipE: l ? l.e : 0 }); }); S.sugg = []; S.tab = 'cards'; render(); toast(`已採用 ${k} 張學習卡`); },

  /* new notebook */
  'nn-pick': el => { const inp = $('#f-' + el.dataset.slot); if (inp) inp.click(); },
  'nn-clear': el => { S.nn[el.dataset.slot] = null; render(); const b = $(`[data-action="nn-pick"][data-slot="${el.dataset.slot}"]`); if (b) b.focus(); },
  'nn-swap': () => { const nn = S.nn; [nn.orig, nn.tr] = [nn.tr, nn.orig]; if (nn.orig && !nn.nameTouched) nn.name = nameFromFile(nn.orig.name); render(); toast('已交換原文與翻譯', { icon: 'swap' }); },

  /* favorites */
  'fav-sel': el => { S.favSel = el.dataset.id; S.mobileDetail = true; render(); const r = $(`[data-action="fav-sel"][data-id="${S.favSel}"]`); if (r) r.focus(); },

  /* practice */
  'pr-type': el => { S.pr.type = el.dataset.v; render(); const b = $(`[data-action="pr-type"][data-v="${S.pr.type}"]`); if (b) b.focus(); },
  'pr-count': el => { S.pr.count = +el.dataset.v; render(); const b = $(`[data-action="pr-count"][data-v="${S.pr.count}"]`); if (b) b.focus(); },
  'pr-start': () => { const pool = poolCards(S.pr.source); S.pr.saved = null; startPractice(shuffle(pool).slice(0, Math.min(S.pr.count, pool.length)).map(c => c.id)); },
  'pr-resume': () => { const sv = S.pr.saved; S.pr.source = sv.source; S.pr.type = sv.type; S.pr.saved = null; startPractice(sv.queue.filter(id => cardById(id)), sv.i, sv.results); },
  'pr-discard': () => { const sv = S.pr.saved; S.pr.saved = null; render(); toast('已捨棄上次的進度', { action: () => { S.pr.saved = sv; render(); } }); },
  'pr-hint': () => { S.pr.hinted = true; render(); focusPractice(); },
  'pr-reveal-ans': () => { S.pr.stage = 'a'; render(); requestAnimationFrame(() => { const b = $('.rate button'); if (b) b.focus(); }); },
  'pr-rate': el => { const pr = S.pr; pr.results.push({ id: pr.queue[pr.i], r: +el.dataset.v }); pr.i++; pr.hinted = false; pr.answer = ''; pr.stage = pr.i >= pr.queue.length ? 'done' : 'q'; render(); if (pr.stage === 'q') focusPractice(); else { const b = $('.qcard ~ * .btn-primary, .setup-grid .btn-primary'); if (b) b.focus(); } },
  'pr-pause': () => { const pr = S.pr; pr.saved = { source: pr.source, type: pr.type, queue: pr.queue, i: pr.i, results: pr.results }; pr.stage = 'setup'; render(true); toast('已儲存進度，下次可以接著練'); },
  'pr-weak': () => { const ids = S.pr.results.filter(x => x.r === 3).map(x => x.id); startPractice(ids); },
  'pr-end': () => { S.pr.stage = 'setup'; render(true); },

  /* review */
  'rv-mode': el => { S.rv.mode = el.dataset.v; render(); },
  'rv-show': () => { S.rv.shown = true; render(); requestAnimationFrame(() => { const b = $('.rate button'); if (b) b.focus(); }); },
  'rv-rate': el => { const c = dueCards()[0]; if (!c) return; const v = +el.dataset.v; const labels = ['重來', '困難', '良好', '簡單'], nexts = ['1 分鐘後', '1 天後', '3 天後', '7 天後']; S.rv.done.add(c.id); S.rv.log.push({ id: c.id, label: labels[v], next: nexts[v] }); S.rv.shown = false; render(); renderNav(); const b = $('.qfoot .btn-primary') || $('.setup-grid .btn-primary'); if (b) b.focus(); if (S.rv.mode === 'listen' && dueCards()[0]) speak(dueCards()[0].text); },
  'rv-again': () => { S.rv.done.clear(); S.rv.log = []; render(); },

  /* settings */
  'set-jump': el => { const t = $('#sec-' + el.dataset.id); const sc = $('#setScroll'); if (t && sc) { markSetNav(el.dataset.id); sc.dataset.lock = el.dataset.id; clearTimeout(sc._unlock); sc._unlock = setTimeout(() => { delete sc.dataset.lock; }, 1200); } if (t) { t.scrollIntoView({ behavior: RM ? 'auto' : 'smooth', block: 'start' }); t.setAttribute('tabindex', '-1'); t.focus({ preventScroll: true }); } },
  'set-theme': el => { S.theme = el.dataset.v; applyTheme(); $$('[data-action="set-theme"]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.v === S.theme))); },
  'set-accent': el => { S.accent = el.dataset.v; applyTheme(); $$('[data-action="set-accent"]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.v === S.accent))); },

  /* video window */
  'close-video': () => closeVideo(),
  'v-toggle': () => togglePlay(),
  'v-prev': () => { const ls = tosLines(), i = ls.findIndex(l => l.id === V.activeId); const l = ls[Math.max(0, i - 1)]; if (l) seekTo(l.s); },
  'v-next': () => { const ls = tosLines(), i = ls.findIndex(l => l.id === V.activeId); const l = ls[Math.min(ls.length - 1, i + 1)]; if (l) seekTo(l.s); },
  'v-jump': el => {
    const id = +el.dataset.id;
    const s = window.getSelection(); if (s && s.toString().trim() && el.contains(s.anchorNode)) { setActive(id); return; }
    const m = V.multi;
    if (m && m.stage !== 'on') { m.sel = id; renderExtra(); renderCues(); return; }
    seekTo(lineById(id).s);
  },
  'v-rate': el => { V.rate = +el.dataset.v; const vid = $('#vid'); if (vid) vid.playbackRate = V.rate; const b = $('#speedBtn'); b.textContent = V.rate + '×'; b.setAttribute('aria-label', `播放速度 ${V.rate}×`); $$('[data-action="v-rate"]').forEach(x => x.setAttribute('aria-checked', String(+x.dataset.v === V.rate))); b.focus(); },
  'v-mode': el => { V.mode = el.dataset.v; $('#subs').className = 'subs mode-' + V.mode; $$('[data-action="v-mode"]').forEach(x => x.setAttribute('aria-checked', String(x.dataset.v === V.mode))); const vid = $('#vid'); updateCaption(vid ? vid.currentTime : 0); const b = $('[aria-controls="p-mode"]'); if (b) b.focus(); },
  'v-mute': el => { V.muted = !V.muted; const vid = $('#vid'); if (vid) vid.muted = V.muted; el.setAttribute('aria-pressed', String(V.muted)); el.innerHTML = icon(V.muted ? 'mute' : 'vol'); const lab = V.muted ? '取消靜音' : '靜音'; el.setAttribute('aria-label', lab); el.dataset.tip = lab; $('#volBtn').innerHTML = icon(V.muted || V.vol === 0 ? 'mute' : 'vol'); },
  'v-full': () => { const p = $('#player'); if (document.fullscreenElement) document.exitFullscreen().catch(() => {}); else if (p && p.requestFullscreen) p.requestFullscreen().catch(() => toast('這個環境不允許全螢幕', { icon: 'info' })); },
  'v-settings': () => { closeVideo(); S.stack = []; S.view = 'settings'; render(true); setTimeout(() => ACT['set-jump']({ dataset: { id: 'video' } }), 50); },
  'v-replay': () => { const l = lineById(V.activeId); if (!l) return; V.stopAt = l.e; const vid = $('#vid'); vid.currentTime = l.s; vid.play().catch(() => {}); markPracticed(l.id); },
  'v-loop': () => { V.loopLine = !V.loopLine; if (V.loopLine) { V.multi = null; renderExtra(); renderSubsHead(); } refreshTools('v-loop'); toast(V.loopLine ? '循環本句：開啟' : '循環本句：關閉', { icon: 'repeat', ms: 1800 }); },
  'v-follow': () => { V.follow = !V.follow; vRangeStatus(); refreshTools('v-follow'); toast(V.follow ? '跟讀：每句播完會暫停，讓你跟著說' : '跟讀：關閉', { icon: 'follow', ms: 2200 }); },
  'v-rec': () => {
    if (V.recording != null) { stopRec(true); refreshTools('v-rec'); return; }
    const vid = $('#vid'); if (vid) vid.pause();
    if (V.recErr) { V.recErr = false; renderExtra(); }
    V.recording = V.activeId; V.recT = 0; refreshTools('v-rec');
    recTimer = setInterval(() => { V.recT += 1; const r = $('#recState'); if (r) r.textContent = `錄音中 ${fmt(V.recT)}`; if (V.recT >= 15) { stopRec(true); refreshTools(); } }, 1000);
  },
  'v-compare': () => { const l = lineById(V.activeId); const vid = $('#vid'); V.stopAt = l.e; V.afterStop = () => toast('接著播放你的錄音（原型以提示代替）', { icon: 'headphones' }); vid.currentTime = l.s; vid.play().catch(() => {}); },
  'v-myrec': () => { if (V.failPlay) { V.recErr = true; renderExtra(); return; } toast('播放你的錄音（原型以提示代替）', { icon: 'headphones' }); },
  'v-flag': () => { const id = V.activeId; if (V.flags.has(id)) V.flags.delete(id); else V.flags.add(id); refreshTools('v-flag'); toast(V.flags.has(id) ? '已加入待練，之後可在練習中挑出' : '已移出待練', { icon: 'flag', ms: 2200 }); },
  'v-card': () => {
    const id = V.activeId; const s = window.getSelection(); let text = lineById(id).o;
    if (s && s.toString().trim() && s.anchorNode && s.anchorNode.parentElement && s.anchorNode.parentElement.closest('.cue .o')) text = s.toString().trim();
    const c = addCardFromLine(id, text);
    refreshTools('v-card-open');
    toast(`已建立學習卡「${text}」`, { action: () => { const n = nbOf('tos'); n.cards.splice(n.cards.indexOf(c), 1); refreshTools('v-card'); }, label: '復原' });
  },
  'v-card-open': el => { const id = el.dataset.id; closeVideo(); S.stack = [{ view: 'library' }]; S.view = 'notebook'; S.nbId = 'tos'; S.tab = 'cards'; S.cardSel = id; render(true); },
  'v-explain': () => startExplain(),
  'v-explain-close': () => { V.explain = null; renderExtra(); const b = $('.line-tools [data-action="v-explain"]'); if (b) b.focus(); },
  'v-explain-save': () => { const e = V.explain; if (!e || e.saved) return; const src = e.card || {}; if (e.card && !e.sel && cardForLine(e.lineId)) { toast('這句已經有學習卡了', { icon: 'info' }); e.saved = true; renderExtra(); return; } addCardFromLine(e.lineId, e.q, { meaning: src.meaning, usage: src.usage, pattern: src.pattern, example: src.example, ...vocabOf(src) }); e.saved = true; renderExtra(); refreshTools(); toast('已存成學習卡'); },
  'v-search-open': () => { V.searchOpen = true; renderSubsHead(); renderCues(); const i = $('#subSearch'); if (i) i.focus(); },
  'v-search-close': () => { V.searchOpen = false; V.search = ''; V.hitIdx = -1; renderSubsHead(); renderCues(); const b = $('[data-action="v-search-open"]'); if (b) b.focus(); ACT['v-return'](); },
  'v-hit': el => { const h = hits(); if (!h.length) return; V.hitIdx = (V.hitIdx + (+el.dataset.d) + h.length) % h.length; const li = $(`.cue[data-id="${h[V.hitIdx]}"]`); if (li) { li.scrollIntoView({ block: 'center', behavior: RM ? 'auto' : 'smooth' }); } const hc = $('#hits'); if (hc) hc.textContent = `${V.hitIdx + 1} / ${h.length} 筆`; },
  'v-return': () => { V.userScrollT = 0; const li = $(`.cue[data-id="${V.activeId}"]`); if (li) li.scrollIntoView({ block: 'center', behavior: RM ? 'auto' : 'smooth' }); },
  'v-multi': () => { if (V.multi) { V.multi = null; } else { V.multi = { stage: 'a' }; V.loopLine = false; } renderSubsHead(); renderExtra(); renderCues(); const b = $('[data-action="v-multi"]'); if (b) b.focus(); },
  'v-multi-clear': () => { V.multi = null; renderSubsHead(); renderExtra(); renderCues(); const b = $('[data-action="v-multi"]'); if (b) b.focus(); },
  'v-shortcuts': () => openDialog({ title: '快捷鍵', body: `<dl class="shortcut-list">${[['空白鍵', '播放／暫停'], ['← / →', '上一句／下一句'], ['R', '重聽原音'], ['L', '循環本句'], ['F', '跟讀模式'], ['M', '開始／停止錄音'], ['Ctrl + L', '解釋本句（先選取字詞可只解釋字詞）'], ['Ctrl + F', '搜尋字幕'], ['F11', '全螢幕'], ['Esc', '關閉搜尋、解釋或選單']].map(([k, v]) => `<dt><kbd>${k}</kbd></dt><dd>${v}</dd>`).join('')}</dl>`, foot: '<button type="button" class="btn btn-primary" data-action="dlg-close">知道了</button>' })
};

function pushHist() { S.subHist.push(JSON.stringify(curNB().lines)); if (S.subHist.length > 50) S.subHist.shift(); S.subFuture = []; }
function restoreLines(n, json) { const arr = JSON.parse(json); n.lines.length = 0; arr.forEach(l => n.lines.push(l)); }
function nameFromFile(f) { return f.replace(/\.(srt|vtt)$/i, '').replace(/\.(en|zh-hant|zh-tw|zh|ja|ko|fr|es)$/i, '').replace(/[._-]+/g, ' ').trim(); }
function cleanCompute() {
  const on = new Set($$('[data-change="clean-preview"]:checked').map(i => i.value));
  const rules = cleanupRules().filter(r => on.has(r[0]));
  const n = curNB(); let changed = 0; const next = [];
  n.lines.forEach(l => { let o = l.o; rules.forEach(([, , re]) => { o = o.replace(re, ' '); }); o = o.replace(/\s{2,}/g, ' ').trim(); next.push(o); if (o !== l.o) changed++; });
  return { changed, apply: () => n.lines.forEach((l, i) => { if (next[i] && next[i] !== l.o) { l.o = next[i]; } }) };
}
function cleanPreview() { const el = $('#cleanCount'); if (!el) return; const { changed } = cleanCompute(); el.textContent = changed ? `會修改 ${changed} 句台詞` : '目前勾選的規則不會修改任何台詞'; }

/* ---------- input / change handlers ---------- */
const INP = {
  libQ: el => { S.libQ = el.value; $('#shelfArea').innerHTML = shelfArea(); },
  cardQ: el => { S.cardF.q = el.value; $('#cardList').innerHTML = cardRows(filteredCards(curNB())); },
  subQ: el => { S.subF.q = el.value; $('#subList').innerHTML = subRows(curNB()); },
  favQ: el => { S.favQ = el.value; const all = favCards(); const q = el.value.trim().toLowerCase(); const list = all.filter(c => !q || (c.text + c.meaning).toLowerCase().includes(q)); $('#favList').innerHTML = list.length ? list.map(c => `<li><button type="button" class="row" data-action="fav-sel" data-id="${c.id}" ${c.id === S.favSel ? 'aria-current="true"' : ''}><span class="k"><span>${KIND[c.kind]}</span><span class="tag lvl">${c.level}</span></span><span class="o od-clamp-2">${esc(c.text)}</span><span class="tr od-truncate">${esc(c.meaning)}</span></button></li>`).join('') : '<li class="empty" style="padding:32px 8px"><h3>沒有符合的收藏</h3></li>'; },
  note: el => { const s = $('#noteSaved' + (el.dataset.sfx || '')); if (s) s.textContent = (el.value === (S.notes[el.dataset.id] || '')) ? (S.notes[el.dataset.id] ? '筆記已儲存。' : '寫好後按「儲存筆記」。') : '有尚未儲存的變更。'; },
  'line-o': el => { const l = curNB().lines.find(x => x.id === +el.dataset.id); l.o = el.value; const r = $(`.sub-row[data-id="${l.id}"] .o`); if (r) r.innerHTML = esc(l.o) + (l.pending ? '<span class="tag warn">待審閱</span>' : ''); },
  'line-tr': el => { const l = curNB().lines.find(x => x.id === +el.dataset.id); l.tr = el.value; const r = $(`.sub-row[data-id="${l.id}"] .tr`); if (r) r.textContent = l.tr; },
  nn: el => { S.nn[el.dataset.k] = el.value; if (el.dataset.k === 'name') { S.nn.nameTouched = true; if (el.value.trim() && S.nn.nameErr) { S.nn.nameErr = ''; el.removeAttribute('aria-invalid'); $('#nnNameErr').hidden = true; } } },
  'pr-ans': el => { S.pr.answer = el.value; },
  'fr-preview': el => { const f = el.value; const c = $('#frCount'); if (!f) { c.textContent = '輸入要尋找的文字'; return; } const k = curNB().lines.reduce((a, l) => a + (l.o.split(f).length - 1), 0); c.textContent = k ? `原文中找到 ${k} 處` : '找不到符合的文字'; },
  'v-seek': el => { const vid = $('#vid'); if (!vid) return; const d = vid.duration || 120; vid.currentTime = (+el.value / 1000) * d; el.style.setProperty('--p', (+el.value / 10) + '%'); },
  'v-vol': el => { V.vol = +el.value / 100; const vid = $('#vid'); if (vid) { vid.volume = V.vol; if (V.vol > 0 && V.muted) { V.muted = false; vid.muted = false; } } el.style.setProperty('--p', el.value + '%'); $('#volVal').textContent = el.value; $('#volBtn').innerHTML = icon(V.muted || V.vol === 0 ? 'mute' : 'vol'); },
  'v-search': el => { V.search = el.value; V.hitIdx = -1; renderCues(); const h = hits(); const hc = $('#hits'); if (hc) hc.textContent = V.search.trim() ? `${h.length} 筆` : ''; if (h.length) { const li = $(`.cue[data-id="${h[0]}"]`); if (li) li.scrollIntoView({ block: 'center' }); } }
};
const CHG = {
  libSort: el => { S.libSort = el.value; $('#shelfArea').innerHTML = shelfArea(); },
  cardLevel: el => { S.cardF.level = el.value; $('#cardList').innerHTML = cardRows(filteredCards(curNB())); },
  'ce-kind': el => { const d = $('#ceVocab'); if (d && el.value === 'word') d.open = true; },
  'line-time': el => {
    const l = curNB().lines.find(x => x.id === +el.dataset.id); const k = el.dataset.k; const t = parseT(el.value); const err = $(k === 's' ? '#edSErr' : '#edEErr');
    const bad = t == null ? '時間格式應為 hh:mm:ss.fff，例如 00:00:26.500。' : (k === 's' && t >= l.e) ? '開始時間要早於結束時間。' : (k === 'e' && t <= l.s) ? '結束時間要晚於開始時間。' : '';
    if (bad) { err.textContent = bad; err.hidden = false; el.setAttribute('aria-invalid', 'true'); return; }
    err.hidden = true; el.removeAttribute('aria-invalid'); pushHist(); l[k] = t; el.value = fmtMs(t);
    const r = $(`.sub-row[data-id="${l.id}"] .tm`); if (r) r.textContent = fmt(l.s);
  },
  nn: el => { S.nn[el.dataset.k] = el.value; },
  'nn-check': el => { S.nn[el.dataset.k] = el.checked; },
  'fav-review': el => { if (el.checked) S.reviewOff.delete(el.dataset.id); else S.reviewOff.add(el.dataset.id); renderNav(); toast(el.checked ? '已加入複習排程' : '不會再出現在複習', { icon: 'history', ms: 2000 }); },
  'pr-src': el => { S.pr.source = el.value; render(); const s = $('#prSrc'); if (s) s.focus(); },
  'pr-reveal': el => { S.pr.reveal = el.checked; },
  set: el => { S.set[el.dataset.k] = el.value; toast('已套用', { ms: 1400 }); },
  'set-bool': el => { S.set[el.dataset.k] = el.checked; toast('已套用', { ms: 1400 }); },
  'accent-hex': el => {
    const v = el.value.trim(); const err = $('#accErr');
    if (!v) { err.hidden = true; el.removeAttribute('aria-invalid'); return; }
    if (!/^#[0-9a-f]{6}$/i.test(v)) { err.textContent = '請輸入 #RRGGBB 格式，例如 #C0392B。'; err.hidden = false; el.setAttribute('aria-invalid', 'true'); return; }
    if (contrastWhite(v) < 4.5) { err.textContent = `這個顏色太淺，白色文字的對比只有 ${contrastWhite(v).toFixed(1)}:1（需要 4.5:1 以上）。`; err.hidden = false; el.setAttribute('aria-invalid', 'true'); return; }
    err.hidden = true; el.removeAttribute('aria-invalid'); S.accent = v; applyTheme(); $$('[data-action="set-accent"]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.v.toLowerCase() === v.toLowerCase()))); toast('已套用自訂主色', { ms: 1600 });
  },
  'clean-preview': () => cleanPreview()
};

/* =========================================================
   補齊畫面：各區的對話框、選單與狀態。每區只改自己的段落。
   ========================================================= */
/* --- ext:library --- */
// 書架／封面／分類、匯入教材包、批次匯入、建立筆記本頁、筆記本設定。
// 對外：openNbSettings(id, {resume}) · openCoverDialog(id) · openBatch(groupId) · LIB／NS 為本區內部狀態。
function nbMenu(n) {
  return `${n.video ? menuItem('open-video', 'play', '繼續看', n.id) : ''}${menuItem('open-nb', 'book', '開啟筆記本', n.id)}${menuItem('nb-settings', 'gear', '筆記本設定', n.id)}<hr>${coverItems(n.id, !!n.cover, !!n.group)}<hr>${menuItem('export-pack', 'export', '匯出教材包', n.id)}<hr>${menuItem('remove-nb', 'trash', '從書架移除', n.id, 'danger')}`;
}
function groupMenu(g) {
  return `${menuItem('open-group', 'layers', '查看所有單元', g.id)}${menuItem('rename-group', 'edit', '重新命名', g.id)}${g.kind === '影集' ? menuItem('batch-import', 'import', '批次匯入集數', g.id) : ''}<hr>${coverItems(g.id, !!g.cover, false)}`;
}
// 右鍵選單：沿用該書／該集的 ⋯ 選單內容，顯示在游標位置
document.addEventListener('contextmenu', e => {
  const t = e.target.closest && e.target.closest('.book, .ep'); if (!t || (S.view !== 'library' && S.view !== 'group')) return;
  const m = t.querySelector('.pop.menu'); if (!m) return;
  e.preventDefault(); closePops();
  let c = $('#lib-ctx'); if (!c) { c = document.createElement('div'); c.id = 'lib-ctx'; c.className = 'pop menu lib-ctx'; c.setAttribute('role', 'menu'); document.body.append(c); }
  c.innerHTML = m.innerHTML; c.hidden = false;
  c.style.left = Math.max(8, Math.min(e.clientX, innerWidth - c.offsetWidth - 8)) + 'px'; c.style.top = Math.max(8, Math.min(e.clientY, innerHeight - c.offsetHeight - 8)) + 'px';
  const f = c.querySelector('button'); if (f) f.focus();
});

// 書架／封面／分類工具。本區新增的 helper：LIB、allCats、coverItems、withBack、openCoverDialog、openThemeDialog、openCatMgr
Object.assign(P, {
  image: '<rect x="3" y="4" width="18" height="16" rx="2"/><circle cx="9" cy="10" r="1.6"/><path d="m21 16-5-5L6 20"/>',
  clipboard: '<rect x="6" y="4" width="12" height="17" rx="2"/><path d="M9 4h6v3H9z"/>',
  copy: '<rect x="9" y="9" width="11" height="11" rx="2"/><path d="M5 15V6a2 2 0 0 1 2-2h9"/>',
  external: '<path d="M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5"/>',
  warn: '<path d="M12 3 2.5 20h19Z"/><path d="M12 10v4.5M12 17.2h.01"/>'
});
const LIB = { cats: [], back: null, cv: null, bi: null, ip: null, catEdit: null, discardThen: null, timers: {} };
GROUPS.forEach(g => { if (g.id === 'daily' && g.cat == null) g.cat = '日常英語聽說'; });
if (!GROUPS.some(g => g.id === 'harbor')) { // 補一部影集，讓「影集」流程（批次匯入、新增一集）有東西可點
  GROUPS.push({ id: 'harbor', title: 'Harbor Lights', kind: '影集', color: '#3B4A6B', cat: '' });
  NB.push(
    { id: 'hl1', group: 'harbor', no: 1, chapter: '第 1 季', title: '第 1 集・Pilot', kind: '影集', dur: '44 分鐘', lines: [], cards: [], src: 'en', tr: 'zh-Hant', status: '已學完', progress: 1, opened: 8, color: '#3B4A6B' },
    { id: 'hl2', group: 'harbor', no: 2, chapter: '第 1 季', title: '第 2 集・Low Tide', kind: '影集', dur: '43 分鐘', lines: [], cards: [], src: 'en', tr: 'zh-Hant', status: '未開始', progress: 0, opened: 0, color: '#3B4A6B' }
  );
}
const nbCat = n => n.cat || ((GROUPS.find(g => g.id === n.group) || {}).cat) || '';
const catOfItem = i => i.type === 'group' ? (i.o.cat || (i.units.find(u => u.cat) || {}).cat || '') : (i.o.cat || '');
function allCats() { const s = new Set(LIB.cats); NB.forEach(n => { if (n.cat) s.add(n.cat); }); GROUPS.forEach(g => { if (g.cat) s.add(g.cat); }); return [...s]; }
const catNbs = c => NB.filter(n => nbCat(n) === c);
const catCardCount = c => catNbs(c).reduce((a, n) => a + n.cards.length, 0);
// 對話框「疊在別的對話框上」時：關閉後回到前一個（對話框一次只有一個）
function withBack(back, fn) { LIB.back = back; fn(); }
function dlgSize(cls) { if (cls) dlg.classList.add(cls); }

/* ---------- 書架：標題列、篩選 flyout、空狀態 ---------- */
function shelfArea() {
  const items = shelfItems(), tos = nbOf('tos');
  const filtered = !!(S.libQ.trim() || S.libKind !== 'all' || S.libCat);
  let h = (!filtered && tos) ? continueRow(tos) : '';
  h += `<div class="section-title"><h2 style="font-size:inherit">所有筆記本</h2><span class="faint">${items.length}</span></div>`;
  if (items.length) h += `<div class="shelf">${items.map(bookTile).join('')}</div>`;
  else if (NB.length) h += `<div class="empty">${icon('search')}<h3>沒有符合篩選條件的教材</h3><p>換個關鍵字，或清除篩選看看全部教材。</p><button type="button" class="btn" data-action="lib-clear">清除篩選</button></div>`;
  else h += `<div class="empty">${icon('book')}<h3>書架還沒有教材</h3><p>建立筆記本，或匯入別人分享的教材包。</p><div class="od-cluster" style="justify-content:center"><button type="button" class="btn btn-primary" data-action="go-new">${icon('plus')}建立筆記本</button><button type="button" class="btn" data-action="import-pack">${icon('import')}匯入教材包</button><button type="button" class="btn" data-action="open-local">${icon('folder')}開啟本機筆記本</button></div></div>`;
  return h;
}
function vLibrary() {
  const kl = (KINDS.find(k => k.v === S.libKind) || KINDS[0]).l;
  const cats = allCats(); if (S.libCat && !cats.includes(S.libCat)) S.libCat = '';
  const nf = (S.libKind !== 'all' ? 1 : 0) + (S.libCat ? 1 : 0);
  const radio = (act, v, label, on) => `<button type="button" role="menuitemradio" aria-checked="${on}" data-action="${act}" data-v="${esc(v)}">${esc(label)}</button>`;
  return `<div class="page">
  <header class="page-head"><h1>書架</h1><div class="actions">
    <div class="pop-wrap"><div class="split"><button type="button" class="btn btn-primary" data-action="go-new">${icon('plus')}建立筆記本</button><button type="button" class="btn btn-primary" data-action="pop" aria-haspopup="menu" aria-expanded="false" aria-controls="m-create" aria-label="其他加入方式">${icon('chevDown')}</button></div>
      <div class="pop menu" role="menu" id="m-create" hidden style="min-width:270px">
        ${menuItem('import-pack', 'import', '匯入教材包', '', '', '開啟別人分享的 .pinpack')}
        ${menuItem('open-local', 'folder', '開啟本機筆記本', '', '', '選擇既有的筆記本資料夾')}
        ${menuItem('batch-import', 'layers', '批次匯入影集', '', '', '依檔名辨識季與集數')}
      </div></div>
  </div></header>
  <div class="page-scroll">
    <div class="filters">
      <label class="search"><span class="sr-only">搜尋筆記本</span>${icon('search')}<input class="input" type="search" placeholder="搜尋筆記本" value="${esc(S.libQ)}" data-input="libQ"></label>
      <div class="pop-wrap"><button type="button" class="btn" data-action="pop" aria-haspopup="true" aria-expanded="false" aria-controls="p-filter">${icon('filter')}篩選${nf ? `<span class="lib-badge" aria-label="，已套用 ${nf} 個條件">${nf}</span>` : ''}</button>
        <div class="pop left menu radio-list" id="p-filter" hidden style="min-width:250px">
          ${cats.length ? `<div class="pop-title">分類</div>${radio('lib-cat', '', '所有分類', !S.libCat)}${cats.map(c => radio('lib-cat', c, c, S.libCat === c)).join('')}<hr>` : ''}
          <div class="pop-title">教材類型</div>${KINDS.map(k => radio('lib-kind', k.v, k.l, S.libKind === k.v)).join('')}
          <hr>${nf ? menuItem('lib-clear', 'x', '清除篩選') : ''}${menuItem('manage-cats', 'edit', '分類管理')}</div></div>
      <label class="sr-only" for="libSort">排序方式</label>
      <select class="select" id="libSort" style="width:auto" data-change="libSort"><option value="recent" ${S.libSort === 'recent' ? 'selected' : ''}>最近開啟</option><option value="title" ${S.libSort === 'title' ? 'selected' : ''}>書名</option></select>
      ${S.libKind !== 'all' ? `<button type="button" class="active-filter" data-action="lib-kind" data-v="all" aria-label="清除篩選：${kl}">${kl}${icon('x')}</button>` : ''}
      ${S.libCat ? `<span class="od-row" style="--od-gap:2px"><button type="button" class="active-filter" data-action="lib-cat" data-v="" aria-label="清除分類篩選：${esc(S.libCat)}">分類：${esc(S.libCat)}${icon('x')}</button><span class="pop-wrap">${moreBtn('m-cat', '分類操作：' + S.libCat)}<div class="pop left menu" role="menu" id="m-cat" hidden style="min-width:220px">${menuItem('cat-export', 'export', '匯出分類', S.libCat, '', '把分類內的學習卡存成 .zip')}${menuItem('cat-theme', 'copy', '建立主題副本…', S.libCat, '', '複製學習卡，組成主題合集')}</div></span></span>` : ''}
    </div>
    <div id="shelfArea">${shelfArea()}</div>
  </div></div>`;
}

/* ---------- 封面 ---------- */
const coverItems = (id, hasCover, inGroup) => menuItem('cover-pick', 'image', '選擇或更換封面…', id) + menuItem('cover-search', 'search', '搜尋封面…', id) + menuItem('cover-paste', 'clipboard', '從剪貼簿貼上圖片', id) + (hasCover ? menuItem('cover-remove', 'x', inGroup ? '移除封面，改用影集／課程封面' : '移除封面', id) : '');
function coverTarget(id) { const n = nbOf(id); if (n) return { t: 'nb', o: n }; const g = GROUPS.find(x => x.id === id); return g ? { t: 'group', o: g } : null; }
function coverChanged(o, old, msg) {
  render(); nsRefreshCover();
  toast(msg, { icon: 'image', action: () => { o.cover = old; render(); nsRefreshCover(); }, label: '復原' });
}
function coverApply(o, url, msg) { const old = o.cover; o.cover = url; coverChanged(o, old, msg || `已更換「${o.title}」的封面`); }
function coverPick(id) {
  const t = coverTarget(id); if (!t) return;
  const inp = document.createElement('input'); inp.type = 'file'; inp.accept = 'image/*';
  inp.addEventListener('change', () => {
    const f = inp.files && inp.files[0]; if (!f) return;
    if (!/^image\//.test(f.type)) { toast('這不是圖片檔，請選擇 JPG、PNG 或 WebP。', { icon: 'info' }); return; }
    const r = new FileReader(); r.onload = () => coverApply(t.o, r.result); r.readAsDataURL(f);
  });
  inp.click();
}
function cvMsg(text) { const m = $('#cvMsg'); if (!m) return; m.innerHTML = text ? icon('warn') + '<span>' + esc(text) + '</span>' : ''; m.hidden = !text; }
function cvSetImg(blob) {
  if (!blob || !LIB.cv) return;
  const r = new FileReader();
  r.onload = () => {
    if (!LIB.cv) return;
    LIB.cv.img = r.result; cvMsg('');
    $('#cvPrev').innerHTML = `<img src="${r.result}" alt="封面預覽">`;
    const a = $('#cvApply'); a.disabled = false; a.removeAttribute('aria-describedby'); a.focus();
  };
  r.readAsDataURL(blob);
}
async function cvClipboard() {
  try {
    const items = await navigator.clipboard.read();
    for (const it of items) { const ty = it.types.find(x => x.startsWith('image/')); if (ty) { cvSetImg(await it.getType(ty)); return; } }
    cvMsg('剪貼簿中沒有圖片。請先在瀏覽器對圖片按右鍵選「複製圖片」，再回來貼上。');
  } catch (e) { cvMsg('無法讀取剪貼簿圖片。請改按 Ctrl+V 貼上，或確認這個程式可以讀取剪貼簿。'); }
}
function openCoverDialog(id, { paste = false } = {}) {
  const t = coverTarget(id); if (!t) return;
  LIB.cv = { id, img: null };
  openDialog({
    title: '搜尋封面…',
    body: `<div class="lib-cv"><div class="od-stack" style="--od-gap:12px">
      <div class="field"><label for="cvName">電影或影集名稱</label><input class="input" id="cvName" value="${esc(t.o.title)}" autocomplete="off" data-enter="cv-google" aria-describedby="cvMsg"></div>
      <div><button type="button" class="btn" data-action="cv-google">在 Google 圖片搜尋${icon('external')}</button></div>
      <p class="help">在瀏覽器找到喜歡的圖片後，對圖片按右鍵選「複製圖片」，再回到這裡貼上。</p>
      <div class="od-cluster" style="--od-gap:10px"><button type="button" class="btn" data-action="cv-paste">${icon('clipboard')}從剪貼簿貼上圖片</button><span class="kbd-hint">或按 <kbd>Ctrl</kbd> + <kbd>V</kbd></span></div>
      <p class="inline-msg err" id="cvMsg" role="alert" hidden></p></div>
      <figure class="lib-prev"><div class="lib-prev-box" id="cvPrev"><span>貼上圖片以預覽封面</span></div><figcaption class="help">預覽是書架上的裁切效果（2:3）。</figcaption></figure></div>`,
    foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" id="cvApply" data-action="cv-apply" disabled aria-describedby="cvPrevHint">套用封面</button><span class="sr-only" id="cvPrevHint">先貼上圖片才能套用</span>`
  });
  if (paste) cvClipboard();
}
document.addEventListener('paste', e => {
  if (!LIB.cv || !dlg.open) return;
  const it = [...(e.clipboardData ? e.clipboardData.items : [])].find(i => i.kind === 'file' && /^image\//.test(i.type));
  if (it) { e.preventDefault(); cvSetImg(it.getAsFile()); return; }
  if (!(e.target && e.target.id === 'cvName')) { e.preventDefault(); cvMsg('剪貼簿中沒有圖片。請先在瀏覽器對圖片按右鍵選「複製圖片」，再回來貼上。'); }
});

/* ---------- 分類：管理、匯出、主題副本 ---------- */
function catRow(c) {
  if (LIB.catEdit && LIB.catEdit.name === c) {
    return `<div class="set-row" role="listitem"><div class="od-field"><label class="sr-only" for="catEdit">分類名稱</label><input class="input" id="catEdit" value="${esc(LIB.catEdit.v)}" data-enter="cat-save" data-input="cat-edit" aria-describedby="catErr" ${LIB.catEdit.err ? 'aria-invalid="true"' : ''}><small class="lib-err" id="catErr" ${LIB.catEdit.err ? '' : 'hidden'}>${esc(LIB.catEdit.err || '')}</small></div><div class="ctl"><button type="button" class="btn btn-sm btn-primary" data-action="cat-save">儲存</button><button type="button" class="btn btn-sm" data-action="cat-cancel">取消</button></div></div>`;
  }
  return `<div class="set-row" role="listitem"><div class="od-field"><b>${esc(c)}</b><small>${catNbs(c).length} 本筆記本 · ${catCardCount(c)} 張學習卡</small></div><div class="ctl">${ib('cat-rename', 'edit', `重新命名「${c}」`, c)}${ib('cat-export', 'export', `匯出分類「${c}」`, c)}${ib('cat-theme', 'copy', `建立「${c}」的主題副本`, c)}</div></div>`;
}
function catMgrBody() {
  const cats = allCats();
  return `<p class="muted">同一部影集或課程共用一個分類，新集數會自動沿用。</p>${cats.length ? `<div role="list">${cats.map(catRow).join('')}</div>` : `<div class="empty" style="padding:24px 8px">${icon('folder')}<h3>還沒有分類</h3><p>在筆記本設定或建立筆記本時輸入分類名稱，就會出現在這裡。</p></div>`}<p class="help" id="catStatus" role="status" aria-live="polite">${esc(LIB.catStatus || '')}</p>`;
}
function openCatMgr() { LIB.catEdit = null; LIB.catStatus = ''; openDialog({ title: '分類管理', body: catMgrBody(), foot: '<button type="button" class="btn btn-primary" data-action="dlg-close">完成</button>' }); }
function catMgrRender(focus) { const b = $('.dlg-body', dlg); if (b) b.innerHTML = catMgrBody(); const el = focus && $(focus, dlg); if (el) el.focus(); }
function openThemeDialog(c) {
  const k = catCardCount(c);
  openDialog({
    title: '建立主題副本',
    body: `<div class="field"><label for="thName">筆記本名稱</label><input class="input" id="thName" data-id="${esc(c)}" value="${esc(c)} 主題副本" data-enter="th-go" data-input="th-name" aria-describedby="thHelp thErr" ${k ? '' : 'disabled'}><p class="help lib-err" id="thErr" hidden></p></div>
      <p class="help" id="thHelp">${k ? `會把「${esc(c)}」分類內的 ${k} 張學習卡複製成一本新的「主題合集」。原本的筆記本和學習卡都不會改變。` : `「${esc(c)}」裡還沒有學習卡，沒有東西可以複製。先在筆記本裡建立學習卡再來。`}</p>`,
    foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="th-go" data-id="${esc(c)}" ${k ? '' : 'disabled'}>建立筆記本</button>`
  });
}

Object.assign(ACT, {
  'lib-cat': el => { S.libCat = el.dataset.v; render(); const f = $('[aria-controls="p-filter"]'); if (f) f.focus(); },
  'lib-clear': () => { S.libQ = ''; S.libKind = 'all'; S.libCat = ''; render(); const f = $('[aria-controls="p-filter"]'); if (f) f.focus(); },
  'manage-cats': () => openCatMgr(),
  'cat-rename': el => { LIB.catEdit = { name: el.dataset.id, v: el.dataset.id, err: '' }; LIB.catStatus = ''; catMgrRender('#catEdit'); const i = $('#catEdit'); if (i) i.select(); },
  'cat-cancel': () => { const c = LIB.catEdit && LIB.catEdit.name; LIB.catEdit = null; catMgrRender(c ? `[data-action="cat-rename"][data-id="${CSS.escape(c)}"]` : ''); },
  'cat-save': () => {
    const ed = LIB.catEdit; if (!ed) return;
    const v = ($('#catEdit').value || '').trim();
    const err = !v ? '請輸入分類名稱。' : (v !== ed.name && allCats().some(c => c.toLowerCase() === v.toLowerCase())) ? '已經有同名的分類。' : '';
    if (err) { ed.v = $('#catEdit').value; ed.err = err; catMgrRender('#catEdit'); return; }
    if (v !== ed.name) {
      NB.forEach(n => { if (n.cat === ed.name) n.cat = v; }); GROUPS.forEach(g => { if (g.cat === ed.name) g.cat = v; });
      LIB.cats = LIB.cats.map(c => c === ed.name ? v : c); if (S.libCat === ed.name) S.libCat = v;
      LIB.catStatus = `已把「${ed.name}」改名為「${v}」。`; render();
    } else LIB.catStatus = '';
    LIB.catEdit = null; catMgrRender(`[data-action="cat-rename"][data-id="${CSS.escape(v)}"]`);
  },
  'cat-export': el => {
    const c = el.dataset.id, k = catCardCount(c), b = catNbs(c).length;
    if (!k) { toast('這個分類沒有可匯出的學習卡。', { icon: 'info' }); return; }
    toast('正在匯出分類內的學習卡…', { icon: 'loader', ms: RM ? 300 : 1100 });
    setTimeout(() => toast(`已匯出 ${b} 本筆記本、${k} 張學習卡到「${c}.zip」。`, { icon: 'export' }), RM ? 80 : 1200);
  },
  'cat-theme': el => { const c = el.dataset.id; const inMgr = dlg.open && $('#catStatus'); if (inMgr) withBack(openCatMgr, () => openThemeDialog(c)); else openThemeDialog(c); },
  'th-go': el => {
    const c = el.dataset.id, inp = $('#thName'), v = (inp.value || '').trim(), er = $('#thErr');
    const bad = !v ? '請輸入筆記本名稱。' : NB.some(n => n.title.trim().toLowerCase() === v.toLowerCase()) ? '書架上已經有同名的筆記本，換個名稱。' : '';
    if (bad) { er.textContent = bad; er.hidden = false; inp.setAttribute('aria-invalid', 'true'); inp.focus(); return; }
    const id = newId('n'); const cards = catNbs(c).flatMap(n => n.cards).map(x => ({ ...x, id: newId('c'), nb: id }));
    NB.push({ id, title: v, kind: '主題合集', dur: '', lines: [], cards, src: 'en', tr: 'zh-Hant', status: '未開始', opened: Date.now(), color: '#5A4A2E' });
    LIB.back = null; dlg.close(); render();
    toast(`已建立「${v}」，共 ${cards.length} 張學習卡`, { icon: 'copy', action: () => ACT['open-nb']({ dataset: { id } }), label: '開啟' });
  },
  'import-pack': () => openImportPack(),
  'open-local': () => toast('選擇筆記本或未完成的工作資料夾（原型示意：這裡會開啟系統的資料夾選擇視窗）', { icon: 'folder', ms: 4500 }),
  'rename-group': el => {
    const g = GROUPS.find(x => x.id === (el.dataset.id || S.groupId)); if (!g) return; S.rgId = g.id;
    openDialog({ title: '重新命名', body: `<div class="field"><label for="rgName">${g.kind === '課程' ? '課程' : '影集'}名稱</label><input class="input" id="rgName" value="${esc(g.title)}" data-enter="rg-save" data-input="rg-name" aria-describedby="rgErr"><p class="help lib-err" id="rgErr" hidden></p></div>`, foot: '<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="rg-save">儲存變更</button>' });
  },
  'rg-save': () => {
    const inp = $('#rgName'), v = inp.value.trim(), er = $('#rgErr');
    const bad = !v ? '請輸入名稱。' : GROUPS.some(x => x.id !== S.rgId && x.title.trim().toLowerCase() === v.toLowerCase()) ? '已經有同名的影集或課程。' : '';
    if (bad) { er.textContent = bad; er.hidden = false; inp.setAttribute('aria-invalid', 'true'); inp.focus(); return; }
    GROUPS.find(x => x.id === S.rgId).title = v; dlg.close(); render(); toast('已重新命名');
  },
  'cover-pick': el => coverPick(el.dataset.id),
  'cover-search': el => { const id = el.dataset.id; const go = () => openCoverDialog(id); if (NS && NS.active && dlg.open && !NS.sub) nsSub(go); else go(); },
  'cover-paste': el => { const id = el.dataset.id; const go = () => openCoverDialog(id, { paste: true }); if (NS && NS.active && dlg.open && !NS.sub) nsSub(go); else go(); },
  'cover-remove': el => { const t = coverTarget(el.dataset.id); if (!t) return; const old = t.o.cover; t.o.cover = undefined; coverChanged(t.o, old, t.t === 'nb' && t.o.group ? `已移除封面，「${t.o.title}」改用影集／課程封面` : `已移除「${t.o.title}」的封面`); },
  'cv-google': () => {
    const inp = $('#cvName'), q = (inp.value || '').trim();
    if (!q) { cvMsg('請先輸入電影或影集名稱。'); inp.setAttribute('aria-invalid', 'true'); inp.focus(); return; }
    inp.removeAttribute('aria-invalid');
    const w = window.open('https://www.google.com/search?tbm=isch&q=' + encodeURIComponent(q + ' 海報'), '_blank');
    if (w) { try { w.opener = null; } catch (e) { /* ignore */ } cvMsg(''); } else cvMsg(`無法開啟瀏覽器。請自己到瀏覽器搜尋「${q} 海報」。`);
  },
  'cv-paste': () => cvClipboard(),
  'cv-apply': () => {
    if (!LIB.cv || !LIB.cv.img) return; const t = coverTarget(LIB.cv.id), img = LIB.cv.img; dlg.close(); if (t) coverApply(t.o, img);
  }
});
Object.assign(INP, {
  'cat-edit': el => { if (LIB.catEdit) { LIB.catEdit.v = el.value; if (LIB.catEdit.err) { LIB.catEdit.err = ''; el.removeAttribute('aria-invalid'); const e = $('#catErr'); if (e) e.hidden = true; } } },
  'th-name': el => { el.removeAttribute('aria-invalid'); const e = $('#thErr'); if (e) e.hidden = true; },
  'rg-name': el => { el.removeAttribute('aria-invalid'); const e = $('#rgErr'); if (e) e.hidden = true; }
});
document.addEventListener('keydown', e => {
  const t = e.target;
  if (e.key === 'Enter' && !e.isComposing && t && t.dataset && t.dataset.enter && ACT[t.dataset.enter]) { e.preventDefault(); ACT[t.dataset.enter](t, e); }
  if (e.key === 'Escape' && t && t.id === 'catEdit') { e.preventDefault(); e.stopPropagation(); ACT['cat-cancel'](t, e); }
}, true);
// 書的 ⋯ 選單比以前長；開在第一欄時會被側欄切掉，所以靠左邊界時改成往右展開
const basePop = ACT.pop;
ACT.pop = (el, e) => {
  basePop(el, e);
  const p = document.getElementById(el.getAttribute('aria-controls'));
  if (!p || p.hidden || !p.closest('.book, .ep')) return;
  p.style.left = p.style.right = '';
  if (p.getBoundingClientRect().left < $('#main').getBoundingClientRect().left + 8) { p.style.right = 'auto'; p.style.left = '0'; }
};


/* ---------- 匯入教材包（同一個對話框內：選檔 → 預覽 → 匯入） ---------- */
const PACKS = {
  ok: { title: 'Big Buck Bunny', lines: 112, cards: 24, src: 'Blender Foundation · peach.blender.org', rights: 'CC BY 3.0' },
  conflict: { title: 'Tears of Steel', src: 'Blender Foundation · mango.blender.org', rights: 'CC BY 3.0', conflict: 'tos' },
  broken: { bad: true }
};
function ipBody() {
  const ip = LIB.ip;
  if (ip.step === 'pick') return `<p>選擇 <span class="mono">.pinpack</span> 檔案。教材包含字幕、學習卡與封面，不含影片；匯入後再連結你自己的影片就能開始學習。</p>
    <div class="drop">${icon('import')}<p><b style="color:var(--text)">把 .pinpack 拖到這裡</b></p><button type="button" class="btn btn-sm" data-action="ip-choose">選擇檔案</button><input type="file" id="ipFile" accept=".pinpack,.zip" hidden tabindex="-1" data-change="ip-file"></div>
    <details class="adv"><summary>${icon('chevRight')}原型示意：模擬不同的教材包</summary><div class="od-cluster" style="margin-top:8px"><button type="button" class="btn btn-sm" data-action="ip-sim" data-v="ok">一般教材包</button><button type="button" class="btn btn-sm" data-action="ip-sim" data-v="conflict">書架上已有同一本</button><button type="button" class="btn btn-sm" data-action="ip-sim" data-v="broken">驗證失敗</button></div><p class="help" style="margin-top:6px">實際選檔時，檔名含 conflict 或 broken 也會顯示對應的畫面。</p></details>`;
  if (ip.step === 'checking') return `<p class="inline-msg" role="status">${icon('loader', 'spin')}<span>正在檢查「${esc(ip.file)}」…</span></p>`;
  const p = ip.pack;
  if (p.bad) return `<div class="lib-note err" role="alert">${icon('warn')}<div><b>無法匯入這個教材包</b><p>套件驗證沒有通過：manifest.json 記錄的檔案雜湊與實際內容不符，檔案可能已損壞或被修改過。請向分享的人重新取得教材包。</p><p class="help" style="margin-top:4px">檔案：<span class="mono">${esc(ip.file)}</span></p></div></div>`;
  const tos = p.conflict ? nbOf(p.conflict) : null;
  const lines = tos ? tos.lines.length : p.lines, cards = tos ? tos.cards.length : p.cards;
  return `<div class="od-stack" style="--od-gap:12px"><div><h3 style="font-size:var(--fs-md)">「${esc(p.title)}」</h3><p class="muted">${lines} 句台詞 · ${cards} 張學習卡 · 不含影片</p></div>
    <dl class="lib-dl"><dt>來源</dt><dd>${esc(p.src)}</dd><dt>權利</dt><dd>${esc(p.rights)}</dd></dl>
    ${tos ? `<div class="lib-note warn" role="group" aria-label="書架上已有同一本">${icon('warn')}<div><b>書架上已經有「${esc(tos.title)}」</b><dl class="lib-dl" style="margin-top:6px"><dt>匯入至書架</dt><dd>另外新增一本，原本那本不會改變。</dd><dt>更新書架項目</dt><dd>把書架上的項目切換到這個匯入版本，原有資料夾會保留。</dd></dl></div></div>` : ''}
    <p class="inline-msg ok">${icon('check')}<span>套件驗證通過，請確認是否匯入。</span></p></div>`;
}
function ipFoot() {
  const ip = LIB.ip;
  if (ip.step === 'pick' || ip.step === 'checking') return `<button type="button" class="btn" data-action="dlg-close">取消</button>`;
  if (ip.pack.bad) return `<button type="button" class="btn" data-action="ip-again">選擇其他檔案</button><button type="button" class="btn btn-primary" data-action="dlg-close">關閉</button>`;
  return `<button type="button" class="btn btn-ghost lib-foot-left" data-action="ip-again">重選檔案</button><button type="button" class="btn" data-action="dlg-close">取消</button>${ip.pack.conflict ? `<button type="button" class="btn" data-action="ip-do" data-v="update" data-tip="切換書架到匯入版本，原有資料夾會保留。">更新書架項目</button>` : ''}<button type="button" class="btn btn-primary" data-action="ip-do" data-v="add">${icon('import')}匯入至書架</button>`;
}
function ipRender(focus) { const b = $('.dlg-body', dlg), f = $('.dlg-foot', dlg); b.innerHTML = ipBody(); f.innerHTML = ipFoot(); const el = $(focus || '.dlg-foot .btn-primary', dlg) || $('.dlg-foot .btn', dlg); if (el) el.focus(); }
function openImportPack() { LIB.ip = { step: 'pick', file: '', pack: null }; openDialog({ title: '匯入教材包', body: ipBody(), foot: ipFoot() }); requestAnimationFrame(() => { const b = $('[data-action="ip-choose"]'); if (b) b.focus(); }); }
function ipCheck(file, variant) {
  const ip = LIB.ip; ip.step = 'checking'; ip.file = file; ipRender('.dlg-foot .btn');
  setTimeout(() => { if (!LIB.ip) return; ip.step = 'preview'; ip.pack = PACKS[variant]; ipRender(); }, RM ? 30 : 700);
}
Object.assign(ACT, {
  'ip-choose': () => { const i = $('#ipFile'); if (i) i.click(); },
  'ip-sim': el => ipCheck({ ok: 'big-buck-bunny.pinpack', conflict: 'tears-of-steel.pinpack', broken: 'broken.pinpack' }[el.dataset.v], el.dataset.v),
  'ip-again': () => { LIB.ip.step = 'pick'; LIB.ip.pack = null; ipRender('[data-action="ip-choose"]'); },
  'ip-do': el => {
    const p = LIB.ip.pack, mode = el.dataset.v;
    if (mode === 'update') { const n = nbOf(p.conflict); n.opened = Date.now(); dlg.close(); render(); toast(`已把書架上的「${n.title}」更新為匯入版本，原有資料夾仍保留。`, { icon: 'refresh', action: () => ACT['open-nb']({ dataset: { id: n.id } }), label: '開啟' }); return; }
    const id = newId('n'), t = p.conflict ? p.title : p.title;
    NB.push({ id, title: t, kind: '電影', cat: '', dur: '', lines: [], cards: [], src: 'en', tr: 'zh-Hant', status: '未開始', opened: Date.now(), color: '#2E4E5E' });
    dlg.close(); render(); toast(`已把「${t}」匯入書架。連結你自己的影片後就能開始學習。`, { icon: 'import', action: () => ACT['open-nb']({ dataset: { id } }), label: '開啟' });
  }
});
Object.assign(CHG, {
  'ip-file': el => { const f = el.files && el.files[0]; if (!f) return; const v = /conflict/i.test(f.name) ? 'conflict' : /broken|bad/i.test(f.name) ? 'broken' : 'ok'; ipCheck(f.name, v); }
});

/* ---------- 批次匯入影集（820 寬；每集一張卡） ---------- */
const BI_FILES = {
  video: ['Harbor.Lights.S01E01.mkv', 'Harbor.Lights.S01E02.mkv', 'Harbor.Lights.S01E03.mkv'],
  sub: ['Harbor.Lights.S01E01.en.srt', 'Harbor.Lights.S01E02.en.srt', 'Harbor.Lights.S01E01.zh-Hant.srt', 'Harbor.Lights.S01E02.zh-Hant.srt', 'Harbor.Lights.S01E03.zh-Hant.srt']
};
const biNeeds = e => !e.orig;
const biOn = () => LIB.bi.eps.filter(e => e.on && e.state !== 'ok');
const biReview = () => biOn().filter(biNeeds).length;
function biSel(e, k, label, pool) {
  return `<div class="field"><label for="biS-${e.id}-${k}">${label}</label><select class="select" id="biS-${e.id}-${k}" data-change="bi-ep" data-id="${e.id}" data-k="${k}"><option value="">不選擇檔案</option>${pool.map(f => `<option value="${esc(f)}" ${f === e[k] ? 'selected' : ''}>${esc(f)}</option>`).join('')}</select></div>`;
}
function biCard(e) {
  const lock = e.state === 'ok' ? 'disabled' : '';
  return `<article class="lib-ep ${biNeeds(e) && e.on ? 'needs' : ''}" id="biC-${e.id}" aria-labelledby="biT-${e.id}">
    <div class="od-row" style="--od-gap:12px"><label class="check"><input type="checkbox" data-change="bi-ep" data-id="${e.id}" data-k="on" ${e.on ? 'checked' : ''} ${lock}><span>匯入這一集</span></label><span class="lib-ep-result" id="biR-${e.id}" role="status"></span></div>
    <div class="lib-ep-grid"><div class="field"><label for="biT-${e.id}">單集名稱</label><input class="input" id="biT-${e.id}" value="${esc(e.title)}" data-input="bi-ep" data-id="${e.id}" data-k="title" ${lock}></div>
      <div class="field"><label for="biSe-${e.id}">季數 <span class="faint">（選填，0 為特別篇）</span></label><input class="input mono" type="number" min="0" id="biSe-${e.id}" value="${esc(e.season)}" data-input="bi-ep" data-id="${e.id}" data-k="season" ${lock}></div>
      <div class="field"><label for="biEp-${e.id}">集數 <span class="faint">（選填）</span></label><input class="input mono" type="number" min="1" id="biEp-${e.id}" value="${esc(e.ep)}" data-input="bi-ep" data-id="${e.id}" data-k="ep" ${lock}></div></div>
    <div class="lib-ep-grid3">${biSel(e, 'video', '本機影片', BI_FILES.video)}${biSel(e, 'orig', '原文字幕', BI_FILES.sub)}${biSel(e, 'tr', '翻譯字幕', BI_FILES.sub)}</div>
    <p class="lib-warnline" id="biW-${e.id}" ${biNeeds(e) && e.on ? '' : 'hidden'}>${icon('warn')}<span>找不到原文字幕。請從「原文字幕」選一個檔案，或取消勾選這一集。</span></p></article>`;
}
function biStatusText() {
  const bi = LIB.bi;
  if (bi.phase === 'detecting') return `正在辨識檔名…`;
  if (bi.phase === 'running') return `正在匯入影集…（${bi.done}／${bi.total}）`;
  if (bi.msg) return bi.msg;
  if (!bi.eps.length) return '選擇檔案後，這裡會顯示辨識結果。';
  const r = biReview(); const n = biOn().length;
  return r ? `有 ${r} 集待確認` : (n ? `${n} 集已就緒，可以匯入。` : '沒有勾選任何一集。');
}
function biFoot() {
  const bi = LIB.bi;
  const st = `<span class="lib-foot-status" id="biStatus" role="status" aria-live="polite">${bi.phase === 'detecting' || bi.phase === 'running' ? icon('loader', 'spin') : ''}<span>${esc(biStatusText())}</span></span>`;
  if (bi.phase === 'running') return st + `<button type="button" class="btn" data-action="bi-cancel">取消</button>`;
  return st + `<button type="button" class="btn" data-action="dlg-close">關閉</button><button type="button" class="btn btn-primary" id="biGo" data-action="bi-go" ${biOn().length && bi.phase !== 'detecting' ? '' : 'disabled'}>${icon('import')}匯入勾選項目</button>`;
}
function biBody() {
  const bi = LIB.bi, g = GROUPS.find(x => x.id === bi.gid);
  return `<fieldset class="lib-fs" id="biFs" ${bi.phase === 'running' ? 'disabled' : ''}>
    <div class="form-grid3">
      <div class="field"><label for="biName">${g ? (g.kind === '課程' ? '課程' : '影集') + '名稱' : '影集名稱'}</label><input class="input" id="biName" value="${esc(bi.name)}" ${g ? 'readonly aria-readonly="true"' : 'placeholder="選擇檔案後會依檔名帶入"'} data-input="bi-name" aria-describedby="biNameErr"><p class="help lib-err" id="biNameErr" hidden>請輸入影集名稱。</p></div>
      <div class="field"><label for="biSrc">原文語言</label><select class="select" id="biSrc" data-change="bi" data-k="src">${langOpts(bi.src)}</select></div>
      <div class="field"><label for="biTrl">解說／翻譯語言</label><select class="select" id="biTrl" data-change="bi" data-k="trl">${langOpts(bi.trl)}</select></div></div>
    <div class="od-row lib-pickrow" style="--od-gap:12px"><button type="button" class="btn ${bi.eps.length ? '' : 'btn-primary'}" id="biPick" data-action="bi-pick">${icon('folder')}選擇檔案</button><p class="help">可一起選取影片與字幕，會依檔名辨識季與集數（例如 S01E02）。</p></div>
    <div class="od-stack" style="--od-gap:10px" id="biList" aria-label="辨識到的集數">${bi.eps.length ? bi.eps.map(biCard).join('') : `<div class="lib-ep-empty">${icon('layers')}<span>還沒有選擇檔案</span></div>`}</div></fieldset>`;
}
function biRefresh() {
  const bi = LIB.bi; if (!bi) return;
  bi.eps.forEach(e => { const w = $('#biW-' + e.id), c = $('#biC-' + e.id); const need = biNeeds(e) && e.on && e.state !== 'ok'; if (w) w.hidden = !need; if (c) c.classList.toggle('needs', need); });
  const s = $('#biStatus'); if (s && bi.phase !== 'running') s.innerHTML = `<span>${esc(biStatusText())}</span>`;
  const go = $('#biGo'); if (go) go.disabled = !biOn().length;
}
function biGroup() {
  const bi = LIB.bi; let g = GROUPS.find(x => x.id === bi.gid) || GROUPS.find(x => x.title.trim().toLowerCase() === bi.name.trim().toLowerCase());
  if (!g) { g = { id: newId('g'), title: bi.name.trim(), kind: '影集', color: '#3B4A6B', cat: '' }; GROUPS.push(g); }
  bi.gid = g.id; return g;
}
function biSetRes(e, html, cls = '') { const r = $('#biR-' + e.id); if (r) { r.className = 'lib-ep-result ' + cls; r.innerHTML = html; } }
function biFinish(msg) {
  const bi = LIB.bi; clearInterval(bi.timer); bi.phase = 'idle'; bi.msg = msg;
  const fs = $('#biFs'); if (fs) fs.disabled = false;
  $$('#biList .lib-ep').forEach(c => { /* 已匯入的卡維持鎖定 */ });
  bi.eps.forEach(e => { if (e.state === 'ok') { const c = $('#biC-' + e.id); if (c) $$('input,select', c).forEach(x => { x.disabled = true; }); } });
  $('.dlg-foot', dlg).innerHTML = biFoot();
  const f = $('#biGo') && !$('#biGo').disabled ? $('#biGo') : $('.dlg-foot .btn'); if (f) f.focus();
}
function biRun() {
  const bi = LIB.bi, queue = biOn(); bi.total = queue.length; bi.done = 0; bi.msg = ''; bi.phase = 'running'; bi.ok = 0; bi.skip = 0;
  const fs = $('#biFs'); if (fs) fs.disabled = true;
  $('.dlg-foot', dlg).innerHTML = biFoot(); const cb = $('[data-action="bi-cancel"]'); if (cb) cb.focus();
  let i = 0, p = 0; const STEPS = RM ? 1 : 6;
  bi.timer = setInterval(() => {
    if (i >= queue.length) { const done = `已匯入勾選的 ${queue.length} 集中的 ${bi.ok} 集。${bi.skip ? `${bi.skip} 集已略過，請補齊檔案後再匯入。` : ''}`; biFinish(done); if (bi.ok) render(); return; }
    const e = queue[i]; bi.cur = e;
    if (biNeeds(e)) { e.state = 'skip'; bi.skip++; biSetRes(e, `${icon('warn')}略過：缺少原文字幕`, 'warn'); i++; p = 0; bi.done = i; const s = $('#biStatus span'); if (s) s.textContent = biStatusText(); return; }
    p++; biSetRes(e, `<span class="progress" role="progressbar" aria-label="${esc(e.title)} 匯入進度" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${Math.round(p / STEPS * 100)}"><i style="transform:scaleX(${p / STEPS})"></i></span><span>正在匯入…</span>`);
    if (p >= STEPS) {
      const g = biGroup();
      NB.push({ id: newId('n'), group: g.id, no: +e.ep || undefined, chapter: e.season === '' ? '未分季' : (+e.season === 0 ? '特別篇' : `第 ${+e.season} 季`), title: e.title, kind: g.kind, dur: '', lines: [], cards: [], src: bi.src, tr: bi.trl, status: '未開始', progress: 0, opened: Date.now(), color: g.color });
      e.state = 'ok'; e.on = false; bi.ok++; bi.imported = (bi.imported || 0) + 1; biSetRes(e, `${icon('check')}已匯入`, 'ok');
      const cb = $(`#biC-${e.id} [data-k="on"]`); if (cb) cb.checked = false;
      i++; p = 0; bi.done = i; const s = $('#biStatus span'); if (s) s.textContent = biStatusText();
    }
  }, RM ? 30 : 140);
}
function openBatch(gid) {
  const g = GROUPS.find(x => x.id === gid);
  LIB.bi = { gid: g ? g.id : '', name: g ? g.title : '', src: 'en', trl: 'zh-Hant', eps: [], phase: 'idle', msg: '', imported: 0 };
  openDialog({ title: g ? `批次匯入：${g.title}` : '批次匯入影集', wide: true, body: biBody(), foot: biFoot() }); dlgSize('lib-xwide');
}
Object.assign(ACT, {
  'batch-import': el => openBatch(el.dataset.id || (S.view === 'group' ? S.groupId : '')),
  'bi-pick': () => {
    const bi = LIB.bi; bi.phase = 'detecting'; bi.msg = ''; $('.dlg-foot', dlg).innerHTML = biFoot(); $('#biPick').disabled = true;
    setTimeout(() => {
      if (!LIB.bi) return; const name = bi.name.trim() || 'Harbor Lights'; if (!bi.name.trim()) { bi.name = name; $('#biName').value = name; $('#biNameErr').hidden = true; $('#biName').removeAttribute('aria-invalid'); }
      bi.eps = [1, 2, 3].map(n => ({ id: 'e' + n, on: true, title: `${name} S01E0${n}`, season: '1', ep: String(n), video: BI_FILES.video[n - 1], orig: n < 3 ? BI_FILES.sub[n - 1] : '', tr: BI_FILES.sub[n + 1], state: 'idle' }));
      bi.phase = 'idle'; $('#biFs').outerHTML = biBody(); $('.dlg-foot', dlg).innerHTML = biFoot();
      const s = $('#biStatus'); if (s) s.innerHTML = `<span>辨識到 3 集（S01E01–E03）。${esc(biStatusText())}</span>`;
      const w = $('#biW-e3'); if (w) { w.setAttribute('tabindex', '-1'); }
      const first = $('#biT-e1'); if (first) first.focus();
    }, RM ? 30 : 600);
  },
  'bi-go': () => {
    const bi = LIB.bi, nm = $('#biName');
    if (!bi.name.trim()) { nm.setAttribute('aria-invalid', 'true'); $('#biNameErr').hidden = false; nm.focus(); return; }
    biRun();
  },
  'bi-cancel': () => { const bi = LIB.bi; if (bi.cur && bi.cur.state === 'idle') biSetRes(bi.cur, icon('info') + '已取消', ''); biFinish('匯入已停止，已匯入 ' + bi.ok + ' 集。'); }
});
Object.assign(CHG, {
  bi: el => { LIB.bi[el.dataset.k] = el.value; },
  'bi-ep': el => { const e = LIB.bi.eps.find(x => x.id === el.dataset.id); if (!e) return; e[el.dataset.k] = el.type === 'checkbox' ? el.checked : el.value; biRefresh(); }
});
Object.assign(INP, {
  'bi-name': el => { LIB.bi.name = el.value; el.removeAttribute('aria-invalid'); const e = $('#biNameErr'); if (e) e.hidden = true; },
  'bi-ep': el => { const e = LIB.bi.eps.find(x => x.id === el.dataset.id); if (e) e[el.dataset.k] = el.value; }
});


/* ---------- 影集／課程頁：新增一集／一課 → 建立筆記本頁（預填） ---------- */
function freshNN() { return { orig: null, tr: null, video: null, name: '', kind: '電影', src: 'en', trl: 'zh-Hant', cat: '', aiTr: false, aiCards: true, nameErr: '', grp: '', newGrp: '', season: '', ep: '', chapterNo: '', chapterName: '', year: '', skipTr: false, feed: null, cand: null, busy: null, err: '', cancelled: false, showErr: false, advOpen: false }; }
const nnGKind = nn => { const g = GROUPS.find(x => x.id === nn.grp); return g ? g.kind : nn.grp === '+series' ? '影集' : nn.grp === '+course' ? '課程' : ''; };
function nnPreset(nn, g) { // 依既有影集／課程，帶入下一集的編號
  const units = NB.filter(n => n.group === g.id).sort((a, b) => (a.no || 0) - (b.no || 0)), last = units[units.length - 1];
  const num = (last && /\d+/.exec(last.chapter || '')) ? +/\d+/.exec(last.chapter)[0] : 1;
  const same = units.filter(u => u.chapter === (last && last.chapter));
  nn.ep = String(Math.max(0, ...same.map(u => u.no || 0)) + 1);
  if (g.kind === '課程') { nn.chapterNo = String(num); nn.season = ''; } else { nn.season = last && last.chapter === '特別篇' ? '0' : String(num); nn.chapterNo = ''; }
  nn.kind = g.kind; if (g.cat && !nn.cat) nn.cat = g.cat;
}
const nnChapLabel = (nn, k) => k === '課程' ? (nn.chapterNo === '' ? '未分章' : `第 ${+nn.chapterNo} 章`) : (nn.season === '' ? '未分季' : +nn.season === 0 ? '特別篇' : `第 ${+nn.season} 季`);
function nnErr(k, nn = S.nn) {
  const v = String(nn[k] == null ? '' : nn[k]).trim(), int = /^\d+$/.test(v), gk = nnGKind(nn);
  if (k === 'newGrp') { if (!/^\+/.test(nn.grp)) return ''; if (!v) return nn.grp === '+course' ? '請輸入課程名稱。' : '請輸入影集名稱。'; return GROUPS.some(g => g.title.trim().toLowerCase() === v.toLowerCase()) ? '已經有同名的影集或課程，請改從上面的清單選它。' : ''; }
  if (!gk) return k === 'year' && v !== '' && !(/^\d{4}$/.test(v) && +v >= 1888 && +v <= 2100) ? '請輸入 4 位數的西元年份，例如 2012。' : '';
  if (k === 'season') return gk !== '影集' || v === '' || int ? '' : '季數要是 0 以上的整數（0 為特別篇）。';
  if (k === 'chapterNo') return gk !== '課程' || v === '' || (int && +v >= 1) ? '' : '章節要是 1 以上的整數。';
  if (k === 'ep') {
    if (v !== '' && (!int || +v < 1)) return gk === '課程' ? '課次要是 1 以上的整數。' : '集數要是 1 以上的整數。';
    const g = GROUPS.find(x => x.id === nn.grp);
    if (v !== '' && g && NB.some(u => u.group === g.id && u.no === +v && u.chapter === nnChapLabel(nn, gk))) return `「${g.title}」的${nnChapLabel(nn, gk)}已經有第 ${+v} ${gk === '課程' ? '課' : '集'}。`;
    return '';
  }
  if (k === 'year') return v === '' || (/^\d{4}$/.test(v) && +v >= 1888 && +v <= 2100) ? '' : '請輸入 4 位數的西元年份，例如 2012。';
  return '';
}
const NN_KEYS = ['newGrp', 'season', 'chapterNo', 'ep', 'year'];
function nnShow(k) { const m = nnErr(k), e = $('#nnE-' + k), i = $('#nnF-' + k); if (e) { e.textContent = m; e.hidden = !m; } if (i) { if (m) i.setAttribute('aria-invalid', 'true'); else i.removeAttribute('aria-invalid'); } return m; }
function nnRerender(focus) { const sc = $('.page-scroll'), top = sc ? sc.scrollTop : 0; render(); const s2 = $('.page-scroll'); if (s2) s2.scrollTop = top; const el = focus && $(focus); if (el) el.focus(); }
function nnGroupSection(nn) {
  const gk = nnGKind(nn), e = k => (nn.showErr ? nnErr(k) : '');
  const fld = (k, label, type, extra = '') => { const m = e(k); return `<div class="field"><label for="nnF-${k}">${label}</label><input class="input ${type === 'number' ? 'mono' : ''}" id="nnF-${k}" type="${type}" ${extra} value="${esc(nn[k])}" data-change="nn-f" data-input="nn-fi" data-k="${k}" aria-describedby="nnE-${k}" ${m ? 'aria-invalid="true"' : ''}><p class="help lib-err" id="nnE-${k}" ${m ? '' : 'hidden'}>${esc(m)}</p></div>`; };
  return `<details class="adv" id="nnAdv" ${nn.advOpen || nn.grp || nn.year ? 'open' : ''}><summary>${icon('chevRight')}影集／課程資料</summary><div class="od-stack" style="--od-gap:14px;margin-top:8px">
    <div class="field"><label for="nnGrp">所屬影集／課程</label><select class="select" id="nnGrp" data-change="nn-grp"><option value="">不加入（單獨一本）</option>${GROUPS.map(g => `<option value="${esc(g.id)}" ${nn.grp === g.id ? 'selected' : ''}>${esc(g.title)}（${g.kind}）</option>`).join('')}<option value="+series" ${nn.grp === '+series' ? 'selected' : ''}>建立影集…</option><option value="+course" ${nn.grp === '+course' ? 'selected' : ''}>建立課程…</option></select></div>
    ${/^\+/.test(nn.grp) ? fld('newGrp', nn.grp === '+course' ? '新課程名稱' : '新影集名稱', 'text', 'autocomplete="off"') : ''}
    ${gk === '影集' ? `<div class="form-grid">${fld('season', '季數 <span class="faint">（選填，0 為特別篇）</span>', 'number', 'min="0"')}${fld('ep', '集數', 'number', 'min="1"')}</div>` : ''}
    ${gk === '課程' ? `<div class="form-grid">${fld('chapterNo', '章節', 'number', 'min="1"')}${fld('ep', '課次', 'number', 'min="1"')}</div>${fld('chapterName', '章節名稱 <span class="faint">（選填）</span>', 'text')}` : ''}
    ${gk !== '課程' ? fld('year', '發行年份 <span class="faint">（選填）</span>', 'text', 'inputmode="numeric" maxlength="4" placeholder="例如 2012"') : ''}
  </div></details>`;
}

/* ---------- 建立筆記本頁 ---------- */
function slotHTML(key, label, hint, req, accept) {
  const nn = S.nn, f = nn[key], ic = key === 'video' ? 'video' : 'file';
  const hasVid = !!nn.video;
  const extra = key === 'orig' ? (hasVid ? `<button type="button" class="btn btn-sm btn-ghost" data-action="nn-gen-subs">${icon('sparkle')}產生字幕</button><button type="button" class="btn btn-sm btn-ghost" data-action="nn-embed" data-slot="orig">內嵌原文</button>` : '')
    : key === 'tr' ? ((hasVid ? `<button type="button" class="btn btn-sm btn-ghost" data-action="nn-embed" data-slot="tr">內嵌翻譯</button>` : '') + (!f && !nn.skipTr ? `<button type="button" class="btn btn-sm btn-ghost" data-action="nn-skip-tr">略過翻譯</button>` : '')) : '';
  const shown = f ? esc(f.name) : (key === 'tr' && nn.skipTr ? '已略過，建立後仍可在筆記本設定加入' : hint);
  return `<div class="slot ${f ? 'filled' : ''}">
    ${icon(f ? 'check' : ic, 'lead')}
    <div class="od-field"><b>${label}${req ? '<span class="req" aria-hidden="true">*</span><span class="sr-only">（必填）</span>' : '<span class="faint" style="font-weight:500">（選填）</span>'}</b><small class="od-truncate">${shown}</small></div>
    <div class="ctl">
      ${extra}
      ${f ? ib('nn-clear', 'x', '移除' + label, null, `data-slot="${key}"`) : ''}
      <button type="button" class="btn btn-sm" data-action="nn-pick" data-slot="${key}">${f ? '更換' : '選擇'}</button>
      <input type="file" id="f-${key}" accept="${accept}" hidden data-change="nn-file" data-slot="${key}" tabindex="-1">
    </div></div>`;
}
function nnAmb() {
  const c = S.nn.cand;
  const opt = (arr, sel, none) => `<option value="-1" ${sel < 0 ? 'selected' : ''}>${none}</option>${arr.map((f, i) => `<option value="${i}" ${i === sel ? 'selected' : ''}>${esc(f.name)}</option>`).join('')}`;
  return `<div class="lib-amb" role="group" aria-labelledby="nnAmbT"><b id="nnAmbT">請確認配對</b><p class="help">選到 ${c.vids.length} 部影片、${c.subs.length} 份字幕。請指定要用哪一個，沒選的檔案不會加入。</p>
    <div class="lib-amb-grid">
      <div class="field"><label for="nnAmbO">原文字幕</label><select class="select" id="nnAmbO">${opt(c.subs, c.sel.orig, '不選擇檔案')}</select></div>
      <div class="field"><label for="nnAmbR">翻譯字幕</label><select class="select" id="nnAmbR">${opt(c.subs, c.sel.tr, '不加入翻譯字幕')}</select></div>
      <div class="field"><label for="nnAmbV">本機影片</label><select class="select" id="nnAmbV">${opt(c.vids, c.sel.video, '不加入影片')}</select></div></div>
    <p class="help lib-err" id="nnAmbErr" role="alert" hidden></p>
    <div class="od-row"><button type="button" class="btn btn-sm btn-primary" data-action="nn-amb-ok">套用配對</button><button type="button" class="btn btn-sm btn-ghost" data-action="nn-amb-cancel">重新選擇</button></div></div>`;
}
function nnFoot() {
  const nn = S.nn; let st = '';
  if (nn.busy) st = `<span class="lib-nn-status" role="status">${icon('loader', 'spin')}<span>${esc(nn.busy.text)}</span><span class="progress" id="nnProg" role="progressbar" aria-label="匯入進度" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${Math.round(nn.busy.p * 100)}"><i style="transform:scaleX(${nn.busy.p})"></i></span></span>`;
  else if (nn.err) st = `<span class="lib-nn-status err" role="alert">${icon('warn')}<span>${esc(nn.err)}</span></span>`;
  else if (nn.cancelled) st = `<span class="lib-nn-status" role="status">${icon('info')}<span>已取消。再次按「建立筆記本」可繼續。</span></span>`;
  return `<div class="od-stack" style="--od-gap:6px">
      <label class="check"><input type="checkbox" data-change="nn-check" data-k="aiTr" ${nn.aiTr ? 'checked' : ''}><span>建立後用 AI 翻譯沒有譯文的台詞</span></label>
      <label class="check"><input type="checkbox" data-change="nn-check" data-k="aiCards" ${nn.aiCards ? 'checked' : ''}><span>建立後用 AI 產生學習卡建議</span></label>
      <p class="help">送出前會先顯示預估用量，確認後才會呼叫 AI。</p>
    </div>
    <div class="right">${st}<button type="button" class="btn" data-action="${nn.busy ? 'nn-cancel' : 'back'}">${nn.busy ? '取消匯入' : '取消'}</button><button type="button" class="btn btn-primary" data-action="nn-create" ${nn.orig && !nn.busy ? '' : 'disabled'} ${nn.orig ? '' : 'aria-describedby="nnNeed"'}>${icon('check')}建立筆記本</button></div>
    ${nn.orig ? '' : '<p class="help" id="nnNeed" style="width:100%;text-align:right">先選擇原文字幕，才能建立。</p>'}`;
}
function vNew() {
  if (!S.nn) S.nn = freshNN();
  const nn = S.nn, prev = S.stack[S.stack.length - 1], gTag = GROUPS.find(g => g.id === nn.grp);
  const fe = nn.feed ? `<p class="lib-feed ${nn.feed.k}">${icon(nn.feed.k === 'ok' ? 'check' : nn.feed.k === 'warn' ? 'info' : 'warn')}<span>${esc(nn.feed.t)}</span></p>` : '';
  return `<div class="page" style="grid-template-rows:auto minmax(0,1fr) auto">
  <header class="page-head">${ib('back', 'arrowLeft', prev && prev.view === 'group' ? '返回' : '返回書架', null, '', 'tip-below')}<h1>建立筆記本</h1>${gTag && prev && prev.view === 'group' ? `<span class="tag">新增到：${esc(gTag.title)}</span>` : ''}</header>
  <div class="page-scroll"><div class="nn">
    <section class="od-stack" style="--od-gap:12px" aria-labelledby="nnFiles">
      <h2 id="nnFiles" style="font-size:var(--fs-md)">教材檔案</h2>
      <div class="drop" id="drop">${icon('import')}<p><b style="color:var(--text)">把影片與字幕一起拖到這裡</b></p><p class="help">支援 .srt、.vtt 與影片內嵌字幕；檔名的語言後綴（如 .en、.zh-Hant）會自動配對。</p><button type="button" class="btn btn-sm" data-action="nn-pick-multi">選擇檔案</button><input type="file" id="f-multi" multiple hidden accept=".srt,.vtt,video/*,.mkv" tabindex="-1" data-change="nn-multi"></div>
      <div id="nnFeedBox" aria-live="polite">${fe}</div>
      ${nn.cand ? nnAmb() : ''}
      <div class="slots">
        ${slotHTML('orig', '原文字幕', 'UTF-8 的 .srt 或 .vtt', true, '.srt,.vtt')}
        <button type="button" class="icon-btn sm swap-btn" data-action="nn-swap" aria-label="交換原文與翻譯" data-tip="交換原文與翻譯" ${nn.orig || nn.tr ? '' : 'disabled'}>${icon('swap')}</button>
        ${slotHTML('tr', '翻譯字幕', '加入後會依時間自動對齊', false, '.srt,.vtt')}
        ${slotHTML('video', '本機影片', '用於影片學習與擷取原聲，建立後也能加入', false, 'video/*,.mkv')}
      </div>
    </section>
    <section class="od-stack" style="--od-gap:16px" aria-labelledby="nnInfo">
      <h2 id="nnInfo" style="font-size:var(--fs-md)">筆記本資訊</h2>
      <div class="field"><label for="nnName">名稱<span class="req" aria-hidden="true">*</span></label><input class="input" id="nnName" value="${esc(nn.name)}" placeholder="預設使用原文字幕的檔名" data-input="nn" data-k="name" data-blur="nn-name" aria-describedby="nnNameErr" ${nn.nameErr ? 'aria-invalid="true"' : ''}><p class="help" id="nnNameErr" style="color:var(--danger)" ${nn.nameErr ? '' : 'hidden'}>${esc(nn.nameErr)}</p></div>
      <div class="form-grid">
        <div class="field"><label for="nnKind">教材類型</label><select class="select" id="nnKind" data-change="nn" data-k="kind" ${nn.grp ? 'disabled aria-describedby="nnKindHelp"' : ''}>${KINDS.slice(1).map(k => `<option ${k.v === nn.kind ? 'selected' : ''}>${k.v}</option>`).join('')}</select>${nn.grp ? '<p class="help" id="nnKindHelp">跟著所屬的影集／課程。</p>' : ''}</div>
        <div class="field"><label for="nnCat">分類</label><input class="input" id="nnCat" list="catList" value="${esc(nn.cat)}" placeholder="選擇或輸入分類" data-input="nn" data-k="cat"><datalist id="catList">${allCats().map(c => `<option value="${esc(c)}">`).join('')}</datalist></div>
        <div class="field"><label for="nnSrc">原文語言</label><select class="select" id="nnSrc" data-change="nn" data-k="src">${langOpts(nn.src)}</select></div>
        <div class="field"><label for="nnTrl">解說／翻譯語言</label><select class="select" id="nnTrl" data-change="nn" data-k="trl">${langOpts(nn.trl)}</select></div>
      </div>
      ${nnGroupSection(nn)}
      <details class="adv"><summary>${icon('chevRight')}教材儲存位置</summary><div class="field" style="margin-top:8px"><label for="nnDir">資料夾</label><div class="od-row"><input class="input od-fill mono" id="nnDir" value="C:\\Users\\你\\Documents\\NootBook" readonly><button type="button" class="btn" data-action="toast-demo" data-msg="選擇資料夾（原型示意：這裡會開啟系統的資料夾選擇視窗）">選擇</button></div><p class="help">用來儲存教材資料與擷取的原聲。</p></div></details>
    </section>
  </div></div>
  <footer class="sticky-foot" id="nnFoot">${nnFoot()}</footer></div>`;
}
function nnAssign(o, t, v) {
  const nn = S.nn;
  if (o) nn.orig = { name: o.name, file: o }; if (t) { nn.tr = { name: t.name, file: t }; nn.skipTr = false; } if (v) nn.video = { name: v.name, file: v };
  if (nn.orig && nn.orig.file && !nn.nameTouched) { nn.name = nameFromFile(nn.orig.name); nn.nameErr = ''; }
}
function nnIngest(files) {
  const nn = S.nn; if (!nn || !files.length) return;
  const isSub = f => /\.(srt|vtt)$/i.test(f.name), isVid = f => /\.(mp4|mkv|webm|mov|avi|m4v)$/i.test(f.name) || (f.type || '').startsWith('video');
  const subs = files.filter(isSub), vids = files.filter(f => !isSub(f) && isVid(f)), bad = files.filter(f => !isSub(f) && !isVid(f));
  const zh = f => /\.(zh|zh-hant|zh-tw|zh-hans|cmn)\./i.test(f.name) ? 1 : 0;
  subs.sort((a, b) => zh(a) - zh(b));
  const note = bad.length ? `不支援的檔案：${bad.map(f => f.name).join('、')}，已略過。` : '';
  nn.cand = null;
  if (!subs.length && !vids.length) { nn.feed = { k: 'err', t: bad.length ? `不支援的檔案：${bad.map(f => f.name).join('、')}` : '沒有選到本機影片或字幕。' }; nnRerender(); return; }
  if (vids.length > 1 || subs.length > 2) {
    nn.cand = { vids, subs, sel: { orig: subs.length ? 0 : -1, tr: subs.length > 1 ? Math.max(1, subs.findIndex(f => zh(f))) : -1, video: vids.length ? 0 : -1 } };
    nn.feed = { k: 'warn', t: '請確認下方配對：選到多個影片或字幕，要指定用哪一個。' + note };
    nnRerender('#nnAmbO'); return;
  }
  nnAssign(subs[0], subs[1], vids[0]);
  nn.feed = { k: bad.length ? 'warn' : 'ok', t: `已配對 ${subs.length + vids.length} 個檔案。${note}` };
  nnRerender();
}
function nnEmbedDialog(slot) {
  const v = S.nn.video; if (!v) return;
  const none = /nosub/i.test(v.name), label = slot === 'orig' ? '原文' : '翻譯';
  const tracks = none ? [] : [{ i: 2, lang: '英文', code: 'en', codec: 'SubRip', cues: 412 }, { i: 3, lang: '繁體中文', code: 'zh-Hant', codec: 'ASS', cues: 398 }, { i: 4, lang: '日文', code: 'ja', codec: 'PGS', image: true }];
  openDialog({
    title: `選擇內嵌${label}字幕`,
    body: `<p class="muted">從「<span class="mono">${esc(v.name)}</span>」選一條文字字幕軌。</p>` + (tracks.length ? `<ul class="lib-tracks" role="list">${tracks.map(t => t.image
      ? `<li><button type="button" class="lib-track" disabled aria-describedby="tk${t.i}"><span class="od-field"><b>#${t.i} · ${t.lang}（${t.code}）</b><small id="tk${t.i}">${t.lang} 無法轉成文字字幕：這是圖像字幕（${t.codec}），需要先用 OCR 工具轉成 .srt。</small></span></button></li>`
      : `<li><button type="button" class="lib-track" data-action="nn-track" data-slot="${slot}" data-i="${t.i}" data-lang="${t.lang}" data-cues="${t.cues}"><span class="od-field"><b>#${t.i} · ${t.lang}（${t.code}）</b><small>${t.codec} · ${t.cues} 條</small></span>${icon('chevRight')}</button></li>`).join('')}</ul>`
      : `<div class="empty" style="padding:20px 8px">${icon('file')}<h3>沒有內嵌字幕</h3><p>這個檔案沒有內嵌字幕。請改選字幕檔，或用「產生字幕」從聲音辨識。</p></div>`),
    foot: `<button type="button" class="btn btn-primary" data-action="dlg-close">${tracks.length ? '取消' : '知道了'}</button>`
  }); dlgSize('lib-w460');
}
async function nnFinish() {
  const nn = S.nn; let lines = [];
  try {
    if (nn.orig && nn.orig.file) { const o = parseSubs(await nn.orig.file.text()); const t = nn.tr && nn.tr.file ? parseSubs(await nn.tr.file.text()) : []; lines = o.map((c, i) => ({ id: i + 1, s: c.s, e: c.e, o: c.t, tr: (t.find(z => Math.abs(z.s - c.s) < 0.8) || {}).t || '' })); }
    else if (nn.orig && nn.orig.lines) lines = nn.orig.lines.map((c, i) => ({ id: i + 1, s: c.s, e: c.e, o: c.o, tr: c.tr || '' }));
    else if (nn.orig && nn.orig.embedded) lines = D.lines.slice(0, 12).map((l, i) => ({ id: i + 1, s: l.s, e: l.e, o: l.o, tr: '' }));
  } catch (e) { lines = []; }
  if (nn.orig && nn.orig.file && !lines.length) { nn.busy = null; nn.err = '無法讀取原文字幕：找不到任何台詞。請確認檔案是 UTF-8 編碼的 .srt 或 .vtt。'; $('#nnFoot').innerHTML = nnFoot(); const b = $('[data-action="nn-create"]'); if (b) b.focus(); return; }
  let g = GROUPS.find(x => x.id === nn.grp);
  if (/^\+/.test(nn.grp)) { g = { id: newId('g'), title: nn.newGrp.trim(), kind: nnGKind(nn), color: '#3B4A6B', cat: nn.cat.trim() }; GROUPS.push(g); }
  const last = lines.length ? lines[lines.length - 1].e : 0, kind = g ? g.kind : nn.kind;
  const n = { id: newId('n'), title: nn.name.trim(), kind, cat: nn.cat.trim(), dur: last ? `${Math.max(1, Math.round(last / 60))} 分鐘` : '', lines, cards: [], src: nn.src, tr: nn.trl, status: '未開始', opened: Date.now(), color: g ? g.color : '#4A3F6B' };
  if (nn.year) n.year = nn.year;
  if (g) { Object.assign(n, { group: g.id, no: nn.ep === '' ? undefined : +nn.ep, chapter: nnChapLabel(nn, kind), progress: 0 }); if (kind === '課程' && nn.chapterName.trim()) n.chapterName = nn.chapterName.trim(); }
  NB.push(n); S.nn = null;
  S.stack = g ? [{ view: 'library' }, { view: 'group', groupId: g.id, groupChapter: 'all' }] : [{ view: 'library' }];
  S.view = 'notebook'; S.nbId = n.id; S.tab = lines.length ? 'subs' : 'cards'; S.lineSel = lines[0] ? lines[0].id : null;
  render(true);
  toast(lines.length ? `已建立「${n.title}」，共 ${lines.length} 句` : `已建立「${n.title}」`);
  const wantTr = nn.aiTr && lines.length, wantCards = nn.aiCards && lines.length;
  if (wantTr && ACT['ai-translate']) { setTimeout(() => { ACT['ai-translate'](); if (wantCards) toast('翻譯完成後，可以接著產生 AI 學習卡建議', { icon: 'sparkle', action: () => ACT['ai-suggest'](), label: '產生建議', ms: 9000 }); }, 300); }
  else if (wantCards) setTimeout(() => ACT['ai-suggest'](), 300);
}
Object.assign(ACT, {
  'group-add': el => {
    const g = GROUPS.find(x => x.id === (el.dataset.id || S.groupId)); if (!g) return;
    S.nn = freshNN(); S.nn.grp = g.id; S.nn.advOpen = true; nnPreset(S.nn, g); go('newnb');
  },
  'nn-pick-multi': () => { const i = $('#f-multi'); if (i) i.click(); },
  'nn-amb-ok': () => {
    const c = S.nn.cand, o = +$('#nnAmbO').value, t = +$('#nnAmbR').value, v = +$('#nnAmbV').value, er = $('#nnAmbErr');
    if (o >= 0 && o === t) { er.textContent = '原文字幕與翻譯字幕不能是同一個檔案。'; er.hidden = false; $('#nnAmbR').setAttribute('aria-invalid', 'true'); $('#nnAmbR').focus(); return; }
    nnAssign(o >= 0 ? c.subs[o] : null, t >= 0 ? c.subs[t] : null, v >= 0 ? c.vids[v] : null);
    S.nn.cand = null; S.nn.feed = { k: 'ok', t: `已配對 ${[o, t, v].filter(x => x >= 0).length} 個檔案。` }; nnRerender();
  },
  'nn-amb-cancel': () => { S.nn.cand = null; S.nn.feed = null; nnRerender('[data-action="nn-pick-multi"]'); },
  'nn-embed': el => { const slot = el.dataset.slot; ffmpegGate(() => nnEmbedDialog(slot)); },
  'nn-track': el => {
    const slot = el.dataset.slot; S.nn[slot] = { name: `內嵌：${el.dataset.lang} · 軌道 #${el.dataset.i}`, embedded: true, cues: +el.dataset.cues }; if (slot === 'tr') S.nn.skipTr = false;
    if (slot === 'orig' && !S.nn.nameTouched && S.nn.video) { S.nn.name = S.nn.name || nameFromFile(S.nn.video.name.replace(/\.[^.]+$/, '') + '.srt'); S.nn.nameErr = ''; }
    dlg.close(); nnRerender(`[data-action="nn-embed"][data-slot="${slot}"]`); toast(`已選用內嵌字幕軌 #${el.dataset.i}（${el.dataset.lang}）`, { icon: 'file' });
  },
  'nn-skip-tr': () => { S.nn.skipTr = true; nnRerender('[data-action="nn-pick"][data-slot="tr"]'); },
  'nn-gen-subs': () => {
    if (S.view !== 'newnb' || !S.nn) return;
    ffmpegGate(() => openTranscribe({ from: 'new', onAccept: lines => {
      const ls = (lines || []).map(l => ({ s: l.s, e: l.e, o: l.o != null ? l.o : (l.t != null ? l.t : (l.text || '')), tr: l.tr || '' }));
      if (S.view !== 'newnb' || !S.nn) return;
      S.nn.orig = { name: `產生的字幕 · ${ls.length} 句`, lines: ls, gen: true }; if (!S.nn.name && S.nn.video) S.nn.name = nameFromFile(S.nn.video.name.replace(/\.[^.]+$/, '') + '.srt');
      nnRerender('[data-action="nn-create"]'); toast(`已使用產生的字幕，共 ${ls.length} 句`, { icon: 'sparkle' });
    } }));
  },
  'nn-create': () => {
    const nn = S.nn; if (nn.busy) return;
    nn.err = ''; nn.cancelled = false;
    if (!nn.name.trim()) { nn.nameErr = '請輸入筆記本名稱。'; render(); $('#nnName').focus(); return; }
    nn.showErr = true; const bad = NN_KEYS.find(k => nnErr(k));
    if (bad) { nnRerender('#nnF-' + bad); return; }
    nn.busy = { text: nn.orig && (nn.orig.file || nn.orig.lines) ? '正在匯入字幕…' : '正在建立空白筆記…', p: 0 };
    $('#nnFoot').innerHTML = nnFoot(); const cb = $('[data-action="nn-cancel"]'); if (cb) cb.focus();
    const steps = RM ? 1 : 10; let i = 0;
    LIB.timers.nn = setInterval(() => {
      i++; nn.busy.p = i / steps; const pr = $('#nnProg'); if (pr) { pr.setAttribute('aria-valuenow', String(Math.round(nn.busy.p * 100))); pr.firstElementChild.style.transform = `scaleX(${nn.busy.p})`; }
      if (i >= steps) { clearInterval(LIB.timers.nn); nnFinish(); }
    }, RM ? 30 : 110);
  },
  'nn-cancel': () => { clearInterval(LIB.timers.nn); const nn = S.nn; if (!nn) return; nn.busy = null; nn.cancelled = true; $('#nnFoot').innerHTML = nnFoot(); const b = $('[data-action="nn-create"]'); if (b) b.focus(); }
});
Object.assign(CHG, {
  'nn-file': el => {
    const f = el.files && el.files[0]; if (!f) return; const k = el.dataset.slot;
    S.nn[k] = { name: f.name, file: f }; if (k === 'tr') S.nn.skipTr = false;
    if (k === 'orig' && !S.nn.nameTouched) { S.nn.name = nameFromFile(f.name); S.nn.nameErr = ''; }
    nnRerender(`[data-action="nn-pick"][data-slot="${k}"]`);
  },
  'nn-multi': el => { nnIngest([...el.files]); el.value = ''; },
  'nn-grp': el => {
    const nn = S.nn; nn.grp = el.value; nn.advOpen = true; nn.showErr = false; nn.newGrp = '';
    const g = GROUPS.find(x => x.id === nn.grp);
    if (g) nnPreset(nn, g); else if (nn.grp === '+series') { nn.kind = '影集'; nn.season = '1'; nn.ep = '1'; nn.chapterNo = ''; } else if (nn.grp === '+course') { nn.kind = '課程'; nn.chapterNo = '1'; nn.ep = '1'; nn.season = ''; } else { nn.season = nn.ep = nn.chapterNo = ''; }
    nnRerender('#nnGrp');
  },
  'nn-f': el => { S.nn[el.dataset.k] = el.value; nnShow(el.dataset.k); if (el.dataset.k === 'season' || el.dataset.k === 'chapterNo') nnShow('ep'); }
});
Object.assign(INP, { 'nn-fi': el => { S.nn[el.dataset.k] = el.value; if (el.getAttribute('aria-invalid')) nnShow(el.dataset.k); } });
document.addEventListener('toggle', e => { if (e.target && e.target.id === 'nnAdv' && S.nn) S.nn.advOpen = e.target.open; }, true);


/* ---------- 筆記本設定（NS 是對話框內的暫存狀態；按「儲存變更」才寫回） ---------- */
let NS = null;
const NS_KEYS = ['title', 'kind', 'cat', 'src', 'tr', 'no', 'chapter'];
const nsDirty = () => !!NS && (NS_KEYS.some(k => String(NS.f[k]) !== String(NS.f0[k])) || !!NS.origFile || !!NS.trFile);
function nsSub(fn) { NS.sub = true; withBack(() => openNbSettings(NS.id, { resume: true }), fn); }
function nsLeave(then) { if (nsDirty()) nbsAskDiscard(then); else { NS = null; dlg.close(); if (then) then(); } }
function nsCoverRow(n) {
  const thumb = n.cover ? `<div class="lib-thumb"><img src="${n.cover}" alt="目前封面"></div>` : `<div class="lib-thumb gen" style="background:${n.color || '#3A3A42'}" role="img" aria-label="預設封面"></div>`;
  return `<div class="od-row" style="--od-gap:12px" id="nbsCover">${thumb}<div class="od-stack" style="--od-gap:6px"><span class="label">封面</span><span class="help">${n.cover ? '已加入封面' : (n.group ? '使用影集／課程封面' : '使用預設封面')}</span>
    <div class="pop-wrap"><button type="button" class="btn btn-sm" data-action="pop" aria-haspopup="menu" aria-expanded="false" aria-controls="p-nbs-cover">${icon('image')}選擇或更換封面${icon('chevDown')}</button><div class="pop up left menu" role="menu" id="p-nbs-cover" hidden style="min-width:250px">${coverItems(n.id, !!n.cover, !!n.group)}</div></div></div></div>`;
}
function nsRefreshCover() { if (!NS || !NS.active || NS.sub || !dlg.open) return; const c = $('#nbsCover'), n = nbOf(NS.id); if (c && n) c.outerHTML = nsCoverRow(n); }
function nsBasic(n) {
  const f = NS.f, g = GROUPS.find(x => x.id === n.group);
  const langCh = f.src !== NS.f0.src || f.tr !== NS.f0.tr, leaves = g && f.kind !== g.kind;
  const sel = (k, opts) => `<select class="select" id="nbs-${k}" data-change="nbs" data-k="${k}">${opts}</select>`;
  return `<div class="od-stack" style="--od-gap:16px;margin-top:12px">
    <div class="field"><label for="nbsName">名稱</label><input class="input" id="nbsName" value="${esc(f.title)}" data-input="nbs" data-k="title" aria-describedby="nbsNameErr"><p class="help lib-err" id="nbsNameErr" hidden>請輸入名稱。</p></div>
    <div class="form-grid"><div class="field"><label for="nbs-kind">教材類型</label>${sel('kind', KINDS.slice(1).map(k => `<option ${k.v === f.kind ? 'selected' : ''}>${k.v}</option>`).join(''))}</div>
      <div class="field"><label for="nbsCat">分類</label><input class="input" id="nbsCat" list="nbsCats" value="${esc(f.cat)}" placeholder="選擇或輸入分類" data-input="nbs" data-k="cat"><datalist id="nbsCats">${allCats().map(c => `<option value="${esc(c)}">`).join('')}</datalist></div>
      <div class="field"><label for="nbs-src">原文語言</label>${sel('src', langOpts(f.src))}</div>
      <div class="field"><label for="nbs-tr">解說／翻譯語言</label>${sel('tr', langOpts(f.tr))}</div></div>
    <p class="help" id="nbsLangNote" aria-live="polite" ${langCh ? '' : 'hidden'}>語言變更會用於之後的學習與分析，既有譯文和解說保留原語言。</p>
    ${g ? `<div class="od-stack" style="--od-gap:8px"><span class="label">影集／課程資料</span><div class="form-grid"><div class="field"><label for="nbsNo">${g.kind === '課程' ? '課次' : '集數'}</label><input class="input mono" type="number" min="1" id="nbsNo" value="${esc(f.no)}" data-input="nbs" data-k="no"></div><div class="field"><label for="nbsCh">${g.kind === '課程' ? '章節' : '季'}</label><input class="input" id="nbsCh" value="${esc(f.chapter)}" data-input="nbs" data-k="chapter"></div></div><p class="help">目前屬於「${esc(g.title)}」。</p><p class="lib-warnline" id="nbsMoveNote" aria-live="polite" ${leaves ? '' : 'hidden'}>${icon('warn')}<span>儲存後，這本筆記本會從「${esc(g.title)}」移出，變成單獨一本。</span></p></div>` : ''}
    ${nsCoverRow(n)}</div>`;
}
function nsMedia(n) {
  const v = NS.vState, missing = v === 'missing';
  const vdesc = v === 'ok' ? `<span class="mono">${esc(NS.vName)}</span>` : missing ? `<span class="lib-warnline">${icon('warn')}<span>檔案找不到：<span class="mono">${esc(NS.vName)}</span>。可能已被移動或改名。</span></span>` : '尚未加入';
  const vbtn = v === 'ok' ? `<button type="button" class="btn btn-sm" data-action="nbs-vid">更換</button><button type="button" class="btn btn-sm btn-ghost" data-action="nbs-recut">重切原聲</button>` : missing ? `<button type="button" class="btn btn-sm btn-primary" data-action="nbs-vid">${icon('link')}重新連結影片</button>` : `<button type="button" class="btn btn-sm" data-action="nbs-vid">選擇本機影片</button>`;
  const pick = (k, label, cur, off) => setRow(label, NS[k + 'File'] ? `將更換為 <span class="mono">${esc(NS[k + 'File'].name)}</span>（尚未套用）` : cur ? `<span class="mono">${esc(cur)}</span>${k === 'orig' ? ` · ${n.lines.length} 句` : ''}` : '尚未加入', `<button type="button" class="btn btn-sm" data-action="nbs-pick" data-k="${k}">${cur || NS[k + 'File'] ? '更換' : '加入'}</button>`);
  const picked = (NS.origFile || NS.trFile) ? `<div class="lib-picked" role="group" aria-label="選取的字幕檔設定">
      ${NS.origFile ? `<div class="od-row"><label class="od-fill" for="nbsOrigOff"><b>原文偏移</b> <span class="help">整份原文字幕前移或後移</span></label><input class="input mono" type="number" step="50" id="nbsOrigOff" value="${NS.origOff}" style="width:100px" data-input="nbs-off" data-k="origOff"><span class="help">ms</span></div>` : ''}
      ${NS.trFile ? `<div class="od-row"><label class="od-fill" for="nbsTrOff"><b>翻譯偏移</b> <span class="help">整份翻譯字幕前移或後移</span></label><input class="input mono" type="number" step="50" id="nbsTrOff" value="${NS.trOff}" style="width:100px" data-input="nbs-off" data-k="trOff"><span class="help">ms</span></div>
        <label class="check"><input type="checkbox" id="nbsOnly" data-change="nbs-only" ${NS.onlyEmpty ? 'checked' : ''}><span>只補空白譯文<span class="help" style="display:block">已經有譯文的台詞不會被覆蓋。</span></span></label>` : ''}
      <div><button type="button" class="btn btn-sm btn-ghost" data-action="nbs-clearfiles">${icon('x')}清除選取的檔案</button></div></div>` : '';
  const pend = n.lines.filter(l => l.pending || !l.tr).length;
  return `<div style="margin-top:8px">${setRow('本機影片', vdesc, vbtn)}
    ${pick('orig', '原文字幕', NS.origName)}${pick('tr', '翻譯字幕', NS.trName)}${picked}
    ${n.lines.length ? setRow('譯文補齊', pend ? `有 ${pend} 句待審閱或缺少譯文` : '每一句都有譯文', `<button type="button" class="btn btn-sm" data-action="nbs-manual">手動補譯</button><button type="button" class="btn btn-sm" data-action="nbs-ai">${icon('sparkle')}AI 補譯</button>`) : ''}
    <input type="file" id="nbsFvideo" accept="video/*,.mkv" hidden tabindex="-1" data-change="nbs-file" data-k="video"><input type="file" id="nbsForig" accept=".srt,.vtt" hidden tabindex="-1" data-change="nbs-file" data-k="orig"><input type="file" id="nbsFtr" accept=".srt,.vtt" hidden tabindex="-1" data-change="nbs-file" data-k="tr">
    <details class="adv"><summary>${icon('chevRight')}原型示意：切換影片狀態</summary><div class="od-cluster" style="margin-top:8px"><button type="button" class="btn btn-sm" data-action="nbs-demo" data-v="ok">影片正常</button><button type="button" class="btn btn-sm" data-action="nbs-demo" data-v="missing">找不到檔案</button><button type="button" class="btn btn-sm" data-action="nbs-demo" data-v="none">尚未加入</button></div></details></div>`;
}
// 預覽資料：依台詞產生「變更前／變更後／結果」
function nsRows(n, kind) {
  const base = n.lines.length ? n.lines : [{ s: 1, o: 'Nice to meet you.', tr: '很高興認識你。' }, { s: 4, o: 'Where are you from?', tr: '你從哪裡來？' }, { s: 7, o: 'I live near the harbor.', tr: '我住在港口附近。' }, { s: 10, o: 'It was a long day.', tr: '今天真漫長。' }, { s: 13, o: 'See you tomorrow.', tr: '明天見。' }, { s: 16, o: 'Take care.', tr: '保重。' }];
  return base.map((l, i) => {
    let res = '保留連結', before = kind === 'tr' ? l.tr : l.o, after = before;
    if (kind === 'tr') {
      const r = i % 9;
      if (r === 2) { res = '新增譯文'; before = ''; after = l.tr; }
      else if (r === 5) { if (NS.onlyEmpty) { res = '保留連結'; } else { res = '更新譯文'; after = l.tr.replace(/[。！？]$/, '') + '（新版）'; } }
      else if (r === 7) { res = '待核對'; after = ''; }
    } else {
      const r = i % 11;
      if (r === 3) { res = '新增台詞'; before = ''; after = l.o; }
      else if (r === 8) { res = '移除台詞'; after = ''; }
      else if (r === 5) { res = '待核對'; after = l.o.replace(/[.!?…]+$/, '') + '…'; }
    }
    return { l, before, after, res };
  });
}
const NS_TAG = { '新增譯文': 'ok', '新增台詞': 'ok', '更新譯文': '', '待核對': 'warn', '保留連結': 'lib-mute', '移除台詞': 'lib-del' };
function nsPreview(n) {
  const kind = NS.pvKind, rows = nsRows(n, kind), cnt = {}; rows.forEach(r => { cnt[r.res] = (cnt[r.res] || 0) + 1; });
  const flt = kind === 'tr' ? '待核對' : '移除台詞', shown = (NS.pvFilter ? rows.filter(r => r.res === flt) : rows), cut = shown.slice(0, 40);
  const order = kind === 'tr' ? ['新增譯文', '更新譯文', '待核對', '保留連結'] : ['新增台詞', '移除台詞', '待核對', '保留連結'];
  const off = kind === 'tr' ? NS.trOff : NS.origOff;
  return `<div class="od-stack" style="--od-gap:12px">
    <div class="od-row" style="--od-gap:12px;flex-wrap:wrap"><h3 id="nbsPvT" tabindex="-1" style="font-size:var(--fs-md)">${kind === 'tr' ? '預覽字幕對齊' : '預覽原文字幕變更'}</h3>
      ${NS.origFile && NS.trFile ? `<div class="seg" role="group" aria-label="預覽內容"><button type="button" aria-pressed="${kind === 'orig'}" data-action="nbs-pvk" data-v="orig">原文字幕變更</button><button type="button" aria-pressed="${kind === 'tr'}" data-action="nbs-pvk" data-v="tr">翻譯字幕對齊</button></div>` : ''}</div>
    <p class="muted" role="status">共 ${rows.length} 句：${order.map(k => `${k} ${cnt[k] || 0}`).join('、')}。${off ? `已套用 ${off > 0 ? '+' : ''}${off} ms 的時間偏移。` : ''}${kind === 'tr' && NS.onlyEmpty ? '已勾選「只補空白譯文」，既有譯文不會被改。' : ''}</p>
    <label class="check"><input type="checkbox" id="nbsPvF" data-change="nbs-pvf" ${NS.pvFilter ? 'checked' : ''}><span>${kind === 'tr' ? '只看待核對台詞' : '只看移除的台詞'}</span></label>
    <div class="lib-table-wrap" tabindex="0" role="region" aria-label="字幕變更清單"><table class="lib-table"><thead><tr><th scope="col" style="width:72px">時間</th><th scope="col">變更前</th><th scope="col">變更後</th><th scope="col" style="width:92px">結果</th></tr></thead><tbody>
      ${cut.length ? cut.map(r => `<tr class="${r.res === '移除台詞' ? 'del' : ''}"><td class="mono">${fmt(r.l.s)}</td><td>${r.before ? esc(r.before) : '<span class="faint">（空白）</span>'}</td><td>${r.after ? esc(r.after) : '<span class="faint">—</span>'}</td><td><span class="tag ${NS_TAG[r.res]}">${r.res}</span></td></tr>`).join('') : `<tr><td colspan="4" class="faint" style="text-align:center;padding:20px">沒有符合的台詞。</td></tr>`}</tbody></table></div>
    ${shown.length > cut.length ? `<p class="help">還有 ${shown.length - cut.length} 句未列出。</p>` : ''}</div>`;
}
function nsBody(n) {
  if (NS.view === 'preview') return nsPreview(n);
  return `<div class="seg" role="tablist" aria-label="設定分類"><button type="button" role="tab" aria-pressed="${NS.tab === 'basic'}" data-action="nbs-tab" data-v="basic">基本資料</button><button type="button" role="tab" aria-pressed="${NS.tab === 'media'}" data-action="nbs-tab" data-v="media">影片與字幕</button></div>${NS.tab === 'basic' ? nsBasic(n) : nsMedia(n)}`;
}
function nsFoot() {
  const st = NS.busy ? `<span class="lib-foot-status" id="nbsStatus" role="status">${icon('loader', 'spin')}<span>${esc(NS.busy)}</span></span>` : `<span class="lib-foot-status" id="nbsStatus" role="status" aria-live="polite"><span>${esc(NS.status || '')}</span></span>`;
  const dis = NS.busy ? 'disabled' : '';
  if (NS.view === 'preview') return st + `<button type="button" class="btn" data-action="nbs-back" ${dis}>返回素材</button><button type="button" class="btn btn-primary" data-action="nbs-apply" ${dis}>${icon('check')}套用變更</button>`;
  if (NS.tab === 'media') return st + (NS.origFile || NS.trFile ? `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn" data-action="nbs-preview" ${dis}>${icon('link')}預覽變更</button><button type="button" class="btn btn-primary" data-action="nbs-apply" ${dis}>${icon('check')}套用變更</button>` : `<button type="button" class="btn" data-action="dlg-close">關閉</button>`);
  return st + `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="nbs-save">${icon('check')}儲存變更</button>`;
}
function nbsRender(focus) {
  const n = nbOf(NS.id); if (!n || !dlg.open) return;
  const a = document.activeElement; let key = '';
  if (a && a.id) key = '#' + a.id; else if (a && a.dataset && a.dataset.action) key = `[data-action="${a.dataset.action}"]${a.dataset.k ? `[data-k="${a.dataset.k}"]` : ''}${a.dataset.v ? `[data-v="${a.dataset.v}"]` : ''}`;
  $('.dlg-body', dlg).innerHTML = nsBody(n); $('.dlg-foot', dlg).innerHTML = nsFoot();
  const el = (focus && $(focus, dlg)) || (key && $(key, dlg)); if (el) el.focus();
}
function openNbSettings(id, opts = {}) {
  const n = nbOf(id) || curNB();
  if (!(opts.resume && NS && NS.id === n.id)) {
    const f = { title: n.title, kind: n.kind, cat: n.cat || '', src: n.src || 'en', tr: n.tr || 'zh-Hant', no: n.no == null ? '' : String(n.no), chapter: n.chapter || '' };
    const stem = n.video ? n.video.replace(/\.[^.]+$/, '') : 'subtitles';
    NS = { active: true, sub: false, id: n.id, tab: S.nbsTab === 'media' ? 'media' : 'basic', view: 'form', f, f0: { ...f }, vState: n.video ? 'ok' : 'none', vName: n.video || '', origName: n.lines.length ? `${stem}.${n.src || 'en'}.srt` : '', trName: n.lines.length ? `${stem}.${n.tr || 'zh-Hant'}.srt` : '', origFile: null, trFile: null, origOff: 0, trOff: 0, onlyEmpty: true, pvKind: 'tr', pvFilter: false, busy: '', status: '' };
  } else NS.sub = false;
  S.nbsId = n.id;
  openDialog({ title: '筆記本設定', wide: true, body: nsBody(n), foot: nsFoot() });
  requestAnimationFrame(() => { const f = $('#nbsName', dlg) || $('.seg [aria-pressed="true"]', dlg); if (f) f.focus(); });
}
// 未儲存的變更：在同一個對話框上方蓋一層確認（保留所有已編輯的內容）
function nbsAskDiscard(then) {
  if ($('#nbsConfirm')) return;
  LIB.discardThen = then || null;
  [...dlg.children].forEach(c => { c.inert = true; });
  const d = document.createElement('div'); d.className = 'lib-scrim'; d.id = 'nbsConfirm';
  d.innerHTML = `<div class="lib-confirm" role="alertdialog" aria-modal="true" aria-labelledby="nbsCT" aria-describedby="nbsCD"><h3 id="nbsCT">尚未儲存的變更</h3><p id="nbsCD" class="muted">離開會捨棄尚未儲存的資料和未套用的字幕變更。</p><div class="od-row" style="justify-content:flex-end;margin-top:16px"><button type="button" class="btn btn-primary" data-action="nbs-keep">繼續編輯</button><button type="button" class="btn btn-danger" data-action="nbs-discard">捨棄變更</button></div></div>`;
  dlg.append(d); d.querySelector('[data-action="nbs-keep"]').focus();
}
function nbsCloseConfirm() { const d = $('#nbsConfirm'); if (d) d.remove(); [...dlg.children].forEach(c => { c.inert = false; }); }
dlg.addEventListener('cancel', e => {
  if (!NS || !NS.active || NS.sub) return;
  if ($('#nbsConfirm')) { e.preventDefault(); ACT['nbs-keep'](); return; }
  if (nsDirty()) { e.preventDefault(); nbsAskDiscard(); }
});
dlg.addEventListener('close', () => {
  if (dlg.open) return;
  nbsCloseConfirm();
  if (LIB.bi) { clearInterval(LIB.bi.timer); if (LIB.bi.imported) render(); LIB.bi = null; }
  LIB.cv = null; LIB.ip = null; LIB.catEdit = null; clearTimeout(LIB.timers.rc); clearTimeout(LIB.timers.ns);
  const b = LIB.back; LIB.back = null;
  // 別的對話框（例如 FFmpeg 關卡成功後接著開的下一個）可能緊接著接手；那就把「返回」留給它關閉時再用
  if (b) { setTimeout(() => { if (dlg.open) LIB.back = LIB.back || b; else b(); }, 160); return; }
  NS = null;
});
const baseDlgClose = ACT['dlg-close'];
ACT['dlg-close'] = (el, e) => { if (NS && NS.active && !NS.sub && nsDirty()) { nbsAskDiscard(); return; } baseDlgClose(el, e); };

function recutBody(n) { return `<p>來源：<span class="mono">${esc(NS.vName)}</span></p><div class="field"><label for="rcPad">原聲留白（每側毫秒）</label><input class="input mono" type="number" id="rcPad" min="0" max="5000" step="50" value="${S.set.pad}" data-input="rc-pad" data-enter="rc-go" aria-describedby="rcHelp rcErr" style="width:140px"><p class="help" id="rcHelp">每句原聲前後各多留一點時間，聲音比較不會被截斷。</p><p class="help lib-err" id="rcErr" hidden>請輸入 0–5000 毫秒的整數。</p></div><p class="inline-msg" id="rcStatus" role="status" aria-live="polite"></p>`; }
function rcPad() { const i = $('#rcPad'), v = i.value.trim(), ok = /^\d+$/.test(v) && +v <= 5000; i.toggleAttribute('aria-invalid', !ok); if (!ok) i.setAttribute('aria-invalid', 'true'); $('#rcErr').hidden = ok; if (!ok) i.focus(); return ok ? +v : null; }
function rcStatus(html) { const s = $('#rcStatus'); if (s) s.innerHTML = html; }
function openRecut() {
  const n = nbOf(NS.id);
  openDialog({ title: '重切原聲', body: recutBody(n), foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn" data-action="rc-try">${icon('speaker')}試聽</button><button type="button" class="btn btn-primary" data-action="rc-go">重切原聲</button>` }); dlgSize('lib-w500');
}

Object.assign(ACT, {
  'nbs-tab': el => { NS.tab = S.nbsTab = el.dataset.v; nbsRender(); },
  'nbs-save': () => {
    const n = nbOf(NS.id), f = NS.f;
    if (!f.title.trim()) { const i = $('#nbsName'); i.setAttribute('aria-invalid', 'true'); $('#nbsNameErr').hidden = false; i.focus(); return; }
    const g = GROUPS.find(x => x.id === n.group);
    n.title = f.title.trim(); n.kind = f.kind; n.cat = f.cat.trim(); n.src = f.src; n.tr = f.tr;
    if (g) { if (f.kind !== g.kind) { delete n.group; delete n.no; delete n.chapter; } else { n.no = f.no === '' ? undefined : +f.no; n.chapter = f.chapter; } }
    NS.f0 = { ...f }; render();
    if (NS.origFile || NS.trFile) { NS.tab = 'media'; NS.status = '已儲存基本資料。字幕變更還沒套用，請預覽後套用。'; nbsRender('[data-action="nbs-preview"]'); toast('已儲存筆記本設定', { ms: 2000 }); return; }
    NS = null; dlg.close(); toast('已儲存筆記本設定');
  },
  'nbs-keep': () => { nbsCloseConfirm(); LIB.discardThen = null; const f = $('.dlg-body input,.dlg-body select', dlg); if (f) f.focus(); },
  'nbs-discard': () => { const then = LIB.discardThen; LIB.discardThen = null; nbsCloseConfirm(); NS = null; dlg.close(); if (then) then(); },
  'nbs-pick': el => { const i = $('#nbsF' + el.dataset.k); if (i) i.click(); },
  'nbs-vid': () => { const i = $('#nbsFvideo'); if (i) i.click(); },
  'nbs-demo': el => { NS.vState = el.dataset.v; if (el.dataset.v === 'none') NS.vName = ''; else if (!NS.vName) NS.vName = 'tears-of-steel.mp4'; nbsRender(); },
  'nbs-clearfiles': () => { NS.origFile = NS.trFile = null; NS.origOff = NS.trOff = 0; NS.status = ''; nbsRender('[data-action="nbs-pick"][data-k="orig"]'); },
  'nbs-recut': () => nsSub(() => ffmpegGate(() => openRecut())),
  'rc-try': () => { if (rcPad() == null) return; const n = nbOf(NS.id); rcStatus(`${icon('speaker')}<span>正在試聽。確認後會重切這個來源的 ${n.lines.length} 句字幕原聲。</span>`); },
  'rc-go': () => {
    const p = rcPad(); if (p == null) return; const n = nbOf(NS.id);
    rcStatus(`${icon('loader', 'spin')}<span>正在本機讀取影音…</span>`); $$('.dlg-foot .btn', dlg).forEach(b => { b.disabled = true; });
    LIB.timers.rc = setTimeout(() => { S.set.pad = p; dlg.close(); toast(`已重切 ${n.lines.length} 句原聲（前後各留 ${p} 毫秒）`, { icon: 'speaker' }); }, RM ? 50 : 1200);
  },
  'nbs-preview': () => {
    NS.busy = NS.origFile ? '正在比對原文字幕…' : '正在對齊翻譯字幕…'; nbsRender();
    LIB.timers.ns = setTimeout(() => { NS.busy = ''; NS.view = 'preview'; NS.pvKind = NS.origFile ? 'orig' : 'tr'; NS.pvFilter = false; nbsRender('#nbsPvT'); }, RM ? 30 : 700);
  },
  'nbs-pvk': el => { NS.pvKind = el.dataset.v; NS.pvFilter = false; nbsRender(); },
  'nbs-back': () => { NS.view = 'form'; nbsRender('[data-action="nbs-preview"]'); },
  'nbs-apply': () => {
    const n = nbOf(NS.id); const kinds = [NS.origFile && 'orig', NS.trFile && 'tr'].filter(Boolean); if (!kinds.length) return;
    NS.busy = '正在匯入字幕…'; nbsRender();
    LIB.timers.ns = setTimeout(() => {
      const cs = kinds.flatMap(k => nsRows(n, k)), upd = cs.filter(r => ['新增譯文', '更新譯文', '新增台詞'].includes(r.res)).length, chk = cs.filter(r => r.res === '待核對').length;
      if (NS.origFile) NS.origName = NS.origFile.name; if (NS.trFile) NS.trName = NS.trFile.name;
      NS.origFile = NS.trFile = null; NS.origOff = NS.trOff = 0; NS.busy = ''; NS.view = 'form'; NS.tab = 'media'; S.nbsTab = 'media';
      NS.status = `已匯入字幕。更新 ${upd} 句，${chk} 句待核對。`; nbsRender('[data-action="nbs-pick"][data-k="orig"]'); toast('已匯入字幕', { icon: 'file' });
    }, RM ? 30 : 900);
  },
  'nbs-manual': () => { const id = NS.id; nsLeave(() => { S.subF = { q: '', pending: true }; if (S.view === 'notebook' && S.nbId === id) { S.tab = 'subs'; render(); } else go('notebook', { nbId: id, tab: 'subs' }); toast('已切到字幕編輯，只顯示待審閱的台詞', { icon: 'edit' }); }); },
  'nbs-ai': () => { nsLeave(() => { if (ACT['ai-translate']) ACT['ai-translate'](); else toast('會先顯示預估用量，確認後才送出', { icon: 'sparkle' }); }); }
});
Object.assign(INP, {
  nbs: el => {
    NS.f[el.dataset.k] = el.value;
    if (el.dataset.k === 'title') { el.removeAttribute('aria-invalid'); const e = $('#nbsNameErr'); if (e) e.hidden = true; }
    nsHints();
  },
  'nbs-off': el => { NS[el.dataset.k] = parseInt(el.value, 10) || 0; },
  'rc-pad': el => { el.removeAttribute('aria-invalid'); const e = $('#rcErr'); if (e) e.hidden = true; }
});
function nsHints() {
  const n = nbOf(NS.id), g = GROUPS.find(x => x.id === n.group), f = NS.f;
  const a = $('#nbsLangNote'); if (a) a.hidden = !(f.src !== NS.f0.src || f.tr !== NS.f0.tr);
  const m = $('#nbsMoveNote'); if (m) m.hidden = !(g && f.kind !== g.kind);
}
Object.assign(CHG, {
  nbs: el => { NS.f[el.dataset.k] = el.value; nsHints(); },
  'nbs-only': el => { NS.onlyEmpty = el.checked; },
  'nbs-pvf': el => { NS.pvFilter = el.checked; nbsRender('#nbsPvF'); },
  'nbs-file': el => {
    const f = el.files && el.files[0]; if (!f) return; const k = el.dataset.k; el.value = '';
    if (k === 'video') { NS.vState = 'ok'; NS.vName = f.name; nbOf(NS.id).video = f.name; NS.status = `已連結「${f.name}」。`; nbsRender('[data-action="nbs-vid"]'); toast(`已重新連結「${f.name}」`, { icon: 'link' }); return; }
    NS[k + 'File'] = { name: f.name }; NS.status = ''; nbsRender(`#nbsOrigOff`.replace('Orig', k === 'orig' ? 'Orig' : 'Tr'));
  }
});
/* --- end:library --- */

/* --- ext:notebook --- */
// 共用（其他區會呼叫，簽名不可改）：
// modelPickerHTML(id) → AI 模型選擇器的 HTML（供應商＋模型，摘要「使用：…」或「尚未設定 AI 供應商」）
// startJob({ label, total, onStep(i), onDone, onCancel }) → 顯示全域背景工作進度（對應程式底部狀態列＋取消處理）
// startJob 另外接受選用的 onBatchDone(i)（第 i 批完成時呼叫）；onStep(i) 在第 i 批開始時呼叫，可回傳一段說明文字（例如「台詞 1–12」）顯示在狀態列。
P.expand = '<path d="M15 3h6v6M9 21H3v-6M21 3l-7 7M3 21l7-7"/>';
P.trim = '<path d="M5 4v16M19 4v16"/><path d="M9 12h6M9 12l2-2M9 12l2 2M15 12l-2-2M15 12l-2 2"/>';
P.alert = '<path d="M12 3 2 20h20Z"/><path d="M12 10v4M12 17h.01"/>';

const NBX = {
  pick: {}, mpOpen: null,                                   // 各供應商目前選的模型、哪個選擇器展開
  types: { word: true, phrase: true, sentence: true },     // AI 建議類型
  ai: { mode: 'all', ids: [], est: null, timer: null },
  sel: new Set(), sugSel: new Set(), suggLevel: 'all',     // 字幕多選、AI 建議多選
  running: false, ran: true, added: 0,
  stale: new Set(['c4']), noSrc: new Set(['c7']), suggStale: new Set(['s2']), // 原型示範：來源待核對／無字幕來源
  tr: { mode: 'direct', scope: 'all', fill: false, stage: 'form', results: [], timer: null }
};
S.subSel = NBX.sel; // 字幕多選：與匯出範圍（w-media）共用同一個 Set
const SUGG_EXTRA = [
  { id: 's4', kind: 'phrase', level: 'A2', text: 'Speed it up', meaning: '快一點', usage: '催促對方加快動作。', pattern: 'Speed [something] up', example: 'Can you speed it up a little?', lineId: 10 },
  { id: 's5', kind: 'word', level: 'B1', text: 'admit', meaning: '承認', usage: '承認自己不想說的事實。', pattern: 'admit (that) …', example: 'I have to admit I was wrong.', lineId: 12, headword: 'admit', pos: 'verb', infl: 'admits / admitted / admitting', syn: 'confess, acknowledge', ant: 'deny' },
  { id: 's6', kind: 'sentence', level: 'B1', text: 'Why does he do this?', meaning: '他為什麼要這樣？', usage: '對某人的行為感到不解或不耐。', pattern: 'Why does [someone] do this?', example: 'Why does she always leave the door open?', lineId: 16 },
  { id: 's7', kind: 'phrase', level: 'B1', text: 'destroy the world', meaning: '毀滅世界', usage: '誇張地形容後果嚴重。', pattern: 'destroy the [noun]', example: 'One mistake will not destroy the world.', lineId: 15 },
  { id: 's8', kind: 'word', level: 'C1', text: 'ad-lib', meaning: '即興發揮', usage: '不照劇本、當場自己想台詞。', pattern: 'ad-lib a [noun]', example: 'She ad-libbed the whole speech.', lineId: 30, headword: 'ad-lib', pos: 'verb' }
];
const SUGG_POOL = [...SUGG_SEED, ...SUGG_EXTRA];
if (!S.sugg.some(s => s.id === 's4')) S.sugg.push({ ...SUGG_EXTRA[0] }); // 這張已有對應學習卡 → 示範「已建立學習卡」

const focusLater = sel => requestAnimationFrame(() => requestAnimationFrame(() => { const f = $(sel); if (f) f.focus(); }));
const aiProfiles = () => PROFILES.filter(p => p.saved !== false);   // 設定頁尚未儲存的草稿不列入
const aiProf = () => aiProfiles().find(p => p.id === S.ai.active) || aiProfiles()[0];
const aiReady = () => !!(S.ai.enabled && S.ai.active && aiProf());
const aiPName = p => p.name || p.provider;
const aiModel = p => NBX.pick[p.id] || p.model;
const AI_MODELS = { Gemini: ['gemini-2.5-flash', 'gemini-2.5-pro', 'gemini-2.0-flash'], Ollama: ['llama3.1:8b', 'qwen2.5:7b'] };
const aiModelsOf = p => { const b = p.models && p.models.length ? p.models : (AI_MODELS[p.provider] || [p.model]); return !p.model || b.includes(p.model) ? b : [p.model, ...b]; };
const selLines = (n = curNB()) => n.lines.filter(l => NBX.sel.has(l.id));
const subVisible = n => { const q = S.subF.q.trim().toLowerCase(); return n.lines.filter(l => (!S.subF.pending || l.pending) && (!q || (l.o + ' ' + l.tr).toLowerCase().includes(q))); };
const suggMade = (s, n) => n.cards.some(c => normWord(c.text) === normWord(s.text));
const suggVisible = () => S.sugg.filter(s => NBX.suggLevel === 'all' || s.level === NBX.suggLevel);
dlg.addEventListener('close', () => { clearTimeout(NBX.ai.timer); clearInterval(NBX.tr.timer); NBX.mpOpen = null; });

/* ---- 共用：AI 模型選擇器（行內展開，可放在 #dlg 內） ---- */
function modelPickerHTML(id = 'mp') {
  if (!aiReady()) return `<div class="nbx-mp" data-mp="${id}"><p class="inline-msg err" role="status">${icon('alert')}<span>尚未設定 AI 供應商。${aiProfiles().length ? 'AI 分析目前已停用。' : ''}<button type="button" class="nbx-link" data-action="mp-settings">到「設定 → AI 供應商」${aiProfiles().length ? '啟用' : '新增'}</button></span></p></div>`;
  const p = aiProf(), m = aiModel(p), open = NBX.mpOpen === id;
  return `<div class="nbx-mp" data-mp="${id}">
    <button type="button" class="btn btn-sm nbx-mp-chip" data-action="mp-toggle" data-id="${id}" aria-expanded="${open}" aria-controls="mp-${id}-panel">${icon('sparkle')}<span class="od-truncate">使用：${esc(aiPName(p))} · <span class="mono">${esc(m)}</span></span>${icon('chevDown')}</button>
    <div class="nbx-mp-panel" id="mp-${id}-panel" ${open ? '' : 'hidden'}>
      <div class="form-grid">
        <div class="field"><label for="mp-${id}-prov">供應商</label><select class="select" id="mp-${id}-prov" data-change="mp-prov" data-id="${id}">${aiProfiles().map(x => `<option value="${x.id}" ${x.id === p.id ? 'selected' : ''}>${esc(aiPName(x))}（${esc(x.provider)}）</option>`).join('')}</select></div>
        <div class="field"><label for="mp-${id}-model">模型</label><select class="select" id="mp-${id}-model" data-change="mp-model" data-id="${id}">${aiModelsOf(p).map(x => `<option ${x === m ? 'selected' : ''}>${esc(x)}</option>`).join('')}</select></div>
      </div>
      <p class="help">只影響這次分析。要新增或修改供應商，請到<button type="button" class="nbx-link" data-action="mp-settings">設定 → AI 供應商</button>。</p>
    </div></div>`;
}
function mpRefresh(id, focusSel) { const w = $(`.nbx-mp[data-mp="${id}"]`); if (!w) return; w.outerHTML = modelPickerHTML(id); if (focusSel) { const f = $(focusSel); if (f) f.focus(); } }

/* ---- 共用：背景工作進度（對應程式底部狀態列＋取消處理） ---- */
let jobCur = null;
function jobBarEl() {
  let b = $('#jobbar');
  if (!b) { b = document.createElement('div'); b.id = 'jobbar'; b.className = 'nbx-job'; b.hidden = true; b.setAttribute('role', 'region'); b.setAttribute('aria-label', '背景工作'); document.body.append(b); window.addEventListener('resize', jobMeasure); }
  return b;
}
function jobMeasure() { const b = $('#jobbar'); document.documentElement.style.setProperty('--job-h', b && !b.hidden ? b.offsetHeight + 'px' : '0px'); }
function jobHide() { const b = $('#jobbar'); if (b) b.hidden = true; document.body.classList.remove('has-job'); jobMeasure(); }
function startJob({ label, total = 1, onStep, onDone, onCancel, onBatchDone } = {}) {
  if (jobCur) { toast('已有處理正在進行。要開始新的處理，請先在畫面底部按「取消處理」。', { icon: 'info' }); return false; }
  const bar = jobBarEl(), T = Math.max(1, total | 0), job = jobCur = { timer: null, onCancel };
  bar.innerHTML = `${icon('loader', 'nbx-spin')}<span class="nbx-job-text" aria-live="polite"><b class="od-truncate">${esc(label || '處理中…')}</b><span class="muted nbx-job-detail" id="jobDetail"></span></span><span class="nbx-job-count num" id="jobCount"></span><div class="progress nbx-job-prog" id="jobProg" role="progressbar" aria-label="處理進度" aria-valuemin="0" aria-valuemax="100" aria-valuenow="0"><i style="transform:scaleX(0)"></i></div><button type="button" class="btn btn-sm" data-action="job-cancel">取消處理</button>`;
  bar.hidden = false; document.body.classList.add('has-job'); jobMeasure();
  const prog = f => { const p = $('#jobProg'); if (!p) return; p.setAttribute('aria-valuenow', String(Math.round(f * 100))); p.firstElementChild.style.transform = `scaleX(${f})`; };
  const begin = i => {
    const d = onStep ? onStep(i) : '';
    const c = $('#jobCount'), t = $('#jobDetail'); if (c) c.textContent = `第 ${i}/${T} 批`; if (t) t.textContent = d ? ' · ' + d : '';
    prog((i - 1) / T);
    job.timer = setTimeout(() => { if (onBatchDone) onBatchDone(i); prog(i / T); if (i >= T) { jobCur = null; jobHide(); if (onDone) onDone(); } else begin(i + 1); }, RM ? 120 : 1100);
  };
  begin(1);
  return true;
}

/* ---- AI 建議：對話框（產生 AI 建議／批次分析／分析這句） ---- */
function aiEstimateData() {
  const n = curNB(), N = NBX.ai.mode === 'lines' ? selIds().length : n.lines.length, B = Math.max(1, Math.ceil(N / 12));
  const k = Object.values(NBX.types).filter(Boolean).length;
  return { N, B, ctx: Math.min(N, B * 4), tok: N * 70 + 600 + k * 100 };
}
const selIds = () => NBX.ai.ids.filter(id => curNB().lines.some(l => l.id === id));
function aiScopeText(n) {
  if (NBX.ai.mode !== 'lines') return `分析《${esc(n.title)}》的全部 ${n.lines.length} 句台詞，挑出值得學的單字、片語與句子。`;
  const ids = selIds(); const l = n.lines.find(x => x.id === ids[0]);
  return ids.length === 1 && l ? `分析這一句台詞：「${esc(l.o)}」` : `分析已選的 ${ids.length} 句台詞。`;
}
function openAiDialog(opt = {}) {
  const n = curNB(); NBX.mpOpen = null;
  NBX.ai = { mode: opt.ids && opt.ids.length ? 'lines' : 'all', ids: opt.ids || [], est: null, timer: null };
  openDialog({
    title: '產生 AI 建議',
    body: `<p class="muted">${aiScopeText(n)}採用後才會成為正式學習卡。</p>
      <div class="field"><span class="label">AI 模型</span>${modelPickerHTML('ai')}</div>
      <fieldset class="nbx-fs" id="aiTypes" aria-describedby="aiTypeErr"><legend class="label">AI 建議類型</legend>
        <div class="od-cluster" style="--od-gap:20px">${Object.entries(KIND).map(([k, l]) => `<label class="check"><input type="checkbox" data-change="ai-type" value="${k}" ${NBX.types[k] ? 'checked' : ''}><span>${l}</span></label>`).join('')}</div>
        <p class="help nbx-err" id="aiTypeErr" role="alert" hidden>${icon('alert')}請至少選擇一種 AI 建議類型。</p></fieldset>
      <div class="answer-box" id="aiEst" aria-live="polite" aria-label="本次分析估算"></div>
      <p class="help">${icon('info')} 將傳送字幕原文、翻譯與相鄰上下文給你選的 AI 供應商。影片、錄音、收藏與學習紀錄不會送出。</p>
      <p class="inline-msg err" id="aiErr" role="alert" ${aiReady() ? 'hidden' : ''}>${aiReady() ? '' : `${icon('alert')}<span>請先到設定新增 AI 設定，才能產生 AI 建議。<button type="button" class="nbx-link" data-action="mp-settings">前往設定</button></span>`}</p>`,
    foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" id="aiGo" data-action="ai-go" disabled>${icon('sparkle')}產生 AI 建議</button>`
  });
  aiEstimate();
  focusLater('#dlg .nbx-mp-chip, #dlg #aiTypes input');
}
function aiEstimate() {
  const box = $('#aiEst'); if (!box) return;
  clearTimeout(NBX.ai.timer); NBX.ai.est = null; aiGoSync();
  box.innerHTML = `<div class="od-row">${icon('loader', 'nbx-spin')}<span>正在估算批次與輸入 token…</span></div>`;
  NBX.ai.timer = setTimeout(() => {
    const e = NBX.ai.est = aiEstimateData();
    box.innerHTML = `<div class="od-row"><span class="od-fill muted">分析範圍</span><b class="num">${e.N} 句字幕 · 共 ${e.B} 批</b></div><div class="od-row"><span class="od-fill muted">預計送出</span><b class="num">${e.N} 句台詞＋${e.ctx} 句相鄰上下文</b></div><div class="od-row"><span class="od-fill muted">預估輸入</span><b class="num">約 ${e.tok.toLocaleString()} tokens</b></div>`;
    aiGoSync();
  }, RM ? 30 : 700);
}
function aiGoSync() { const b = $('#aiGo'); if (b) b.disabled = !(NBX.ai.est && aiReady()); }
function runAiJob() {
  const n = curNB(), types = { ...NBX.types };
  const lines = NBX.ai.mode === 'lines' ? n.lines.filter(l => selIds().includes(l.id)) : n.lines.slice();
  if (jobCur) { toast('已有處理正在進行，請先等它完成或取消。', { icon: 'info' }); return; }
  const batches = []; for (let i = 0; i < lines.length; i += 12) batches.push(lines.slice(i, i + 12));
  const nth = l => n.lines.indexOf(l) + 1;
  NBX.running = true; NBX.added = 0;
  if (S.view === 'notebook' && n.id === 'tos') { S.tab = 'ai'; S.mobileDetail = false; }
  if (S.view === 'notebook') render();
  const label = NBX.ai.mode === 'lines' ? `AI 建議：${lines.length === 1 ? '分析這句' : `分析已選 ${lines.length} 句`}` : `AI 建議：${n.title}`;
  startJob({
    label, total: batches.length,
    onStep: i => { const b = batches[i - 1]; return `台詞 ${nth(b[0])}–${nth(b[b.length - 1])}`; },
    onBatchDone: i => {
      const ids = new Set(batches[i - 1].map(l => l.id));
      const add = SUGG_POOL.filter(s => ids.has(s.lineId) && types[s.kind] && !S.sugg.some(x => x.id === s.id));
      add.forEach(s => S.sugg.push({ ...s })); NBX.added += add.length;
      if (add.length && S.view === 'notebook' && S.tab === 'ai') render();
    },
    onDone: () => {
      NBX.running = false; NBX.ran = true; if (S.view === 'notebook') render();
      const onAi = S.view === 'notebook' && S.tab === 'ai';
      toast(NBX.added ? `AI 建議了 ${NBX.added} 張學習卡` : '這次分析沒有產生新的建議', Object.assign({ icon: 'sparkle' }, NBX.added && !onAi ? { label: '查看', action: () => { S.stack = [{ view: 'library' }]; Object.assign(S, { view: 'notebook', nbId: 'tos', tab: 'ai' }); render(true); } } : {}));
    },
    onCancel: () => { NBX.running = false; if (S.view === 'notebook') render(); toast('已取消處理，已產生的建議會保留。', { icon: 'info' }); }
  });
}

/* ---- AI 建議分頁 ---- */
function aiTabHTML(n) {
  const none = !S.sugg.length, dis = !S.ai.enabled;
  if (none) {
    const k = NBX.running ? 'waiting' : dis ? 'disabled' : !NBX.ran ? 'never' : 'none';
    const T = { waiting: ['AI 正在分析字幕', '等候第一批建議。進度與「取消處理」在畫面底部。', 'loader'], disabled: ['AI 分析已停用', '到「AI 設定」啟用分析供應商，才能產生 AI 建議。', 'alert'], never: ['還沒有 AI 建議', '按「產生 AI 建議」開始分析字幕。', 'sparkle'], none: ['這次沒有新的建議', '這次分析沒有產生建議。可以換個建議類型或模型再試一次。', 'info'] }[k];
    const act = k === 'waiting' ? '' : k === 'disabled' ? `<button type="button" class="btn btn-primary" data-action="mp-settings">${icon('gear')}前往 AI 設定</button>` : `<button type="button" class="btn btn-primary" data-action="ai-suggest">${icon('sparkle')}產生 AI 建議</button>`;
    return `<div class="empty nbx-aiempty" data-state="${k}">${icon(T[2], k === 'waiting' ? 'nbx-spin' : '')}<h3>${T[0]}</h3><p id="aiHint" role="status">${T[1]}</p>${act}</div>`;
  }
  const list = suggVisible(), staleN = S.sugg.filter(s => NBX.suggStale.has(s.id)).length;
  const hint = NBX.running ? 'AI 正在分析，新的建議會陸續出現在這裡。' : `AI 從 ${n.lines.length} 句台詞中建議了 ${S.sugg.length} 張學習卡，採用後才會成為正式內容。`;
  const sel = [...NBX.sugSel].filter(id => S.sugg.some(s => s.id === id));
  const vis = list.filter(s => !suggMade(s, n)), allOn = vis.length > 0 && vis.every(s => NBX.sugSel.has(s.id));
  return `<div class="page-scroll" style="padding-top:16px;height:100%"><div class="center-col" style="max-width:880px">
    <div class="od-row nbx-aihead"><p class="muted od-fill" id="aiHint" role="status">${NBX.running ? icon('loader', 'nbx-spin') + ' ' : ''}${hint}</p><button type="button" class="btn" data-action="ai-suggest" ${NBX.running ? 'disabled' : ''}>${icon('sparkle')}產生 AI 建議</button></div>
    ${staleN ? `<p class="inline-msg nbx-warn">${icon('alert')}部分來源字幕已變更，有 ${staleN} 張建議的來源台詞可能和建議當時不同。採用前請先核對。</p>` : ''}
    ${dis ? `<p class="inline-msg nbx-warn">${icon('alert')}<span>AI 分析目前已停用，已有的建議仍可採用。到「AI 設定」啟用分析供應商後，才能產生新的建議。<button type="button" class="nbx-link" data-action="mp-settings">前往 AI 設定</button></span></p>` : ''}
    <div class="od-row nbx-aibar"><label class="check"><input type="checkbox" id="sgAll" data-change="sugg-all-chk" ${allOn ? 'checked' : ''} ${vis.length ? '' : 'disabled'}><span>全選</span></label>
      <select class="select" style="height:30px;width:auto" aria-label="CEFR 程度" data-change="sugg-level"><option value="all">所有程度</option>${LEVELS.map(l => `<option ${NBX.suggLevel === l ? 'selected' : ''}>${l}</option>`).join('')}</select>
      <span class="faint num" id="sgCount" role="status">顯示 ${list.length}/${S.sugg.length} 張</span><span class="od-fill"></span>
      <button type="button" class="btn btn-primary btn-sm" id="sgBatch" data-action="sugg-batch" ${sel.length ? '' : 'disabled'}>${icon('check')}批次採用${sel.length ? `（${sel.length}）` : ''}</button></div>
    ${list.length ? list.map(s => suggRow(s, n)).join('') : `<div class="empty" style="padding:32px 8px">${icon('filter')}<h3>這個程度沒有建議</h3><button type="button" class="btn btn-sm" data-action="sugg-level-clear">顯示所有程度</button></div>`}
  </div></div>`;
}
function suggRow(s, n) {
  const l = n.lines.find(x => x.id === s.lineId), made = suggMade(s, n), stale = NBX.suggStale.has(s.id);
  return `<div class="sugg nbx-sg" data-sid="${s.id}">
    <label class="nbx-sgchk"><input type="checkbox" data-change="sugg-chk" data-id="${s.id}" ${NBX.sugSel.has(s.id) ? 'checked' : ''} ${made ? 'disabled' : ''} aria-label="選取建議：${esc(s.text)}"></label>
    <div class="od-stack" style="--od-gap:4px"><span class="tag">${KIND[s.kind]}</span><span class="tag lvl">${s.level}</span></div>
    <div class="od-field" style="--od-gap:4px"><span class="o">${esc(s.text)}${s.pos && POS[s.pos] ? `<span class="tag pos">${POS[s.pos]}</span>` : ''}${made ? '<span class="tag ok">已建立學習卡</span>' : ''}${stale ? '<span class="tag warn">來源待核對</span>' : ''}</span><span>${esc(s.meaning)}</span>${l ? `<span class="faint" style="font-size:12px">來源 <span class="mono">${fmt(l.s)}</span> · ${esc(l.o)}${stale ? '（原句已變更）' : ''}</span>` : ''}</div>
    <div class="acts">${ib('sugg-range', 'trim', '調整音檔範圍', s.id)}<button type="button" class="btn btn-ghost btn-sm" data-action="sugg-skip" data-id="${s.id}">忽略</button><button type="button" class="btn btn-sm" data-action="sugg-edit" data-id="${s.id}" ${made ? 'disabled' : ''}>編輯後加入</button><button type="button" class="btn btn-primary btn-sm" data-action="sugg-add" data-id="${s.id}" ${made ? 'disabled' : ''}>${icon('plus')}快速加入</button></div>
  </div>`;
}
function suggSync() {
  const n = curNB(), sel = [...NBX.sugSel].filter(id => S.sugg.some(s => s.id === id)), b = $('#sgBatch'), all = $('#sgAll');
  if (b) { b.disabled = !sel.length; b.innerHTML = `${icon('check')}批次採用${sel.length ? `（${sel.length}）` : ''}`; }
  if (all) { const vis = suggVisible().filter(s => !suggMade(s, n)); all.checked = vis.length > 0 && vis.every(s => NBX.sugSel.has(s.id)); all.indeterminate = !all.checked && vis.some(s => NBX.sugSel.has(s.id)); }
}
function suggCard(s) {
  const n = nbOf('tos'), l = n.lines.find(x => x.id === s.lineId);
  const c = { id: newId('c'), nb: 'tos', lineId: s.lineId, kind: s.kind, level: s.level, text: s.text, meaning: s.meaning, usage: s.usage, pattern: s.pattern, example: s.example, ...vocabOf(s), clipS: l ? l.s : 0, clipE: l ? l.e : 0 };
  n.cards.unshift(c); return c;
}
function suggUndo(items, cards) { return () => { const n = nbOf('tos'); cards.forEach(c => { const i = n.cards.indexOf(c); if (i >= 0) n.cards.splice(i, 1); }); items.forEach(([i, s]) => { if (!S.sugg.includes(s)) S.sugg.splice(Math.min(i, S.sugg.length), 0, s); }); render(); }; }

/* ---- 字幕編輯：篩選、多選列、對齊翻譯 ---- */
function subFilterHTML(pend) {
  const act = S.subF.pending;
  return `<div class="pop-wrap"><button type="button" class="btn btn-sm" id="subFilterBtn" data-action="pop" aria-haspopup="true" aria-expanded="false" aria-controls="p-subf">${icon('filter')}篩選${act ? '<span class="tag">1</span>' : ''}</button>
    <div class="pop left menu keep-open" id="p-subf" hidden style="min-width:230px"><div class="pop-title">篩選台詞</div>
      <label class="check nbx-pf"><input type="checkbox" data-change="sub-pend" ${act ? 'checked' : ''}><span>只顯示待審閱<span class="faint num"> · ${pend} 句</span></span></label><hr>
      <button type="button" role="menuitem" id="subClearBtn" data-action="sub-clear" ${act || S.subF.q ? '' : 'disabled'}>清除篩選</button></div></div>`;
}
function subSelBarHTML(n) {
  const k = selLines(n).length;
  return `<div class="nbx-selbar" id="subSelBar" ${k ? '' : 'hidden'}><span class="nbx-selcount num" role="status" aria-live="polite">已選 ${k} 句</span><span class="od-fill"></span>
    <button type="button" class="btn btn-sm" data-action="sub-batch-confirm">${icon('check')}批次確認</button><button type="button" class="btn btn-sm" data-action="ai-suggest-sel">${icon('sparkle')}批次分析</button><button type="button" class="btn btn-sm" data-action="save-as-nb">${icon('book')}另存為新筆記本…</button>${ib('sub-selclear', 'x', '取消選取')}</div>`;
}
function subSelSync() { const b = $('#subSelBar'); if (b) b.outerHTML = subSelBarHTML(curNB()); }
function alignPopHTML(n, l) {
  const i = n.lines.indexOf(l), src = n.lines.slice(Math.max(0, i - 1), i + 2), cand = n.lines.slice(Math.max(0, i - 1), i + 3).filter(x => x.tr);
  const msg = l.tr ? '翻譯字幕在這句附近多出幾行，已先勾選目前的譯文。若這句的翻譯被拆成多行，請一併勾選。' : '這一句沒有對上的翻譯。請從下方勾選對應的翻譯行。';
  return `<div class="pop-wrap"><button type="button" class="btn btn-sm" data-action="pop" aria-haspopup="true" aria-expanded="false" aria-controls="p-align">${icon('link')}對齊翻譯${icon('chevDown')}</button>
    <div class="pop keep-open nbx-align" id="p-align" hidden role="group" aria-label="對齊翻譯">
      <p class="inline-msg" role="status">${icon('info')}<span>${msg}</span></p>
      <div class="pop-title">來源字幕（對照用）</div>
      <ul class="nbx-ref">${src.map(x => `<li ${x === l ? 'aria-current="true"' : ''}><span class="mono">${fmt(x.s)}</span><span>${esc(x.o)}</span></li>`).join('')}</ul>
      <div class="pop-title" id="alignTrT">翻譯字幕（勾選一行或多行）</div>
      <div class="nbx-checks" role="group" aria-labelledby="alignTrT">${cand.map(x => `<label class="check"><input type="checkbox" name="alignTr" value="${x.id}" data-change="align-chk" ${x === l ? 'checked' : ''}><span><span class="mono faint">${fmt(x.s)}</span> ${esc(x.tr)}</span></label>`).join('') || '<p class="help">附近沒有可選的翻譯行。</p>'}</div>
      <div class="od-row nbx-align-foot"><span class="help od-fill" id="alignCount" role="status" aria-live="polite">已勾選 ${l.tr ? 1 : 0} 行</span><button type="button" class="btn btn-primary btn-sm" id="alignApply" data-action="align-apply" data-id="${l.id}" ${l.tr ? '' : 'disabled'}>套用勾選翻譯並確認</button></div>
    </div></div>`;
}

/* ---- AI 整理翻譯字幕 ---- */
const TR_KNOWN = { 9: { t: '好的，它們來了。還剩兩分鐘！' }, 14: { t: '...而且還是個混蛋。', manual: '含有俚語「dick」，AI 對語氣沒把握，請人工確認。' } };
function trTargets(n) {
  const pend = n.lines.filter(l => l.pending);
  return NBX.tr.scope === 'sel' ? pend.filter(l => NBX.sel.has(l.id)) : pend;
}
function trFormHTML(n) {
  const pend = n.lines.filter(l => l.pending), selP = pend.filter(l => NBX.sel.has(l.id)).length, t = NBX.tr;
  return `<p class="muted">AI 會翻譯或重新對齊待審閱的台詞，先產生預覽；你確認後才會套用，套用後仍可復原。</p>
    <div class="field"><span class="label">AI 模型</span>${modelPickerHTML('tr')}</div>
    <div class="form-grid">
      <div class="field"><label for="trMode">翻譯模式</label><select class="select" id="trMode" data-change="tr-mode"><option value="direct" ${t.mode === 'direct' ? 'selected' : ''}>直接翻譯待審閱或缺譯台詞</option><option value="realign" ${t.mode === 'realign' ? 'selected' : ''}>重新對齊既有譯文</option></select></div>
      <div class="field"><label for="trScope">字幕範圍</label><select class="select" id="trScope" data-change="tr-scope"><option value="all">全部待審閱台詞（${pend.length} 句）</option><option value="sel" ${t.scope === 'sel' ? 'selected' : ''} ${selP ? '' : 'disabled'}>選取的待審閱台詞（${selP} 筆）</option></select></div>
    </div>
    <label class="check"><input type="checkbox" id="trFill" data-change="tr-fill" ${t.mode === 'realign' ? '' : 'disabled'} ${t.fill ? 'checked' : ''}><span>補譯缺漏內容<span class="help" style="display:block">只在「重新對齊既有譯文」可用：對不上的台詞會一併翻譯。</span></span></label>
    <p class="help">${icon('info')} 將傳送待處理台詞的原文、既有譯文與相鄰上下文給你選的 AI 供應商；影片與學習紀錄不會送出。</p>
    <p class="inline-msg err" id="trErr" role="alert" ${aiReady() ? 'hidden' : ''}>${aiReady() ? '' : `${icon('alert')}<span>請先到設定新增 AI 設定，才能整理翻譯。<button type="button" class="nbx-link" data-action="mp-settings">前往設定</button></span>`}</p>`;
}
const trFootForm = () => `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="tr-run" ${aiReady() ? '' : 'disabled'}>${icon('sparkle')}產生預覽</button>`;
function openTranslateDlg() {
  const n = curNB(); NBX.mpOpen = null;
  NBX.tr = { mode: 'direct', scope: NBX.sel.size && n.lines.some(l => l.pending && NBX.sel.has(l.id)) ? 'sel' : 'all', fill: false, stage: 'form', results: [], timer: null };
  if (!n.lines.some(l => l.pending)) { openDialog({ title: 'AI 整理翻譯字幕', wide: true, body: `<div class="empty" style="padding:24px 0">${icon('check')}<h3>目前沒有待審閱的台詞。</h3><p>AI 整理翻譯只處理待審閱的台詞。字幕有新的變更或匯入後，再回來整理。</p></div>`, foot: `<button type="button" class="btn btn-primary" data-action="dlg-close">關閉</button>` }); return; }
  openDialog({ title: 'AI 整理翻譯字幕', wide: true, body: trFormHTML(n), foot: trFootForm() });
  focusLater('#dlg .nbx-mp-chip, #dlg #trMode');
}
function trResultHTML() {
  const r = NBX.tr.results, ok = r.filter(x => !x.manual).length, man = r.length - ok, n = curNB();
  return `<p role="status" class="nbx-trsum"><b>預覽完成。</b>共 ${r.length} 句：${ok} 句有 AI 翻譯，${man} 句需人工確認。確認後按「套用建議」；需人工確認的台詞不會被改動，仍保留待審閱。</p>
    <ul class="nbx-res" aria-label="翻譯預覽">${r.map(x => { const l = n.lines.find(y => y.id === x.id); return `<li class="${x.manual ? 'is-manual' : ''}"><div class="od-row" style="flex-wrap:wrap"><b class="mono">第 ${n.lines.indexOf(l) + 1} 句 · ${fmt(l.s)}</b><span class="tag ${x.manual ? 'warn' : 'ok'}">${x.manual ? '需人工確認' : 'AI 翻譯'}</span></div><div class="nbx-o">${esc(l.o)}</div>${l.tr ? `<div class="nbx-old">${esc(l.tr)}</div>` : ''}<div class="nbx-new">${esc(x.t)}</div>${x.manual ? `<p class="help">${icon('alert')} ${esc(x.manual)}</p>` : ''}</li>`; }).join('')}</ul>`;
}
function trSimulate() {
  const n = curNB(), ts = trTargets(n), body = dlg.querySelector('.dlg-body'), foot = dlg.querySelector('.dlg-foot'), T = ts.length;
  NBX.tr.stage = 'run'; let i = 0;
  const draw = txt => { body.innerHTML = `<div class="nbx-trrun" role="status" aria-live="polite"><p>${icon('loader', 'nbx-spin')} ${txt}</p><div class="progress" role="progressbar" aria-label="翻譯進度" aria-valuemin="0" aria-valuemax="${T}" aria-valuenow="${Math.min(i, T)}"><i style="transform:scaleX(${T ? Math.min(i, T) / T : 0})"></i></div></div>`; };
  foot.innerHTML = `<button type="button" class="btn" data-action="tr-cancel">取消處理</button>`;
  draw(`正在翻譯台詞（${Math.min(i + 1, T)}／${T}）…`);
  const f = foot.querySelector('button'); if (f) f.focus();
  NBX.tr.timer = setInterval(() => {
    i++;
    if (i < T) { draw(`正在翻譯台詞（${i + 1}／${T}）…`); return; }
    clearInterval(NBX.tr.timer);
    draw('正在檢查翻譯…');
    NBX.tr.timer = setTimeout(() => {
      NBX.tr.results = ts.map((l, k) => { const kn = TR_KNOWN[l.id]; return kn ? { id: l.id, t: kn.t, manual: kn.manual || '' } : { id: l.id, t: l.tr || '（AI 翻譯）', manual: k % 2 ? 'AI 回覆的行數與原文不符，請手動確認。' : '' }; });
      NBX.tr.stage = 'result';
      body.innerHTML = trResultHTML();
      const okN = NBX.tr.results.filter(x => !x.manual).length;
      foot.innerHTML = `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="tr-apply" ${okN ? '' : 'disabled'}>${icon('check')}套用建議</button>`;
      const b = foot.querySelector('.btn-primary'); if (b) b.focus();
    }, RM ? 20 : 600);
  }, RM ? 40 : 700);
}

/* ---- 另存為新筆記本… ---- */
function openSaveNb() {
  const n = curNB(), ls = selLines(n), k = ls.length;
  openDialog({
    title: '另存為新筆記本',
    body: k ? `<p class="muted">把已選的台詞（含譯文）複製成一本新的筆記本；目前的筆記本不會改變。</p>
      <div class="field"><label for="svName">筆記本名稱<span class="req" aria-hidden="true">*</span></label><input class="input" id="svName" value="${esc(n.title)}・片段" aria-describedby="svNameErr" required><p class="help" id="svNameErr" role="alert" style="color:var(--danger)" hidden></p></div>
      <p class="inline-msg" role="status">${icon('check')}已選 <b class="num">${k}</b> 句台詞。學習卡與收藏不會一併複製。</p>`
      : `<div class="field"><label for="svName">筆記本名稱</label><input class="input" id="svName" value="${esc(n.title)}・片段" disabled></div>
      <p class="inline-msg err" role="alert">${icon('alert')}請先選取要複製的台詞。</p><p class="help">關閉後，在字幕清單勾選台詞前面的核取方塊，再回來另存。</p>`,
    foot: `<button type="button" class="btn" data-action="dlg-close">${k ? '取消' : '關閉'}</button><button type="button" class="btn btn-primary" data-action="svnb-go" ${k ? '' : 'disabled'}>${icon('book')}建立筆記本</button>`
  });
}

/* ---- 學習卡詳情輔助 ---- */
function favRefresh(id, on) {
  const c = cardById(id);
  if (S.view === 'notebook') { const d = $('#cardDetail'); if (d && c && S.cardSel === id) d.innerHTML = cardDetail(c); }
  if (dlg.open && c && dlg.querySelector('.detail')) dlg.querySelector('.dlg-body').innerHTML = cardDetail(c, 'pop');
  if (S.view === 'fav') render();
  const star = (dlg.open ? dlg : document).querySelector(`[data-action="fav"][data-id="${id}"]`); if (star) star.focus();
}
function gotoLine(c) {
  const ls = linesOf(c); if (dlg.open) dlg.close();
  S.subF = { q: '', pending: false };
  const p = { nbId: c.nb, tab: 'subs', lineSel: ls[0] ? ls[0].id : S.lineSel };
  if (S.view === 'notebook' && S.nbId === c.nb) { Object.assign(S, p); S.mobileDetail = true; render(true); } else go('notebook', p);
}

Object.assign(ACT, {
  /* 模型選擇器、背景工作 */
  'mp-toggle': el => { const id = el.dataset.id; NBX.mpOpen = NBX.mpOpen === id ? null : id; mpRefresh(id, `[data-action="mp-toggle"][data-id="${id}"]`); },
  'mp-settings': () => { if (dlg.open) dlg.close(); ACT.nav({ dataset: { view: 'settings' } }); const s = $('#sec-ai'); if (s) s.scrollIntoView({ block: 'start' }); },
  'job-cancel': () => { const j = jobCur; if (!j) return; clearTimeout(j.timer); jobCur = null; jobHide(); if (j.onCancel) j.onCancel(); else toast('已取消處理', { icon: 'info' }); const h = $('h1', main); if (h) { h.tabIndex = -1; h.focus({ preventScroll: true }); } },
  /* AI 建議 */
  'ai-suggest': () => openAiDialog(),
  'ai-suggest-sel': () => { const ids = selLines().map(l => l.id); if (!ids.length) { toast('請先勾選要分析的台詞。', { icon: 'info' }); return; } openAiDialog({ ids }); },
  'ai-suggest-line': el => openAiDialog({ ids: [+el.dataset.id] }),
  'ai-go': () => {
    const err = $('#aiErr'), te = $('#aiTypeErr');
    if (!aiReady()) { err.hidden = false; return; }
    if (!Object.values(NBX.types).some(Boolean)) { te.hidden = false; $('#aiTypes').setAttribute('aria-invalid', 'true'); const f = $('#aiTypes input'); if (f) f.focus(); return; }
    if (aiProf().provider === 'Ollama') { err.hidden = false; err.innerHTML = `${icon('alert')}<span>錯誤：連不到 http://localhost:11434，請確認 Ollama 已啟動，或在上方換一個供應商。</span>`; return; }
    dlg.close(); runAiJob();
  },
  'sugg-add': el => {
    const s = S.sugg.find(x => x.id === el.dataset.id); if (!s) return;
    const i = S.sugg.indexOf(s), c = suggCard(s); S.sugg.splice(i, 1); NBX.sugSel.delete(s.id); render();
    toast(`已加入「${s.text}」`, { action: suggUndo([[i, s]], [c]), label: '復原' });
  },
  'sugg-skip': el => { const s = S.sugg.find(x => x.id === el.dataset.id); const i = S.sugg.indexOf(s); S.sugg.splice(i, 1); NBX.sugSel.delete(s.id); render(); toast('已忽略建議', { action: () => { S.sugg.splice(i, 0, s); render(); } }); },
  'sugg-edit': el => { const s = S.sugg.find(x => x.id === el.dataset.id); openCardEditor(null, s, 'tos'); },
  'sugg-batch': () => {
    const n = nbOf('tos'), picks = S.sugg.filter(s => NBX.sugSel.has(s.id) && !suggMade(s, n)); if (!picks.length) return;
    const items = picks.map(s => [S.sugg.indexOf(s), s]).sort((a, b) => a[0] - b[0]), cards = picks.map(suggCard);
    S.sugg = S.sugg.filter(s => !picks.includes(s)); NBX.sugSel.clear(); render();
    const t = $('#tab-ai'); if (t) t.focus();
    toast(`已採用 ${picks.length} 張學習卡`, { action: suggUndo(items, cards), label: '復原' });
  },
  'sugg-range': el => openRangeDialog({ kind: 'sugg', id: el.dataset.id }),
  'sugg-level-clear': () => { NBX.suggLevel = 'all'; render(); },
  /* 字幕編輯 */
  'line-range': el => openRangeDialog({ kind: 'line', id: +el.dataset.id }),
  'sub-selall': () => { const n = curNB(); subVisible(n).forEach(l => NBX.sel.add(l.id)); $('#subList').innerHTML = subRows(n); subSelSync(); toast(`已選取 ${selLines(n).length} 句`, { icon: 'check', ms: 1600 }); },
  'sub-selclear': () => { NBX.sel.clear(); $('#subList').innerHTML = subRows(curNB()); subSelSync(); const f = $('#subList input'); if (f) f.focus(); },
  'sub-batch-confirm': () => {
    const n = curNB(), ls = selLines(n).filter(l => l.pending);
    if (!ls.length) { toast('選取的台詞都已確認過了。', { icon: 'info' }); return; }
    pushHist(); ls.forEach(l => { l.pending = false; }); NBX.sel.clear(); render();
    toast(`已確認 ${ls.length} 句`, { action: () => ACT['sub-undo'](), label: '復原' });
  },
  'align-apply': el => {
    const n = curNB(), l = n.lines.find(x => x.id === +el.dataset.id), picks = $$('#p-align input[name="alignTr"]:checked').map(i => +i.value);
    if (!picks.length) return;
    pushHist(); l.tr = n.lines.filter(x => picks.includes(x.id)).map(x => x.tr).join(''); l.pending = false; render();
    const t = $('#edT'); if (t) t.focus();
    toast('已套用勾選的翻譯，並確認這一句', { icon: 'link', action: () => ACT['sub-undo'](), label: '復原' });
  },
  'ai-translate': () => openTranslateDlg(),
  'tr-run': () => { if (!aiReady()) { $('#trErr').hidden = false; return; } if (!trTargets(curNB()).length) { const e = $('#trErr'); e.innerHTML = `${icon('alert')}<span>這個範圍沒有待審閱的台詞。</span>`; e.hidden = false; return; } trSimulate(); },
  'tr-cancel': () => { clearInterval(NBX.tr.timer); clearTimeout(NBX.tr.timer); NBX.tr.stage = 'form'; dlg.querySelector('.dlg-body').innerHTML = trFormHTML(curNB()); dlg.querySelector('.dlg-foot').innerHTML = trFootForm(); focusLater('#dlg .btn-primary'); toast('已取消處理', { icon: 'info' }); },
  'tr-apply': () => {
    const n = curNB(), r = NBX.tr.results, ok = r.filter(x => !x.manual), man = r.length - ok.length;
    pushHist(); ok.forEach(x => { const l = n.lines.find(y => y.id === x.id); l.tr = x.t; l.pending = false; });
    dlg.close(); NBX.sel.clear(); render();
    toast(`已套用 ${ok.length} 句翻譯${man ? `，${man} 句需人工確認` : ''}`, { action: () => ACT['sub-undo'](), label: '復原' });
  },
  'save-as-nb': () => openSaveNb(),
  'svnb-go': () => {
    const nm = $('#svName'), err = $('#svNameErr'), src = curNB(), ls = selLines(src);
    if (!nm.value.trim()) { err.textContent = '請輸入筆記本名稱。'; err.hidden = false; nm.setAttribute('aria-invalid', 'true'); nm.focus(); return; }
    const nb = { id: newId('n'), title: nm.value.trim(), kind: src.kind, cat: src.cat, dur: '', lines: ls.map((l, i) => ({ ...l, id: i + 1 })), cards: [], src: src.src, tr: src.tr, status: '未開始', opened: Date.now(), color: '#4A3F6B' };
    NB.push(nb); NBX.sel.clear(); dlg.close(); render();
    toast(`已建立「${nb.title}」，共 ${nb.lines.length} 句`, { icon: 'book', label: '前往', action: () => go('notebook', { nbId: nb.id, tab: 'subs', lineSel: 1 }) });
  },
  /* 學習卡詳情 */
  'card-pop': el => { const c = cardById(el.dataset.id); if (!c) return; openDialog({ title: '學習卡預覽', wide: true, body: cardDetail(c, 'pop'), foot: `<button type="button" class="btn btn-primary" data-action="dlg-close">關閉</button>` }); focusLater('#dlg .dlg-foot .btn-primary'); },
  'card-range': el => openRangeDialog({ kind: 'card', id: el.dataset.id }),
  'note-save': el => {
    const id = el.dataset.id, sfx = el.dataset.sfx || '', t = $(`#note-${id}${sfx}`), s = $('#noteSaved' + sfx);
    if (t.value.trim()) S.notes[id] = t.value; else delete S.notes[id];
    if (s) s.textContent = S.notes[id] ? '筆記已儲存。' : '筆記已清除。';
  },
  'back-to-line': el => {
    const c = cardById(el.dataset.id), ls = linesOf(c), msg = $(`#srcMsg-${c.id}${dlg.open ? '-pop' : ''}`);
    if (NBX.stale.has(c.id) || !ls.length) { msg.innerHTML = `${icon('alert')}<span>原句已變更，請回筆記本確認字幕。<button type="button" class="nbx-link" data-action="src-subs" data-id="${c.id}">前往字幕編輯</button></span>`; msg.hidden = false; return; }
    msg.hidden = true; gotoLine(c);
  },
  'src-subs': el => gotoLine(cardById(el.dataset.id))
});
Object.assign(CHG, {
  'mp-prov': el => { S.ai.active = el.value; mpRefresh(el.dataset.id, `#mp-${el.dataset.id}-prov`); aiEstimate(); },
  'mp-model': el => { NBX.pick[aiProf().id] = el.value; mpRefresh(el.dataset.id, `#mp-${el.dataset.id}-model`); },
  'ai-type': el => {
    NBX.types[el.value] = el.checked; const none = !Object.values(NBX.types).some(Boolean), te = $('#aiTypeErr'), fs = $('#aiTypes');
    te.hidden = !none; if (none) fs.setAttribute('aria-invalid', 'true'); else fs.removeAttribute('aria-invalid');
    aiEstimate();
  },
  'sub-pend': el => {
    const n = curNB(); S.subF.pending = el.checked; $('#subList').innerHTML = subRows(n);
    const b = $('#subFilterBtn'); if (b) b.innerHTML = `${icon('filter')}篩選${S.subF.pending ? '<span class="tag">1</span>' : ''}`;
    const c = $('#subClearBtn'); if (c) c.disabled = !(S.subF.pending || S.subF.q);
  },
  'sub-chk': el => { const id = +el.dataset.id; if (el.checked) NBX.sel.add(id); else NBX.sel.delete(id); subSelSync(); },
  'align-chk': () => { const k = $$('#p-align input[name="alignTr"]:checked').length, c = $('#alignCount'), b = $('#alignApply'); if (c) c.textContent = k ? `已勾選 ${k} 行` : '請至少勾選一行翻譯。'; if (b) b.disabled = !k; },
  'sugg-chk': el => { if (el.checked) NBX.sugSel.add(el.dataset.id); else NBX.sugSel.delete(el.dataset.id); suggSync(); },
  'sugg-all-chk': el => { const n = curNB(); suggVisible().filter(s => !suggMade(s, n)).forEach(s => { if (el.checked) NBX.sugSel.add(s.id); else NBX.sugSel.delete(s.id); }); $$('.nbx-sg input[data-change="sugg-chk"]').forEach(i => { if (!i.disabled) i.checked = NBX.sugSel.has(i.dataset.id); }); suggSync(); },
  'sugg-level': el => { NBX.suggLevel = el.value; render(); const s = $('[data-change="sugg-level"]'); if (s) s.focus(); },
  'tr-mode': el => { NBX.tr.mode = el.value; const f = $('#trFill'); f.disabled = el.value !== 'realign'; if (f.disabled) { f.checked = false; NBX.tr.fill = false; } },
  'tr-scope': el => { NBX.tr.scope = el.value; },
  'tr-fill': el => { NBX.tr.fill = el.checked; }
});
/* --- end:notebook --- */

/* --- ext:media --- */
// 共用（其他區會呼叫，簽名不可改）：
// ffmpegGate(next) → 若 FFmpeg 未安裝，先開「FFmpeg 音訊工具」對話框，安裝成功後呼叫 next；已安裝直接 next()
// openTranscribe({ from: 'new'|'video'|'notebook', onAccept(lines) }) → 「產生字幕」對話框
// openRangeDialog({ kind: 'card'|'sugg'|'line', id }) → 「調整音檔範圍」對話框
// ffmpegGate(next, onCancel?) 的第二個參數是選用的（取消時呼叫）。
// 狀態：S.tools.ffmpeg = { s: 'none'|'dl'|'fail'|'ok', p: 0–100, phase: 'dl'|'unzip'|'verify', err }。原型預設「未安裝」，裝過一次後維持已安裝。
S.tools.ffmpeg = { s: 'none', p: 0 };
S.sim = S.sim || {};
const FF_MB = 82, TR_MB = 150;

/* ---- 小工具 ---- */
function medSet(body, foot) { const b = $('.dlg-body', dlg), f = $('.dlg-foot', dlg); if (b) b.innerHTML = body; if (f && foot != null) f.innerHTML = foot; }
function medFocus(sel) { requestAnimationFrame(() => { const e = $(sel, dlg); if (e) e.focus(); }); }
const simVal = (id, def) => S.sim[id] || def;
function simHTML(id, opts) { const cur = simVal(id, opts[0][0]); return `<label class="med-sim"><span>原型情境</span><select class="select" id="${id}" data-change="med-sim" aria-label="原型：模擬結果">${opts.map(([v, l]) => `<option value="${v}" ${v === cur ? 'selected' : ''}>${l}</option>`).join('')}</select></label>`; }
const progHTML = (id, label, p, text) => `<div class="med-prog"><span class="state" id="${id}Txt" aria-live="polite">${text}</span><div class="progress" id="${id}" role="progressbar" aria-label="${label}" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${Math.round(p)}"><i style="transform:scaleX(${p / 100})"></i></div></div>`;
function progSet(id, p, text) { const b = $('#' + id), t = $('#' + id + 'Txt'); if (b) { b.setAttribute('aria-valuenow', Math.round(p)); b.firstElementChild.style.transform = `scaleX(${p / 100})`; } if (t && text != null) t.textContent = text; }
const mb = (p, total) => (total * p / 100).toFixed(1);

/* =========================================================
   FFmpeg 關卡
   ========================================================= */
function ffLabel() { const t = S.tools.ffmpeg; return t.phase === 'unzip' ? '正在解壓縮…' : t.phase === 'verify' ? '正在確認安裝結果…' : `正在下載… ${mb(t.p, FF_MB)} / ${FF_MB} MB（${Math.round(t.p)}%）`; }
function ffCardHTML() {
  const t = S.tools.ffmpeg; let status, btn;
  if (['dl', 'extract', 'verify'].includes(t.s)) { status = progHTML('ffBar', 'FFmpeg 安裝進度', t.p, ffLabel()); btn = '<button type="button" class="btn btn-sm" data-action="ff-cancel">取消安裝</button>'; }
  else if (t.s === 'fail') { status = `<span class="state med-err" role="alert">安裝失敗。${esc(t.err)}</span>`; btn = `<button type="button" class="btn btn-sm btn-primary" data-action="ff-install">${icon('refresh')}重試</button>`; }
  else if (t.s === 'ok') { status = '<span class="status-dot on">已安裝</span>'; btn = ''; }
  else { status = '<span class="state">尚未安裝。下載需要網路連線。</span>'; btn = `<button type="button" class="btn btn-sm btn-primary" data-action="ff-install">${icon('import')}下載並安裝 FFmpeg</button>`; }
  return `<div class="med-tool" id="ffCard" role="group" aria-label="FFmpeg"><span class="med-tool-ic">${icon('headphones')}</span><div class="od-field med-tool-main"><b>FFmpeg</b><small>擷取與轉換音訊的工具 · 約 ${FF_MB} MB</small>${status}</div><div class="med-tool-act">${btn}</div></div>`;
}
function ffPaint(full, focusSel) {
  const t = S.tools.ffmpeg; if (!$('#ffCard')) return;
  if (!full && t.s === 'dl' && t.phase === 'dl') { progSet('ffBar', t.p, ffLabel()); return; }
  $('#ffCard').outerHTML = ffCardHTML();
  if (typeof refreshTool === 'function' && $('[data-tool="ffmpeg"]')) refreshTool('ffmpeg');
  if (focusSel) { const b = $(focusSel); if (b) b.focus(); }
}
function ffStop() { const t = S.tools.ffmpeg; clearInterval(t.timer); }
function ffInstall() {
  const t = S.tools.ffmpeg; ffStop();
  const fail = simVal('simFf', 'ok') === 'fail';
  t.s = 'dl'; t.p = 0; t.phase = 'dl'; t.err = '';
  ffPaint(true, '#ffCard [data-action="ff-cancel"]');
  let hold = 0;
  t.timer = setInterval(() => {
    if (S.ffg && !$('#ffCard')) { ffStop(); t.s = 'none'; t.p = 0; return; }
    if (t.phase === 'dl') {
      t.p = Math.min(100, t.p + (RM ? 50 : 7));
      if (fail && t.p >= 45) { ffStop(); t.s = 'fail'; t.reason = 'network'; t.err = '網路連線中斷，已下載的部分不會保留。請檢查連線後再試一次。'; ffPaint(true, '#ffCard [data-action="ff-install"]'); return; }
      if (t.p >= 100) { t.phase = 'unzip'; t.s = 'extract'; hold = RM ? 1 : 3; ffPaint(true); } else ffPaint(false);
    } else if (--hold > 0) { return; }
    else if (t.phase === 'unzip') { t.phase = 'verify'; t.s = 'verify'; hold = RM ? 1 : 3; ffPaint(true); }
    else {
      ffStop(); t.s = 'ok'; t.p = 100; ffPaint(true);
      const g = S.ffg; S.ffg = null;
      if (g) { dlg.close(); toast('FFmpeg 已安裝，已驗證 SHA-256', { icon: 'check' }); if (g.next) setTimeout(g.next, 40); }
    }
  }, RM ? 50 : 220);
}
function ffmpegGate(next, onCancel) {
  const t = S.tools.ffmpeg = S.tools.ffmpeg || { s: 'none', p: 0 };
  if (t.s === 'ok') { if (next) next(); return; }
  if (['dl', 'extract', 'verify'].includes(t.s)) ffStop();
  t.s = 'none'; t.p = 0;
  S.ffg = { next, onCancel };
  openDialog({
    title: 'FFmpeg 音訊工具',
    body: `<p>擷取原音需要 FFmpeg。你可以立即下載並繼續，或取消後再從「設定 → 媒體工具」安裝。</p>${ffCardHTML()}<p class="help">下載後會驗證檔案完整性，只安裝在你的使用者資料夾，不影響系統。</p>${simHTML('simFf', [['ok', '安裝成功'], ['fail', '下載到一半失敗']])}`,
    foot: '<button type="button" class="btn" data-action="dlg-close">取消</button>'
  });
}
dlg.addEventListener('close', () => {
  const g = S.ffg; if (!g) return;
  if (dlg.open && $('#ffCard')) return;
  S.ffg = null; const t = S.tools.ffmpeg; if (['dl', 'extract', 'verify', 'fail'].includes(t.s)) { ffStop(); t.s = 'none'; t.p = 0; }
  if (g.onCancel) g.onCancel();
});

/* =========================================================
   產生字幕（LocalSubtitleDialog）
   ========================================================= */
const TR_CUES = [[1.0, 3.2, "Okay, everyone, stay calm."], [3.6, 6.1, "We only have two minutes left."], [6.5, 8.4, "Check the signal again."], [8.9, 11.7, "It's not working. Try the other one."], [12.2, 14.0, "You're a jerk, Thom."], [14.4, 16.9, "That's not what I meant."], [17.5, 20.3, "Look, it's awesome that you came."], [20.8, 22.2, "Can you hear me?"], [23.0, 25.4, "Hold on. Something is wrong."], [25.9, 28.0, "Get everyone out of here."], [28.8, 31.6, "We did it. We actually did it."], [32.2, 33.9, "Let's go home."]];
const TR_LANGS = [['en', '英文'], ['ja', '日文'], ['ko', '韓文'], ['es', '西班牙文'], ['fr', '法文'], ['de', '德文'], ['zh', '中文']];
function openTranscribe(opts = {}) { ffmpegGate(() => trOpen(opts)); }
function trOpen({ from = 'notebook', onAccept } = {}) {
  clearInterval((S.tr || {}).timer);
  S.tr = { from, onAccept, stage: 'idle', p: 0, cues: [], sel: 0, lang: (nbOf(S.nbId) || {}).src || 'en' };
  openDialog({
    title: '產生字幕', wide: true,
    body: `<p class="help">語音辨識在這台裝置上執行，音訊不會離開你的電腦。首次使用需下載約 ${TR_MB} MB 的語音模型。</p>
      <div class="med-tr-top"><div class="field"><label for="trLang">語言</label><select class="select" id="trLang" data-change="tr-lang">${TR_LANGS.map(([v, l]) => `<option value="${v}" ${v === S.tr.lang ? 'selected' : ''}>${l}</option>`).join('')}</select></div><button type="button" class="btn btn-primary" id="trGo" data-action="tr-start">${icon('mic')}開始辨識</button></div>
      <div id="trStatus"></div><div id="trPanes"></div>${simHTML('simTr', [['ok', '辨識成功'], ['empty', '未偵測到語音'], ['err', '辨識失敗']])}`,
    foot: ''
  });
  trRender(true);
  medFocus('#trLang');
}
const trBusy = () => S.tr && (S.tr.stage === 'model' || S.tr.stage === 'run');
function trStatusHTML() {
  const t = S.tr, p = t.p;
  if (t.stage === 'model') return progHTML('trBar', '語音模型下載進度', p, `正在下載語音模型… ${mb(p, TR_MB)} / ${TR_MB} MB（${Math.round(p)}%）`);
  if (t.stage === 'run') return progHTML('trBar', '語音辨識進度', p, '正在辨識語音…');
  if (t.stage === 'done') return `<p class="med-ok" role="status">${icon('check')}共 ${t.cues.length} 句字幕。請檢查內容，可以直接修改時間與文字。</p>`;
  if (t.stage === 'empty') return `<p class="med-warn" role="status">${icon('info')}未偵測到語音。請確認影音裡有人聲、語言選對了，再試一次。</p>`;
  if (t.stage === 'err') return `<p class="med-err" role="alert">${icon('info')}無法產生字幕。辨識引擎意外結束（錯誤碼 0x2A），請再試一次。</p>`;
  return '';
}
function trItemHTML(c, i) { return `<li><button type="button" class="med-cue" role="option" aria-selected="${i === S.tr.sel}" data-action="tr-sel" data-i="${i}" id="trItem${i}"><span class="tm">${fmtMs(c.s).slice(3)}</span><span class="tx">${esc(c.o)}</span>${c.err && Object.values(c.err).some(Boolean) ? '<span class="tag warn">需修正</span>' : ''}</button></li>`; }
function trEditorHTML() {
  const c = S.tr.cues[S.tr.sel]; if (!c) return '';
  const fld = (k, id, label) => `<div class="field"><label for="${id}">${label}</label><input class="input mono" id="${id}" data-input="tr-f" data-k="${k}" value="${fmtMs(c[k])}" autocomplete="off" aria-describedby="${id}Err"><p class="help med-err" id="${id}Err" hidden></p></div>`;
  return `<div class="od-stack" style="--od-gap:12px"><b>第 ${S.tr.sel + 1} 句</b><div class="form-grid">${fld('s', 'trS', '起點')}${fld('e', 'trE', '終點')}</div><p class="help" style="margin-top:-6px">格式 時:分:秒.毫秒，例如 00:01:23.450</p><div class="field"><label for="trO">字幕文字</label><textarea class="textarea" id="trO" rows="3" data-input="tr-f" data-k="o" aria-describedby="trOErr">${esc(c.o)}</textarea><p class="help med-err" id="trOErr" hidden></p></div></div>`;
}
function trFoot() {
  const t = S.tr, fin = ['done', 'empty', 'err'].includes(t.stage), bad = t.cues.some(c => c.err && Object.values(c.err).some(Boolean));
  return `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn" data-action="tr-retry" ${fin ? '' : 'disabled'}>${icon('refresh')}重試</button><button type="button" class="btn btn-primary" data-action="tr-accept" ${t.stage === 'done' && !bad ? '' : 'disabled'}>${icon('check')}${t.from === 'video' ? '匯入字幕' : '使用這份字幕'}</button>`;
}
function trRender(full) {
  const t = S.tr; if (!$('#trStatus')) { clearInterval(t.timer); return; }
  if (!full && trBusy()) { progSet('trBar', t.p, t.stage === 'model' ? `正在下載語音模型… ${mb(t.p, TR_MB)} / ${TR_MB} MB（${Math.round(t.p)}%）` : null); return; }
  $('#trStatus').innerHTML = trStatusHTML();
  $('#trLang').disabled = trBusy(); $('#trGo').hidden = t.stage !== 'idle';
  $('#trPanes').innerHTML = t.stage === 'done' ? `<div class="med-tr-panes"><ul class="med-cuelist" role="listbox" aria-label="字幕預覽">${t.cues.map(trItemHTML).join('')}</ul><div class="med-tr-ed" id="trEd">${trEditorHTML()}</div></div>` : '';
  $('.dlg-foot', dlg).innerHTML = trFoot();
}
function trStart() {
  const t = S.tr; clearInterval(t.timer); const out = simVal('simTr', 'ok');
  t.cues = []; t.sel = 0; t.p = 0; t.stage = S.trModel ? 'run' : 'model'; trRender(true);
  const step = RM ? 50 : 5;
  t.timer = setInterval(() => {
    if (!$('#trStatus')) { clearInterval(t.timer); return; }
    t.p = Math.min(100, t.p + (t.stage === 'model' ? step + 3 : step));
    if (t.p < 100) { trRender(false); return; }
    if (t.stage === 'model') { S.trModel = true; t.stage = 'run'; t.p = 0; trRender(true); return; }
    clearInterval(t.timer);
    if (out === 'empty') t.stage = 'empty'; else if (out === 'err') t.stage = 'err'; else { t.stage = 'done'; t.cues = TR_CUES.map(([s, e, o]) => ({ s, e, o })); }
    trRender(true); medFocus(t.stage === 'done' ? '#trItem0' : '[data-action="tr-retry"]');
  }, RM ? 40 : 130);
}
function trCheck(c) {
  const r = c.raw || {}, ps = parseT(r.s ?? fmtMs(c.s)), pe = parseT(r.e ?? fmtMs(c.e)), er = {}, fmtErr = '請用「時:分:秒.毫秒」格式，例如 00:01:23.450。';
  if (ps == null) er.s = fmtErr; if (pe == null) er.e = fmtErr;
  if (ps != null && pe != null) { if (pe <= ps) er.e = '終點要晚於起點。'; else { c.s = ps; c.e = pe; } }
  if (!String(c.o).trim()) er.o = '字幕文字不能留空。';
  c.err = er; return er;
}

/* =========================================================
   調整音檔範圍
   ========================================================= */
function rdTarget(kind, id) {
  let t, n, ls;
  if (kind === 'card') { t = cardById(id); if (!t) return null; n = nbOf(t.nb); ls = linesOf(t); }
  else if (kind === 'sugg') { t = S.sugg.find(x => x.id === id); if (!t) return null; n = nbOf('tos'); ls = n.lines.filter(l => l.id === t.lineId); }
  else { n = curNB(); t = n.lines.find(x => x.id === +id); if (!t) return null; ls = [t]; }
  return { t, n, ls };
}
const rdLo = () => S.rd.base.s - 1, rdHi = () => S.rd.base.e + 1;
function openRangeDialog({ kind = 'card', id } = {}) {
  const r = rdTarget(kind, id);
  if (!r || !r.n || !r.n.video || !r.ls.length) {
    openDialog({ title: '調整音檔範圍', body: `<div class="med-empty">${icon('video')}<p><b>請先連結原始本機影音並擷取音檔。</b></p><p class="help">調整範圍需要原始影音。可以到「筆記本設定 → 影片與字幕」連結影片，或直接加入影音並擷取原聲。</p></div>`, foot: '<button type="button" class="btn" data-action="dlg-close">關閉</button><button type="button" class="btn btn-primary" data-action="rd-add-media">加入影音／擷取原聲</button>' });
    return;
  }
  const base = { s: r.ls[0].s, e: r.ls[r.ls.length - 1].e };
  const cur = kind === 'line' ? base : { s: r.t.clipS ?? base.s, e: r.t.clipE ?? base.e };
  S.rd = { kind, id, base, s: cur.s, e: cur.e, saved: { s: cur.s, e: cur.e }, text: r.ls.map(l => l.o).join(' '), busy: false, note: '' };
  const lead = kind === 'card' ? '這張學習卡「重聽原音」會播放下面這段。拖曳波形兩側的把手，或用 0.1 秒微調，讓句首句尾剛好不被切掉。' : kind === 'sugg' ? '採用這張建議後，學習卡的原音會用這段範圍。拖曳把手或用 0.1 秒微調。' : '這句台詞的原聲會用這段範圍。拖曳把手或用 0.1 秒微調，不會改動字幕時間。';
  openDialog({
    title: '調整音檔範圍',
    body: `<p class="help">${lead}</p><blockquote class="med-q">${esc(S.rd.text)}<small>台詞時間 ${fmtMs(base.s).slice(3)} – ${fmtMs(base.e).slice(3)}</small></blockquote><div id="rdBody">${rdHTML()}</div>`,
    foot: `<div class="med-foot-l"><button type="button" class="btn" data-action="rd-play">${icon('play')}試聽</button><button type="button" class="btn btn-ghost" data-action="rd-reset" id="rdReset">還原初始擷取時間</button></div><button type="button" class="btn btn-primary" data-action="rd-save" id="rdSave">${icon('check')}儲存並擷取</button><button type="button" class="btn" data-action="dlg-close">完成</button>`
  });
  rdPaint();
}
function rdHTML() {
  const d = S.rd, lo = rdLo(), hi = rdHi();
  const hdl = (k, lab) => `<span class="hdl hdl-${k}" role="slider" tabindex="0" data-k="${k}" aria-label="${lab}" aria-valuemin="${lo.toFixed(2)}" aria-valuemax="${hi.toFixed(2)}" aria-valuenow="${d[k]}"></span>`;
  const col = (k, id, lab) => `<div class="field"><label for="${id}">${lab}</label><input class="input mono" id="${id}" data-change="rd-t" data-k="${k}" value="${fmtMs(d[k])}" autocomplete="off" aria-describedby="${id}Err"><div class="od-row" style="--od-gap:6px"><button type="button" class="btn btn-sm" data-action="rd-step" data-k="${k}" data-d="-0.1">提早 0.1 秒</button><button type="button" class="btn btn-sm" data-action="rd-step" data-k="${k}" data-d="0.1">延後 0.1 秒</button></div><p class="help med-err" id="${id}Err" role="alert" hidden></p></div>`;
  return `<div class="range-ed med-rd"><div class="wave" id="rdWave">${waveSVG()}<div class="sel" id="rdSel">${hdl('s', '開始時間')}${hdl('e', '結束時間')}</div></div><div class="med-ticks"><span>${fmtMs(lo).slice(3, 11)}</span><span id="rdLen" aria-live="polite"></span><span>${fmtMs(hi).slice(3, 11)}</span></div></div>
    <div class="form-grid">${col('s', 'rdS', '開始')}${col('e', 'rdE', '結束')}</div><p class="help" id="rdStat" role="status" aria-live="polite"></p>`;
}
const rdDirty = () => S.rd.s !== S.rd.saved.s || S.rd.e !== S.rd.saved.e;
function rdPaint() {
  const d = S.rd; if (!$('#rdSel')) return; const lo = rdLo(), span = rdHi() - lo;
  const sel = $('#rdSel'); sel.style.left = ((d.s - lo) / span * 100) + '%'; sel.style.width = ((d.e - d.s) / span * 100) + '%';
  ['s', 'e'].forEach(k => { const h = $(`.hdl-${k}`, sel); h.setAttribute('aria-valuenow', d[k]); h.setAttribute('aria-valuetext', fmtMs(d[k])); const inp = $('#rd' + k.toUpperCase()); if (document.activeElement !== inp) inp.value = fmtMs(d[k]); inp.removeAttribute('aria-invalid'); $('#rd' + k.toUpperCase() + 'Err').hidden = true; });
  $('#rdLen').textContent = `長度 ${(d.e - d.s).toFixed(2)} 秒`;
  $('#rdStat').textContent = d.busy ? '正在擷取原音片段…' : d.note || (rdDirty() ? '尚未儲存的調整。按「儲存並擷取」才會重新擷取這段原音。' : '目前範圍已儲存。');
  const sv = $('#rdSave'), rs = $('#rdReset'); if (sv) sv.disabled = d.busy || !rdDirty(); if (rs) rs.disabled = d.busy || (d.s === d.base.s && d.e === d.base.e);
}
function rdSet(k, v) {
  const d = S.rd; v = Math.round(v * 100) / 100; d.note = '';
  if (k === 's') d.s = Math.min(Math.max(v, rdLo()), d.e - 0.3); else d.e = Math.max(Math.min(v, rdHi()), d.s + 0.3);
  rdPaint();
}

/* =========================================================
   加入影音／擷取原聲
   ========================================================= */
function openAddMedia() {
  const n = curNB(), name = n.video || 'tears-of-steel.mp4';
  S.am = { nb: n.id, name };
  openDialog({
    title: '擷取原聲',
    body: `<div class="med-file">${icon('film')}<div class="od-field"><b class="mono">${esc(name)}</b><small>已選擇的本機影音檔。檔案不會被複製或上傳。</small></div></div>
      <div class="field"><label for="amPad">原聲留白（每側毫秒）</label><input class="input mono" id="amPad" type="number" inputmode="numeric" min="0" max="5000" step="50" value="${S.set.pad}" data-input="am-pad" aria-describedby="amPadHelp amPadErr"><p class="help" id="amPadHelp">每句原聲前後各多留一點，避免字尾被切掉。可輸入 0–5000。</p><p class="help med-err" id="amPadErr" role="alert" hidden>請輸入 0–5000 毫秒的整數。</p></div>
      <p class="help">會依字幕時間擷取「${esc(n.title)}」${n.lines.length} 句台詞的原聲，已建立的學習卡不受影響。擷取需要 FFmpeg。</p>`,
    foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="am-go">${icon('speaker')}擷取原聲</button>`
  });
}
function amValid() { const el = $('#amPad'), ok = /^\d+$/.test(el.value.trim()) && +el.value >= 0 && +el.value <= 5000; $('#amPadErr').hidden = ok; if (ok) el.removeAttribute('aria-invalid'); else el.setAttribute('aria-invalid', 'true'); return ok; }

/* =========================================================
   匯出教材包
   ========================================================= */
const exSelLines = n => { const ids = S.subSel instanceof Set ? [...S.subSel] : (S.lineSel ? [S.lineSel] : []); return ids.filter(id => n.lines.some(l => l.id === id)); };
const exSelCards = n => (S.cardSel && n.cards.some(c => c.id === S.cardSel)) ? [S.cardSel] : [];
function exCounts() {
  const e = S.ex, n = nbOf(e.nb); let lines, cards;
  if (e.scope === 'all') { lines = n.lines.length; cards = n.cards.length; }
  else if (e.scope === 'lines') { const ids = exSelLines(n); lines = ids.length; cards = n.cards.filter(c => linesOf(c).some(l => ids.includes(l.id))).length; }
  else { const ids = exSelCards(n); cards = ids.length; lines = new Set(ids.flatMap(id => linesOf(cardById(id)).map(l => l.id))).size; }
  const clips = e.clips && n.video ? (e.scope === 'cards' ? cards : lines) : 0;
  return { lines, cards, clips, cover: !!n.cover, mb: 0.2 + clips * 0.06 + (n.cover ? 0.1 : 0) };
}
function exPrevHTML() {
  const c = exCounts();
  return `<ul class="med-files"><li>${icon('file')}<span class="od-field"><b class="mono">manifest.json</b><small>套件資訊、語言、來源／出處</small></span></li>
    <li>${icon('box')}<span class="od-field"><b class="mono">notebook.db</b><small>${c.lines} 句台詞 · ${c.cards} 張學習卡</small></span></li>
    ${c.clips ? `<li>${icon('speaker')}<span class="od-field"><b class="mono">audio/</b><small>${c.clips} 個原聲片段</small></span></li>` : ''}
    ${c.cover ? `<li>${icon('layers')}<span class="od-field"><b class="mono">cover.jpg</b><small>封面圖片</small></span></li>` : ''}</ul>
    <p class="help" aria-live="polite">預估大小約 ${c.mb < 1 ? '< 1' : c.mb.toFixed(1)} MB</p>`;
}
function exFormHTML() {
  const e = S.ex, n = nbOf(e.nb), all = exCounts, nl = exSelLines(n).length, nc = exSelCards(n).length;
  return `<div class="med-two" id="exBody"><div class="od-stack" style="--od-gap:16px">
    <div class="field"><label for="exScope">匯出範圍</label><select class="select" id="exScope" data-change="ex-scope"><option value="all" ${e.scope === 'all' ? 'selected' : ''}>整本筆記本（${n.lines.length} 句、${n.cards.length} 張學習卡）</option><option value="lines" ${e.scope === 'lines' ? 'selected' : ''} ${nl ? '' : 'disabled'}>選取的 ${nl} 句台詞${nl ? '' : '（先到字幕編輯選取台詞）'}</option><option value="cards" ${e.scope === 'cards' ? 'selected' : ''} ${nc ? '' : 'disabled'}>所選學習卡（${nc} 張）</option></select></div>
    <label class="check"><input type="checkbox" id="exClips" data-change="ex-clips" ${e.clips && n.video ? 'checked' : ''} ${n.video ? '' : 'disabled'}><span>包含原聲片段<span class="help" style="display:block">${n.video ? '檔案會變大，但對方不用自己擷取。' : '這本筆記本還沒有擷取原聲。'}</span></span></label>
    <div class="field"><label for="exSrc">來源／出處</label><input class="input" id="exSrc" data-input="ex-src" value="${esc(e.src)}" placeholder="例如：Blender Foundation，CC BY 3.0" autocomplete="off" aria-describedby="exSrcHelp"><p class="help" id="exSrcHelp">選填。會寫進教材包，匯入的人看得到。</p></div>
    <label class="check"><input type="checkbox" id="exOk" data-change="ex-ok" ${e.ok ? 'checked' : ''} aria-describedby="exOkHelp"><span>我已確認可分享所選教材內容<span class="help" style="display:block" id="exOkHelp">字幕與原聲可能有著作權，請確認你有權分享。</span></span></label>
    ${simHTML('simEx', [['ok', '匯出成功'], ['err', '寫入失敗']])}</div>
    <aside class="med-prev" aria-labelledby="exPrevH"><h3 id="exPrevH">教材內容預覽</h3><div id="exPrev">${exPrevHTML()}</div><p class="help med-priv"><b>不包含：</b>影片、影片指紋、字幕原始檔名、本機路徑、API 金鑰，以及收藏、個人註記與複習紀錄（這些保存在你的個人資料中）。</p></aside></div>`;
}
function exFootHTML() { return `<span class="help med-foot-note" id="exNote" ${S.ex.ok ? 'hidden' : ''}>勾選「我已確認可分享所選教材內容」後才能選擇儲存位置。</span><button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" id="exGo" data-action="export-go" ${S.ex.ok ? '' : 'disabled'}>${icon('export')}選擇儲存位置</button>`; }
function openExport(id) {
  const n = nbOf(id) || curNB();
  S.ex = { nb: n.id, scope: 'all', clips: !!n.video, src: '', ok: false, stage: 'form' };
  openDialog({ title: '匯出教材包', wide: true, body: exFormHTML(), foot: exFootHTML() });
  dlg.classList.add('med-xl');
}
function exUpdate() { const p = $('#exPrev'); if (p) p.innerHTML = exPrevHTML(); const g = $('#exGo'), nt = $('#exNote'); if (g) g.disabled = !S.ex.ok; if (nt) nt.hidden = S.ex.ok; }
function exRun() {
  const e = S.ex, n = nbOf(e.nb), c = exCounts(), fail = simVal('simEx', 'ok') === 'err';
  e.stage = 'run'; e.p = 0; e.path = `D:\\NootBook\\匯出\\${n.title}.pinpack`;
  const names = ['manifest.json', 'notebook.db', ...(c.clips ? ['audio/'] : []), ...(c.cover ? ['cover.jpg'] : [])];
  medSet(`<div id="exBody" class="med-run">${progHTML('exBar', '匯出進度', 0, '正在匯出教材包…')}<p class="help" id="exCur"></p></div>`, '<button type="button" class="btn" data-action="ex-cancel">取消匯出</button>');
  medFocus('[data-action="ex-cancel"]');
  clearInterval(e.timer);
  e.timer = setInterval(() => {
    if (!$('#exBar')) { clearInterval(e.timer); return; }
    e.p = Math.min(100, e.p + (RM ? 50 : 8));
    if (fail && e.p >= 56) { clearInterval(e.timer); e.stage = 'err'; medSet(`<div id="exBody" class="med-result"><p class="med-err" role="alert">${icon('info')}<span><b>無法匯出教材包。</b><br>寫入 ${esc(e.path)} 時失敗：磁碟空間不足。請清出空間或換一個位置再試。</span></p></div>`, '<button type="button" class="btn" data-action="ex-back">返回修改</button><button type="button" class="btn btn-primary" data-action="export-go">' + icon('refresh') + '重試</button>'); medFocus('[data-action="export-go"]'); return; }
    if (e.p >= 100) {
      clearInterval(e.timer); e.stage = 'done';
      medSet(`<div id="exBody" class="med-result"><p class="med-ok" role="status">${icon('check')}<span><b>已匯出至 <span class="mono">${esc(e.path)}</span></b><br>${c.lines} 句台詞、${c.cards} 張學習卡${c.clips ? `、${c.clips} 個原聲片段` : ''}。把這個檔案傳給對方，他們可以從書架「匯入教材包」。</span></p></div>`, `<button type="button" class="btn" data-action="ex-folder">${icon('folder')}開啟資料夾</button><button type="button" class="btn btn-primary" data-action="dlg-close">完成</button>`);
      medFocus('.dlg-foot .btn-primary'); toast('已匯出教材包', { icon: 'export' }); return;
    }
    progSet('exBar', e.p, `正在匯出教材包…（${Math.round(e.p)}%）`); const cur = $('#exCur'); if (cur) cur.textContent = `正在寫入 ${names[Math.min(names.length - 1, Math.floor(e.p / 100 * names.length))]}`;
  }, RM ? 40 : 160);
}

/* =========================================================
   學習卡編輯器：AI 填入、卡片原音、來源
   ========================================================= */
function ceAiHTML(n) {
  return `<div class="med-block" id="ceAi"><div class="od-row"><b>${icon('sparkle')} 用 AI 填入空白欄位</b></div>${modelPickerHTML('ceMp')}
    <div class="od-row med-ai-row"><button type="button" class="btn btn-sm" data-action="ce-ai" id="ceAiBtn">${icon('sparkle')}產生 AI 建議</button>${simHTML('simAi', [['ok', '有建議'], ['none', '沒有建議'], ['err', '產生失敗']])}</div>
    <p class="help" id="ceAiStat" role="status" aria-live="polite">所選模型會收到原文與語言設定（${esc(n ? n.src : 'en')} → ${esc(n ? n.tr : 'zh-Hant')}），不會送出影片或錄音。只會填入空白欄位，不會覆蓋你已寫的內容。</p></div>`;
}
const AI_FILL = t => ({ ceMeaning: ['意思', `「${t}」在這裡的意思（AI 建議，請確認）`], ceUsage: ['用法', '口語中常見的說法，語氣隨情境而定。'], cePattern: ['句型', t.split(/\s+/).length > 2 ? '[主詞] + [動詞片語]' : '[形容詞] + [名詞]'], ceExample: ['例句', `I heard someone say "${t}" yesterday.`] });
function ceAiRun() {
  const text = $('#ceText').value.trim(), stat = $('#ceAiStat'), btn = $('#ceAiBtn'), out = simVal('simAi', 'ok');
  if (!PROFILES.length || !S.ai.active) { stat.className = 'help med-err'; stat.textContent = '請先到設定新增 AI 設定，再回來產生建議。'; return; }
  if (!text) { stat.className = 'help med-err'; stat.textContent = '請先輸入原文，AI 才知道要補什麼。'; $('#ceText').setAttribute('aria-invalid', 'true'); $('#ceText').focus(); return; }
  clearTimeout(S.ce.aiT); btn.disabled = true; stat.className = 'help'; stat.textContent = '正在產生建議…';
  S.ce.aiT = setTimeout(() => {
    const st = $('#ceAiStat'), b = $('#ceAiBtn'); if (!st || !b) return; b.disabled = false;
    if (out === 'err') { st.className = 'help med-err'; st.textContent = '無法產生建議。連線逾時，請檢查網路，或到設定確認 AI 供應商。'; b.lastChild.textContent = '重試'; return; }
    if (out === 'none') { st.className = 'help'; st.textContent = 'AI 沒有提供建議。可以改寫原文，或自己填寫。'; return; }
    const filled = [], fill = AI_FILL(text);
    Object.entries(fill).forEach(([id, [lab, val]]) => { const el = $('#' + id); if (el && !el.value.trim()) { el.value = val; el.classList.add('med-filled'); filled.push(lab); } });
    if ($('#ceKind').value === 'word') { [['ceHeadword', '字典形式', text.toLowerCase()]].forEach(([id, lab, v]) => { const el = $('#' + id); if (el && !el.value.trim()) { el.value = v; el.classList.add('med-filled'); filled.push(lab); } }); const d = $('#ceVocab'); if (d) d.open = true; }
    st.className = 'help'; st.textContent = filled.length ? `已填入空白欄位：${filled.join('、')}。已有內容的欄位沒有更動，請檢查後再儲存。` : '所有欄位都已有內容，沒有更動。';
    b.lastChild.textContent = '重新產生';
  }, RM ? 80 : 1100);
}
function ceClipHTML() {
  if (!S.ce.base) return '';
  return `<div class="med-block" id="ceClip"><b>卡片原音片段</b>${rangeEditorHTML()}<p class="help" id="ceClipStat" role="status" aria-live="polite">範圍有調整時，儲存學習卡後會重新擷取這段原音。</p></div>`;
}
function ceSrcHTML(srcLines) {
  if (!srcLines.length) return '';
  const a = srcLines[0], z = srcLines[srcLines.length - 1];
  return `<div class="med-block" id="ceSrc"><b>來源</b>
    <label class="check"><input type="checkbox" id="ceKeepSrc" checked><span>保留字幕來源<span class="help" style="display:block">之後可以從學習卡回到這句台詞。取消勾選會讓卡片不再連到字幕。</span></span></label>
    <div class="field"><label for="ceSrcText">來源字幕（唯讀）</label><textarea class="textarea" id="ceSrcText" readonly rows="2">${esc(srcLines.map(l => l.o).join(' '))}</textarea><p class="help">${fmtMs(a.s).slice(3)} – ${fmtMs(z.e).slice(3)}</p></div>
    <div class="od-row"><button type="button" class="btn btn-sm" id="ceUseSrc" data-action="ce-use-src" disabled>使用選取的原文</button><span class="help">在上方來源文字選取字詞，再按這裡，會取代「原文」。</span></div></div>`;
}
document.addEventListener('selectionchange', () => {
  const ta = $('#ceSrcText'); if (!ta || document.activeElement !== ta) return;
  S.ceSel = ta.value.slice(ta.selectionStart, ta.selectionEnd).trim(); const b = $('#ceUseSrc'); if (b) b.disabled = !S.ceSel;
});

/* =========================================================
   處理器
   ========================================================= */
Object.assign(ACT, {
  'ff-install': () => ffInstall(),
  'ff-cancel': () => { const t = S.tools.ffmpeg; ffStop(); t.s = 'none'; t.p = 0; ffPaint(true, '#ffCard [data-action="ff-install"]'); toast('已取消安裝', { icon: 'info' }); },
  'tr-start': () => trStart(),
  'tr-retry': () => trStart(),
  'tr-sel': el => { S.tr.sel = +el.dataset.i; $$('#trPanes [role="option"]').forEach(b => b.setAttribute('aria-selected', String(+b.dataset.i === S.tr.sel))); $('#trEd').innerHTML = trEditorHTML(); },
  'tr-accept': () => { const t = S.tr, cues = t.cues.map(({ s, e, o }) => ({ s, e, o })), cb = t.onAccept; dlg.close(); if (cb) cb(cues); else toast(`已加入 ${cues.length} 句字幕`, { icon: 'cc' }); },
  'rd-step': el => { const k = el.dataset.k; rdSet(k, S.rd[k] + (+el.dataset.d)); },
  'rd-play': () => { speak(S.rd.text); S.rd.note = '正在試聽（原型用朗讀代替原音片段）。' + (rdDirty() ? '調整尚未儲存。' : ''); rdPaint(); },
  'rd-reset': () => { S.rd.s = S.rd.base.s; S.rd.e = S.rd.base.e; S.rd.note = ''; rdPaint(); },
  'rd-add-media': () => ACT['add-media'](),
  'rd-save': () => {
    const d = S.rd, run = () => {
      d.busy = true; d.note = ''; if ($('#rdSel')) rdPaint();
      startJob({ label: '正在擷取原音片段…', total: 1, onDone: () => {
        const r = rdTarget(d.kind, d.id); if (r && d.kind !== 'line') { r.t.clipS = d.s; r.t.clipE = d.e; }
        d.busy = false; d.saved = { s: d.s, e: d.e }; d.note = '已儲存並重新擷取原音片段。';
        if ($('#rdSel')) rdPaint(); else toast('已儲存並重新擷取原音片段', { icon: 'speaker' });
      } });
    };
    ffmpegGate(run, () => toast('原音範圍尚未儲存。沒有安裝 FFmpeg 就無法擷取。', { icon: 'info' }));
  },
  'add-media': () => openAddMedia(),
  'am-go': () => {
    if (!amValid()) { $('#amPad').focus(); return; }
    const pad = +$('#amPad').value, n = nbOf(S.am.nb);
    const go = () => { if (!n.video) n.video = S.am.name; startJob({ label: `正在擷取原聲…（${n.lines.length} 句）`, total: n.lines.length, onDone: () => { toast(`已擷取 ${n.lines.length} 句台詞的原聲（每側留白 ${pad} 毫秒）`, { icon: 'speaker' }); if (S.view === 'notebook') render(); } }); };
    if (S.tools.ffmpeg.s === 'ok') { dlg.close(); setTimeout(go, 40); } else ffmpegGate(go, () => toast('已取消。沒有安裝 FFmpeg 就無法擷取原聲。', { icon: 'info' }));
  },
  'gen-subs': () => openTranscribe({ from: 'notebook', onAccept: cues => toast(`已加入 ${cues.length} 句字幕，標為待審閱`, { icon: 'cc' }) }),
  'export-pack': el => openExport(el.dataset.id),
  'export-go': () => { if (S.ex && S.ex.ok) exRun(); },
  'ex-back': () => { S.ex.stage = 'form'; medSet(exFormHTML(), exFootHTML()); dlg.classList.add('med-xl'); medFocus('#exScope'); },
  'ex-cancel': () => { clearInterval(S.ex.timer); toast('已取消匯出', { icon: 'info' }); ACT['ex-back'](); },
  'ex-folder': () => toast('已在檔案總管開啟（原型示意）', { icon: 'folder' }),
  'ce-ai': () => ceAiRun(),
  'ce-use-src': () => { const t = S.ceSel; if (!t) return; const el = $('#ceText'); el.value = t; el.removeAttribute('aria-invalid'); const er = $('#ceTextErr'); if (er) er.hidden = true; el.focus(); toast('已改用選取的原文', { icon: 'check', ms: 1800 }); }
});
if (!ACT['card-range']) ACT['card-range'] = el => openRangeDialog({ kind: 'card', id: el.dataset.id });
Object.assign(CHG, {
  'med-sim': el => { S.sim[el.id] = el.value; },
  'tr-lang': el => { S.tr.lang = el.value; },
  'ex-scope': el => { S.ex.scope = el.value; exUpdate(); },
  'ex-clips': el => { S.ex.clips = el.checked; exUpdate(); },
  'ex-ok': el => { S.ex.ok = el.checked; exUpdate(); },
  'rd-t': el => {
    const k = el.dataset.k, v = parseT(el.value), err = $('#rd' + k.toUpperCase() + 'Err'); let msg = '';
    if (v == null) msg = '請用「時:分:秒.毫秒」格式，例如 00:01:23.450。';
    else if (v < rdLo() || v > rdHi()) msg = `時間要在 ${fmtMs(rdLo()).slice(3)} 到 ${fmtMs(rdHi()).slice(3)} 之間。`;
    else if (k === 's' ? v > S.rd.e - 0.3 : v < S.rd.s + 0.3) msg = k === 's' ? '開始要比結束早至少 0.3 秒。' : '結束要比開始晚至少 0.3 秒。';
    if (msg) { err.textContent = msg; err.hidden = false; el.setAttribute('aria-invalid', 'true'); return; }
    rdSet(k, v); el.value = fmtMs(S.rd[k]);
  }
});
Object.assign(INP, {
  'ex-src': el => { S.ex.src = el.value; },
  'am-pad': () => { if (!$('#amPadErr').hidden) amValid(); },
  'tr-f': el => {
    const t = S.tr, c = t.cues[t.sel], k = el.dataset.k;
    if (k === 'o') c.o = el.value; else { c.raw = c.raw || {}; c.raw[k] = el.value; }
    const er = trCheck(c);
    [['s', 'trS'], ['e', 'trE'], ['o', 'trO']].forEach(([kk, id]) => { const inp = $('#' + id), m = $('#' + id + 'Err'); if (!inp) return; m.textContent = er[kk] || ''; m.hidden = !er[kk]; if (er[kk]) inp.setAttribute('aria-invalid', 'true'); else inp.removeAttribute('aria-invalid'); });
    const li = $('#trItem' + t.sel); if (li) li.outerHTML = trItemHTML(c, t.sel);
    $('.dlg-foot', dlg).innerHTML = trFoot();
  }
});
/* 波形把手：拖曳與鍵盤 */
document.addEventListener('pointerdown', e => {
  const h = e.target.closest && e.target.closest('.hdl'); if (!h || !S.rd) return;
  e.preventDefault(); h.focus(); try { h.setPointerCapture(e.pointerId); } catch (x) { /* ignore */ }
  const w = $('#rdWave'), move = ev => { const r = w.getBoundingClientRect(); rdSet(h.dataset.k, rdLo() + Math.min(1, Math.max(0, (ev.clientX - r.left) / r.width)) * (rdHi() - rdLo())); };
  const up = () => { h.removeEventListener('pointermove', move); h.removeEventListener('pointerup', up); h.removeEventListener('pointercancel', up); };
  h.addEventListener('pointermove', move); h.addEventListener('pointerup', up); h.addEventListener('pointercancel', up);
});
document.addEventListener('keydown', e => {
  const h = e.target.closest && e.target.closest('.hdl'); if (!h || !S.rd || !['ArrowLeft', 'ArrowRight'].includes(e.key)) return;
  e.preventDefault(); rdSet(h.dataset.k, S.rd[h.dataset.k] + (e.key === 'ArrowRight' ? 0.1 : -0.1) * (e.shiftKey ? 10 : 1));
});
/* --- end:media --- */

/* --- ext:video --- */
// 共用狀態（V 為影片視窗狀態）。renderVideo 內的 vLsBadge / vAudioMenu / renderPstat 等 helper 都在這裡。
const VP_RATES = [0.5, 0.6, 0.7, 0.75, 0.8, 0.9, 1, 1.25, 1.5, 2];
Object.assign(V, { ps: null, inst: 0, ls: { done: 3, total: 100, pct: 42, state: 'ok' }, audio: 1, rlN: 0, rl: null, aiOff: false, aiFail: false, recErr: false, noSubs: false });
let vpTimer = null;
const VP_ORIG = 'D:\\教材\\Tears of Steel\\tears-of-steel.mp4';
const VP_FILES = [
  { path: 'E:\\影片備份\\tears-of-steel.mp4', k: 'same' },
  { path: 'C:\\Users\\Public\\Videos\\tears_of_steel_720p.mkv', k: 'unknown' },
  { path: 'D:\\Videos\\Sintel (2010).mp4', k: 'diff' }
];

/* ---- 100LS ---- */
function vLsBadge() {
  const l = V.ls;
  return `<div class="pop-wrap"><button type="button" class="btn btn-ghost btn-sm vp-ls" id="lsBtn" data-action="pop" aria-haspopup="true" aria-expanded="false" aria-controls="p-ls" aria-label="100LS 練習進度">${icon(l.state === 'ok' ? 'repeat' : l.state === 'loading' ? 'loader' : 'info', l.state === 'loading' ? 'spin' : '')}<b>100LS</b><span class="mono" id="lsNum">${l.state === 'ok' || l.state === 'savefail' ? `${l.done}/${l.total}` : '—'}</span></button>
    <div class="pop up keep-open vp-lspop" id="p-ls" hidden>${vLsBody()}</div></div>`;
}
function vLsBody() {
  const l = V.ls;
  if (l.state === 'loading') return `<p class="inline-msg muted" role="status">${icon('loader', 'spin')}正在讀取 100LS 紀錄…</p>`;
  if (l.state === 'err' || l.state === 'nolen') return `<div class="pop-title">100LS</div><p class="inline-msg err" role="alert">${icon('info')}${l.state === 'err' ? '無法讀取 100LS 紀錄。' : '無法取得片長，這次的播放進度不會計入。'}</p><div class="od-row"><button type="button" class="btn btn-sm btn-primary" data-action="v-ls-retry">${icon('refresh')}重試讀取</button></div>${vLsHelp()}`;
  return `<div class="pop-title">100LS · 已完成 ${l.done} / ${l.total} 遍</div>
    <div class="progress" aria-hidden="true"><i style="transform:scaleX(${l.done / l.total})"></i></div>
    <p class="vp-ls-pct">本次已播放 <b id="lsPct">${l.pct}%</b></p>
    <div class="progress" role="progressbar" aria-label="本次播放進度" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${l.pct}"><i id="lsBar" style="transform:scaleX(${l.pct / 100})"></i></div>
    ${l.state === 'savefail' ? `<p class="inline-msg err" role="alert">${icon('info')}暫時無法儲存這次的進度，稍後會自動再試。</p>` : ''}
    <div class="od-row vp-ls-act"><button type="button" class="btn btn-sm btn-primary" data-action="v-ls-done">${icon('check')}完成本次練習</button><button type="button" class="btn btn-sm" data-action="v-ls-restart">${icon('replay')}從頭再練</button></div>${vLsHelp()}`;
}
const vLsHelp = () => '<p class="help vp-ls-help">100LS 是把同一部影片完整看 100 遍的練習方法。看完一遍就按「完成本次練習」，次數會記在這部教材上。</p>';
function vLsRefresh() {
  const p = $('#p-ls'); if (p) p.innerHTML = vLsBody();
  const b = $('#lsBtn'); if (b) b.outerHTML = vLsBadge().match(/<button[\s\S]*?<\/button>/)[0].replace('aria-expanded="false"', `aria-expanded="${p && !p.hidden}"`);
}
function vLsTick(t, d) {
  const l = V.ls; if (l.state !== 'ok' && l.state !== 'savefail') return;
  const pct = Math.min(100, Math.round(t / d * 100));
  if (pct <= l.pct) return;
  l.pct = pct;
  const a = $('#lsPct'), bar = $('#lsBar'); if (a) a.textContent = pct + '%'; if (bar) { bar.style.transform = `scaleX(${pct / 100})`; bar.parentElement.setAttribute('aria-valuenow', pct); }
}

/* ---- audio ---- */
function vAudioMenu() {
  return `<div class="pop up menu radio-list" role="menu" id="p-audio" hidden style="min-width:230px"><div class="pop-title">音軌</div>${[[1, '音軌 1 · 英語（預設）'], [2, '音軌 2 · 語言未標示']].map(([v, t]) => `<button type="button" role="menuitemradio" aria-checked="${V.audio === v}" data-action="v-audio" data-v="${v}">${t}</button>`).join('')}</div>`;
}

/* ---- loop range ---- */
function vRangeText(m) {
  const A = lineById(Math.min(m.a, m.b)), B = lineById(Math.max(m.a, m.b)); const r = `${fmt(A.s)}–${fmt(B.e)}`, n = Math.abs(m.b - m.a) + 1;
  if (m.wait) return `已暫停，可以跟讀。（${r}）`;
  return V.follow ? `播放 ${r}，句尾暫停（${n} 句）` : `循環 ${r}（${n} 句）`;
}
function vRangeStatus() { const m = V.multi, e = $('#rangeText'); if (m && m.stage === 'on' && e) e.textContent = vRangeText(m); }
function vRangeResume() { const m = V.multi; if (!m || !m.wait) return; m.wait = false; const vid = $('#vid'); vid.currentTime = lineById(Math.min(m.a, m.b)).s; vRangeStatus(); }
function vLoopBanner(m) {
  const btn = (a, label, cls = 'btn-ghost', dis = false) => `<button type="button" class="btn btn-sm ${cls}" data-action="${a}" ${dis ? 'disabled' : ''}>${label}</button>`;
  let txt, acts;
  if (m.stage === 'a') { txt = m.sel ? `已選取 ${fmt(lineById(m.sel).s)} 這句。按「設為首句」開始設定區間。` : '多句循環：先點選要開始的那句台詞，再按「設為首句」。'; acts = btn('v-set-a', '設為首句', 'btn-primary', !m.sel) + (m.sel ? btn('v-sel-cancel', '取消選取') : '') + btn('v-multi-clear', '退出循環'); }
  else if (m.stage === 'b') { txt = `首句是 ${fmt(lineById(m.a).s)}。點選要結束的那句台詞，再按「設為尾句」。`; acts = btn('v-set-b', '設為尾句', 'btn-primary', !m.sel) + btn('v-sel-cancel', '取消選取') + btn('v-multi-clear', '退出循環'); }
  else { txt = `<span id="rangeText">${vRangeText(m)}</span>`; acts = btn('v-multi-clear', '退出循環'); }
  return `<div class="loop-banner vp-loop" role="status">${icon('repeat')}<span class="vp-loop-t">${txt}</span><span class="vp-loop-a">${acts}</span></div>`;
}

/* ---- recording ---- */
function vRecErrBanner() {
  return `<div class="vp-banner err" role="alert">${icon('mic')}<span class="vp-b-t"><b>錄音或回放失敗。</b>請確認麥克風已接上，且 Windows 允許桌面應用程式使用麥克風。</span><span class="vp-b-a"><button type="button" class="btn btn-sm" data-action="v-mic-settings">Windows 麥克風設定</button><button type="button" class="btn btn-sm btn-primary" data-action="v-rec-retry">重試</button></span></div>`;
}

/* ---- explain ---- */
function vExplainHTML(e) {
  const head = `<div class="explain-head">${icon('sparkle', 'lead')}<b>${e.sel ? '解釋字詞' : '解釋本句'}</b>${ib('v-explain-close', 'x', '關閉解釋', null, '', 'sm tip-left')}</div>`;
  const note = `<span class="explain-note od-fill">只送出選字、本句與前後各一句，不含你的錄音與個人筆記。${e.demo ? '此段為原型示意內容。' : ''}</span>`;
  let body;
  if (e.loading) body = `<p class="inline-msg muted">${icon('loader', 'spin')}正在解釋「${esc(e.q)}」…</p>`;
  else if (e.noai) body = `<p class="q" lang="en">${esc(e.q)}</p><p class="inline-msg">${icon('info')}目前沒有啟用的 AI 模型。</p><p class="explain-note">啟用一組 AI 供應商和模型後，就能解釋台詞。</p><div class="od-row" style="flex-wrap:wrap"><button type="button" class="btn btn-primary btn-sm" data-action="v-ai-settings">${icon('gear')}AI 設定</button>${note}</div>`;
  else if (e.error) body = `<p class="q" lang="en">${esc(e.q)}</p><p class="inline-msg err" role="alert">${icon('info')}無法解釋本句。${esc(e.error)}</p><div class="od-row" style="flex-wrap:wrap"><button type="button" class="btn btn-primary btn-sm" data-action="v-explain-again">${icon('refresh')}重試解釋</button><button type="button" class="btn btn-sm btn-ghost" data-action="v-ai-settings">${icon('gear')}AI 設定</button></div>`;
  else body = `<p class="q" lang="en">${esc(e.q)}</p><dl>${e.rows.map(([k, v]) => `<dt>${k}</dt><dd>${esc(v)}</dd>`).join('')}</dl>
        <div class="od-row" style="flex-wrap:wrap"><button type="button" class="btn btn-primary btn-sm" data-action="v-explain-save" ${e.saved ? 'disabled' : ''}>${icon(e.saved ? 'check' : 'cardPlus')}${e.saved ? '已存成學習卡' : '存成學習卡'}</button><button type="button" class="btn btn-sm btn-ghost" data-action="v-explain-again">${icon('refresh')}重新解釋</button></div><div class="od-row">${note}</div>`;
  return `<section class="explain" aria-label="AI 解釋" aria-busy="${!!e.loading}">${head}<div class="explain-body">${body}</div></section>`;
}

/* ---- no subtitles ---- */
function vNoSubsHTML() {
  return `<li class="empty vp-empty">${icon('cc')}<h3>這部影片還沒有字幕。</h3><p>產生或匯入原文字幕後，就能逐句重聽、跟讀和建卡。</p>
    <div class="od-row" style="justify-content:center;flex-wrap:wrap"><button type="button" class="btn btn-primary" data-action="v-gen-subs">${icon('sparkle')}產生字幕</button><button type="button" class="btn" data-action="v-pick-subs">${icon('file')}選擇來源字幕</button></div></li>`;
}
function vSubsBack(msg) { V.noSubs = false; renderSubsHead(); renderExtra(); renderCues(); const vid = $('#vid'); if (vid) { const l = lineAt(vid.currentTime); if (l) setActive(l.id, true); updateCaption(vid.currentTime); } if (msg) toast(msg, { icon: 'cc' }); }

/* ---- player status overlay ---- */
function renderPstat(foc) {
  const box = $('#pstat'); if (!box) return;
  const s = V.ps; const vid = $('#vid');
  const ov = (ic, title, text, acts, busy) => `<div class="vp-ov" role="${busy ? 'status' : 'alert'}" aria-live="polite"><div class="vp-card">${icon(ic, busy ? 'spin' : '')}<h3>${title}</h3>${text ? `<p>${text}</p>` : ''}${acts ? `<div class="od-row" style="justify-content:center;flex-wrap:wrap">${acts}</div>` : ''}</div></div>`;
  const B = (a, t, cls = '', ic = '') => `<button type="button" class="btn ${cls}" data-action="${a}">${ic ? icon(ic) : ''}${t}</button>`;
  const relink = B('v-relink', '重新連結影片', 'btn-primary', 'link');
  let h = '';
  if (s === 'opening') h = ov('loader', '正在開啟影片…', '', '', true);
  else if (s === 'fingerprint') h = ov('loader', '正在比對影片指紋…', '確認這個檔案和建立教材時用的是同一部影片。', '', true);
  else if (s === 'nompv') h = ov('film', '尚未安裝影片播放器', '影片學習需要 mpv 播放器。安裝一次就好，約 30 MB。', B('v-mpv-install', '安裝 mpv', 'btn-primary', 'import') + B('v-settings', '影片學習設定', 'btn-ghost', 'gear'));
  else if (s === 'installing') h = `<div class="vp-ov" role="status" aria-live="polite"><div class="vp-card">${icon('loader', 'spin')}<h3>正在下載並安裝 mpv…</h3><p id="instTxt">已完成 ${V.inst}%</p><div class="progress" role="progressbar" aria-label="mpv 安裝進度" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${V.inst}"><i id="instBar" style="transform:scaleX(${V.inst / 100})"></i></div><div class="od-row" style="justify-content:center">${B('v-mpv-cancel', '取消安裝')}</div></div></div>`;
  else if (s === 'notfound') h = ov('film', '找不到影片檔', '影片可能被移動、改名，或存在沒接上的外接硬碟。請選擇原始影片，回到儲存的位置和台詞；進度與學習卡都會保留。', relink);
  else if (s === 'novideo') h = ov('film', '檔案沒有可播放的視訊軌', '這個檔案只有聲音，或格式無法辨識。請選擇有畫面的影片檔。', relink);
  else if (s === 'error') h = ov('info', '無法播放影片', '播放器沒有回應，或檔案已損毀。', B('v-ps-retry', '重試', 'btn-primary', 'refresh') + B('v-relink', '重新連結影片', '', 'link'));
  else if (s === 'mismatch' || s === 'nofp') h = `<div class="vp-banner warn vp-top" role="alert">${icon('info')}<span class="vp-b-t"><b>${s === 'mismatch' ? '這個檔案與教材的影片指紋不同。' : '這個來源沒有影片指紋。'}</b>${s === 'mismatch' ? '字幕時間可能對不上，已儲存的位置和卡片原音片段也可能偏移。' : '無法確認這是不是同一部影片，播放位置可能不準。'}</span><span class="vp-b-a"><button type="button" class="btn btn-sm" data-action="v-relink">重新連結影片</button><button type="button" class="btn btn-sm btn-primary" data-action="v-ps-ok">我知道了</button></span></div>`;
  box.innerHTML = h;
  if (h && vid && !['mismatch', 'nofp'].includes(s)) vid.pause();
  if (foc) { const b = box.querySelector('button.btn-primary') || box.querySelector('button'); if (b) b.focus(); }
}

/* ---- dialogs ---- */
function openRelink(i) {
  V.rl = i % VP_FILES.length; const f = VP_FILES[V.rl];
  const msg = { same: ['ok', 'check', '這是同一部影片。重新連結後，進度、學習卡和錄音都會保留。'], unknown: ['warn', 'info', '無法確認原始檔案是不是同一部影片：原始檔案已不在原位置，沒有可比對的指紋。如果你確定是同一部，可以仍使用這個檔案。'], diff: ['err', 'info', '這個檔案與建立筆記本時用的影片不同。字幕時間可能對不上，已儲存的位置和卡片原音片段也可能偏移。'] }[f.k];
  openDialog({
    title: '重新連結影片',
    body: `<dl class="vp-paths"><dt>原始檔案</dt><dd class="mono">${esc(VP_ORIG)}</dd><dt>所選檔案</dt><dd class="mono">${esc(f.path)}</dd></dl>
      <p class="vp-verdict ${msg[0]}" role="status">${icon(msg[1])}<span>${msg[2]}</span></p>
      <div class="field"><label for="rlSim">原型：模擬比對結果</label><select class="select" id="rlSim" data-change="v-relink-var"><option value="0" ${V.rl === 0 ? 'selected' : ''}>同一部影片</option><option value="1" ${V.rl === 1 ? 'selected' : ''}>無法確認</option><option value="2" ${V.rl === 2 ? 'selected' : ''}>不同的影片</option></select></div>`,
    foot: `<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn" data-action="v-relink-other">另選檔案</button><button type="button" class="btn ${f.k === 'diff' ? 'btn-danger' : 'btn-primary'}" data-action="v-relink-ok">${f.k === 'same' ? '重新連結影片' : '仍使用這個檔案'}</button>`
  });
}
function openVideoDemo() {
  const cur = (k, v) => ({ ps: (V.ps || 'ok') === v, subs: (V.noSubs ? 'none' : 'has') === v, ai: (V.aiOff ? 'off' : V.aiFail ? 'fail' : 'ok') === v, ls: V.ls.state === v }[k]);
  const grp = (title, k, items) => `<fieldset class="vp-demo-g"><legend>${title}</legend><div class="vp-demo-grid">${items.map(([v, t]) => `<button type="button" class="btn btn-sm" data-action="v-demo-set" data-k="${k}" data-v="${v}" ${cur(k, v) !== undefined ? `aria-pressed="${cur(k, v)}"` : ''}>${t}</button>`).join('')}</div></fieldset>`;
  openDialog({
    title: '原型：切換播放器狀態', wide: true,
    body: `<p class="help">這些狀態在正式版會依實際情況出現。選一個就會立刻套用到影片視窗。</p>
      ${grp('播放器', 'ps', [['ok', '正常播放'], ['opening', '正在開啟影片'], ['fingerprint', '正在比對影片指紋'], ['nompv', '尚未安裝播放器'], ['notfound', '找不到影片檔'], ['novideo', '沒有視訊軌'], ['error', '無法播放'], ['mismatch', '指紋不同（警示）'], ['nofp', '沒有指紋（警示）']])}
      ${grp('字幕面板', 'subs', [['has', '有字幕'], ['none', '沒有字幕']])}
      ${grp('錄音', 'rec', [['err', '顯示錄音失敗橫幅']])}
      ${grp('AI 解釋', 'ai', [['ok', '正常'], ['off', '沒有啟用的 AI 模型'], ['fail', '解釋失敗']])}
      ${grp('100LS', 'ls', [['ok', '正常'], ['loading', '正在讀取'], ['err', '讀取失敗'], ['nolen', '無法取得片長'], ['savefail', '暫時無法儲存']])}`,
    foot: '<button type="button" class="btn btn-primary" data-action="dlg-close">關閉</button>'
  });
}
function openPickSubs() {
  openDialog({
    title: '選擇來源字幕',
    body: `<p>選擇這部影片的原文字幕檔（.srt、.vtt 或 .ass）。</p><div class="vp-paths"><dl class="vp-paths"><dt>所選檔案</dt><dd class="mono">D:\\教材\\Tears of Steel\\tears-of-steel.en.srt</dd></dl></div><p class="help">匯入後可到「影片與字幕」再加入翻譯字幕。</p>`,
    foot: '<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-primary" data-action="v-pick-subs-ok">匯入字幕</button>'
  });
}

Object.assign(ACT, {
  'v-audio': el => { V.audio = +el.dataset.v; $$('[data-action="v-audio"]').forEach(x => x.setAttribute('aria-checked', String(+x.dataset.v === V.audio))); toast(V.audio === 1 ? '已切換到音軌 1 · 英語（預設）' : '已切換到音軌 2 · 語言未標示', { icon: 'headphones', ms: 2200 }); const b = $('[aria-controls="p-audio"]'); if (b) b.focus(); },
  'v-ls-done': () => { const l = V.ls; l.done = Math.min(l.total, l.done + 1); l.pct = 0; vLsRefresh(); toast(`已記下第 ${l.done} 遍，下一遍從頭開始`, { icon: 'repeat' }); const b = $('#lsBtn'); if (b) b.focus(); },
  'v-ls-restart': () => { V.ls.pct = 0; const vid = $('#vid'); if (vid) vid.currentTime = 0; vLsRefresh(); toast('本次進度已歸零，從頭再練', { icon: 'replay', ms: 2200 }); },
  'v-ls-retry': () => { V.ls.state = 'loading'; vLsRefresh(); const p = $('#p-ls'); if (p) p.hidden = false; setTimeout(() => { V.ls.state = 'ok'; vLsRefresh(); const p2 = $('#p-ls'); if (p2) p2.hidden = false; }, RM ? 50 : 900); },
  'v-set-a': () => { const m = V.multi; if (!m || !m.sel) return; m.a = m.sel; m.sel = null; m.stage = 'b'; renderExtra(); renderCues(); },
  'v-set-b': () => { const m = V.multi; if (!m || !m.sel) return; m.b = m.sel; m.sel = null; m.stage = 'on'; m.wait = false; renderExtra(); renderCues(); seekTo(lineById(Math.min(m.a, m.b)).s); },
  'v-sel-cancel': () => { const m = V.multi; if (!m) return; if (m.stage === 'b' && !m.sel) { m.stage = 'a'; m.a = null; } m.sel = null; renderExtra(); renderCues(); },
  'v-rec-del': () => { const id = V.activeId; confirmDlg({ title: '刪除錄音', msg: '要刪除這句話的本機錄音嗎？此操作無法復原。', ok: '刪除錄音', danger: true, onOk: () => { V.recs.delete(id); refreshTools(); toast('已刪除這句的錄音', { icon: 'trash' }); } }); },
  'v-mic-settings': () => toast('原型：正式版會開啟 Windows 設定 › 隱私權與安全性 › 麥克風', { icon: 'mic' }),
  'v-rec-retry': () => { V.recErr = false; renderExtra(); ACT['v-rec'](); },
  'v-card-edit': el => { const c = cardById(el.dataset.id); if (c) openCardEditor(c); },
  'v-card-undo': el => { const n = nbOf('tos'), c = cardById(el.dataset.id); if (!c) return; const i = n.cards.indexOf(c); n.cards.splice(i, 1); refreshTools('v-card'); toast('已復原，這句的學習卡已移除', { icon: 'undo', label: '重做', action: () => { n.cards.splice(Math.min(i, n.cards.length), 0, c); refreshTools(); } }); },
  'v-ai-settings': () => openAiSettingsDialog(),
  'v-explain-again': () => { if (V.explain && V.explain.error) V.aiFail = false; startExplain(true); },
  'v-gen-subs': () => openTranscribe({ from: 'video', onAccept: () => vSubsBack('字幕已加入，可以開始逐句學習') }),
  'v-pick-subs': () => openPickSubs(),
  'v-pick-subs-ok': () => { dlg.close(); vSubsBack('已匯入 ' + tosLines().length + ' 句字幕'); },
  'v-media': () => { S.nbsTab = 'media'; openNbSettings('tos'); },
  'v-relink': () => openRelink(V.rlN++),
  'v-relink-other': () => openRelink((V.rl == null ? 0 : V.rl) + 1),
  'v-relink-ok': () => { const k = VP_FILES[V.rl].k; dlg.close(); V.ps = k === 'diff' ? 'mismatch' : null; renderPstat(); toast(k === 'same' ? '已重新連結影片，進度與學習卡都保留' : k === 'unknown' ? '已改用所選檔案，無法確認是否為同一部影片' : '已改用所選檔案，請留意字幕時間', { icon: 'link' }); },
  'v-demo': () => openVideoDemo(),
  'v-demo-set': el => {
    const k = el.dataset.k, v = el.dataset.v; dlg.close();
    if (k === 'ps') { clearInterval(vpTimer); V.ps = v === 'ok' ? null : v; renderPstat(true); }
    else if (k === 'subs') { if (v === 'none') { V.noSubs = true; renderSubsHead(); renderExtra(); renderCues(); updateCaption(0); } else vSubsBack(); }
    else if (k === 'rec') { V.recErr = true; renderExtra(); }
    else if (k === 'ai') { V.aiOff = v === 'off'; V.aiFail = v === 'fail'; toast(v === 'ok' ? 'AI 解釋恢復正常' : '之後按「解釋」就會看到這個狀態', { icon: 'sparkle', ms: 2400 }); }
    else if (k === 'ls') { V.ls.state = v; vLsRefresh(); }
  },
  'v-ps-ok': () => { V.ps = null; renderPstat(); },
  'v-ps-retry': () => { V.ps = 'opening'; renderPstat(); setTimeout(() => { if (V.ps === 'opening') { V.ps = null; renderPstat(); } }, RM ? 100 : 1200); },
  'v-mpv-install': () => {
    V.ps = 'installing'; V.inst = 0; renderPstat(true); clearInterval(vpTimer);
    vpTimer = setInterval(() => {
      if (V.ps !== 'installing' || !$('#pstat')) { clearInterval(vpTimer); return; }
      V.inst = Math.min(100, V.inst + (RM ? 50 : 8));
      const t = $('#instTxt'), b = $('#instBar'); if (t) t.textContent = `已完成 ${V.inst}%`; if (b) { b.style.transform = `scaleX(${V.inst / 100})`; b.parentElement.setAttribute('aria-valuenow', V.inst); }
      if (V.inst >= 100) { clearInterval(vpTimer); V.ps = null; renderPstat(); toast('mpv 已安裝，可以播放影片了', { icon: 'check' }); }
    }, 300);
  },
  'v-mpv-cancel': () => { clearInterval(vpTimer); V.ps = 'nompv'; renderPstat(true); toast('已取消安裝', { icon: 'info', ms: 2200 }); }
});
Object.assign(CHG, {
  'v-relink-var': el => openRelink(+el.value)
});
/* --- end:video --- */

/* --- ext:settings --- */
// 共用（其他區會呼叫，簽名不可改）：
// openAiSettingsDialog() → 在對話框裡開完整 AI 設定（影片選字解釋面板的「AI 設定」會用）
// 工具卡狀態共用 S.tools[k]（s: check|ok|none|manual|dl|extract|install|verify|cancelled|fail, p, reason）；改狀態後呼叫 refreshTool(k)，設定頁與其他畫面的同一張卡會一起更新。

/* ---------- 狀態與假資料 ---------- */
const SET_TOOL_NAMES = { mpv: ['mpv', '影片學習的播放器'], ffmpeg: ['FFmpeg', '為學習卡擷取原音片段'], whisper: ['whisper.cpp', '在自己的電腦產生字幕'], piper: ['Piper', '離線朗讀引擎，在這台電腦把卡片念出來'] };
const SET_TOOL_MB = { mpv: 34, ffmpeg: 78, whisper: 148, piper: 22 };
const SET_FAIL = {
  net: '無法連線下載。請檢查網路連線後重試。',
  stall: '下載停滯超過 30 秒，已中止。',
  verify: '驗證失敗：檔案的 SHA-256 與預期不符，已刪除下載內容。',
  access: '無法寫入安裝資料夾。請確認檔案沒有被其他程式使用。',
  other: '原因：磁碟空間不足（需要 120 MB）。'
};
Object.assign(S.tools.piper, { s: 'none', p: 0, failOnce: true });

PROFILES.forEach(p => { p.saved = true; p.adv = {}; p.url = ''; p.keySaved = p.provider !== 'Ollama'; p.models = p.provider === 'Gemini' ? ['gemini-2.5-flash', 'gemini-2.5-pro'] : [p.model]; });
Object.assign(S.ai, { edit: S.ai.active, step: null, ctx: 'page', am: null, timer: null, advOpen: false });
const AI_PROVS = ['Gemini', 'OpenAI', 'Claude', 'Ollama', 'OpenAI 相容端點'];
const AI_SUGG = {
  Gemini: ['gemini-2.5-flash', 'gemini-2.5-pro', 'gemini-2.5-flash-lite'],
  OpenAI: ['gpt-5', 'gpt-5-mini', 'gpt-4.1'],
  Claude: ['claude-sonnet-5-5', 'claude-haiku-5-5', 'claude-opus-5-5'],
  Ollama: ['llama3.1:8b', 'qwen2.5:7b', 'gemma3:4b'],
  'OpenAI 相容端點': []
};
const isCustom = p => p.provider === 'OpenAI 相容端點';
const editProfile = () => PROFILES.find(x => x.id === S.ai.edit) || null;
const activeProfile = () => PROFILES.find(x => x.id === S.ai.active) || null;

const VLANG = { all: '所有語言', en_US: '英文（美國）', en_GB: '英文（英國）', zh_CN: '中文（簡體）', fr_FR: '法文', de_DE: '德文', es_ES: '西班牙文' };
const VOICES = [
  { id: 'en_US-lessac-medium', name: 'Lessac', lang: 'en_US', q: '中等品質', mb: 61, dl: true },
  { id: 'en_US-amy-medium', name: 'Amy', lang: 'en_US', q: '中等品質', mb: 63, dl: false },
  { id: 'en_US-ryan-high', name: 'Ryan', lang: 'en_US', q: '高品質', mb: 116, dl: false },
  { id: 'en_GB-alan-medium', name: 'Alan', lang: 'en_GB', q: '中等品質', mb: 63, dl: true },
  { id: 'en_GB-jenny_dioco-medium', name: 'Jenny', lang: 'en_GB', q: '中等品質', mb: 63, dl: false },
  { id: 'zh_CN-huayan-medium', name: 'Huayan', lang: 'zh_CN', q: '中等品質', mb: 63, dl: false },
  { id: 'fr_FR-siwis-medium', name: 'Siwis', lang: 'fr_FR', q: '中等品質', mb: 63, dl: false },
  { id: 'de_DE-thorsten-medium', name: 'Thorsten', lang: 'de_DE', q: '中等品質', mb: 63, dl: false },
  { id: 'es_ES-davefx-medium', name: 'Davefx', lang: 'es_ES', q: '中等品質', mb: 63, dl: false }
];
S.speech = { voice: 'en_US-lessac-medium', model: 'ok', catalogFail: false, cacheMB: 12, custom: '' };
S.vm = { step: 'list', lang: 'all', only: false, loading: false, fail: false, dl: null, status: '', exe: '', model: '', err: '', msg: '', t: null, dlT: null };
S.bk = { last: null, restore: 'ok', export: 'ok', busy: false };
S.upd = { st: 'idle', p: 0, cur: '1.0.0', ver: '1.4.0', noinstall: false, snooze: false, note: null, next: 'avail', dl: 'ok', restart: 'idle', timer: null };
const BK_FILE = { name: 'NootBook-個人備份-2026-12-10.nootbackup', date: '2026-12-10 21:42', ver: '1.0.0', fav: 12, notes: 5, reviews: 214, pos: 3 };

/* ---------- 離線語音 ---------- */
function speechCurHTML() {
  const s = S.speech, v = VOICES.find(x => x.id === s.voice);
  let help, btns = `<button type="button" class="btn btn-sm" data-action="vm-open">管理語音包</button>`;
  const ok = s.model === 'ok';
  if (s.model === 'none') help = '<span class="set-st">尚未選用離線語音。到「管理語音包」挑一個聲音，就能在沒有原音時朗讀卡片。</span>';
  else if (s.model === 'partial') { help = `<span class="set-st err">${icon('info')}模型檔案不完整（找不到 .onnx.json 設定檔）。請重新下載這個語音，或換一個聲音。</span>`; btns = `<button type="button" class="btn btn-sm btn-primary" data-action="vm-open">重新下載或更換</button>`; }
  else if (s.model === 'unreadable') { help = `<span class="set-st err">${icon('info')}無法讀取語音模型。檔案可能被移動、刪除或損毀。</span>`; btns = `<button type="button" class="btn btn-sm btn-primary" data-action="vm-open">更換語音</button>`; }
  else help = s.custom ? `<span class="mono">${esc(s.custom)}</span> · 自行指定的模型` : `<span class="mono">${esc(v.id)}</span> · ${VLANG[v.lang]} · ${v.q}`;
  if (ok) btns = `<button type="button" class="btn btn-sm" data-action="speak" data-text="We have to follow our passions.">${icon('speaker')}試聽</button>` + btns;
  return setRow('目前使用的語音', help, btns).replace('class="set-row"', 'class="set-row" id="speechCur"');
}
function speechCurRefresh() { const r = $('#speechCur'); if (r) r.outerHTML = speechCurHTML(); }
function speechCacheHTML() { const n = S.speech.cacheMB; return setRow('朗讀快取', n ? `已使用 ${n} MB` : '目前沒有快取', `<button type="button" class="btn btn-sm btn-ghost" data-action="speech-clear" ${n ? '' : 'disabled'}>清除朗讀快取</button>`).replace('class="set-row"', 'class="set-row" id="speechCache"'); }
function speechSection() {
  const st = S.set;
  return `<section class="set-sec" id="sec-speech"><h2>離線語音</h2><p class="muted">沒有原音時，用 Piper 在這台電腦朗讀卡片，文字不會離開電腦。</p>
      ${setRow('預設朗讀速度', '', `<select class="select" aria-label="預設朗讀速度" data-change="set" data-k="ttsRate">${['0.75', '0.9', '1.0', '1.1'].map(v => `<option ${v === st.ttsRate ? 'selected' : ''}>${v}×</option>`).join('')}</select>`)}
      ${toolRow('piper', ...SET_TOOL_NAMES.piper, '-sp')}
      ${speechCurHTML()}
      ${speechCacheHTML()}
      <details class="adv" data-set-adv="sp"><summary>${icon('chevRight')}原型：預覽各種狀態</summary><p class="help" style="margin:4px 0 12px">這一區只在原型裡出現，用來檢視不同狀態；正式版沒有。</p>
        <div class="form-grid">
          <div class="field"><label for="demoSp">目前使用的語音</label><select class="select" id="demoSp" data-change="set-demo" data-k="speech"><option value="ok">正常</option><option value="none">尚未選用離線語音</option><option value="partial">模型檔案不完整</option><option value="unreadable">無法讀取模型</option></select></div>
          <div class="field"><label for="demoCat">下次開啟語音包時的線上目錄</label><select class="select" id="demoCat" data-change="set-demo" data-k="catalog"><option value="ok">載入成功</option><option value="fail">載入失敗</option></select></div>
        </div></details>
    </section>`;
}

const vmVisible = () => VOICES.filter(x => (S.vm.lang === 'all' || x.lang === S.vm.lang) && (!S.vm.only || x.dl) && (!S.vm.fail || x.dl));
function vmRow(x) {
  const v = S.vm, using = S.speech.voice === x.id && S.speech.model !== 'none' && !S.speech.custom, dling = v.dl && v.dl.id === x.id;
  const acts = dling
    ? `<div class="set-vdl"><div class="progress" role="progressbar" aria-label="下載 ${esc(x.name)}" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${v.dl.p}"><i id="vmBar" style="transform:scaleX(${v.dl.p / 100})"></i></div><span class="num help" id="vmPct">${v.dl.p}%</span><button type="button" class="btn btn-sm" data-action="vm-cancel">取消</button></div>`
    : `<button type="button" class="btn btn-sm" data-action="vm-try" data-id="${x.id}" aria-label="試聽 ${esc(x.name)}">${icon('speaker')}試聽</button>${using ? '' : `<button type="button" class="btn btn-sm ${x.dl ? '' : 'btn-primary'}" data-action="vm-use" data-id="${x.id}" ${v.dl ? 'disabled' : ''}>${x.dl ? '使用此聲音' : '下載並使用'}</button>`}`;
  return `<li class="set-voice${using ? ' is-use' : ''}"><div class="od-field"><b>${esc(x.name)}${using ? '<span class="tag ok">使用中</span>' : ''}</b><small>${VLANG[x.lang]} · ${x.q} · <span class="mono">${x.id}</span></small></div><span class="set-vstat${x.dl ? ' on' : ''}">${x.dl ? '已下載' : '未下載'}</span><span class="num muted set-vmb">${x.mb} MB</span><div class="set-vact">${acts}</div></li>`;
}
function vmListHTML() {
  const v = S.vm;
  if (v.loading) return `<p class="set-empty" role="status">${icon('loader', 'spin')} 正在載入 Piper 語音目錄…</p>`;
  const rows = vmVisible();
  const fail = v.fail ? `<div class="set-fail" role="alert">${icon('info')}<div class="od-field"><b>目前無法載入線上目錄</b><small>請確認網路連線。下面只列出已下載的語音，仍可選用。</small></div><button type="button" class="btn btn-sm" data-action="vm-reload">${icon('refresh')}重新載入目錄</button></div>` : '';
  const empty = `<div class="set-empty">沒有符合篩選條件的語音。<br><button type="button" class="btn btn-sm btn-ghost" data-action="vm-clear" style="margin-top:8px">清除篩選</button></div>`;
  const piper = S.tools.piper.s === 'ok' ? '' : `<p class="inline-msg warn">${icon('info')}還沒有安裝 Piper。語音包可以先下載，要朗讀前請先到「設定 › 離線語音」安裝 Piper。</p>`;
  return `${fail}${piper}${rows.length ? `<ul class="set-voices" role="list">${rows.map(vmRow).join('')}</ul>` : empty}<p class="help" id="vmStatus" role="status" aria-live="polite">${esc(v.status)}</p>`;
}
function vmBody() {
  const v = S.vm;
  if (v.step === 'adv') return `<p class="muted">已經有 Piper 與 .onnx 語音模型的話，可以直接指定位置。兩個欄位都留空時，會使用上面選好的語音包。</p>
    <div class="field"><label for="vmExe">Piper 執行檔</label><div class="od-row"><input class="input od-fill mono" id="vmExe" data-input="vm-exe" placeholder="留空使用自動偵測的 Piper" value="${esc(v.exe)}" autocomplete="off"><button type="button" class="btn" data-action="vm-exe-pick">${icon('folder')}選擇</button></div></div>
    <div class="field"><label for="vmModel">語音模型</label><div class="od-row"><input class="input od-fill mono" id="vmModel" data-input="vm-model" placeholder="尚未選擇 .onnx 模型" value="${esc(v.model)}" autocomplete="off" aria-describedby="vmModelErr vmModelHelp" ${v.err ? 'aria-invalid="true"' : ''}><button type="button" class="btn" data-action="vm-model-pick">${icon('file')}選擇 .onnx 模型</button></div><p class="help" id="vmModelHelp">同一個資料夾需要有同名的 .onnx.json 設定檔。</p><p class="set-err" id="vmModelErr" role="alert" ${v.err ? '' : 'hidden'}>${esc(v.err)}</p></div>
    <p class="inline-msg ok" id="vmAdvMsg" role="status" ${v.msg ? '' : 'hidden'}>${icon('check')}${esc(v.msg)}</p>`;
  return `<p class="muted">Piper 語音包下載後在這台電腦朗讀，不需要網路。挑一個聲音，按「下載並使用」。</p>
    <div class="od-cluster" style="gap:16px"><div class="field" style="min-width:200px"><label for="vmLang">語言</label><select class="select" id="vmLang" data-change="vm-lang">${Object.entries(VLANG).map(([k, l]) => `<option value="${k}" ${k === v.lang ? 'selected' : ''}>${l}</option>`).join('')}</select></div>
    <label class="check" style="align-self:flex-end;min-height:36px;align-items:center"><input type="checkbox" data-change="vm-only" ${v.only ? 'checked' : ''}><span>只顯示已下載</span></label></div>
    <div id="vmWrap">${vmListHTML()}</div>`;
}
function vmFoot() {
  if (S.vm.step === 'adv') return `<button type="button" class="btn btn-ghost" data-action="vm-back">${icon('arrowLeft')}返回語音包</button><span class="od-fill"></span><button type="button" class="btn btn-primary" data-action="vm-adv-save">儲存設定</button>`;
  return `<button type="button" class="btn btn-ghost" data-action="vm-adv">進階：使用既有模型</button><span class="od-fill"></span><button type="button" class="btn btn-primary" data-action="dlg-close">關閉</button>`;
}
const vmOn = () => dlg.open && dlg.classList.contains('set-dlg-vm');
function vmPaint(focus) {
  if (!vmOn()) return;
  $('#dlgTitle').textContent = S.vm.step === 'adv' ? '離線朗讀設定' : '離線朗讀 · Piper 語音包';
  $('.dlg-body', dlg).innerHTML = vmBody(); $('.dlg-foot', dlg).innerHTML = vmFoot();
  if (focus) { const f = $(focus, dlg); if (f) f.focus(); }
}
function vmPaintList(focus) { const w = $('#vmWrap'); if (!w) return; w.innerHTML = vmListHTML(); if (focus) { const f = $(focus, dlg); if (f) f.focus(); } }
function vmLoad() {
  const v = S.vm; v.loading = true; v.fail = false; v.status = ''; vmPaintList();
  clearTimeout(v.t);
  v.t = setTimeout(() => { v.loading = false; v.fail = S.speech.catalogFail; v.status = v.fail ? '' : `可選擇 ${VOICES.length} 組聲音。`; if (v.fail) S.speech.catalogFail = false; vmPaintList(v.fail ? '[data-action="vm-reload"]' : ''); }, RM ? 50 : 800);
}
function vmOpen() {
  const v = S.vm; clearInterval(v.dlT); v.dl = null; Object.assign(v, { step: 'list', lang: 'all', only: false, err: '', msg: '', loading: true, fail: false, status: '' });
  openDialog({ title: '離線朗讀 · Piper 語音包', body: vmBody(), foot: vmFoot() });
  dlg.classList.add('set-dlg-vm');
  vmLoad();
}
function vmUse(x) {
  S.speech.voice = x.id; S.speech.model = 'ok'; S.speech.custom = '';
  S.vm.status = `已選用 ${x.name}。之後沒有原音的卡片會用這個聲音朗讀。`;
  speechCurRefresh(); vmPaintList(`[data-action="vm-try"][data-id="${x.id}"]`);
}

/* ---------- 工具卡 ---------- */
function toolRow(k, name, use, sfx = '') {
  const t = S.tools[k], mb = SET_TOOL_MB[k] || 50, pct = Math.round(t.p || 0);
  const ind = txt => `<div class="od-stack" style="--od-gap:4px"><span class="state" role="status">${txt}</span><div class="progress set-ind" aria-hidden="true"><i></i></div></div>`;
  let state, btn = '';
  const inst = (label, primary = true) => `<button type="button" class="btn btn-sm ${primary ? 'btn-primary' : ''}" data-action="tool-install" data-id="${k}">${icon('import')}${label}</button>`;
  const lbl = k === 'piper' ? '安裝 Piper' : '安裝';
  switch (t.s) {
    case 'check': state = `<span class="state" role="status">${icon('loader', 'spin')}正在檢查安裝狀態…</span>`; break;
    case 'ok': state = '<span class="status-dot on">已安裝</span>'; btn = `<button type="button" class="btn btn-sm btn-ghost" data-action="tool-reinstall" data-id="${k}">重新安裝</button>`; break;
    case 'manual': state = '<span class="state">未安裝。這個平台需手動設定執行檔。</span>'; btn = `<button type="button" class="btn btn-sm" data-action="toast-demo" data-msg="選擇 ${esc(name)} 執行檔（原型示意）">${icon('folder')}選擇執行檔</button>`; break;
    case 'dl': {
      const got = t.mb != null ? t.mb : (mb * pct / 100);
      state = `<div class="od-stack" style="--od-gap:4px"><span class="state num" role="status">正在下載… ${(+got).toFixed(1)} / ${mb} MB（${pct}%）</span><div class="progress" role="progressbar" aria-label="下載 ${esc(name)}" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${pct}"><i style="transform:scaleX(${pct / 100})"></i></div></div>`;
      btn = `<button type="button" class="btn btn-sm" data-action="tool-cancel" data-id="${k}">取消</button>`; break;
    }
    case 'extract': state = ind('正在解壓縮…'); btn = `<button type="button" class="btn btn-sm" data-action="tool-cancel" data-id="${k}">取消</button>`; break;
    case 'install': state = ind('正在安裝套件…'); btn = `<button type="button" class="btn btn-sm" data-action="tool-cancel" data-id="${k}">取消</button>`; break;
    case 'verify': state = ind('正在確認安裝結果…'); break;
    case 'cancelled': state = '<span class="state">已取消安裝。</span>'; btn = inst(lbl); break;
    case 'fail': state = `<span class="state err" role="alert">${icon('info')}安裝失敗。${esc(SET_FAIL[t.reason] || SET_FAIL.other)}</span>`; btn = `<button type="button" class="btn btn-sm btn-primary" data-action="tool-install" data-id="${k}">${icon('refresh')}重試</button>`; break;
    default: state = '<span class="state">未安裝。下載需要網路連線。</span>'; btn = inst(lbl);
  }
  return `<div class="set-row tool-row" id="tool-${k}${sfx}" data-tool="${k}" data-sfx="${sfx}"><div class="od-field"><b>${name}</b><small>${use}</small></div><div class="ctl">${state}${btn}</div></div>`;
}
function refreshTool(k, focus) {
  $$(`[data-tool="${k}"]`).forEach(row => { row.outerHTML = toolRow(k, ...SET_TOOL_NAMES[k], row.dataset.sfx || ''); });
  if (focus) { const b = $(`[data-tool="${k}"] ${focus}`); if (b) b.focus(); }
}
function toolRun(k) {
  const t = S.tools[k], mb = SET_TOOL_MB[k], nm = SET_TOOL_NAMES[k][0];
  clearInterval(t.timer); Object.assign(t, { s: 'dl', p: 0, reason: null, n: 0 }); refreshTool(k, '[data-action="tool-cancel"]');
  t.timer = setInterval(() => {
    if (t.s === 'dl') {
      t.p = Math.min(100, t.p + (RM ? 34 : 7)); t.mb = mb * t.p / 100;
      if (t.failOnce && t.p >= 40) { clearInterval(t.timer); t.failOnce = false; Object.assign(t, { s: 'fail', reason: 'net' }); refreshTool(k, '[data-action="tool-install"]'); return; }
      if (t.p >= 100) { t.s = 'extract'; t.n = 0; }
    } else if (++t.n >= (RM ? 1 : 3)) {
      t.n = 0;
      if (t.s === 'extract') t.s = 'install'; else if (t.s === 'install') t.s = 'verify';
      else { clearInterval(t.timer); t.s = 'ok'; refreshTool(k); toast(`${nm} 已安裝，已驗證 SHA-256`); speechCurRefresh(); return; }
    }
    refreshTool(k);
  }, 220);
}
function toolsSection() {
  const states = [['check', '正在檢查安裝狀態'], ['ok', '已安裝'], ['none', '未安裝（需要網路）'], ['manual', '未安裝（需手動設定的平台）'], ['dl', '下載中'], ['extract', '解壓縮中'], ['install', '安裝套件中'], ['verify', '確認安裝結果'], ['cancelled', '已取消'], ['fail:net', '失敗：網路'], ['fail:stall', '失敗：下載停滯'], ['fail:verify', '失敗：驗證'], ['fail:access', '失敗：檔案存取'], ['fail:other', '失敗：其他原因']];
  return `<section class="set-sec" id="sec-tools"><h2>媒體工具</h2><p class="muted">第一次需要時才下載，版本固定並驗證 SHA-256。</p>
      ${['mpv', 'ffmpeg', 'whisper'].map(k => toolRow(k, ...SET_TOOL_NAMES[k])).join('')}
      <details class="adv" data-set-adv="tl"><summary>${icon('chevRight')}原型：預覽各種狀態</summary><p class="help" style="margin:4px 0 12px">這一區只在原型裡出現。選一個工具與狀態，上方的卡片就會切換。FFmpeg 與 Piper 也可以直接按「安裝」，Piper 第一次安裝會示範失敗與重試。</p>
        <div class="od-cluster" style="align-items:flex-end;gap:12px"><div class="field"><label for="tdTool">工具</label><select class="select" id="tdTool">${['mpv', 'ffmpeg', 'whisper', 'piper'].map(k => `<option value="${k}">${SET_TOOL_NAMES[k][0]}</option>`).join('')}</select></div>
        <div class="field"><label for="tdState">狀態</label><select class="select" id="tdState">${states.map(([v, l]) => `<option value="${v}">${l}</option>`).join('')}</select></div>
        <button type="button" class="btn" data-action="tool-demo">套用</button></div></details>
    </section>`;
}

/* ---------- AI 供應商 ---------- */
function aiModelList(p) {
  if (!p.models.length) return '<p class="set-empty">目前沒有模型。按「新增模型」從建議清單挑選，或手動輸入模型 ID。</p>';
  return `<ul class="set-models" role="list">${p.models.map(m => { const def = m === p.model; return `<li class="set-model${def ? ' is-def' : ''}"><button type="button" class="set-model-pick" data-action="ai-model-def" data-m="${esc(m)}" aria-pressed="${def}"><span class="mono">${esc(m)}</span>${def ? '<span class="tag ok">預設模型</span>' : '<span class="help">點選設為預設</span>'}</button><button type="button" class="icon-btn" data-action="ai-model-rm" data-m="${esc(m)}" aria-label="移除模型 ${esc(m)}" data-tip="移除模型">${icon('x')}</button></li>`; }).join('')}</ul>`;
}
function aiBody(d = '') {
  const p = editProfile(), ap = activeProfile(), on = S.ai.enabled && ap, tm = S.ai.testMsg, ts = S.ai.testing;
  const cur = on
    ? `<div class="set-cur"><div class="od-field"><b>目前用於分析</b><small>${esc(ap.name)} · <span class="mono">${esc(ap.model || '尚未選擇模型')}</span></small></div><button type="button" class="btn btn-sm" data-action="ai-disable">停用 AI 分析</button></div>`
    : `<div class="set-cur off"><div class="od-field"><b>AI 分析已停用</b><small>建卡、翻譯與解說都改為手動。選一組已儲存的設定，按「啟用已儲存設定」就能重新開啟。</small></div></div>`;
  const chips = `<p class="label" style="margin:12px 0 8px">已儲存的設定</p><div class="profiles">${PROFILES.map(x => `<button type="button" class="profile" aria-pressed="${x.id === S.ai.edit}" data-action="ai-profile" data-id="${x.id}"><b>${x.name ? esc(x.name) : '未命名設定'}</b><small>${esc(x.provider)} · <span class="mono">${esc(x.model || '無模型')}</span></small>${on && x.id === S.ai.active ? '<small style="color:var(--accent-text);font-weight:650">使用中</small>' : !x.saved ? '<small style="color:var(--hit);font-weight:650">尚未儲存</small>' : ''}</button>`).join('')}<button type="button" class="profile" data-action="ai-new" style="place-content:center;justify-items:center;color:var(--text-2)">${icon('plus')}<small>新增設定</small></button></div>`;
  if (!p) return cur + chips + '<p class="set-empty">還沒有任何 AI 設定。按「新增設定」開始。</p>';
  const custom = isCustom(p), isOl = p.provider === 'Ollama', ad = p.adv || {};
  const keyHelp = p.keySaved ? '已儲存金鑰，留空可保留原值。' : (isOl || custom ? '服務無須驗證時可留空。' : '貼上供應商提供的 API 金鑰。金鑰只會加密保存在這台電腦。');
  const num = (k, label, ph, extra = '') => `<div class="field"><label for="${d}ai-${k}">${label}</label><input class="input" id="${d}ai-${k}" type="number" ${extra} placeholder="${ph}" value="${esc(ad[k] ?? '')}" data-input="ai-f" data-k="adv.${k}"></div>`;
  return `${cur}${chips}
    <div class="form-grid">
      <div class="field"><label for="${d}aiName">設定名稱</label><input class="input" id="${d}aiName" value="${esc(p.name)}" placeholder="例如：個人 Gemini" data-input="ai-f" data-k="name" aria-describedby="${d}aiNameErr" autocomplete="off"><p class="set-err" id="${d}aiNameErr" role="alert" hidden></p></div>
      <div class="field"><label for="${d}aiProv">供應商</label><select class="select" id="${d}aiProv" data-change="ai-prov">${AI_PROVS.map(v => `<option ${v === p.provider ? 'selected' : ''}>${v}</option>`).join('')}</select></div>
      <div class="field set-span"><label id="${d}aiModelsL">模型</label><div role="group" aria-labelledby="${d}aiModelsL">${aiModelList(p)}</div><div class="od-row" style="justify-content:space-between;margin-top:6px"><p class="help">點選一個模型設為預設，AI 分析會用預設模型。</p><button type="button" class="btn btn-sm" data-action="ai-model-add">${icon('plus')}新增模型</button></div><p class="set-err" id="${d}aiModelErr" role="alert" hidden></p></div>
      ${custom ? `<div class="field set-span"><label for="${d}aiUrl">API 端點</label><input class="input mono" id="${d}aiUrl" value="${esc(p.url)}" placeholder="https://example.com/v1" data-input="ai-f" data-k="url" aria-describedby="${d}aiUrlHelp ${d}aiUrlErr" autocomplete="off"><p class="help" id="${d}aiUrlHelp">支援 OpenAI 相容格式的服務，例如自己架設的閘道或本機伺服器。</p><p class="set-err" id="${d}aiUrlErr" role="alert" hidden></p></div>` : ''}
      <div class="field set-span"><label for="${d}aiKey">API 金鑰</label><input class="input mono" id="${d}aiKey" type="password" placeholder="${p.keySaved ? '••••••••（已儲存）' : ''}" autocomplete="off" aria-describedby="${d}aiKeyHelp"><p class="help" id="${d}aiKeyHelp">${keyHelp}</p>${p.keySaved ? `<label class="check"><input type="checkbox" data-change="ai-chk" data-k="clearKey" ${p.clearKey ? 'checked' : ''}><span>儲存時清除原有金鑰</span></label>` : ''}</div>
    </div>
    <details class="adv" data-set-adv="ai" ${S.ai.advOpen ? 'open' : ''}><summary>${icon('chevRight')}進階分析參數</summary><p class="help" style="margin:4px 0 12px">欄位留空會採用預設值。變更後可先測試連線。</p>
      <div class="form-grid">
        ${num('batch', '每批最多台詞數', '預設 80')}${num('timeout', '每次請求逾時（秒）', '預設 120')}${num('inTok', '輸入 token 上限（估算）', '留空僅依句數分批')}${num('outTok', '輸出 token 上限', '留空採預設')}
        ${num('temp', 'Temperature', '0–2，依模型支援', 'step="0.1" min="0" max="2"')}${isOl ? num('numCtx', 'Ollama num_ctx', '留空採模型預設') : ''}
      </div>${isOl ? '' : `<label class="check" style="margin-top:12px"><input type="checkbox" data-change="ai-chk" data-k="maxCompl" ${p.maxCompl ? 'checked' : ''}><span>使用 max_completion_tokens（部分新模型需要，取代 max_tokens）</span></label>`}</details>
    <div class="od-cluster set-actions" style="margin-top:16px">
      ${ts ? `<button type="button" class="btn" data-action="ai-test-cancel">${icon('x')}取消測試</button><span class="inline-msg" role="status">${icon('loader', 'spin')}${ts === 'chat' ? '正在測試基本聊天…' : '正在測試連線…'}</span>`
      : `<button type="button" class="btn" data-action="ai-test" data-mode="conn" data-d="${d}">${icon('link')}測試連線</button><button type="button" class="btn" data-action="ai-test" data-mode="chat" data-d="${d}">${icon('sparkle')}測試基本聊天</button>`}
      ${!ts && tm ? `<span class="inline-msg ${tm.ok === true ? 'ok' : tm.ok === false ? 'err' : ''}" role="status">${icon(tm.ok === true ? 'check' : 'info')}${esc(tm.text)}</span>` : ''}</div>
    <div class="od-cluster" style="margin-top:12px"><button type="button" class="btn btn-ghost" data-action="ai-remove" style="color:var(--danger)">${icon('trash')}移除設定</button><span class="od-fill"></span>
      <button type="button" class="btn" data-action="ai-save" data-d="${d}">${icon('check')}加密儲存</button>
      <button type="button" class="btn btn-primary" data-action="ai-use" ${!p.saved || (on && S.ai.active === p.id) ? 'disabled' : ''} ${!p.saved ? 'data-tip="先儲存才能啟用"' : ''}>${on && S.ai.active === p.id ? '使用中' : '啟用已儲存設定'}</button></div>`;
}
const AI_PRIVACY = 'AI 是選用功能，只在你要求時執行，而且只會送出字幕文字（原文、翻譯與相鄰上下文），不會送出影片、錄音、個人筆記或複習紀錄。金鑰以目前的 Windows 使用者加密保存在本機。';
function aiSection() { return `<section class="set-sec" id="sec-ai"><h2>AI</h2><p class="muted">${AI_PRIVACY}</p>${aiBody('')}</section>`; }
function aiRoot() { return dlg.open && S.ai.ctx === 'dlg' && !S.ai.step ? dlg : document; }
function rerenderAi(focus) {
  const sec = $('#sec-ai'); if (sec) sec.outerHTML = aiSection();
  const r = $('#aiDlgRoot'); if (r) r.innerHTML = aiBody('d');
  if (focus) { const f = aiRoot().querySelector(focus); if (f) f.focus(); }
}
function aiErr(id, msg, inputId) {
  const e = $('#' + id); if (e) { e.textContent = msg; e.hidden = false; }
  const i = $('#' + (inputId || '')); if (i) { i.setAttribute('aria-invalid', 'true'); i.focus(); }
}
function aiTestEnd(res) { S.ai.testing = false; S.ai.testMsg = res; rerenderAi('[data-action="ai-test"]'); }

// 新增模型（頁面內用獨立對話框；在 AI 設定對話框裡則換成同一個對話框的一個步驟）
function amHTML() {
  const p = editProfile(), am = S.ai.am, sug = AI_SUGG[p.provider] || [];
  const body = `<p class="muted">勾選要加入的模型，也可以直接輸入模型 ID。</p>
    ${sug.length ? `<fieldset class="set-am"><legend class="label">${esc(p.provider)} 的建議模型</legend>${sug.map(m => { const has = p.models.includes(m); return `<label class="check"><input type="checkbox" data-change="am-sel" data-m="${esc(m)}" ${has ? 'checked disabled' : am.sel.has(m) ? 'checked' : ''}><span><span class="mono">${esc(m)}</span>${has ? ' <span class="help">已在清單中</span>' : ''}</span></label>`; }).join('')}</fieldset>` : `<p class="set-empty">這個供應商沒有建議模型，請手動輸入模型 ID。</p>`}
    <div class="field"><label for="amManual">手動輸入模型 ID</label><input class="input mono" id="amManual" value="${esc(am.manual)}" placeholder="例如 ${esc(sug[0] || 'my-model-v1')}" data-input="am-manual" autocomplete="off" aria-describedby="amErr" ${am.err ? 'aria-invalid="true"' : ''}><p class="set-err" id="amErr" role="alert" ${am.err ? '' : 'hidden'}>${esc(am.err)}</p></div>`;
  const foot = `<button type="button" class="btn" data-action="am-cancel">取消</button><button type="button" class="btn btn-primary" data-action="am-add">加入清單</button>`;
  return { body, foot };
}
function aiDlgPaint(focus) {
  if (!(dlg.open && S.ai.ctx === 'dlg')) return;
  const st = S.ai.step, title = $('#dlgTitle'), body = $('.dlg-body', dlg), foot = $('.dlg-foot', dlg);
  if (st === 'add') { const h = amHTML(); title.textContent = '新增模型'; body.innerHTML = h.body; foot.innerHTML = h.foot; }
  else if (st === 'remove') { title.textContent = '移除這組設定？'; body.innerHTML = '<p>這組本機設定會被刪除；若正在使用，AI 分析會停用。</p>'; foot.innerHTML = '<button type="button" class="btn" data-action="ai-step-back">取消</button><button type="button" class="btn btn-danger" data-action="ai-remove-ok">移除</button>'; }
  else { title.textContent = 'AI 設定'; body.innerHTML = `<p class="muted">${AI_PRIVACY}</p><div id="aiDlgRoot">${aiBody('d')}</div>`; foot.innerHTML = '<button type="button" class="btn btn-primary" data-action="dlg-close">關閉</button>'; }
  const f = focus ? $(focus, dlg) : null; if (f) f.focus();
}
function aiRemoveDo() {
  const p = editProfile(); if (!p) return;
  const wasActive = S.ai.active === p.id;
  PROFILES.splice(PROFILES.indexOf(p), 1);
  S.ai.edit = PROFILES.length ? PROFILES[0].id : null;
  if (wasActive) { S.ai.enabled = false; S.ai.active = S.ai.edit; }
  if (!PROFILES.length) { S.ai.active = null; S.ai.enabled = false; }
  S.ai.testMsg = null;
  toast(wasActive ? '已移除設定，AI 分析已停用' : '已移除設定', { icon: 'trash' });
}
function openAiSettingsDialog() {
  S.ai.step = null;
  openDialog({ title: 'AI 設定', wide: true, body: `<p class="muted">${AI_PRIVACY}</p><div id="aiDlgRoot">${aiBody('d')}</div>`, foot: '<button type="button" class="btn btn-primary" data-action="dlg-close">關閉</button>' });
  S.ai.ctx = 'dlg';
}

/* ---------- 備份與更新 ---------- */
function backupSection() {
  return `<section class="set-sec" id="sec-backup"><h2>個人學習備份</h2><p class="muted">備份收藏、個人筆記、複習紀錄、練習進度與續播位置（.nootbackup），可以搬到另一台電腦還原。不含影片與跟讀錄音，也不含教材內容本身。</p>
      ${setRow('匯出個人備份', `<span id="bkLast">${S.bk.last ? `上次備份：${esc(S.bk.last)}` : '上次備份：尚未備份'}</span>`, `<button type="button" class="btn btn-sm btn-primary" id="bkExport" data-action="bk-export">${icon('export')}匯出個人備份</button>`)}
      ${setRow('還原個人備份', '選擇備份檔後會先顯示內容，確認才會取代目前的個人學習資料。', `<button type="button" class="btn btn-sm" id="bkRestore" data-action="bk-restore">${icon('import')}還原個人備份</button>`)}
      <p class="inline-msg" id="bkMsg" role="status" aria-live="polite" hidden></p>
      <details class="adv" data-set-adv="bk"><summary>${icon('chevRight')}原型：預覽各種結果</summary><p class="help" style="margin:4px 0 12px">這一區只在原型裡出現，用來檢視成功與失敗的畫面；正式版沒有。</p>
        <div class="form-grid"><div class="field"><label for="demoBkE">匯出結果</label><select class="select" id="demoBkE" data-change="set-demo" data-k="bkExport"><option value="ok">成功</option><option value="err">失敗：磁碟空間不足</option></select></div>
        <div class="field"><label for="demoBkR">選到的備份檔</label><select class="select" id="demoBkR" data-change="set-demo" data-k="bkRestore"><option value="ok">正常，還原成功</option><option value="apply">正常，但還原時失敗</option><option value="corrupt">檔案損毀或不是備份檔</option><option value="newer">來自較新的版本</option></select></div></div></details>
    </section>`;
}
function bkMsg(kind, text) { const m = $('#bkMsg'); if (!m) return; m.className = 'inline-msg ' + kind; m.innerHTML = icon(kind === 'ok' ? 'check' : 'info') + esc(text); m.hidden = false; }
function bkBusy(on, which, label) {
  S.bk.busy = on;
  const e = $('#bkExport'), r = $('#bkRestore'); if (!e || !r) return;
  e.disabled = r.disabled = on;
  e.innerHTML = icon(on && which === 'e' ? 'loader' : 'export', on && which === 'e' ? 'spin' : '') + (on && which === 'e' ? label : '匯出個人備份');
  r.innerHTML = icon(on && which === 'r' ? 'loader' : 'import', on && which === 'r' ? 'spin' : '') + (on && which === 'r' ? label : '還原個人備份');
}

function updPanel() {
  const u = S.upd, dis = u.noinstall;
  const B = (a, label, cls = '', ic = '') => `<button type="button" class="btn btn-sm ${cls}" data-action="${a}" ${dis ? 'disabled' : ''}>${ic ? icon(ic) : ''}${label}</button>`;
  let msg = 'MIT 授權 · 第三方授權列於 THIRD-PARTY-NOTICES', cls = '', btn = B('check-update', '檢查更新', '', 'refresh');
  if (u.st === 'checking') { msg = '正在檢查更新…'; btn = `<button type="button" class="btn btn-sm" disabled>${icon('loader', 'spin')}檢查中…</button>`; }
  else if (u.st === 'latest') { msg = '目前已是最新版本。'; cls = 'ok'; }
  else if (u.st === 'checkErr') { msg = '無法檢查更新。請確認網路連線後再試一次。'; cls = 'err'; btn = B('check-update', '重新檢查', '', 'refresh'); }
  else if (u.st === 'avail') { msg = `有新版 ${u.ver} 可下載。`; cls = 'acc'; btn = B('upd-download', '下載更新', 'btn-primary', 'import'); }
  else if (u.st === 'dl') { msg = `正在下載更新… ${Math.round(u.p)}%`; btn = `<button type="button" class="btn btn-sm" data-action="upd-cancel">取消下載</button>`; }
  else if (u.st === 'dlErr') { msg = '無法下載更新。連線中斷了，稍後可以再試一次。'; cls = 'err'; btn = B('upd-download', '重新下載', 'btn-primary', 'refresh'); }
  else if (u.st === 'ready') { msg = `新版 ${u.ver} 已下載完成。請先儲存手上的工作，再重新啟動安裝。`; cls = 'ok'; btn = B('upd-restart', '重新啟動並安裝', 'btn-primary', 'refresh'); }
  const prog = u.st === 'dl' ? `<div class="set-upd-prog"><div class="progress" role="progressbar" aria-label="下載更新" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${Math.round(u.p)}"><i id="updBar" style="transform:scaleX(${u.p / 100})"></i></div></div>` : '';
  const note = u.note ? `<p class="inline-msg ${u.note.kind}" role="alert">${icon('info')}${esc(u.note.text)}</p>` : '';
  const ni = dis ? `<p class="inline-msg warn" role="status">${icon('info')}這份 NootBook 不是用安裝檔安裝的，無法自動更新。請使用 Windows 安裝檔 Setup.exe 安裝 NootBook，之後就能在這裡檢查與安裝更新。</p>` : '';
  return `${setRow(`NootBook ${u.cur}`, `<span class="upd-st ${cls}" id="updMsg" role="status">${esc(msg)}</span>`, btn)}${prog}${note}${ni}`;
}
function aboutSection() {
  return `<section class="set-sec" id="sec-about"><h2>更新與關於</h2>
      <div id="updPanel">${updPanel()}</div>
      ${setRow('啟動時自動檢查更新', '有新版時會在視窗上方顯示通知。', `<label class="switch"><input type="checkbox" aria-label="啟動時自動檢查更新" data-change="set-bool" data-k="autoUpdate" ${S.set.autoUpdate ? 'checked' : ''}></label>`)}
      <details class="adv" data-set-adv="upd"><summary>${icon('chevRight')}原型：預覽各種結果</summary><p class="help" style="margin:4px 0 12px">這一區只在原型裡出現。先選好下一步的結果，再按上方的按鈕走流程；或用下面的按鈕直接看視窗上方的更新橫幅。</p>
        <div class="form-grid">
          <div class="field"><label for="demoUN">按「檢查更新」之後</label><select class="select" id="demoUN" data-change="set-demo" data-k="updNext"><option value="avail">有新版 1.4.0</option><option value="latest">已是最新版本</option><option value="err">檢查失敗</option></select></div>
          <div class="field"><label for="demoUD">按「下載更新」之後</label><select class="select" id="demoUD" data-change="set-demo" data-k="updDl"><option value="ok">下載完成</option><option value="err">下載失敗</option></select></div>
          <div class="field"><label for="demoUR">按「重新啟動並安裝」時</label><select class="select" id="demoUR" data-change="set-demo" data-k="updRestart"><option value="idle">沒有進行中的工作</option><option value="busy">筆記工作還在進行</option><option value="fail">重新啟動失敗</option></select></div>
          <div class="field"><label for="demoUI">這份 NootBook 的安裝方式</label><select class="select" id="demoUI" data-change="set-demo" data-k="updInst"><option value="installed">用安裝檔安裝</option><option value="setup">不是用 Setup.exe 安裝</option></select></div>
        </div>
        <div class="od-cluster" style="margin-top:12px"><button type="button" class="btn btn-sm" data-action="upd-demo" data-st="avail">模擬：有新版 1.4.0</button><button type="button" class="btn btn-sm" data-action="upd-demo" data-st="ready">模擬：已下載完成</button><button type="button" class="btn btn-sm btn-ghost" data-action="upd-demo" data-st="idle">重設</button></div></details>
    </section>`;
}
function updRefresh(focus) { const p = $('#updPanel'); if (p) p.innerHTML = updPanel(); if (focus) { const b = $(focus, $('#updPanel')); if (b) b.focus(); } }
function updSet(st, extra, focus) { clearTimeout(S.upd.timer); clearInterval(S.upd.timer); Object.assign(S.upd, extra || {}, { st, snooze: false }); updRefresh(focus === undefined ? '[data-action]:not([disabled])' : focus); updBannerSync(); }
function updBannerSync() {
  const b = $('#updBanner'), u = S.upd; if (!b) return;
  const show = (u.st === 'avail' || u.st === 'ready') && !u.snooze && !u.noinstall;
  b.hidden = !show; if (!show) { b.innerHTML = ''; return; }
  b.innerHTML = `${icon('import')}<span class="txt">${u.st === 'avail' ? `有新版 ${esc(u.ver)} 可以更新。` : `新版 ${esc(u.ver)} 已下載完成，重新啟動即可安裝。`}</span><button type="button" class="btn btn-sm btn-primary" data-action="upd-go">前往更新</button><button type="button" class="btn btn-sm btn-ghost" data-action="upd-later">稍後</button>`;
}

/* ---------- 處理器 ---------- */
Object.assign(ACT, {
  /* 離線語音 */
  'vm-open': () => vmOpen(),
  'vm-reload': () => { vmLoad(); },
  'vm-clear': () => { Object.assign(S.vm, { lang: 'all', only: false }); vmPaint('#vmLang'); },
  'vm-use': el => {
    const x = VOICES.find(v => v.id === el.dataset.id), v = S.vm; if (!x || v.dl) return;
    if (x.dl) { vmUse(x); return; }
    v.dl = { id: x.id, p: 0 }; v.status = `正在下載 ${x.name}…`; vmPaintList('[data-action="vm-cancel"]');
    clearInterval(v.dlT);
    v.dlT = setInterval(() => {
      v.dl.p = Math.min(100, v.dl.p + (RM ? 50 : 8));
      const bar = $('#vmBar'), pc = $('#vmPct'); if (bar) { bar.style.transform = `scaleX(${v.dl.p / 100})`; bar.parentNode.setAttribute('aria-valuenow', v.dl.p); } if (pc) pc.textContent = v.dl.p + '%';
      if (v.dl.p >= 100) { clearInterval(v.dlT); v.dl = null; x.dl = true; toast(`已下載並選用 ${x.name}`); vmUse(x); }
    }, 200);
  },
  'vm-cancel': () => { const v = S.vm; const id = v.dl && v.dl.id; clearInterval(v.dlT); v.dl = null; v.status = '已取消下載。'; vmPaintList(id ? `[data-action="vm-use"][data-id="${id}"]` : ''); },
  'vm-try': el => {
    const x = VOICES.find(v => v.id === el.dataset.id); if (!x) return;
    S.vm.status = '正在合成試聽…'; const s = $('#vmStatus'); if (s) s.textContent = S.vm.status;
    setTimeout(() => { S.vm.status = `正在試聽 ${x.name}。`; const s2 = $('#vmStatus'); if (s2) s2.textContent = S.vm.status; speak('We have to follow our passions.', +S.set.ttsRate.replace('×', '') || 1); }, RM ? 50 : 600);
  },
  'vm-adv': () => { S.vm.step = 'adv'; S.vm.err = ''; S.vm.msg = ''; vmPaint('#vmExe'); },
  'vm-back': () => { S.vm.step = 'list'; vmPaint('[data-action="vm-adv"]'); },
  'vm-exe-pick': () => { S.vm.exe = 'C:\\Tools\\piper\\piper.exe'; const i = $('#vmExe'); if (i) { i.value = S.vm.exe; i.focus(); } },
  'vm-model-pick': () => { S.vm.model = 'C:\\Voices\\en_US-amy-medium.onnx'; S.vm.err = ''; const i = $('#vmModel'), e = $('#vmModelErr'); if (i) { i.value = S.vm.model; i.removeAttribute('aria-invalid'); i.focus(); } if (e) e.hidden = true; },
  'vm-adv-save': () => {
    const v = S.vm, m = v.model.trim(); v.msg = '';
    let err = '';
    if (m && !/\.onnx$/i.test(m)) err = '語音模型必須是 .onnx 檔。請重新選擇。';
    else if (!m && v.exe.trim()) err = '指定了 Piper 執行檔時，也需要選擇語音模型（.onnx）。';
    if (err) { v.err = err; vmPaint('#vmModel'); return; }
    v.err = '';
    if (m) { S.speech.custom = m.split(/[\\/]/).pop(); S.speech.model = 'ok'; v.msg = '已儲存離線朗讀設定。之後會使用這個模型朗讀。'; speechCurRefresh(); toast('已儲存離線朗讀設定'); }
    else { S.speech.custom = ''; v.msg = '已儲存。兩個欄位都是空的，會使用語音包與自動偵測的 Piper。'; speechCurRefresh(); }
    vmPaint('#vmAdvMsg');
  },
  'speech-clear': () => { const n = S.speech.cacheMB ? 3 : 0; S.speech.cacheMB = 0; const c = $('#speechCache'); if (c) c.outerHTML = speechCacheHTML(); toast(`已清除 ${n} 個朗讀音檔。`, { icon: 'trash' }); },
  /* 工具卡 */
  'tool-install': el => toolRun(el.dataset.id),
  'tool-cancel': el => { const k = el.dataset.id, t = S.tools[k]; clearInterval(t.timer); t.s = 'cancelled'; t.p = 0; refreshTool(k, '[data-action="tool-install"]'); toast('已取消安裝', { icon: 'info' }); },
  'tool-reinstall': () => toast('已是最新的固定版本', { icon: 'info' }),
  'tool-demo': () => {
    const k = $('#tdTool').value, [s, r] = $('#tdState').value.split(':'), t = S.tools[k];
    clearInterval(t.timer); Object.assign(t, { s, p: s === 'dl' ? 62 : 0, mb: undefined, reason: r || null }); refreshTool(k);
  },
  /* AI 供應商 */
  'ai-profile': el => { clearTimeout(S.ai.timer); S.ai.testing = false; S.ai.edit = el.dataset.id; S.ai.testMsg = null; rerenderAi(`[data-action="ai-profile"][data-id="${el.dataset.id}"]`); },
  'ai-new': () => { const p = { id: newId('p'), name: '', provider: 'Gemini', model: '', models: [], saved: false, keySaved: false, adv: {}, url: '' }; PROFILES.push(p); clearTimeout(S.ai.timer); S.ai.testing = false; S.ai.edit = p.id; S.ai.testMsg = null; rerenderAi(S.ai.ctx === 'dlg' ? '#daiName' : '#aiName'); },
  'ai-disable': () => { S.ai.enabled = false; rerenderAi('[data-action="ai-use"]'); toast('已停用 AI 分析', { icon: 'info', action: () => { S.ai.enabled = true; rerenderAi(); }, label: '復原' }); },
  'ai-use': () => { const p = editProfile(); if (!p || !p.saved) return; S.ai.active = p.id; S.ai.enabled = true; rerenderAi('[data-action="ai-disable"]'); toast(`已啟用「${p.name}」，之後的 AI 分析會用 ${p.model}`); },
  'ai-model-def': el => { const p = editProfile(); p.model = el.dataset.m; rerenderAi(`[data-action="ai-model-def"][data-m="${CSS.escape(el.dataset.m)}"]`); },
  'ai-model-rm': el => {
    const p = editProfile(), m = el.dataset.m, i = p.models.indexOf(m), wasDef = p.model === m; p.models.splice(i, 1); if (wasDef) p.model = p.models[0] || '';
    rerenderAi('[data-action="ai-model-add"]');
    toast(`已移除模型 ${m}`, { icon: 'trash', action: () => { p.models.splice(i, 0, m); if (wasDef) p.model = m; rerenderAi(); }, label: '復原' });
  },
  'ai-model-add': () => {
    S.ai.am = { sel: new Set(), manual: '', err: '' };
    if (S.ai.ctx === 'dlg') { S.ai.step = 'add'; aiDlgPaint('#amManual'); return; }
    const h = amHTML(); openDialog({ title: '新增模型', body: h.body, foot: h.foot }); dlg.classList.add('set-dlg-narrow');
  },
  'am-cancel': () => { if (S.ai.ctx === 'dlg') { S.ai.step = null; aiDlgPaint('[data-action="ai-model-add"]'); } else dlg.close(); },
  'am-add': () => {
    const p = editProfile(), am = S.ai.am, picks = [...am.sel], manual = am.manual.trim();
    const fail = msg => { am.err = msg; const e = $('#amErr'), i = $('#amManual'); if (e) { e.textContent = msg; e.hidden = false; } if (i) { i.setAttribute('aria-invalid', 'true'); i.focus(); } };
    if (!picks.length && !manual) return fail('請勾選模型或輸入模型 ID。');
    if (manual) {
      if (!/^[A-Za-z0-9][A-Za-z0-9._:\/-]{0,127}$/.test(manual)) return fail('請輸入有效的模型 ID。');
      if (p.models.includes(manual) || picks.includes(manual)) return fail('這個模型已在清單中。');
      picks.push(manual);
    }
    p.models.push(...picks); if (!p.model) p.model = picks[0];
    toast(`已加入 ${picks.length} 個模型`);
    if (S.ai.ctx === 'dlg') { S.ai.step = null; aiDlgPaint(); rerenderAi('[data-action="ai-model-add"]'); } else { dlg.close(); rerenderAi('[data-action="ai-model-add"]'); }
  },
  'ai-test': el => {
    const p = editProfile(), mode = el.dataset.mode, d = el.dataset.d || '';
    if (!p.models.length) { S.ai.testMsg = { ok: false, text: '請先加入至少一個模型，再測試。' }; rerenderAi('[data-action="ai-model-add"]'); return; }
    if (isCustom(p) && !p.url.trim()) { S.ai.testMsg = { ok: false, text: '請先填入 API 端點，再測試。' }; rerenderAi(`#${d}aiUrl`); return; }
    S.ai.testing = mode; S.ai.testMsg = null; rerenderAi('[data-action="ai-test-cancel"]');
    S.ai.timer = setTimeout(() => {
      const t = mode === 'chat' ? '基本聊天' : '連線';
      if (p.provider === 'Ollama') aiTestEnd({ ok: false, text: '連不到 http://localhost:11434，請確認 Ollama 已啟動。' });
      else if (mode === 'chat') aiTestEnd({ ok: true, text: `基本聊天成功。${p.model} 回覆：「Hello! How can I help?」（用時 1.4 秒）` });
      else aiTestEnd({ ok: true, text: `${t}成功，模型回應正常（原型示意）` });
    }, RM ? 100 : (mode === 'chat' ? 2400 : 1200));
  },
  'ai-test-cancel': () => { clearTimeout(S.ai.timer); S.ai.testing = false; S.ai.testMsg = { ok: null, text: '已取消測試。' }; rerenderAi('[data-action="ai-test"]'); },
  'ai-save': el => {
    const p = editProfile(), d = el.dataset.d || '';
    $$(`#${d}aiNameErr,#${d}aiModelErr,#${d}aiUrlErr`).forEach(e => { e.hidden = true; });
    $$(`#${d}aiName,#${d}aiUrl`).forEach(i => i.removeAttribute('aria-invalid'));
    if (!p.name.trim()) return aiErr(d + 'aiNameErr', '請輸入設定名稱。', d + 'aiName');
    if (isCustom(p) && !p.url.trim()) return aiErr(d + 'aiUrlErr', '請輸入 API 端點。', d + 'aiUrl');
    if (!p.models.length) { const e = $('#' + d + 'aiModelErr'); if (e) { e.textContent = '請至少加入一個模型。'; e.hidden = false; } const b = aiRoot().querySelector('[data-action="ai-model-add"]'); if (b) b.focus(); return; }
    const k = $('#' + d + 'aiKey'); if (k && k.value) p.keySaved = true; if (p.clearKey) { p.keySaved = false; p.clearKey = false; }
    p.saved = true; rerenderAi('[data-action="ai-use"]'); toast('已加密儲存 AI 設定');
  },
  'ai-remove': () => {
    if (S.ai.ctx === 'dlg') { S.ai.step = 'remove'; aiDlgPaint('[data-action="ai-remove-ok"]'); return; }
    confirmDlg({ title: '移除這組設定？', msg: '這組本機設定會被刪除；若正在使用，AI 分析會停用。', ok: '移除', danger: true, onOk: () => { aiRemoveDo(); rerenderAi(); } });
  },
  'ai-remove-ok': () => { aiRemoveDo(); S.ai.step = null; aiDlgPaint(); rerenderAi(); },
  'ai-step-back': () => { S.ai.step = null; aiDlgPaint('[data-action="ai-remove"]'); },
  /* 備份 */
  'bk-export': () => {
    if (S.bk.busy) return; bkBusy(true, 'e', '正在匯出…');
    setTimeout(() => {
      bkBusy(false);
      if (S.bk.export === 'err') { bkMsg('err', '無法匯出個人備份。目的地的磁碟空間不足，請換一個位置再試。'); toast('匯出失敗', { icon: 'info' }); }
      else { const nm = 'NootBook-個人備份-2026-12-16.nootbackup'; S.bk.last = '2026-12-16 剛剛'; const l = $('#bkLast'); if (l) l.textContent = `上次備份：${S.bk.last}`; bkMsg('ok', `已匯出 ${nm}：收藏 ${S.fav.size} 張、個人筆記 ${Object.keys(S.notes).length} 則、複習紀錄與續播位置。`); toast(`已匯出 ${nm}`); }
      const b = $('#bkExport'); if (b) b.focus();
    }, RM ? 100 : 900);
  },
  'bk-restore': () => {
    if (S.bk.busy) return; bkBusy(true, 'r', '正在讀取備份檔…');
    const m = $('#bkMsg'); if (m) m.hidden = true;
    setTimeout(() => {
      bkBusy(false); const b = $('#bkRestore');
      if (S.bk.restore === 'corrupt') { bkMsg('err', '這個檔案不是有效的 NootBook 個人備份，或已經損毀。目前的資料沒有被變更。'); if (b) b.focus(); return; }
      if (S.bk.restore === 'newer') { bkMsg('err', '這個備份來自較新的 NootBook（1.5.0）。請先更新 NootBook 再還原。目前的資料沒有被變更。'); if (b) b.focus(); return; }
      const f = BK_FILE;
      openDialog({
        title: '還原個人備份',
        body: `<p>還原會以備份取代目前的複習紀錄、收藏、個人筆記和播放位置。這個動作無法復原。</p>
          <dl class="set-kv"><dt>備份檔</dt><dd class="mono">${esc(f.name)}</dd><dt>備份日期</dt><dd>${f.date}（NootBook ${f.ver}）</dd><dt>備份內容</dt><dd>收藏 ${f.fav} 張學習卡、個人筆記 ${f.notes} 則、複習紀錄 ${f.reviews} 筆、續播位置 ${f.pos} 個</dd><dt>目前的資料</dt><dd>收藏 ${S.fav.size} 張學習卡、個人筆記 ${Object.keys(S.notes).length} 則<span class="help">（會被取代）</span></dd></dl>
          <p class="help">不含影片與跟讀錄音。想保險一點，可以先匯出目前的資料。</p>`,
        foot: '<button type="button" class="btn" data-action="dlg-close">取消</button><button type="button" class="btn btn-ghost" data-action="bk-export-first">先匯出目前資料</button><span class="od-fill"></span><button type="button" class="btn btn-danger" data-action="bk-restore-ok">還原個人備份</button>'
      });
      dlg.classList.add('set-dlg-narrow');
    }, RM ? 100 : 700);
  },
  'bk-export-first': () => { dlg.close(); ACT['bk-export'](); },
  'bk-restore-ok': () => {
    dlg.close(); bkBusy(true, 'r', '正在還原…');
    setTimeout(() => {
      bkBusy(false); const b = $('#bkRestore');
      if (S.bk.restore === 'apply') { bkMsg('err', '無法還原個人備份。檔案在讀取途中中斷，目前的資料沒有被變更。'); toast('還原失敗', { icon: 'info' }); }
      else { bkMsg('ok', `已還原個人備份：收藏 ${BK_FILE.fav} 張、個人筆記 ${BK_FILE.notes} 則、複習紀錄 ${BK_FILE.reviews} 筆、續播位置 ${BK_FILE.pos} 個。`); toast('已還原個人備份'); }
      if (b) b.focus();
    }, RM ? 100 : 900);
  },
  /* 更新 */
  'check-update': () => {
    const u = S.upd; if (u.noinstall) return;
    updSet('checking', { note: null }, '');
    u.timer = setTimeout(() => updSet(u.next === 'err' ? 'checkErr' : u.next === 'latest' ? 'latest' : 'avail'), RM ? 100 : 1200);
  },
  'upd-download': () => {
    const u = S.upd; updSet('dl', { p: 0, note: null }, '[data-action="upd-cancel"]');
    u.timer = setInterval(() => {
      u.p = Math.min(100, u.p + (RM ? 30 : 5));
      if (u.dl === 'err' && u.p >= 55) { updSet('dlErr'); return; }
      if (u.p >= 100) { updSet('ready'); toast(`新版 ${u.ver} 已下載完成`); return; }
      const bar = $('#updBar'), msg = $('#updMsg'); if (bar) { bar.style.transform = `scaleX(${u.p / 100})`; bar.parentNode.setAttribute('aria-valuenow', Math.round(u.p)); } if (msg) msg.textContent = `正在下載更新… ${Math.round(u.p)}%`;
    }, 220);
  },
  'upd-cancel': () => { updSet('avail', { p: 0 }, '[data-action="upd-download"]'); toast('已取消下載', { icon: 'info' }); },
  'upd-restart': () => {
    const u = S.upd;
    if (u.restart === 'busy') { u.note = { kind: 'warn', text: '請等筆記工作完成，並關閉其他 NootBook 視窗後再重新啟動。' }; updRefresh('[data-action="upd-restart"]'); }
    else if (u.restart === 'fail') { u.note = { kind: 'err', text: '無法重新啟動來安裝更新。請手動關閉 NootBook，再重新開啟，更新會在啟動時安裝。' }; updRefresh('[data-action="upd-restart"]'); }
    else { u.note = null; updRefresh('[data-action="upd-restart"]'); toast(`正在重新啟動並安裝 ${u.ver}…（原型示意）`, { icon: 'refresh' }); }
  },
  'upd-demo': el => { S.upd.note = null; updSet(el.dataset.st, { p: 0 }, ''); },
  'upd-go': () => { const jump = () => ACT['set-jump']({ dataset: { id: 'about' } }); if (S.view === 'settings') jump(); else { go('settings'); setTimeout(jump, 60); } },
  'upd-later': () => { S.upd.snooze = true; updBannerSync(); const m = $('#main'); if (m) m.focus(); }
});
Object.assign(INP, {
  'vm-exe': el => { S.vm.exe = el.value; },
  'vm-model': el => { S.vm.model = el.value; if (S.vm.err) { S.vm.err = ''; el.removeAttribute('aria-invalid'); const e = $('#vmModelErr'); if (e) e.hidden = true; } },
  'ai-f': el => {
    const p = editProfile(), k = el.dataset.k; if (!p) return;
    if (k.startsWith('adv.')) { p.adv = p.adv || {}; p.adv[k.slice(4)] = el.value; return; }
    p[k] = el.value;
    el.removeAttribute('aria-invalid'); const e = el.parentNode.querySelector('.set-err'); if (e) e.hidden = true;
    if (k === 'name') $$(`.profile[data-id="${p.id}"] b`).forEach(b => { b.textContent = el.value || '未命名設定'; });
  },
  'am-manual': el => { const am = S.ai.am; am.manual = el.value; if (am.err) { am.err = ''; el.removeAttribute('aria-invalid'); const e = $('#amErr'); if (e) e.hidden = true; } }
});
Object.assign(CHG, {
  'vm-lang': el => { S.vm.lang = el.value; vmPaintList(); },
  'vm-only': el => { S.vm.only = el.checked; vmPaintList(); },
  'am-sel': el => { const s = S.ai.am.sel; if (el.checked) s.add(el.dataset.m); else s.delete(el.dataset.m); },
  'ai-chk': el => { const p = editProfile(); if (p) p[el.dataset.k] = el.checked; },
  'ai-prov': el => {
    const p = editProfile(); if (!p || el.value === p.provider) return;
    const old = { provider: p.provider, models: p.models.slice(), model: p.model, url: p.url }; p.provider = el.value; S.ai.testMsg = null;
    if (p.models.length) { p.models = []; p.model = ''; toast('已換供應商，原本的模型清單已清空', { icon: 'info', action: () => { Object.assign(p, old); rerenderAi(); }, label: '復原' }); }
    rerenderAi('[data-change="ai-prov"]');
  },
  'set-demo': el => {
    const k = el.dataset.k, v = el.value;
    if (k === 'speech') { S.speech.model = v; speechCurRefresh(); }
    else if (k === 'catalog') S.speech.catalogFail = v === 'fail';
    else if (k === 'bkExport') S.bk.export = v;
    else if (k === 'bkRestore') S.bk.restore = v;
    else if (k === 'updNext') S.upd.next = v;
    else if (k === 'updDl') S.upd.dl = v;
    else if (k === 'updRestart') { S.upd.restart = v; S.upd.note = null; updRefresh(); }
    else if (k === 'updInst') { S.upd.noinstall = v === 'setup'; updRefresh(); updBannerSync(); }
  }
});
// 進階參數區塊的展開狀態（重畫 AI 區時保留）
document.addEventListener('toggle', e => { const d = e.target; if (d.matches && d.matches('details[data-set-adv="ai"]')) S.ai.advOpen = d.open; }, true);
// 對話框關閉時收尾
dlg.addEventListener('close', () => {
  if (dlg.open) return;
  S.ai.ctx = 'page'; S.ai.step = null; S.ai.am = null;
  const v = S.vm; if (v.dl) { clearInterval(v.dlT); v.dl = null; } clearTimeout(v.t);
});
/* --- end:settings --- */

/* ---------- global listeners ---------- */
document.addEventListener('click', e => {
  const el = e.target.closest('[data-action]');
  if (!e.target.closest('.pop') && !(el && el.dataset.action === 'pop')) closePops();
  if (!el || el.disabled || el.getAttribute('aria-disabled') === 'true') return;
  const a = el.dataset.action, fn = ACT[a];
  if (typeof fn !== 'function') return;
  if (el.tagName === 'A') e.preventDefault();
  const inPop = el.closest('.pop');
  fn(el, e);
  if (inPop && a !== 'pop' && !inPop.classList.contains('keep-open')) closePops();
});
document.addEventListener('input', e => { const el = e.target.closest('[data-input]'); if (el && INP[el.dataset.input]) INP[el.dataset.input](el, e); });
document.addEventListener('change', e => { const el = e.target.closest('[data-change]'); if (el && CHG[el.dataset.change]) CHG[el.dataset.change](el, e); });
document.addEventListener('focusout', e => {
  const el = e.target;
  if (el && el.dataset && el.dataset.blur === 'nn-name' && S.nn) {
    const err = $('#nnNameErr');
    if (!el.value.trim()) { S.nn.nameErr = '請輸入筆記本名稱。'; if (err) { err.textContent = S.nn.nameErr; err.hidden = false; } el.setAttribute('aria-invalid', 'true'); }
  }
});
/* drag & drop on the new-notebook drop zone */
document.addEventListener('dragover', e => { const d = e.target.closest && e.target.closest('#drop'); if (d) { e.preventDefault(); d.classList.add('over'); } });
document.addEventListener('dragleave', e => { const d = e.target.closest && e.target.closest('#drop'); if (d && !d.contains(e.relatedTarget)) d.classList.remove('over'); });
document.addEventListener('drop', e => {
  const d = e.target.closest && e.target.closest('#drop'); if (!d) return; e.preventDefault(); d.classList.remove('over');
  const files = Array.from(e.dataTransfer.files || []); if (!files.length || !S.nn) return;
  nnIngest(files);
});
document.addEventListener('dragend', () => { const d = $('#drop'); if (d) d.classList.remove('over'); });

document.addEventListener('keydown', e => {
  const tgt = e.target;
  const typing = tgt && (tgt.tagName === 'INPUT' && !['checkbox', 'radio', 'range', 'button'].includes(tgt.type) || tgt.tagName === 'TEXTAREA' || tgt.tagName === 'SELECT');
  // role=button divs
  if (!typing && tgt && tgt.getAttribute && tgt.getAttribute('role') === 'button' && tgt.dataset.action && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); tgt.click(); return; }
  if (e.key === 'Escape') {
    const open = $('.pop:not([hidden])');
    if (open) { e.preventDefault(); const b = $(`[aria-controls="${open.id}"]`); closePops(); if (b) b.focus(); return; }
    if (dlg.open) return;
    if (!$('#vwin').hidden) {
      if (V.explain) { ACT['v-explain-close'](); return; }
      if (V.searchOpen) { ACT['v-search-close'](); return; }
      if (V.multi) { ACT['v-multi-clear'](); return; }
    }
    return;
  }
  if (dlg.open) return;
  // tabs: arrow keys
  if (tgt && tgt.getAttribute && tgt.getAttribute('role') === 'tab' && (e.key === 'ArrowRight' || e.key === 'ArrowLeft')) {
    const tabs = $$('[role="tab"]', tgt.parentElement); const i = tabs.indexOf(tgt); const nx = tabs[(i + (e.key === 'ArrowRight' ? 1 : -1) + tabs.length) % tabs.length]; nx.click(); e.preventDefault(); return;
  }
  // video window shortcuts
  if (!$('#vwin').hidden) {
    if ((e.ctrlKey || e.metaKey) && (e.key === 'l' || e.key === 'L')) { e.preventDefault(); startExplain(); return; }
    if ((e.ctrlKey || e.metaKey) && (e.key === 'f' || e.key === 'F')) { e.preventDefault(); ACT['v-search-open'](); return; }
    if (e.key === 'F11') { e.preventDefault(); ACT['v-full'](); return; }
    if (typing || e.ctrlKey || e.metaKey || e.altKey) return;
    const k = e.key;
    if (k === ' ' && !(tgt && (tgt.tagName === 'BUTTON' || tgt.getAttribute('role') === 'button'))) { e.preventDefault(); togglePlay(); return; }
    if (k === 'ArrowLeft' && tgt.type !== 'range') { e.preventDefault(); ACT['v-prev'](); return; }
    if (k === 'ArrowRight' && tgt.type !== 'range') { e.preventDefault(); ACT['v-next'](); return; }
    if (k === 'r' || k === 'R') { ACT['v-replay'](); return; }
    if (k === 'l' || k === 'L') { ACT['v-loop'](); return; }
    if (k === 'f' || k === 'F') { ACT['v-follow'](); return; }
    if (k === 'm' || k === 'M') { ACT['v-rec'](); return; }
    if (k === '?') { ACT['v-shortcuts'](); return; }
    return;
  }
  // practice
  if (S.view === 'practice') {
    if (S.pr.stage === 'q' && (e.ctrlKey || e.metaKey) && e.key === 'Enter') { e.preventDefault(); ACT['pr-reveal-ans'](); return; }
    if (S.pr.stage === 'a' && !typing && ['1', '2', '3'].includes(e.key)) { const b = $(`[data-action="pr-rate"][data-v="${e.key}"]`); if (b) b.click(); return; }
  }
  if (S.view === 'review' && !typing) {
    if (!S.rv.shown && e.key === ' ' && dueCards().length && !(tgt && tgt.tagName === 'BUTTON')) { e.preventDefault(); ACT['rv-show'](); return; }
    if (S.rv.shown && ['1', '2', '3', '4'].includes(e.key)) { const b = $(`[data-action="rv-rate"][data-v="${+e.key - 1}"]`); if (b) b.click(); }
  }
});
window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => { if (S.theme === 'system') applyTheme(); });

/* ---------- boot ---------- */
try { applyTheme(); render(); }
catch (err) { main.innerHTML = `<div class="empty"><h3>介面載入失敗</h3><p>${esc(err.message)}</p></div>`; }
})();
