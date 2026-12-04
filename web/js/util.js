/* Small, dependency-free helpers shared by the shell and the preview engines. */

const ICON_ALIASES = {
  svg: 'image',
  design: 'design',
  file: 'file',
  folder: 'folder',
  desktop: 'desktop',
  download: 'download',
  doc: 'doc',
  sheet: 'sheet',
  slides: 'slides',
  markdown: 'markdown',
  code: 'code',
  text: 'text',
  data: 'data',
  archive: 'archive',
  book: 'book',
  mail: 'mail',
  font: 'font',
  subtitle: 'subtitle',
  database: 'database',
  binary: 'binary',
  model: 'cube',
  image: 'image',
  video: 'video',
  audio: 'audio',
  pdf: 'pdf',
};

export function escapeHtml(value) {
  return String(value ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

export function escapeAttr(value) {
  return escapeHtml(value).replace(/`/g, '&#96;');
}

export function icon(name, className = '') {
  const safe = ICON_ALIASES[name] || (String(name || '').replace(/[^a-z0-9-]/gi, '') || 'file');
  return `<svg class="icon ${className}" aria-hidden="true"><use href="#i-${safe}"></use></svg>`;
}

export function formatBytes(bytes, precision = 1) {
  const n = Number(bytes);
  if (!Number.isFinite(n) || n <= 0) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let value = n;
  let index = 0;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index += 1;
  }
  const digits = index === 0 ? 0 : value >= 100 ? 0 : value >= 10 ? 1 : precision;
  return `${value.toFixed(digits)} ${units[index]}`;
}

export function formatDate(ts, { seconds = false, short = false } = {}) {
  if (ts === null || ts === undefined || ts === '') return '—';
  const date = ts instanceof Date ? ts : new Date(Number(ts) * 1000);
  if (Number.isNaN(date.getTime())) return '—';
  try {
    return new Intl.DateTimeFormat('zh-CN', short
      ? { year: 'numeric', month: '2-digit', day: '2-digit' }
      : { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', ...(seconds ? { second: '2-digit' } : {}) }
    ).format(date);
  } catch (err) {
    return date.toLocaleString();
  }
}

export function formatDateISO(ts) {
  if (!ts) return '';
  const date = new Date(Number(ts) * 1000);
  return Number.isNaN(date.getTime()) ? '' : date.toISOString();
}

export function relativeTime(ts) {
  if (!ts) return '';
  const then = new Date(Number(ts) * 1000).getTime();
  if (Number.isNaN(then)) return '';
  const diff = Math.max(0, Date.now() - then);
  const minute = 60_000;
  const hour = 60 * minute;
  const day = 24 * hour;
  if (diff < minute) return '刚刚';
  if (diff < hour) return `${Math.floor(diff / minute)} 分钟前`;
  if (diff < day) return `${Math.floor(diff / hour)} 小时前`;
  if (diff < day * 2) return '昨天';
  if (diff < day * 7) return `${Math.floor(diff / day)} 天前`;
  return formatDate(ts, { short: true });
}

export function formatDuration(seconds) {
  const n = Number(seconds);
  if (!Number.isFinite(n) || n < 0) return '';
  const total = Math.round(n);
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  if (h > 0) return `${h}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
  return `${m}:${String(s).padStart(2, '0')}`;
}

export function formatPercent(value) {
  const n = Number(value);
  return Number.isFinite(n) ? `${n > 0 && n < 1 ? n.toFixed(1) : Math.round(n)}%` : '—';
}

export function basename(path) {
  const value = String(path || '').replace(/[\\/]+$/, '');
  const idx = Math.max(value.lastIndexOf('\\'), value.lastIndexOf('/'));
  return idx >= 0 ? value.slice(idx + 1) : value;
}

export function dirname(path) {
  const value = String(path || '').replace(/[\\/]+$/, '');
  if (/^[A-Za-z]:$/.test(value)) return value + '\\';
  const idx = Math.max(value.lastIndexOf('\\'), value.lastIndexOf('/'));
  if (idx < 0) return value;
  if (idx === 2 && /^[A-Za-z]:/.test(value)) return value.slice(0, 3);
  return value.slice(0, idx) || '/';
}

export function extname(path) {
  const name = basename(path);
  if (!name || name.startsWith('.') && name.indexOf('.', 1) < 0) return '';
  const idx = name.lastIndexOf('.');
  return idx > 0 ? name.slice(idx + 1).toLowerCase() : '';
}

export function isAbsolutePath(path) {
  const value = String(path || '');
  return /^[A-Za-z]:[\\/]/.test(value) || /^\\\\/.test(value) || value.startsWith('/');
}

export function normalizePath(path) {
  let value = String(path || '').replace(/\//g, '\\');
  if (!value) return value;
  const drive = value.match(/^[A-Za-z]:\\?/);
  const prefix = drive ? drive[0].replace(/\\?$/, '\\') : value.startsWith('\\\\') ? '\\\\' : value.startsWith('\\') ? '\\' : '';
  let rest = drive ? value.slice(drive[0].length) : prefix ? value.slice(prefix.length) : value;
  const parts = [];
  for (const part of rest.split('\\')) {
    if (!part || part === '.') continue;
    if (part === '..') {
      if (parts.length) parts.pop();
      continue;
    }
    parts.push(part);
  }
  return prefix + parts.join('\\');
}

export function joinPath(base, relative) {
  const rel = String(relative || '');
  if (isAbsolutePath(rel)) return normalizePath(rel);
  const left = String(base || '').replace(/[\\/]+$/, '');
  if (!left) return normalizePath(rel);
  return normalizePath(`${left}\\${rel}`);
}

const URL_SCHEME = /^[A-Za-z][A-Za-z0-9+.-]*:/;
export function resolveLocalHref(baseDir, href) {
  let value = String(href || '').trim();
  if (!value || value.startsWith('#') || URL_SCHEME.test(value) && !/^file:/i.test(value)) return null;
  if (/^file:\/\//i.test(value)) {
    try {
      value = decodeURIComponent(new URL(value).pathname);
      if (/^\/[A-Za-z]:/.test(value)) value = value.slice(1);
    } catch (err) {
      value = value.replace(/^file:\/\//i, '');
    }
  }
  value = value.split('#')[0].split('?')[0];
  try {
    value = decodeURIComponent(value);
  } catch (err) {
    /* keep raw */
  }
  value = value.replace(/\//g, '\\');
  if (/^[A-Za-z]:\\/.test(value)) return normalizePath(value);
  return joinPath(baseDir, value);
}

export function parseCrumbs(path) {
  const value = String(path || '');
  if (!value) return [];
  const crumbs = [];
  let acc = '';
  const unc = value.startsWith('\\\\');
  let parts;
  if (/^[A-Za-z]:/.test(value)) {
    acc = value.slice(0, 3);
    crumbs.push({ name: value.slice(0, 2), path: acc, kind: 'drive' });
    parts = value.slice(3).split(/[\\/]+/).filter(Boolean);
  } else if (unc) {
    const bits = value.replace(/^\\\\/, '').split(/[\\/]+/).filter(Boolean);
    acc = '\\\\' + (bits.shift() || '');
    crumbs.push({ name: acc, path: acc, kind: 'unc' });
    if (bits.length) {
      acc += '\\' + bits.shift();
      crumbs.push({ name: basename(acc), path: acc, kind: 'share' });
    }
    parts = bits;
  } else {
    acc = value.startsWith('/') ? '/' : '';
    parts = value.split(/[\\/]+/).filter(Boolean);
  }
  for (const part of parts) {
    acc = acc.replace(/[\\/]+$/, '');
    acc = acc ? `${acc}\\${part}` : part;
    crumbs.push({ name: part, path: acc, kind: 'folder' });
  }
  return crumbs;
}

export function naturalCompare(a, b) {
  return String(a || '').localeCompare(String(b || ''), 'zh-CN', { numeric: true, sensitivity: 'base' });
}

export function debounce(fn, wait = 180) {
  let timer = 0;
  return (...args) => {
    window.clearTimeout(timer);
    timer = window.setTimeout(() => fn(...args), wait);
  };
}

export function clamp(value, min, max) {
  return Math.min(max, Math.max(min, value));
}

export function uniqueId(prefix = 'fl') {
  return `${prefix}-${Math.random().toString(36).slice(2, 9)}`;
}

export function truncate(value, length = 42) {
  const text = String(value ?? '');
  if (text.length <= length) return text;
  return `${text.slice(0, Math.max(0, length - 1))}…`;
}

export function isTextInput(element) {
  if (!element) return false;
  const tag = element.tagName;
  return tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || element.isContentEditable;
}

export async function copyText(text) {
  const value = String(text ?? '');
  try {
    await navigator.clipboard.writeText(value);
    return true;
  } catch (err) {
    try {
      const area = document.createElement('textarea');
      area.value = value;
      area.style.position = 'fixed';
      area.style.opacity = '0';
      document.body.appendChild(area);
      area.select();
      const ok = document.execCommand('copy');
      area.remove();
      return ok;
    } catch (error) {
      return false;
    }
  }
}

export function isMac() {
  return /Mac|iPhone|iPad/i.test(navigator.platform || navigator.userAgent || '');
}

export function shortcutLabel(keys) {
  if (!isMac()) return keys;
  return keys.replace(/Ctrl/g, '⌘').replace(/Alt/g, '⌥').replace(/Shift/g, '⇧');
}

export function safeJsonParse(text) {
  try {
    return { ok: true, value: JSON.parse(text) };
  } catch (error) {
    return { ok: false, error };
  }
}

export function formatCount(n) {
  const value = Number(n);
  if (!Number.isFinite(value)) return '—';
  if (value >= 10000) return `${(value / 10000).toFixed(value >= 100000 ? 0 : 1)} 万`;
  return value.toLocaleString('zh-CN');
}

export function isAnimatedGif(name, info) {
  const image = info?.details?.image || info?.image;
  return image?.animated || /\.gif$/i.test(name || '');
}

export function createElement(tag, className, html) {
  const el = document.createElement(tag);
  if (className) el.className = className;
  if (html !== undefined) el.innerHTML = html;
  return el;
}

export function deburrPath(path) {
  return String(path || '').replace(/\\/g, '/');
}

export function fileSubtitle(entry) {
  if (!entry) return '';
  if (entry.isDir) return '文件夹';
  const bits = [entry.kind || '文件'];
  if (entry.size) bits.push(formatBytes(entry.size));
  return bits.join(' · ');
}

export function categoryColor(category) {
  return `var(--c-${category || 'file'}, var(--muted))`;
}
