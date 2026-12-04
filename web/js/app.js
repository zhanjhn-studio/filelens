import {
  apiGet,
  downloadUrl,
  fetchInfo,
  fetchList,
  openExternal,
  rawUrl,
  revealPath,
  searchFiles,
  thumbUrl,
  uploadFile,
  VERSION,
} from './api.js';
import {
  basename,
  copyText,
  debounce,
  dirname,
  escapeAttr,
  escapeHtml,
  formatBytes,
  formatDate,
  formatDuration,
  icon,
  isTextInput,
  naturalCompare,
  parseCrumbs,
  relativeTime,
  shortcutLabel,
} from './util.js';
import { Preview } from './preview.js';

const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
const BASE_TITLE = 'FileLens 万览 · 全格式文件预览器';
const RECENT_KEY = 'filelens.recent.v1';
const VIEW_KEY = 'filelens.view';
const SORT_KEY = 'filelens.sort';
const DETAILS_KEY = 'filelens.details';

const els = {
  app: $('#app'),
  sidebar: $('#sidebar'),
  sidebarScrim: $('#sidebarScrim'),
  quickList: $('#quickList'),
  driveList: $('#driveList'),
  homeQuick: $('#homeQuick'),
  recentGrid: $('#recentGrid'),
  recentCount: $('#recentCount'),
  recentSection: $('#recentSection'),
  clearRecentBtn: $('#clearRecentBtn'),
  engineDot: $('#engineDot'),
  engineSummary: $('#engineSummary'),
  engineTable: $('#engineTable'),
  engineFact: $('#engineFact'),
  formatBoard: $('#formatBoard'),
  formatCount: $('#formatCount'),
  homePathNote: $('#homePathNote'),
  footVersion: $('#footVersion'),
  aboutVersion: $('#aboutVersion'),
  crumbs: $('#crumbs'),
  searchForm: $('#searchForm'),
  searchInput: $('#searchInput'),
  searchClear: $('#searchClear'),
  searchContext: $('#searchContext'),
  openTopBtn: $('#openTopBtn'),
  sidebarOpenBtn: $('#sidebarOpenBtn'),
  themeBtn: $('#themeBtn'),
  helpBtn: $('#helpBtn'),
  aboutBtn: $('#aboutBtn'),
  aboutDialog: $('#aboutDialog'),
  aboutClose: $('#aboutClose'),
  aboutDone: $('#aboutDone'),
  mobileMenuBtn: $('#mobileMenuBtn'),
  browserPane: $('#browserPane'),
  folderTitle: $('#folderTitle'),
  folderCount: $('#folderCount'),
  folderSize: $('#folderSize'),
  refreshBtn: $('#refreshBtn'),
  revealDirBtn: $('#revealDirBtn'),
  filterChips: $('#filterChips'),
  sortSelect: $('#sortSelect'),
  viewSegments: $$('.segment'),
  fileList: $('#fileList'),
  listFooter: $('#listFooter'),
  homeView: $('#homeView'),
  emptyView: $('#emptyView'),
  emptyTitle: $('#emptyTitle'),
  emptyText: $('#emptyText'),
  emptyOpenBtn: $('#emptyOpenBtn'),
  emptyHomeBtn: $('#emptyHomeBtn'),
  previewShell: $('#previewShell'),
  previewIcon: $('#previewIcon'),
  previewName: $('#previewName'),
  previewType: $('#previewType'),
  previewSub: $('#previewSub'),
  previewBackBtn: $('#previewBackBtn'),
  previewRawBtn: $('#previewRawBtn'),
  previewDownloadBtn: $('#previewDownloadBtn'),
  detailsBtn: $('#detailsBtn'),
  previewMoreBtn: $('#previewMoreBtn'),
  previewStage: $('#previewStage'),
  detailsPanel: $('#detailsPanel'),
  detailsBody: $('#detailsBody'),
  detailsClose: $('#detailsClose'),
  toastHost: $('#toastHost'),
  dropOverlay: $('#dropOverlay'),
  uploadPanel: $('#uploadPanel'),
  uploadTitle: $('#uploadTitle'),
  uploadDetail: $('#uploadDetail'),
  uploadPct: $('#uploadPct'),
  uploadBar: $('#uploadBar'),
  fileInput: $('#fileInput'),
  heroOpenBtn: $('#heroOpenBtn'),
  heroBrowseBtn: $('#heroBrowseBtn'),
  heroDropCard: $('#heroDropCard'),
  formatCount: $('#formatCount'),
};

const state = {
  boot: null,
  currentDir: null,
  entries: [],
  viewEntries: [],
  filter: 'all',
  sort: localStorage.getItem(SORT_KEY) || 'name',
  view: localStorage.getItem(VIEW_KEY) || 'list',
  query: '',
  searchMode: false,
  searchResults: [],
  searchStats: null,
  previewPath: null,
  info: null,
  transient: false,
  returnToInfo: null,
  returnLabel: '',
  detailsOpen: localStorage.getItem(DETAILS_KEY) === '1',
  uploadDir: null,
  beforeUploadDir: null,
  activePath: null,
  recent: readRecent(),
  dirToken: 0,
  openToken: 0,
  dragging: 0,
  searchIgnoreUntil: 0,
};

let moreMenu = null;

/* ================================================================
   Bootstrap
   ================================================================ */

async function boot() {
  bindEvents();
  applyThemeVisuals();
  els.footVersion.textContent = `v${VERSION}`;
  els.aboutVersion.textContent = VERSION;
  els.sortSelect.value = state.sort;
  if (!['list', 'grid'].includes(state.view)) state.view = 'list';
  syncViewButtons();

  try {
    state.boot = await apiGet('/api/bootstrap');
  } catch (error) {
    setOffline(error);
    showHome({ updateUrl: false });
    toast(error.message || '无法连接本地服务', 'error', 6000);
    return;
  }
  applyBoot();
  const params = new URLSearchParams(location.search);
  const path = params.get('path');
  const file = params.get('file');
  if (path) {
    await loadDir(path, { file, historyMode: 'replace' });
  } else if (state.boot.start) {
    await openPath(state.boot.start, { historyMode: 'replace' });
  } else {
    showHome({ updateUrl: false });
  }
  document.body.classList.add('is-ready');
}

function applyBoot() {
  const bootData = state.boot;
  els.formatCount.textContent = bootData.supportedExtCount ? `${bootData.supportedExtCount}` : '150+';
  els.homePathNote.textContent = `所有预览都在本机完成 · ${bootData.platform === 'win32' ? 'Windows' : '本机'}`;
  renderSidebarLocations();
  renderHomeQuick();
  renderRecent();
  renderFormatBoard();
  renderEngine();
  updateEngineAbout();
  updateSidebarActive();
}

function setOffline(error) {
  els.engineDot.classList.add('is-offline');
  els.engineSummary.textContent = '本地服务未连接';
  els.engineFact.textContent = '服务离线';
  els.homePathNote.textContent = '无法连接本地预览服务';
  els.quickList.innerHTML = '';
  els.driveList.innerHTML = '';
  els.homeQuick.innerHTML = '';
  if (document.body.classList.contains('is-ready')) {
    toast(error?.message || '本地服务连接中断', 'error', 5000);
  }
}

/* ================================================================
   Sidebar and home
   ================================================================ */

function renderSidebarLocations() {
  const bootData = state.boot;
  if (!bootData) return;
  els.quickList.innerHTML = (bootData.quick || []).map((item) => `
    <button class="quick-item" data-location="${escapeAttr(item.path)}" title="${escapeAttr(item.path)}">
      ${icon(item.icon || 'folder')}<span>${escapeHtml(item.label)}</span>
    </button>`).join('');
  els.driveList.innerHTML = (bootData.drives || []).map((drive) => {
    const percent = Math.min(100, Math.max(0, Number(drive.percent) || 0));
    return `<button class="drive-item ${percent >= 92 ? 'is-full' : ''}" data-location="${escapeAttr(drive.path)}" title="${escapeAttr(drive.path)}">
      <span class="drive-top">${icon('drive')}<span class="drive-name">${escapeHtml(drive.label || drive.path)}</span><span class="drive-free">${drive.free ? `${formatBytes(drive.free)} 可用` : ''}</span></span>
      ${drive.total ? `<span class="drive-track"><span style="width:${percent}%"></span></span>` : ''}
    </button>`;
  }).join('');
  updateSidebarActive();
}

function renderHomeQuick() {
  if (!state.boot) return;
  const items = [];
  for (const item of state.boot.quick || []) items.push({ ...item, type: 'quick' });
  for (const drive of state.boot.drives || []) items.push({ label: drive.label || drive.path, path: drive.path, icon: 'drive', type: 'drive' });
  els.homeQuick.innerHTML = items.slice(0, 8).map((item) => `
    <button class="quick-card" data-location="${escapeAttr(item.path)}" title="${escapeAttr(item.path)}">
      <span class="file-ico" style="--cat-color:${item.type === 'drive' ? 'var(--accent)' : 'var(--muted)'}">${icon(item.icon || 'folder')}</span>
      <span class="quick-copy"><strong>${escapeHtml(item.label)}</strong><small>${escapeHtml(item.path)}</small></span>
    </button>`).join('');
}

function renderRecent() {
  if (!els.recentGrid) return;
  const items = state.recent;
  els.recentCount.textContent = items.length ? String(items.length) : '';
  if (!items.length) {
    els.recentGrid.innerHTML = `<div class="recent-empty"><span class="file-ico">${icon('clock')}</span><div><strong>还没有最近记录</strong><span>打开一个文件后，它会出现在这里。</span></div></div>`;
    return;
  }
  els.recentGrid.innerHTML = items.map((item) => `
    <button class="recent-card" data-recent="${escapeAttr(item.path)}" title="${escapeAttr(item.path)}">
      <span class="file-ico" style="--cat-color:var(--c-${escapeAttr(item.category || 'file')})">${icon(item.icon || 'file')}</span>
      <span class="recent-copy"><strong>${escapeHtml(item.name)}</strong><small>${escapeHtml(item.kind || '文件')} · ${escapeHtml(relativeTime(item.opened))}</small></span>
    </button>`).join('');
}

function renderFormatBoard() {
  const formats = [
    { category: 'image', icon: 'image', title: '图像', desc: '照片、截图、设计稿', ext: 'JPG · PNG · HEIC · TIFF · PSD · SVG' },
    { category: 'model', icon: 'cube', title: '3D 模型', desc: '轨道、线框与动画预览', ext: 'STL · OBJ · GLB · FBX · 3MF · PLY' },
    { category: 'video', icon: 'video', title: '视频', desc: '原生播放，进度与音量', ext: 'MP4 · WebM · MOV · MKV · AVI' },
    { category: 'audio', icon: 'audio', title: '音频', desc: '标签、封面与真实波形', ext: 'MP3 · FLAC · WAV · M4A · OGG' },
    { category: 'pdf', icon: 'pdf', title: 'PDF', desc: '浏览器原生高清引擎', ext: 'PDF · 加密文档 · 多页排版' },
    { category: 'document', icon: 'doc', title: '文档', desc: '版式、表格与页眉页脚', ext: 'DOCX · DOC · RTF · ODT' },
    { category: 'sheet', icon: 'sheet', title: '表格', desc: '多工作表、公式计算值', ext: 'XLSX · XLS · ODS · CSV · TSV' },
    { category: 'slides', icon: 'slides', title: '演示', desc: '逐页还原幻灯片', ext: 'PPTX · PPT · ODP' },
    { category: 'markdown', icon: 'markdown', title: 'Markdown', desc: '阅读排版与源码切换', ext: 'MD · MDX · MARKDOWN' },
    { category: 'code', icon: 'code', title: '代码', desc: '语法高亮与换行控制', ext: 'JS · PY · GO · RS · SQL · HTML' },
    { category: 'archive', icon: 'archive', title: '压缩包', desc: '浏览目录、直接预览内层', ext: 'ZIP · RAR · 7Z · TAR · GZ' },
    { category: 'ebook', icon: 'book', title: '电子书', desc: '章节目录与舒适阅读', ext: 'EPUB · 图文混排' },
    { category: 'font', icon: 'font', title: '字体', desc: '真实字形、字号与样本', ext: 'TTF · OTF · WOFF · WOFF2' },
    { category: 'email', icon: 'mail', title: '邮件', desc: '主题、正文与附件', ext: 'EML · 隔离 HTML · 附件' },
    { category: 'database', icon: 'database', title: 'SQLite', desc: '表结构与前 250 行', ext: 'DB · SQLITE · SQLITE3' },
    { category: 'subtitle', icon: 'subtitle', title: '字幕', desc: '时间轴与台词文本', ext: 'SRT · VTT · ASS · SSA' },
  ];
  els.formatBoard.innerHTML = formats.map((item) => `
    <div class="format-card" style="--cat-color:var(--c-${item.category})">
      <span class="file-ico">${icon(item.icon)}</span>
      <h3>${escapeHtml(item.title)}</h3>
      <p>${escapeHtml(item.desc)}</p>
      <div class="format-ext">${escapeHtml(item.ext)}</div>
    </div>`).join('');
}

function renderEngine() {
  const capabilities = state.boot?.capabilities || {};
  const labels = {
    images: '图像解码',
    heic: 'HEIC',
    pdf: 'PDF 元数据',
    audioTags: '媒体标签',
    fonts: '字体解析',
    archives: '压缩包',
    office: 'Office',
    rtf: 'RTF',
    sqlite: 'SQLite',
    models: '3D 模型',
  };
  const active = Object.entries(labels).filter(([key]) => capabilities[key]);
  els.engineSummary.textContent = active.slice(0, 5).map(([, label]) => label).join(' · ') || '基础模式';
  els.engineFact.textContent = `${active.length} 个引擎`;
}

function updateEngineAbout() {
  if (!els.engineTable) return;
  const capabilities = state.boot?.capabilities || {};
  const labels = {
    images: '图像解码',
    heic: 'HEIC / HEIF',
    pdf: 'PDF 解析',
    audioTags: '音频标签',
    fonts: '字体信息',
    archives: '压缩包浏览',
    office: 'Office 渲染',
    rtf: 'RTF 渲染',
    sqlite: 'SQLite 读取',
    models: '3D / WebGL',
  };
  els.engineTable.innerHTML = Object.entries(labels).map(([key, label]) => `
    <div class="engine-row ${capabilities[key] ? '' : 'is-off'}"><span class="status-dot"></span><span>${escapeHtml(label)}</span><b>${capabilities[key] ? '可用' : '未启用'}</b></div>`).join('');
}

function updateSidebarActive() {
  const current = state.currentDir ? state.currentDir.toLowerCase() : '';
  $$('[data-location]', els.sidebar).forEach((button) => {
    const path = (button.dataset.location || '').toLowerCase();
    button.classList.toggle('is-current', Boolean(current && (current === path || current.startsWith(path.endsWith('\\') ? path : path + '\\'))));
  });
  $$('.side-nav-item').forEach((item) => {
    item.classList.toggle('is-active', item.dataset.nav === 'home' && els.app.dataset.view === 'home');
  });
}

/* ================================================================
   Directories and URL
   ================================================================ */

async function loadDir(path, options = {}) {
  if (!path) {
    showHome();
    return false;
  }
  const token = ++state.dirToken;
  closeMoreMenu();
  if (state.uploadDir && path !== state.uploadDir) {
    state.uploadDir = null;
  }
  state.currentDir = path;
  state.entries = [];
  state.previewPath = null;
  state.info = null;
  Preview.clear();
  state.transient = false;
  state.returnToInfo = null;
  state.searchMode = false;
  state.searchResults = [];
  state.searchStats = null;
  state.query = '';
  state.filter = 'all';
  state.activePath = null;
  els.searchInput.value = '';
  els.searchClear.hidden = true;
  els.searchForm.classList.remove('is-searching');
  els.searchContext.hidden = true;
  setView('empty');
  showSidebar(false);

  els.folderTitle.textContent = '正在读取…';
  els.folderCount.textContent = '—';
  els.folderSize.textContent = '—';
  els.fileList.className = 'file-list';
  els.fileList.innerHTML = skeletonRows(7);
  els.listFooter.textContent = '正在读取文件夹…';
  els.emptyTitle.textContent = '正在读取文件夹';
  els.emptyText.textContent = '稍等，正在整理这里的文件。';
  renderCrumbs();
  updateSidebarActive();

  let data;
  try {
    data = await fetchList(path);
  } catch (error) {
    if (token !== state.dirToken) return false;
    showDirError(error);
    return false;
  }
  if (token !== state.dirToken) return false;
  state.currentDir = data.path;
  state.entries = data.entries || [];
  renderBrowseHeader();
  renderFilterChips();
  renderList();
  els.fileList.scrollTop = 0;
  updateSidebarActive();

  if (options.file) {
    const entry = state.entries.find((item) => samePath(item.path, options.file)) || { path: options.file, name: basename(options.file) };
    await openFile(entry, {
      skipUrl: options.historyMode === 'none',
      replaceUrl: options.historyMode === 'replace',
      transient: false,
      updateHistory: options.updateHistory,
    });
  } else {
    showEmptyForDir({ updateUrl: false });
    if (options.historyMode !== 'none') {
      syncUrl({ path: state.currentDir }, { replace: options.historyMode === 'replace' });
    }
  }
  return true;
}

function samePath(a, b) {
  return String(a || '').toLowerCase() === String(b || '').toLowerCase();
}

function showDirError(error) {
  els.folderTitle.textContent = '无法打开文件夹';
  els.folderCount.textContent = '—';
  els.folderSize.textContent = '—';
  els.fileList.innerHTML = `<div class="file-empty"><span class="file-ico">${icon('warning')}</span><strong>读取失败</strong><span>${escapeHtml(error.message || '没有权限或路径不存在。')}</span><button class="btn btn-quiet" data-dir-home style="margin-top:10px">回到首页</button></div>`;
  els.fileList.querySelector('[data-dir-home]')?.addEventListener('click', () => showHome());
  els.listFooter.textContent = '无法读取此位置';
  setView('empty');
  els.emptyTitle.textContent = '这个位置打不开';
  els.emptyText.textContent = error.message || '路径不存在，或没有访问权限。';
  els.previewShell.hidden = true;
  toast(error.message || '无法读取文件夹', 'error');
}

function setView(view) {
  els.app.dataset.view = view;
  els.homeView.hidden = view !== 'home';
  els.emptyView.hidden = view !== 'empty';
  els.previewShell.hidden = view !== 'preview';
  els.app.classList.toggle('has-preview', view === 'preview');
  if (view === 'home') {
    els.homeView.scrollTop = 0;
  }
}

function showHome({ updateUrl = true } = {}) {
  ++state.dirToken;
  ++state.openToken;
  Preview.clear();
  state.currentDir = null;
  state.entries = [];
  state.viewEntries = [];
  state.previewPath = null;
  state.info = null;
  state.transient = false;
  state.returnToInfo = null;
  state.searchMode = false;
  state.searchResults = [];
  state.searchStats = null;
  state.query = '';
  state.filter = 'all';
  state.uploadDir = null;
  state.activePath = null;
  els.searchInput.value = '';
  els.searchClear.hidden = true;
  els.searchContext.hidden = true;
  els.fileList.innerHTML = '';
  els.previewStage.innerHTML = '';
  setView('home');
  renderCrumbs();
  renderRecent();
  updateSidebarActive();
  showSidebar(false);
  document.title = BASE_TITLE;
  if (updateUrl) syncUrl({}, { replace: false });
}

function showEmptyForDir({ updateUrl = true } = {}) {
  const info = state.entries;
  if (!info.length) {
    els.emptyTitle.textContent = '这个文件夹是空的';
    els.emptyText.textContent = '把文件拖进窗口，或从左侧换一个位置。';
  } else {
    els.emptyTitle.textContent = '选择一个文件开始预览';
    els.emptyText.textContent = `这里有 ${info.length.toLocaleString('zh-CN')} 个项目。点击任意文件，或用方向键浏览后按 Enter。`;
  }
  els.previewStage.innerHTML = '';
  state.previewPath = null;
  state.info = null;
  state.activePath = null;
  Preview.clear();
  setView('empty');
  if (updateUrl && state.currentDir) syncUrl({ path: state.currentDir }, { replace: true });
}

function openTransient(entry, options = {}) {
  return openFile(entry, { ...options, transient: true, skipUrl: true });
}

async function openPath(rawPath, { historyMode = 'push' } = {}) {
  if (!rawPath) return false;
  try {
    const info = await fetchInfo(rawPath);
    if (info.isDir) {
      return loadDir(info.path, { historyMode });
    }
    const parent = dirname(info.path);
    if (state.currentDir && samePath(parent, state.currentDir)) {
      await openFile(info, { replaceUrl: historyMode === 'replace' });
      return true;
    }
    return loadDir(parent, { file: info.path, historyMode });
  } catch (error) {
    toast(error.message || '无法打开这个位置', 'error');
    return false;
  }
}

function syncUrl(values, { replace = false } = {}) {
  try {
    const url = new URL(location.href);
    url.search = '';
    if (values?.path) url.searchParams.set('path', values.path);
    if (values?.file) url.searchParams.set('file', values.file);
    const method = replace ? 'replaceState' : 'pushState';
    history[method]({ filelens: true }, '', url);
  } catch (error) {
    /* file:// or unsupported */
  }
}

function renderCrumbs() {
  if (!state.currentDir) {
    els.crumbs.innerHTML = `<button class="crumb crumb-home is-current" data-crumb-home>${icon('home')}<span>首页</span></button>`;
    bindCrumbs();
    return;
  }
  const parts = [];
  parts.push(`<button class="crumb crumb-home" data-crumb-home>${icon('home')}<span>首页</span></button>`);
  if (state.uploadDir) {
    const backTarget = state.beforeUploadDir || '';
    if (backTarget) {
      parts.push('<span class="crumb-sep">/</span>');
      parts.push(`<button class="crumb-back" data-crumb-back="${escapeAttr(backTarget)}" title="返回 ${escapeAttr(backTarget)}">${icon('arrow-left')}返回</button>`);
    }
    parts.push('<span class="crumb-sep">/</span>');
    parts.push(`<button class="crumb is-current" data-crumb-path="${escapeAttr(state.currentDir)}">${icon('upload')}<span>本次导入</span></button>`);
  } else {
    const crumbs = parseCrumbs(state.currentDir);
    let visible = crumbs;
    const collapsed = crumbs.length > 4;
    if (collapsed) visible = [crumbs[0], { ellipsis: true }, ...crumbs.slice(-2)];
    for (const crumb of visible) {
      parts.push('<span class="crumb-sep">/</span>');
      if (crumb.ellipsis) {
        parts.push('<span class="crumb-ellipsis">…</span>');
        continue;
      }
      const isCurrent = !state.previewPath && samePath(crumb.path, state.currentDir) && crumb === visible[visible.length - 1];
      parts.push(`<button class="crumb ${isCurrent ? 'is-current' : ''}" data-crumb-path="${escapeAttr(crumb.path)}" title="${escapeAttr(crumb.path)}">${crumb.kind === 'drive' ? icon('drive') : ''}<span>${escapeHtml(crumb.name)}</span></button>`);
    }
  }
  if (state.previewPath && state.info) {
    parts.push('<span class="crumb-sep">/</span>');
    parts.push(`<span class="crumb is-current file-crumb" title="${escapeAttr(state.info.path)}">${icon(state.info.icon || 'file')}<span>${escapeHtml(state.info.name)}</span></span>`);
  }
  els.crumbs.innerHTML = parts.join('');
  bindCrumbs();
}

function bindCrumbs() {
  els.crumbs.querySelector('[data-crumb-home]')?.addEventListener('click', () => showHome());
  els.crumbs.querySelectorAll('[data-crumb-path]').forEach((button) => {
    button.addEventListener('click', () => {
      const path = button.dataset.crumbPath;
      if (!path || samePath(path, state.currentDir)) return;
      loadDir(path, { historyMode: 'push' });
    });
  });
  els.crumbs.querySelector('[data-crumb-back]')?.addEventListener('click', (event) => {
    const target = event.currentTarget.dataset.crumbBack;
    if (target) loadDir(target, { historyMode: 'push' });
    else showHome();
  });
}

/* ================================================================
   Browser header, filters, file list
   ================================================================ */

function renderBrowseHeader() {
  const isUpload = state.uploadDir && samePath(state.currentDir, state.uploadDir);
  let title = isUpload ? '本次导入' : (basename(state.currentDir) || state.currentDir);
  if (isUpload) title = '本次导入';
  els.folderTitle.textContent = title;
  const files = state.entries.filter((entry) => !entry.isDir);
  const folders = state.entries.length - files.length;
  const totalBytes = files.reduce((sum, entry) => sum + (entry.size || 0), 0);
  els.folderCount.textContent = `${state.entries.length.toLocaleString('zh-CN')} 个项目${folders ? ` · ${folders} 个文件夹` : ''}`;
  els.folderSize.textContent = totalBytes ? formatBytes(totalBytes) : (state.entries.length ? '—' : '空');
  renderCrumbs();
}

function renderFilterChips() {
  const base = state.searchMode ? state.searchResults : state.entries;
  const counts = new Map();
  for (const entry of base) {
    const category = entry.isDir ? 'folder' : (entry.category || 'file');
    counts.set(category, (counts.get(category) || 0) + 1);
  }
  const order = ['image', 'model', 'video', 'audio', 'pdf', 'document', 'sheet', 'slides', 'archive', 'markdown', 'code', 'text', 'data', 'ebook', 'email', 'font', 'subtitle', 'database', 'design', 'binary'];
  const labels = state.boot?.categories || {};
  const chips = [{ id: 'all', label: '全部', count: base.length }];
  for (const id of order) {
    if (counts.get(id)) chips.push({ id, label: labels[id] || id, count: counts.get(id) });
  }
  if (state.filter !== 'all' && !chips.some((chip) => chip.id === state.filter)) {
    chips.push({ id: state.filter, label: labels[state.filter] || state.filter, count: 0 });
  }
  if (!chips.some((chip) => chip.id === state.filter)) state.filter = 'all';
  els.filterChips.innerHTML = chips.map((chip) => `
    <button class="filter-chip ${state.filter === chip.id ? 'is-active' : ''}" data-filter="${chip.id}">${escapeHtml(chip.label)}<b>${chip.count}</b></button>`).join('');
  els.filterChips.querySelectorAll('[data-filter]').forEach((button) => {
    button.addEventListener('click', () => {
      state.filter = button.dataset.filter;
      renderFilterChips();
      renderList();
    });
  });
}

function filteredEntries() {
  let list = state.searchMode ? state.searchResults : state.entries;
  if (state.filter !== 'all') list = list.filter((entry) => (entry.isDir ? 'folder' : entry.category) === state.filter);
  if (state.query) {
    const q = state.query.toLowerCase();
    list = list.filter((entry) => entry.name.toLowerCase().includes(q) || (state.searchMode && entry.path.toLowerCase().includes(q)));
  }
  const sorted = [...list];
  sorted.sort((a, b) => {
    if (a.isDir !== b.isDir) return a.isDir ? -1 : 1;
    if (state.sort === 'mtime') return (b.mtime || 0) - (a.mtime || 0) || naturalCompare(a.name, b.name);
    if (state.sort === 'size') return (b.size || 0) - (a.size || 0) || naturalCompare(a.name, b.name);
    if (state.sort === 'type') {
      const typeCompare = String(a.kind || '').localeCompare(String(b.kind || ''), 'zh-CN');
      return typeCompare || naturalCompare(a.name, b.name);
    }
    return naturalCompare(a.name, b.name);
  });
  return sorted;
}

function renderList({ preserveScroll = false } = {}) {
  const scrollTop = els.fileList.scrollTop;
  state.viewEntries = filteredEntries();
  const isGrid = state.view === 'grid';
  els.fileList.className = `file-list ${isGrid ? 'is-grid' : ''}`;
  if (!state.viewEntries.length) {
    els.fileList.classList.remove('is-grid');
    els.fileList.innerHTML = `<div class="file-empty"><span class="file-ico">${icon('search')}</span><strong>${state.searchMode ? '没有找到匹配的文件' : state.query || state.filter !== 'all' ? '没有符合条件的文件' : '这里还没有文件'}</strong><span>${state.searchMode ? '换个关键词，或清除搜索后浏览当前文件夹。' : '换一个筛选条件，或把文件拖进窗口。'}</span></div>`;
    renderListFooter();
    renderSearchContext();
    return;
  }
  if (isGrid) {
    els.fileList.innerHTML = state.viewEntries.map((entry, index) => gridCard(entry, index)).join('');
  } else {
    els.fileList.innerHTML = state.viewEntries.map((entry, index) => listRow(entry, index)).join('');
  }
  markActiveRows();
  if (preserveScroll) els.fileList.scrollTop = scrollTop;
  renderListFooter();
  renderSearchContext();
}

function listRow(entry, index) {
  const category = entry.isDir ? 'folder' : (entry.category || 'file');
  const colorKey = { doc: 'document' }[entry.icon] || category;
  const secondary = state.searchMode
    ? `${escapeHtml(entry.isDir ? '文件夹' : entry.kind || '文件')}${entry.size ? ` · ${formatBytes(entry.size)}` : ''} · ${escapeHtml(keywordRelativePath(entry.path))}`
    : `${escapeHtml(entry.isDir ? '文件夹' : entry.kind || '文件')}${!entry.isDir && entry.size ? ` · ${formatBytes(entry.size)}` : ''}`;
  return `<div class="file-row" role="option" tabindex="-1" data-path="${escapeAttr(entry.path)}" data-index="${index}" data-category="${category}" style="--cat-color:var(--c-${colorKey})" title="${escapeAttr(entry.path)}">
    <span class="file-ico">${icon(entry.isDir ? 'folder' : entry.icon || 'file')}</span>
    <span class="file-main">
      <span class="file-name">${escapeHtml(entry.name)}</span>
      <span class="file-sub">${secondary}</span>
    </span>
    <span class="file-trail">
      <span class="file-date">${entry.mtime ? relativeTime(entry.mtime) : ''}</span>
      <svg class="icon file-chevron"><use href="#i-chevron-right"></use></svg>
    </span>
  </div>`;
}

function gridCard(entry, index) {
  const category = entry.isDir ? 'folder' : (entry.category || 'file');
  const colorKey = { doc: 'document' }[entry.icon] || category;
  const ext = entry.ext ? entry.ext.toUpperCase() : (entry.isDir ? 'DIR' : '');
  let thumbHtml = '';
  if (!entry.isDir && entry.hasThumb) {
    const source = entry.ext === 'svg' ? rawUrl(entry.path) : thumbUrl(entry.path, 520, entry.mtime);
    thumbHtml = `<img src="${escapeAttr(source)}" alt="" loading="lazy" decoding="async">`;
  }
  return `<div class="file-row" role="option" tabindex="-1" data-path="${escapeAttr(entry.path)}" data-index="${index}" data-category="${category}" style="--cat-color:var(--c-${colorKey})" title="${escapeAttr(entry.path)}">
    <span class="file-card-thumb">${thumbHtml}<span class="file-ico">${icon(entry.isDir ? 'folder' : entry.icon || 'file')}</span>${ext ? `<span class="ext-mark">${escapeHtml(ext)}</span>` : ''}</span>
    <span class="file-main"><span class="file-name">${escapeHtml(entry.name)}</span><span class="file-sub">${entry.isDir ? '文件夹' : `${escapeHtml(entry.kind || '')}${entry.size ? ` · ${formatBytes(entry.size)}` : ''}`}</span></span>
  </div>`;
}

function keywordRelativePath(path) {
  if (!state.currentDir) return path;
  const base = state.currentDir.replace(/[\\/]+$/, '');
  if (path.toLowerCase().startsWith(base.toLowerCase())) {
    return path.slice(base.length).replace(/^[\\/]+/, '');
  }
  return dirname(path);
}

function renderListFooter() {
  const base = state.searchMode ? state.searchResults : state.entries;
  const shown = state.viewEntries.length;
  if (state.searchMode) {
    const ms = state.searchStats?.ms;
    els.listFooter.innerHTML = `<span>${shown.toLocaleString('zh-CN')} 条结果${state.searchStats?.truncated ? '（已截断）' : ''}${ms ? ` · ${ms} ms` : ''}</span><button class="footer-action" data-clear-search>退出搜索</button>`;
    els.listFooter.querySelector('[data-clear-search]')?.addEventListener('click', () => clearSearch());
  } else {
    els.listFooter.innerHTML = `<span>${base.length.toLocaleString('zh-CN')} 个项目${state.filter !== 'all' ? ` · 筛选 ${shown}` : ''}</span><span>单击预览 · Enter 打开</span>`;
  }
}

function renderSearchContext() {
  if (!state.searchMode) {
    els.searchContext.hidden = true;
    return;
  }
  els.searchContext.hidden = false;
  els.searchContext.innerHTML = `${icon('search')}<span>在 <b>${escapeHtml(basename(state.currentDir) || state.currentDir)}</b> 下搜索 “<b>${escapeHtml(state.searchStats?.query || '')}</b>”</span><button data-context-clear>清除</button>`;
  els.searchContext.querySelector('[data-context-clear]')?.addEventListener('click', () => clearSearch());
}

function markActiveRows() {
  $$('.file-row', els.fileList).forEach((row) => {
    const active = samePath(row.dataset.path, state.activePath);
    row.classList.toggle('is-active', active);
    row.classList.toggle('is-selected', active && samePath(row.dataset.path, state.previewPath));
  });
}

function setActivePath(path, { scroll = true } = {}) {
  state.activePath = path;
  markActiveRows();
  if (scroll) {
    const row = els.fileList.querySelector(`.file-row[data-path="${cssEscape(path)}"]`);
    row?.scrollIntoView({ block: 'nearest' });
  }
}

function cssEscape(value) {
  if (window.CSS?.escape) return CSS.escape(String(value));
  return String(value).replace(/(["\\])/g, '\\$1');
}

function skeletonRows(count) {
  return `<div class="skeleton-list">${Array.from({ length: count }, () => `<div class="skeleton-row"><span class="skeleton-block"></span><span class="skeleton-lines"><span class="skeleton-block skeleton-line"></span><span class="skeleton-block skeleton-line short"></span></span></div>`).join('')}</div>`;
}

function syncViewButtons() {
  els.viewSegments.forEach((button) => button.classList.toggle('is-active', button.dataset.view === state.view));
}

/* ================================================================
   File preview
   ================================================================ */

async function openFile(target, options = {}) {
  const path = typeof target === 'string' ? target : target?.path;
  if (!path) return false;
  const token = ++state.openToken;
  Preview.clear();
  state.previewPath = path;
  state.transient = Boolean(options.transient);
  state.returnToInfo = options.returnTo || null;
  state.returnLabel = options.returnLabel || '';
  state.activePath = path;
  state.info = null;
  closeMoreMenu();
  setView('preview');
  showSidebar(false);
  renderLoadingHeader(target, path);
  els.previewStage.innerHTML = stageLoading(target?.name || basename(path), target?.kind || '正在识别格式');
  els.detailsPanel.hidden = true;

  let info;
  try {
    info = await fetchInfo(path);
  } catch (error) {
    if (token !== state.openToken) return false;
    renderStageError(error, target, path);
    toast(error.message || '无法读取文件', 'error');
    return false;
  }
  if (token !== state.openToken) return false;
  state.info = info;
  renderPreviewHeader(info);
  renderDetails(info);
  if (state.detailsOpen) setDetails(true, { render: false });
  Preview.show(els.previewStage, info, {
    toast,
    openTransient,
    openPath,
    downloadUrl,
    baseDir: dirname(info.path),
  });
  setActivePath(info.path);
  addRecent(info);
  document.title = `${info.name} · FileLens`;
  if (!state.transient && !options.skipUrl) {
    const pathPart = state.currentDir || dirname(info.path);
    syncUrl({ path: pathPart, file: info.path }, { replace: Boolean(options.replaceUrl) });
  }
  if (state.uploadDir) {
    // Temporary uploads must never leak their cache paths into a reloadable URL.
    syncUrl({}, { replace: true });
  }
  return true;
}

function renderLoadingHeader(target, path) {
  const category = target?.category || 'file';
  const ext = target?.ext || (basename(path).includes('.') ? basename(path).split('.').pop().toLowerCase() : '');
  els.previewIcon.style.setProperty('--cat-color', `var(--c-${category})`);
  els.previewIcon.innerHTML = icon(target?.icon || 'file');
  els.previewName.textContent = target?.name || basename(path);
  els.previewType.textContent = ext ? ext.toUpperCase() : (target?.kind || '文件');
  els.previewSub.textContent = '正在读取文件信息…';
  els.previewBackBtn.hidden = !state.returnToInfo && window.innerWidth > 760;
  els.previewBackBtn.title = state.returnToInfo ? `返回${state.returnLabel || '上一级'}` : '返回文件列表';
  els.previewRawBtn.disabled = false;
  els.previewDownloadBtn.disabled = false;
  els.detailsBody.innerHTML = '<div class="detail-empty">正在整理元数据…</div>';
  els.previewShell.hidden = false;
}

function renderPreviewHeader(info) {
  els.previewIcon.style.setProperty('--cat-color', `var(--c-${info.category || 'file'})`);
  els.previewIcon.innerHTML = icon(info.icon || 'file');
  els.previewName.textContent = info.displayName || info.name;
  els.previewType.textContent = info.ext ? info.ext.toUpperCase() : (info.kind || '文件');
  els.previewSub.textContent = previewSubtitle(info);
  els.previewBackBtn.hidden = !state.returnToInfo && window.innerWidth > 760;
  els.previewBackBtn.title = state.returnToInfo ? `返回${state.returnLabel || '上一级'}` : '返回文件列表';
  els.previewRawBtn.disabled = false;
  els.previewDownloadBtn.disabled = false;
  els.detailsBtn.classList.toggle('is-active', state.detailsOpen);
  if (!els.detailsPanel.hidden) renderDetails(info);
}

function previewSubtitle(info) {
  const bits = [info.kind || '文件'];
  if (info.size) bits.push(formatBytes(info.size));
  const details = info.details || {};
  if (info.category === 'image' && details.image?.width) bits.push(`${details.image.width} × ${details.image.height}`);
  if (info.category === 'pdf' && details.pdf?.pages) bits.push(`${details.pdf.pages} 页`);
  if (info.category === 'video' || info.category === 'audio') {
    const duration = details.media?.durationLabel || formatDuration(details.media?.duration);
    if (duration) bits.push(duration);
  }
  if (details.office?.words) bits.push(`${details.office.words.toLocaleString('zh-CN')} 字`);
  if (details.office?.slideCount) bits.push(`${details.office.slideCount} 页`);
  if (details.office?.sheetCount) bits.push(`${details.office.sheetCount} 个工作表`);
  if (info.mtime) bits.push(formatDate(info.mtime, { short: true }));
  return bits.join(' · ');
}

function stageLoading(name, kind) {
  return `<div class="viewer-loading"><div class="loading-orb">${icon('file')}</div><div class="loading-copy"><strong>${escapeHtml(name)}</strong><span>${escapeHtml(kind)} · 正在准备预览</span><div class="loading-bar"></div></div></div>`;
}

function renderStageError(error, target, path) {
  const name = target?.name || basename(path);
  els.previewName.textContent = name;
  els.previewType.textContent = target?.ext ? target.ext.toUpperCase() : '文件';
  els.previewSub.textContent = '无法读取';
  els.previewStage.innerHTML = `<div class="preview-error"><div class="error-card">
    <div class="error-icon">${icon('warning')}</div>
    <span class="eyebrow">FILE UNAVAILABLE</span>
    <h3>无法读取这个文件</h3>
    <p>${escapeHtml(error.message || '文件可能已经被移动、删除，或没有读取权限。')}</p>
    <div class="error-actions">
      <button class="btn btn-primary" data-stage-retry>${icon('refresh')}重试</button>
      <button class="btn btn-quiet" data-stage-external>${icon('external')}默认应用打开</button>
      <button class="btn btn-quiet" data-stage-download>${icon('download')}下载</button>
    </div>
  </div></div>`;
  els.previewStage.querySelector('[data-stage-retry]')?.addEventListener('click', () => openFile(path, { replaceUrl: false }));
  els.previewStage.querySelector('[data-stage-external]')?.addEventListener('click', async () => {
    try { await openExternal(path); toast('已交给系统默认应用'); } catch (err) { toast(err.message || '无法打开', 'error'); }
  });
  els.previewStage.querySelector('[data-stage-download]')?.addEventListener('click', () => { window.location.href = downloadUrl(path); });
}

function addRecent(info) {
  if (!info || info.isDir || state.transient) return;
  if (/[\\/]\.cache[\\/]uploads[\\/]/i.test(info.path) || /[\\/]uploads[\\/]batch-/i.test(info.path)) return;
  const record = {
    path: info.path,
    name: info.name,
    kind: info.kind,
    category: info.category,
    icon: info.icon,
    size: info.size,
    mtime: info.mtime,
    opened: Date.now(),
  };
  state.recent = [record, ...state.recent.filter((item) => !samePath(item.path, info.path))].slice(0, 12);
  writeRecent();
  if (els.app.dataset.view === 'home') renderRecent();
  els.recentCount.textContent = state.recent.length ? String(state.recent.length) : '';
}

/* ================================================================
   Details
   ================================================================ */

function detailRow(label, value) {
  if (value === undefined || value === null || value === '' || value === '—') return '';
  return `<dt>${escapeHtml(label)}</dt><dd>${escapeHtml(String(value))}</dd>`;
}

function detailSection(title, iconName, rows) {
  const body = rows.filter(Boolean).join('');
  if (!body) return '';
  return `<section class="detail-section"><h4>${icon(iconName)}${escapeHtml(title)}</h4><dl class="detail-grid">${body}</dl></section>`;
}

function renderDetails(info) {
  if (!info) {
    els.detailsBody.innerHTML = '<div class="detail-empty">选择文件后查看详情。</div>';
    return;
  }
  const d = info.details || {};
  const fileRows = [
    detailRow('格式', `${info.ext ? info.ext.toUpperCase() : '—'}${info.kind ? ` · ${info.kind}` : ''}`),
    detailRow('大小', `${formatBytes(info.size)}${info.size ? ` (${Number(info.size).toLocaleString('zh-CN')} B)` : ''}`),
    detailRow('修改时间', formatDate(info.mtime, { seconds: true })),
    detailRow('创建时间', formatDate(info.created, { seconds: true })),
    detailRow('MIME', info.mime),
    detailRow('只读', info.readonly ? '是' : '否'),
  ];
  let html = '';
  html += detailSection('文件', 'file', fileRows);

  if (info.category === 'model') {
    html += detailSection('3D 模型', 'cube', [
      detailRow('格式', info.ext ? info.ext.toUpperCase() : ''),
      detailRow('渲染', 'Three.js / WebGL'),
      detailRow('交互', '旋转 · 缩放 · 平移 · 线框'),
    ]);
  }

  if (info.category === 'image' && d.image) {
    const image = d.image;
    const rows = [
      detailRow('尺寸', image.width && image.height ? `${image.width} × ${image.height} px` : ''),
      detailRow('格式', image.format),
      detailRow('颜色模式', image.mode),
      detailRow('帧数', image.frames > 1 ? `${image.frames} 帧${image.animated ? ' · 动画' : ''}` : ''),
      detailRow('DPI', Array.isArray(image.dpi) ? image.dpi.map((v) => Math.round(v)).join(' × ') : ''),
    ];
    if (image.exif) {
      for (const [key, value] of Object.entries(image.exif)) rows.push(detailRow(key, value));
    }
    html += detailSection('图像', 'image', rows);
  }

  if (info.category === 'pdf' && d.pdf) {
    const pdf = d.pdf;
    html += detailSection('PDF', 'pdf', [
      detailRow('页数', pdf.pages ? `${pdf.pages} 页` : ''),
      detailRow('加密', pdf.encrypted ? '是（仅尝试预览）' : '否'),
      detailRow('标题', pdf.title),
      detailRow('作者', pdf.author),
      detailRow('主题', pdf.subject),
      detailRow('生成器', pdf.creator || pdf.producer),
    ]);
  }

  if ((info.category === 'audio' || info.category === 'video') && d.media) {
    const media = d.media;
    html += detailSection('媒体', info.category === 'video' ? 'video' : 'audio', [
      detailRow('时长', media.durationLabel || formatDuration(media.duration)),
      detailRow('标题', media.title),
      detailRow('艺术家', media.artist),
      detailRow('专辑', media.album),
      detailRow('年份', media.date),
      detailRow('流派', media.genre),
      detailRow('编码', media.codec || media.container),
      detailRow('码率', media.bitrate ? `${Math.round(media.bitrate / 1000)} kbps` : ''),
      detailRow('采样率', media.sampleRate ? `${Number(media.sampleRate).toLocaleString('zh-CN')} Hz` : ''),
      detailRow('声道', media.channels),
    ]);
  }

  if (info.category === 'font' && d.font) {
    const font = d.font;
    html += detailSection('字体', 'font', [
      detailRow('字体家族', font.family),
      detailRow('样式', font.subfamily),
      detailRow('全名', font.fullName),
      detailRow('PostScript', font.postscriptName),
      detailRow('字形数量', font.glyphs ? Number(font.glyphs).toLocaleString('zh-CN') : ''),
      detailRow('UPM', font.unitsPerEm),
      detailRow('字重', font.weightClass),
      detailRow('字体数', font.fonts > 1 ? font.fonts : ''),
      detailRow('版本', font.version),
    ]);
  }

  if (d.office) {
    const office = d.office;
    const core = office.office || {};
    const rows = [
      detailRow('字数', office.words ? Number(office.words).toLocaleString('zh-CN') : ''),
      detailRow('字符数', office.characters ? Number(office.characters).toLocaleString('zh-CN') : ''),
      detailRow('段落', office.paragraphs),
      detailRow('工作表', office.sheetCount ? `${office.sheetCount} 个` : ''),
      detailRow('工作表名称', Array.isArray(office.sheets) ? office.sheets.join(' · ') : ''),
      detailRow('幻灯片', office.slideCount ? `${office.slideCount} 页` : ''),
      detailRow('标题', core.title),
      detailRow('作者', core.creator),
      detailRow('最后修改', core.lastModifiedBy),
      detailRow('修订', core.revision),
    ];
    html += detailSection('文档属性', 'doc', rows);
  }

  if (info.category === 'email' && d.email) {
    html += detailSection('邮件', 'mail', [
      detailRow('主题', d.email.subject),
      detailRow('发件人', d.email.from),
      detailRow('收件人', d.email.to),
      detailRow('日期', d.email.date),
      detailRow('附件', d.email.attachments ? `${d.email.attachments} 个` : ''),
    ]);
  }

  const path = info.path || '';
  html += `<section class="detail-section"><h4>${icon('folder')}路径</h4>
    <div class="detail-path"><span>${escapeHtml(path)}</span><button data-copy-path title="复制路径">${icon('copy')}</button></div>
    <div class="detail-actions">
      <button class="btn btn-quiet" data-detail-reveal>${icon('folder')}在资源管理器中显示</button>
      <button class="btn btn-quiet" data-detail-external>${icon('external')}默认应用打开</button>
    </div>
  </section>`;
  els.detailsBody.innerHTML = html;
  els.detailsBody.querySelector('[data-copy-path]')?.addEventListener('click', async () => {
    if (await copyText(path)) toast('路径已复制');
  });
  els.detailsBody.querySelector('[data-detail-reveal]')?.addEventListener('click', async () => {
    try { await revealPath(path); } catch (error) { toast(error.message || '无法定位文件', 'error'); }
  });
  els.detailsBody.querySelector('[data-detail-external]')?.addEventListener('click', async () => {
    try { await openExternal(path); } catch (error) { toast(error.message || '无法打开文件', 'error'); }
  });
}

function setDetails(open, { render = false } = {}) {
  state.detailsOpen = open;
  localStorage.setItem(DETAILS_KEY, open ? '1' : '0');
  els.detailsPanel.hidden = !open;
  els.detailsBtn.classList.toggle('is-active', open);
  if (open && state.info) {
    if (render || !els.detailsBody.childElementCount) renderDetails(state.info);
  }
}

/* ================================================================
   Search
   ================================================================ */

async function runSearch() {
  if (!state.currentDir) {
    toast('先打开一个文件夹再搜索', 'warn');
    return;
  }
  const query = els.searchInput.value.trim();
  if (!query) {
    clearSearch();
    return;
  }
  closeMoreMenu();
  state.query = query;
  state.searchMode = false;
  state.searchIgnoreUntil = Date.now() + 600;
  els.fileList.className = 'file-list';
  els.fileList.innerHTML = skeletonRows(5);
  els.listFooter.textContent = '正在搜索子文件夹…';
  try {
    const result = await searchFiles(state.currentDir, query);
    state.searchIgnoreUntil = Date.now() + 600;
    state.searchMode = true;
    state.searchResults = result.entries || [];
    state.searchStats = result;
    state.query = query;
    state.filter = 'all';
    els.searchForm.classList.add('is-searching');
    els.searchClear.hidden = false;
    renderFilterChips();
    renderList();
    if (!state.searchResults.length) toast('没有找到匹配的文件', 'warn');
  } catch (error) {
    if (state.searchMode) renderList();
    toast(error.message || '搜索失败', 'error');
  }
}

function clearSearch({ keepFocus = false } = {}) {
  state.searchMode = false;
  state.searchResults = [];
  state.searchStats = null;
  state.query = '';
  els.searchInput.value = '';
  els.searchForm.classList.remove('is-searching');
  els.searchClear.hidden = true;
  els.searchContext.hidden = true;
  state.filter = 'all';
  renderFilterChips();
  renderList();
  if (keepFocus) els.searchInput.focus();
}

/* ================================================================
   Uploads and drag & drop
   ================================================================ */

async function handleFiles(fileList) {
  const files = [...fileList].filter((file) => file && file.size >= 0);
  if (!files.length) return;
  const totalBytes = files.reduce((sum, file) => sum + Math.max(1, file.size), 0);
  const batch = `batch_${Date.now().toString(36)}_${Math.random().toString(36).slice(2, 8)}`;
  const previousDir = state.currentDir;
  let uploaded = 0;
  let lastDir = null;
  let firstEntry = null;
  showUploadPanel(true);
  for (let index = 0; index < files.length; index += 1) {
    const file = files[index];
    els.uploadTitle.textContent = `正在导入 ${index + 1} / ${files.length}`;
    els.uploadDetail.textContent = file.name;
    let baseDone = files.slice(0, index).reduce((sum, f) => sum + Math.max(1, f.size), 0);
    try {
      const payload = await uploadFile(file, {
        batch,
        onProgress: (ratio) => {
          const done = baseDone + Math.max(1, file.size) * ratio;
          setUploadProgress(done / totalBytes, `${formatBytes(done)} / ${formatBytes(totalBytes)}`);
        },
      });
      uploaded += 1;
      lastDir = payload.dir || dirname(payload.file.path);
      if (!firstEntry) firstEntry = payload.file;
    } catch (error) {
      toast(`${file.name} 导入失败：${error.message || '未知错误'}`, 'error', 4500);
    }
  }
  setUploadProgress(1, '完成');
  if (!uploaded) {
    window.setTimeout(() => showUploadPanel(false), 500);
    return;
  }
  window.setTimeout(() => showUploadPanel(false), 700);
  state.uploadDir = lastDir;
  state.beforeUploadDir = previousDir;
  await loadDir(lastDir, { historyMode: 'none' });
  if (firstEntry) await openFile(firstEntry, { skipUrl: true });
  syncUrl({}, { replace: true });
  toast(`已导入 ${uploaded} 个文件 · 临时保留 7 天`);
}

function showUploadPanel(show) {
  els.uploadPanel.hidden = !show;
  if (show) {
    els.uploadBar.style.width = '0%';
    els.uploadPct.textContent = '0%';
    els.uploadTitle.textContent = '正在导入';
    els.uploadDetail.textContent = '准备中…';
  }
}

function setUploadProgress(ratio, detail) {
  const percent = Math.round(Math.min(1, Math.max(0, ratio)) * 100);
  els.uploadBar.style.width = `${percent}%`;
  els.uploadPct.textContent = `${percent}%`;
  if (detail) els.uploadDetail.textContent = detail;
}

function isFileDrag(event) {
  return Boolean(event.dataTransfer && [...(event.dataTransfer.types || [])].includes('Files'));
}

/* ================================================================
   More menu
   ================================================================ */

function closeMoreMenu() {
  if (moreMenu) {
    moreMenu.remove();
    moreMenu = null;
  }
}

function openMoreMenu(anchor) {
  closeMoreMenu();
  if (!state.info) return;
  const info = state.info;
  moreMenu = document.createElement('div');
  moreMenu.className = 'context-menu';
  moreMenu.innerHTML = `
    <button data-menu="details">${icon('info')}查看文件详情</button>
    <button data-menu="external">${icon('external')}用默认应用打开</button>
    <button data-menu="reveal">${icon('folder')}在资源管理器中显示</button>
    <hr>
    <button data-menu="copy-path">${icon('copy')}复制文件路径</button>
    <button data-menu="copy-name">${icon('copy')}复制文件名</button>
    <button data-menu="raw">${icon('arrow-up-right')}在新窗口打开原文件</button>
    <button data-menu="refresh">${icon('refresh')}重新加载预览</button>`;
  document.body.appendChild(moreMenu);
  const rect = anchor.getBoundingClientRect();
  const menuRect = moreMenu.getBoundingClientRect();
  moreMenu.style.left = `${Math.max(10, Math.min(window.innerWidth - menuRect.width - 12, rect.right - menuRect.width))}px`;
  moreMenu.style.top = `${Math.max(10, Math.min(window.innerHeight - menuRect.height - 12, rect.bottom + 6))}px`;
  moreMenu.querySelectorAll('[data-menu]').forEach((button) => {
    button.addEventListener('click', async () => {
      const action = button.dataset.menu;
      closeMoreMenu();
      if (action === 'details') setDetails(true);
      if (action === 'external') { try { await openExternal(info.path); toast('已交给系统默认应用'); } catch (error) { toast(error.message || '无法打开', 'error'); } }
      if (action === 'reveal') { try { await revealPath(info.path); } catch (error) { toast(error.message || '无法定位文件', 'error'); } }
      if (action === 'copy-path') { if (await copyText(info.path)) toast('路径已复制'); }
      if (action === 'copy-name') { if (await copyText(info.displayName || info.name)) toast('文件名已复制'); }
      if (action === 'raw') window.open(rawUrl(info.path), '_blank', 'noopener');
      if (action === 'refresh') openFile(info, { replaceUrl: true });
    });
  });
  window.setTimeout(() => {
    const dismiss = (event) => {
      if (!moreMenu?.contains(event.target)) {
        closeMoreMenu();
        document.removeEventListener('click', dismiss, true);
      }
    };
    document.addEventListener('click', dismiss, true);
  }, 0);
}

/* ================================================================
   Sidebar, theme, about, toasts
   ================================================================ */

function showSidebar(open) {
  els.app.classList.toggle('nav-open', open);
  els.sidebarScrim.hidden = !open;
}

function applyThemeVisuals() {
  const theme = document.documentElement.getAttribute('data-theme') || 'dark';
  els.themeBtn.title = theme === 'dark' ? '切换到浅色主题' : '切换到深色主题';
  els.themeBtn.setAttribute('aria-label', els.themeBtn.title);
}

function toggleTheme() {
  const current = document.documentElement.getAttribute('data-theme') || 'dark';
  const next = current === 'dark' ? 'light' : 'dark';
  document.documentElement.setAttribute('data-theme', next);
  localStorage.setItem('filelens.theme', next);
  applyThemeVisuals();
}

function showAbout() {
  if (!els.aboutDialog.open) els.aboutDialog.showModal();
  updateEngineAbout();
}

function toast(message, type = 'info', duration = 2800) {
  if (!message) return;
  const node = document.createElement('div');
  node.className = `toast ${type === 'error' ? 'is-error' : type === 'warn' ? 'is-warn' : ''}`;
  node.innerHTML = `${icon(type === 'error' ? 'warning' : type === 'warn' ? 'info' : 'check')}<span>${escapeHtml(message)}</span>`;
  els.toastHost.appendChild(node);
  while (els.toastHost.children.length > 3) els.toastHost.firstElementChild.remove();
  window.setTimeout(() => {
    node.classList.add('is-leaving');
    window.setTimeout(() => node.remove(), 230);
  }, duration);
}

function readRecent() {
  try {
    const raw = JSON.parse(localStorage.getItem(RECENT_KEY) || '[]');
    if (!Array.isArray(raw)) return [];
    return raw.filter((item) => item && typeof item.path === 'string' && item.path).slice(0, 12);
  } catch (error) {
    return [];
  }
}

function writeRecent() {
  try { localStorage.setItem(RECENT_KEY, JSON.stringify(state.recent)); } catch (error) { /* ignore */ }
}

/* ================================================================
   Events
   ================================================================ */

function bindEvents() {
  els.themeBtn.addEventListener('click', toggleTheme);
  els.aboutBtn.addEventListener('click', showAbout);
  els.helpBtn.addEventListener('click', showAbout);
  els.aboutClose.addEventListener('click', () => els.aboutDialog.close());
  els.aboutDone.addEventListener('click', () => els.aboutDialog.close());
  els.aboutDialog.addEventListener('click', (event) => {
    if (event.target === els.aboutDialog) els.aboutDialog.close();
  });

  els.sidebarOpenBtn.addEventListener('click', () => els.fileInput.click());
  els.openTopBtn.addEventListener('click', () => els.fileInput.click());
  els.heroOpenBtn.addEventListener('click', () => els.fileInput.click());
  els.heroDropCard.addEventListener('click', () => els.fileInput.click());
  els.emptyOpenBtn.addEventListener('click', () => els.fileInput.click());
  els.emptyHomeBtn.addEventListener('click', () => showHome());
  els.fileInput.addEventListener('change', () => {
    const files = els.fileInput.files;
    if (files && files.length) handleFiles(files);
    els.fileInput.value = '';
  });
  els.heroBrowseBtn.addEventListener('click', () => {
    if (state.boot?.home) loadDir(state.boot.home, { historyMode: 'push' });
    else els.fileInput.click();
  });

  els.mobileMenuBtn.addEventListener('click', () => showSidebar(!els.app.classList.contains('nav-open')));
  els.sidebarScrim.addEventListener('click', () => showSidebar(false));

  els.sidebar.addEventListener('click', (event) => {
    const button = event.target.closest('[data-location]');
    if (!button) return;
    loadDir(button.dataset.location, { historyMode: 'push' });
  });
  els.homeQuick.addEventListener('click', (event) => {
    const button = event.target.closest('[data-location]');
    if (!button) return;
    loadDir(button.dataset.location, { historyMode: 'push' });
  });
  els.recentGrid.addEventListener('click', async (event) => {
    const button = event.target.closest('[data-recent]');
    if (!button) return;
    const path = button.dataset.recent;
    const ok = await loadDir(dirname(path), { file: path, historyMode: 'push' });
    if (!ok) {
      state.recent = state.recent.filter((item) => !samePath(item.path, path));
      writeRecent();
      renderRecent();
      toast('文件已不在原位置，已从最近记录移除', 'warn');
    }
  });
  els.clearRecentBtn.addEventListener('click', () => {
    state.recent = [];
    writeRecent();
    renderRecent();
    toast('最近记录已清空');
  });

  $$('.side-nav-item').forEach((item) => {
    item.addEventListener('click', () => {
      if (item.dataset.nav === 'home') showHome();
      else if (item.dataset.nav === 'recent') {
        if (els.app.dataset.view !== 'home') showHome({ updateUrl: true });
        window.setTimeout(() => els.recentSection.scrollIntoView({ behavior: 'smooth', block: 'start' }), 120);
      }
    });
  });

  els.searchForm.addEventListener('submit', (event) => {
    event.preventDefault();
    runSearch();
  });
  els.searchInput.addEventListener('input', debounce(() => {
    const value = els.searchInput.value.trim();
    if (Date.now() < state.searchIgnoreUntil && value === (state.searchStats?.query || value)) {
      els.searchClear.hidden = !value;
      return;
    }
    state.query = value;
    if (state.searchMode) {
      state.searchMode = false;
      state.searchResults = [];
      state.searchStats = null;
      els.searchForm.classList.remove('is-searching');
      renderFilterChips();
    }
    els.searchClear.hidden = !value;
    renderList({ preserveScroll: true });
  }, 120));
  els.searchInput.addEventListener('keydown', (event) => {
    if (event.key === 'Escape') {
      event.preventDefault();
      clearSearch({ keepFocus: true });
    }
  });
  els.searchClear.addEventListener('click', () => clearSearch({ keepFocus: true }));

  els.fileList.addEventListener('click', (event) => {
    const row = event.target.closest('.file-row');
    if (!row) return;
    const entry = state.viewEntries.find((item) => samePath(item.path, row.dataset.path));
    if (!entry) return;
    if (entry.isDir) {
      loadDir(entry.path, { historyMode: 'push' });
    } else {
      openFile(entry);
    }
  });
  els.fileList.addEventListener('error', (event) => {
    if (event.target instanceof HTMLImageElement) {
      event.target.classList.add('thumb-failed');
      event.target.removeAttribute('src');
    }
  }, true);

  els.filterChips.addEventListener('click', (event) => {
    const chip = event.target.closest('[data-filter]');
    if (!chip) return;
    state.filter = chip.dataset.filter;
    renderFilterChips();
    renderList();
  });

  els.sortSelect.addEventListener('change', () => {
    state.sort = els.sortSelect.value;
    localStorage.setItem(SORT_KEY, state.sort);
    renderList();
  });
  els.viewSegments.forEach((button) => {
    button.addEventListener('click', () => {
      state.view = button.dataset.view;
      localStorage.setItem(VIEW_KEY, state.view);
      syncViewButtons();
      renderList({ preserveScroll: true });
    });
  });

  els.refreshBtn.addEventListener('click', () => {
    if (!state.currentDir) return;
    const reopen = state.info && !state.transient ? state.info.path : null;
    loadDir(state.currentDir, { file: reopen, historyMode: 'replace' });
  });
  els.revealDirBtn.addEventListener('click', async () => {
    if (!state.currentDir) return;
    try { await revealPath(state.currentDir); } catch (error) { toast(error.message || '无法打开资源管理器', 'error'); }
  });

  els.previewBackBtn.addEventListener('click', () => {
    if (state.returnToInfo) openFile(state.returnToInfo, { skipRecent: true });
    else showEmptyForDir();
  });
  els.previewRawBtn.addEventListener('click', () => {
    if (!state.info) return;
    window.open(rawUrl(state.info.path), '_blank', 'noopener');
  });
  els.previewDownloadBtn.addEventListener('click', () => {
    if (!state.info) return;
    window.location.href = downloadUrl(state.info.path);
  });
  els.detailsBtn.addEventListener('click', () => setDetails(!state.detailsOpen));
  els.detailsClose.addEventListener('click', () => setDetails(false));
  els.previewMoreBtn.addEventListener('click', () => openMoreMenu(els.previewMoreBtn));

  window.addEventListener('dragenter', (event) => {
    if (!isFileDrag(event)) return;
    event.preventDefault();
    state.dragging += 1;
    els.dropOverlay.hidden = false;
  });
  window.addEventListener('dragover', (event) => {
    if (!isFileDrag(event)) return;
    event.preventDefault();
    event.dataTransfer.dropEffect = 'copy';
  });
  window.addEventListener('dragleave', (event) => {
    if (!isFileDrag(event)) return;
    state.dragging = Math.max(0, state.dragging - 1);
    if (state.dragging === 0) els.dropOverlay.hidden = true;
  });
  window.addEventListener('drop', (event) => {
    if (!isFileDrag(event)) return;
    event.preventDefault();
    state.dragging = 0;
    els.dropOverlay.hidden = true;
    const files = event.dataTransfer?.files;
    if (files && files.length) handleFiles(files);
    else toast('请拖入文件（暂不支持整个文件夹）', 'warn');
  });

  document.addEventListener('click', (event) => {
    if (!moreMenu) return;
    if (!moreMenu.contains(event.target) && !els.previewMoreBtn.contains(event.target)) closeMoreMenu();
  });

  document.addEventListener('keydown', onGlobalKey);
  window.addEventListener('popstate', restoreFromUrl);
  window.addEventListener('beforeunload', () => Preview.clear());
}

function onGlobalKey(event) {
  if (els.aboutDialog.open) {
    if (event.key === 'Escape') els.aboutDialog.close();
    return;
  }
  if (isTextInput(event.target)) {
    if (event.key === 'Escape' && event.target === els.searchInput) clearSearch({ keepFocus: true });
    return;
  }
  const interactiveTag = event.target?.tagName;
  if (interactiveTag === 'BUTTON' || interactiveTag === 'A' || event.target?.isContentEditable) {
    if (event.key !== 'Escape') return;
  }
  const modifier = event.ctrlKey || event.metaKey;
  if (modifier && event.key.toLowerCase() === 'k') {
    event.preventDefault();
    els.searchInput.focus();
    els.searchInput.select();
    return;
  }
  if (modifier && event.key.toLowerCase() === 'o') {
    event.preventDefault();
    els.fileInput.click();
    return;
  }
  if (event.key === '?') {
    event.preventDefault();
    showAbout();
    return;
  }
  if (event.key === 'Escape') {
    if (moreMenu) { closeMoreMenu(); return; }
    if (!els.detailsPanel.hidden) { setDetails(false); return; }
    if (state.searchMode || state.query) { clearSearch(); return; }
    if (els.app.dataset.view === 'preview' && window.matchMedia('(max-width: 760px)').matches) {
      showEmptyForDir();
      return;
    }
    if (els.app.classList.contains('nav-open')) showSidebar(false);
    return;
  }
  if (els.app.dataset.view === 'home') return;
  if (!state.viewEntries.length) return;
  const currentIndex = state.viewEntries.findIndex((entry) => samePath(entry.path, state.activePath));
  if (event.key === 'ArrowDown') {
    event.preventDefault();
    const next = state.viewEntries[Math.min(state.viewEntries.length - 1, currentIndex + 1)];
    if (next) setActivePath(next.path);
  } else if (event.key === 'ArrowUp') {
    event.preventDefault();
    const previous = state.viewEntries[Math.max(0, (currentIndex < 0 ? 0 : currentIndex) - 1)];
    if (previous) setActivePath(previous.path);
  } else if (event.key === 'Enter' || event.key === ' ') {
    if (event.key === ' ') event.preventDefault();
    const entry = currentIndex >= 0 ? state.viewEntries[currentIndex] : state.viewEntries[0];
    if (!entry) return;
    if (entry.isDir) loadDir(entry.path, { historyMode: 'push' });
    else openFile(entry);
  } else if (event.key === 'ArrowLeft' || event.key === 'Backspace') {
    if (els.app.dataset.view === 'home') return;
    event.preventDefault();
    if (state.searchMode) { clearSearch(); return; }
    if (state.currentDir && dirname(state.currentDir) !== state.currentDir) {
      loadDir(dirname(state.currentDir), { historyMode: 'push' });
    }
  } else if (event.key === '[' || event.key === ']') {
    event.preventDefault();
    const files = state.viewEntries.filter((entry) => !entry.isDir);
    if (!files.length) return;
    const currentFile = files.findIndex((entry) => samePath(entry.path, state.previewPath));
    const nextIndex = event.key === ']' ? Math.min(files.length - 1, currentFile + 1) : Math.max(0, currentFile - 1);
    openFile(files[nextIndex]);
  }
}

function restoreFromUrl() {
  const params = new URLSearchParams(location.search);
  const path = params.get('path');
  const file = params.get('file');
  if (!path) {
    showHome({ updateUrl: false });
    return;
  }
  if (state.currentDir && samePath(state.currentDir, path)) {
    if (file) {
      const entry = state.entries.find((item) => samePath(item.path, file)) || { path: file };
      openFile(entry, { skipUrl: true });
    } else {
      showEmptyForDir();
    }
    return;
  }
  loadDir(path, { file, historyMode: 'none' });
}

/* ================================================================
   Go
   ================================================================ */

window.FileLens = { state, loadDir, openFile, showHome, toast, clearSearch };

boot();
