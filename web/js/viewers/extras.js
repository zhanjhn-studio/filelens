import {
  emailAttachmentUrl,
  emailContent,
  fetchBlob,
  legacyText,
  listDatabase,
  openExternal,
  rawUrl,
  uploadFile,
} from '../api.js';
import {
  basename,
  clamp,
  copyText,
  dirname,
  escapeHtml,
  formatBytes,
  formatDate,
  formatDuration,
  icon,
  joinPath,
  resolveLocalHref,
  uniqueId,
} from '../util.js';
import { ensureScript, mountShadow } from '../ui.js';

/* ================================================================
   Archive explorer (libarchive.js, with a JSZip fallback)
   ================================================================ */

let archiveLibPromise = null;
const extractedCache = new Map();

function loadArchiveLib() {
  if (!archiveLibPromise) {
    archiveLibPromise = import('/vendor/libarchive.js').then((module) => {
      const Archive = module.Archive;
      Archive.init({ workerUrl: '/vendor/worker-bundle.js' });
      return Archive;
    });
  }
  return archiveLibPromise;
}

function posixDir(path) {
  const idx = path.lastIndexOf('/');
  return idx >= 0 ? path.slice(0, idx) : '';
}

function posixJoin(base, rel) {
  const parts = `${base ? `${base}/` : ''}${rel}`.split('/');
  const out = [];
  for (const part of parts) {
    if (!part || part === '.') continue;
    if (part === '..') { if (out.length) out.pop(); continue; }
    out.push(part);
  }
  return out.join('/');
}

function guessEntryIcon(name) {
  const ext = name.toLowerCase().split('.').pop();
  if (['jpg', 'jpeg', 'png', 'gif', 'webp', 'avif', 'bmp', 'svg', 'heic', 'psd', 'tif', 'tiff'].includes(ext)) return 'image';
  if (['mp4', 'mkv', 'mov', 'webm', 'avi', 'wmv'].includes(ext)) return 'video';
  if (['mp3', 'wav', 'flac', 'm4a', 'ogg', 'opus'].includes(ext)) return 'audio';
  if (ext === 'pdf') return 'pdf';
  if (['doc', 'docx', 'rtf', 'odt'].includes(ext)) return 'doc';
  if (['xls', 'xlsx', 'csv', 'ods'].includes(ext)) return 'sheet';
  if (['ppt', 'pptx', 'odp'].includes(ext)) return 'slides';
  if (['md', 'markdown'].includes(ext)) return 'markdown';
  if (['js', 'ts', 'py', 'java', 'c', 'cpp', 'cs', 'go', 'rs', 'html', 'css', 'json', 'xml', 'sh', 'ps1'].includes(ext)) return 'code';
  if (['zip', 'rar', '7z', 'tar', 'gz', 'tgz', 'xz', 'bz2'].includes(ext)) return 'archive';
  if (['epub', 'mobi', 'azw3'].includes(ext)) return 'book';
  if (['ttf', 'otf', 'woff', 'woff2'].includes(ext)) return 'font';
  if (['eml', 'msg'].includes(ext)) return 'mail';
  if (['db', 'sqlite', 'sqlite3'].includes(ext)) return 'database';
  return 'file';
}

function buildArchiveTree(items) {
  const fileMap = new Map();
  const dirs = new Set(['']);
  let totalSize = 0;
  for (const item of items) {
    const f = item.file || item;
    let name = f.name || '';
    if (!name) continue;
    let full = item.path ? posixJoin(item.path, name) : name;
    full = full.replace(/^\/+|\/+$/g, '');
    if (!full) continue;
    if (name.endsWith('/') || (f.isDirectory && !f.size)) {
      dirs.add(full);
      continue;
    }
    const parts = full.split('/');
    for (let i = 1; i < parts.length; i += 1) dirs.add(parts.slice(0, i).join('/'));
    totalSize += Number(f.size) || 0;
    fileMap.set(full, {
      path: full,
      name: basename(full),
      isDir: false,
      size: Number(f.size) || 0,
      mtime: f.lastModified ? Number(f.lastModified) : null,
      source: item,
    });
  }
  for (const dir of dirs) {
    if (dir && !fileMap.has(dir)) {
      fileMap.set(dir, {
        path: dir,
        name: basename(dir),
        isDir: true,
        size: 0,
        mtime: null,
        source: null,
      });
    }
  }
  return {
    entries: [...fileMap.values()],
    dirs,
    totalSize,
    fileCount: [...fileMap.values()].filter((entry) => !entry.isDir).length,
  };
}

function archiveRowsHTML(entries, current, query = '') {
  let list = entries;
  if (query) {
    const q = query.toLowerCase();
    list = entries.filter((entry) => !entry.isDir && entry.path.toLowerCase().includes(q));
  } else {
    list = entries.filter((entry) => {
      if (entry.isDir) return posixDir(entry.path) === current && entry.path !== current;
      return posixDir(entry.path) === current;
    });
  }
  list.sort((a, b) => (a.isDir === b.isDir ? a.name.localeCompare(b.name, 'zh-CN', { numeric: true }) : a.isDir ? -1 : 1));
  if (!list.length) {
    return '<tr><td colspan="3"><div class="archive-empty"><span class="file-ico">' + icon('folder') + '</span><span>' + (query ? '没有匹配的文件' : '这个文件夹是空的') + '</span></div></td></tr>';
  }
  const rows = list.map((entry) => {
    const folder = entry.isDir;
    const entryIcon = folder ? 'folder' : guessEntryIcon(entry.name);
    const colorMap = { doc: 'document', book: 'ebook', mail: 'email', design: 'design', file: 'file', folder: 'folder' };
    const colorKey = colorMap[entryIcon] || entryIcon;
    const stamp = entry.mtime ? (entry.mtime > 100000000000 ? entry.mtime / 1000 : entry.mtime) : null;
    return `<tr class="archive-row ${folder ? 'is-dir' : ''}" data-archive-path="${escapeHtml(entry.path)}">
      <td><div class="archive-name"><span class="file-ico" style="--cat-color:var(--c-${colorKey})">${icon(entryIcon)}</span><span title="${escapeHtml(entry.path)}">${escapeHtml(query ? entry.path : entry.name)}</span><span class="archive-open">${folder ? '打开文件夹' : '预览'}</span></div></td>
      <td class="num">${folder ? '—' : formatBytes(entry.size)}</td>
      <td class="num">${stamp ? formatDate(stamp, { short: true }) : '—'}</td>
    </tr>`;
  }).join('');
  return rows;
}

async function extractZipFallback(blob, info, ctx, stage) {
  const zip = await window.JSZip.loadAsync(blob);
  const items = [];
  zip.forEach((relativePath, zipEntry) => {
    items.push({
      path: '',
      file: {
        name: relativePath,
        size: zipEntry._data?.uncompressedSize || 0,
        lastModified: zipEntry.date ? zipEntry.date.getTime() : null,
        isDirectory: zipEntry.dir,
        extract: () => zipEntry.async('blob').then((data) => new File([data], basename(relativePath))),
      },
    });
  });
  return items;
}

export async function renderArchive(stage, info, ctx) {
  const ext = (info.ext || '').toLowerCase();
  const state = {
    archive: null,
    entries: [],
    dirs: new Set(['']),
    totalSize: 0,
    fileCount: 0,
    current: '',
    query: '',
    disposed: false,
  };
  const format = ext.toUpperCase() || 'ARCHIVE';
  stage.innerHTML = `
    <div class="archive-viewer">
      <div class="archive-toolbar">
        <button class="tb-btn" data-archive-up disabled>${icon('arrow-left')}上一级</button>
        <span class="tb-title">${icon('archive')}${escapeHtml(info.name)}</span>
        <span class="tb-spacer"></span>
        <input class="archive-filter" data-archive-filter placeholder="筛选文件…" aria-label="筛选压缩包文件">
        <button class="tb-btn" data-archive-download>${icon('download')}下载压缩包</button>
      </div>
      <div class="archive-stats">
        <span class="archive-stat">${icon('archive')}<b>${format}</b> 压缩包</span>
        <span class="archive-stat">${icon('file')}<b data-archive-files>—</b> 个文件</span>
        <span class="archive-stat">${icon('folder')}<b data-archive-dirs>—</b> 个文件夹</span>
        <span class="archive-stat">${icon('data')}<b data-archive-size>—</b> 解压后大小</span>
      </div>
      <div class="archive-crumbs" data-archive-crumbs></div>
      <div class="archive-scroll">
        <table class="archive-table">
          <thead><tr><th>名称</th><th class="num">大小</th><th class="num">修改时间</th></tr></thead>
          <tbody data-archive-body></tbody>
        </table>
      </div>
      <div class="archive-loading" data-archive-loading>
        <div class="loading-orb">${icon('archive')}</div>
        <span>正在读取压缩包目录…</span>
      </div>
    </div>`;
  const body = stage.querySelector('[data-archive-body]');
  const crumbs = stage.querySelector('[data-archive-crumbs]');
  const loading = stage.querySelector('[data-archive-loading]');
  const filterInput = stage.querySelector('[data-archive-filter]');
  const upButton = stage.querySelector('[data-archive-up]');
  let password = '';

  stage.querySelector('[data-archive-download]')?.addEventListener('click', () => {
    window.location.href = ctx.downloadUrl(info.path);
  });

  const paint = () => {
    upButton.disabled = !state.current;
    const parts = state.current ? state.current.split('/') : [];
    crumbs.innerHTML = `<button class="archive-crumb" data-archive-crumb="">根目录</button>` +
      parts.map((part, idx) => {
        const path = parts.slice(0, idx + 1).join('/');
        return `<span class="crumb-sep">/</span><button class="archive-crumb" data-archive-crumb="${escapeHtml(path)}">${escapeHtml(part)}</button>`;
      }).join('');
    crumbs.querySelectorAll('[data-archive-crumb]').forEach((button) => {
      button.addEventListener('click', () => {
        state.current = button.dataset.archiveCrumb;
        state.query = '';
        filterInput.value = '';
        paint();
      });
    });
    body.innerHTML = archiveRowsHTML(state.entries, state.current, state.query);
    body.querySelectorAll('[data-archive-path]').forEach((row) => {
      row.addEventListener('click', async () => {
        const entry = state.entries.find((item) => item.path === row.dataset.archivePath);
        if (!entry) return;
        if (entry.isDir) {
          state.current = entry.path;
          state.query = '';
          filterInput.value = '';
          paint();
          return;
        }
        await openArchiveEntry(entry);
      });
    });
  };

  const refreshStats = () => {
    stage.querySelector('[data-archive-files]').textContent = state.fileCount.toLocaleString('zh-CN');
    stage.querySelector('[data-archive-dirs]').textContent = Math.max(0, state.dirs.size - 1).toLocaleString('zh-CN');
    stage.querySelector('[data-archive-size]').textContent = formatBytes(state.totalSize);
  };

  const showPasswordPrompt = (message = '') => {
    loading?.remove();
    const panel = document.createElement('div');
    panel.className = 'archive-password';
    panel.innerHTML = `
      <div class="error-icon">${icon('lock')}</div>
      <h3>压缩包已加密</h3>
      <p>${escapeHtml(message || '输入密码以浏览其中的文件。密码只在本机内存中使用。')}</p>
      <input type="password" placeholder="压缩包密码" autocomplete="off">
      <button class="btn btn-primary">解锁并浏览</button>`;
    stage.querySelector('.archive-viewer')?.appendChild(panel);
    const input = panel.querySelector('input');
    const button = panel.querySelector('button');
    input.focus();
    const submit = async () => {
      const value = input.value;
      if (!value) return;
      button.disabled = true;
      button.textContent = '正在解锁…';
      try {
        await state.archive.usePassword(value);
        password = value;
        const items = await state.archive.getFilesArray();
        panel.remove();
        mountItems(items);
      } catch (error) {
        button.disabled = false;
        button.textContent = '重试';
        panel.querySelector('p').textContent = '密码不正确，或压缩包使用了当前引擎不支持的加密方式。';
      }
    };
    button.addEventListener('click', submit);
    input.addEventListener('keydown', (event) => { if (event.key === 'Enter') submit(); });
  };

  const mountItems = (items) => {
    const tree = buildArchiveTree(items);
    state.entries = tree.entries;
    state.dirs = tree.dirs;
    state.totalSize = tree.totalSize;
    state.fileCount = tree.fileCount;
    refreshStats();
    paint();
    loading?.remove();
  };

  try {
    const blob = await fetchBlob(info.path, { signal: ctx.signal });
    let opened = false;
    try {
      const Archive = await loadArchiveLib();
      const file = new File([blob], info.name || 'archive');
      state.archive = await Archive.open(file);
      opened = true;
      const encrypted = await state.archive.hasEncryptedData().catch(() => null);
      if (encrypted) {
        showPasswordPrompt();
      } else {
        const items = await state.archive.getFilesArray();
        mountItems(items);
      }
    } catch (libError) {
      if (['zip', 'jar', 'apk', 'xpi', 'vsix', 'crx', 'whl', 'epub'].includes(ext)) {
        const items = await extractZipFallback(blob, info, ctx, stage);
        mountItems(items);
      } else {
        throw libError;
      }
    }
    if (!opened && !state.entries.length) {
      throw new Error('无法读取压缩包目录');
    }
  } catch (error) {
    if (error?.name === 'AbortError') throw error;
    stage.innerHTML = `
      <div class="preview-error">
        <div class="error-card">
          <div class="error-icon">${icon('archive')}</div>
          <span class="eyebrow">ARCHIVE INTERRUPTED</span>
          <h3>无法读取压缩包</h3>
          <p>${escapeHtml(error.message || '压缩包可能已损坏、加密，或使用了不支持的算法。')}</p>
          <div class="error-actions">
            <button class="btn btn-primary" data-archive-retry>${icon('refresh')}重试</button>
            <button class="btn btn-quiet" data-archive-dl>${icon('download')}下载压缩包</button>
          </div>
        </div>
      </div>`;
    stage.querySelector('[data-archive-retry]')?.addEventListener('click', () => renderArchive(stage, info, ctx));
    stage.querySelector('[data-archive-dl]')?.addEventListener('click', () => { window.location.href = ctx.downloadUrl(info.path); });
    return () => {};
  }

  async function openArchiveEntry(entry) {
    const cacheKey = `${info.path}::${entry.path}::${password}`;
    let fileEntry = extractedCache.get(cacheKey);
    if (!fileEntry) {
      const busy = document.createElement('div');
      busy.className = 'archive-loading';
      busy.innerHTML = `<div class="loading-orb">${icon('file')}</div><span>正在解压 ${escapeHtml(entry.name)}…</span>`;
      stage.querySelector('.archive-viewer')?.appendChild(busy);
      try {
        let file;
        if (entry.source?.file?.extract) {
          file = await entry.source.file.extract();
        } else if (entry.source?.extract) {
          file = await entry.source.extract();
        }
        if (!file) throw new Error('解压失败');
        const payload = await uploadFile(file, { onProgress: () => {} });
        fileEntry = payload.file;
        extractedCache.set(cacheKey, fileEntry);
      } catch (error) {
        busy.remove();
        ctx.toast(error.message || '无法解压这个文件', 'error');
        return;
      }
      busy.remove();
    }
    ctx.toast(`正在预览压缩包内的 ${entry.name}`);
    ctx.openTransient?.({
      ...fileEntry,
      displayName: entry.name,
      parentArchive: info.path,
      archiveEntry: entry.path,
    }, { returnTo: info, returnLabel: '返回压缩包' });
  }

  upButton.addEventListener('click', () => {
    if (!state.current) return;
    state.current = posixDir(state.current);
    state.query = '';
    filterInput.value = '';
    paint();
  });
  filterInput.addEventListener('input', () => {
    state.query = filterInput.value.trim();
    paint();
  });

  return () => {
    state.disposed = true;
    try { state.archive?.close?.(); } catch (error) { /* ignore */ }
  };
}

/* ================================================================
   EPUB
   ================================================================ */

function xmlFirst(doc, local) {
  return doc.getElementsByTagNameNS('*', local)[0] || null;
}

export async function renderEpub(stage, info, ctx) {
  const buffer = await fetchArrayBufferFromApi(info.path, ctx);
  const zip = await window.JSZip.loadAsync(buffer);
  const containerFile = zip.file('META-INF/container.xml');
  if (!containerFile) throw new Error('不是有效的 EPUB：缺少 container.xml');
  const containerXml = await containerFile.async('string');
  const containerDoc = new DOMParser().parseFromString(containerXml, 'application/xml');
  const rootfile = containerDoc.getElementsByTagNameNS('*', 'rootfile')[0];
  const opfPath = rootfile?.getAttribute('full-path');
  const opfFile = opfPath ? zip.file(opfPath) : null;
  if (!opfFile) throw new Error('无法打开 EPUB 的 OPF 包文件');
  const opfXml = await opfFile.async('string');
  const opfBase = posixDir(opfPath);
  const opf = new DOMParser().parseFromString(opfXml, 'application/xml');
  const title = xmlFirst(opf, 'title')?.textContent?.trim() || info.name.replace(/\.[^.]+$/, '');
  const creator = xmlFirst(opf, 'creator')?.textContent?.trim() || '';
  const language = xmlFirst(opf, 'language')?.textContent?.trim() || '';

  const manifest = new Map();
  [...opf.getElementsByTagNameNS('*', 'item')].forEach((item) => {
    const id = item.getAttribute('id');
    const href = item.getAttribute('href');
    if (!id || !href) return;
    manifest.set(id, {
      id,
      href: posixJoin(opfBase, href),
      type: item.getAttribute('media-type') || '',
      properties: item.getAttribute('properties') || '',
    });
  });
  const spine = [...opf.getElementsByTagNameNS('*', 'itemref')]
    .map((item) => manifest.get(item.getAttribute('idref')))
    .filter((item) => item && /html|xml/i.test(item.type || ''));
  if (!spine.length) throw new Error('EPUB 中没有可阅读的章节');

  let toc = [];
  try {
    const navItem = [...manifest.values()].find((item) => /\bnav\b/.test(item.properties));
    if (navItem) {
      const navFile = zip.file(navItem.href);
      if (navFile) {
        const doc = new DOMParser().parseFromString(await navFile.async('string'), 'text/html');
        toc = [...doc.querySelectorAll('nav a[href]')].map((a) => ({
          title: a.textContent.trim() || '章节',
          href: a.getAttribute('href'),
          file: posixJoin(posixDir(navItem.href), a.getAttribute('href').split('#')[0]),
          fragment: a.getAttribute('href').split('#')[1] || '',
        })).filter((item) => item.title);
      }
    }
  } catch (error) {
    toc = [];
  }
  if (!toc.length) {
    toc = spine.map((item, index) => ({ title: `第 ${index + 1} 章`, href: item.href, file: item.href, fragment: '' }));
  }
  const chapterTitles = new Map();
  for (const entry of toc) {
    if (!chapterTitles.has(entry.file)) chapterTitles.set(entry.file, entry.title);
  }

  stage.innerHTML = `
    <div class="epub-viewer">
      <div class="epub-toolbar">
        <button class="tb-btn" data-epub-toc-toggle>${icon('list')}目录</button>
        <span class="tb-title">${escapeHtml(title)}${creator ? ` · ${escapeHtml(creator)}` : ''}</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-epub-font="down">A−</button>
        <button class="tb-btn" data-epub-font="up">A+</button>
        <button class="tb-btn" data-epub-download>${icon('download')}下载</button>
      </div>
      <div class="epub-main">
        <aside class="epub-toc" data-epub-toc>
          <div class="epub-toc-title">CONTENTS · ${toc.length} 章</div>
          ${toc.map((entry, index) => `<button class="epub-toc-item" data-epub-index="${index}"><span>${escapeHtml(entry.title)}</span></button>`).join('')}
        </aside>
        <div class="epub-reader-scroll">
          <article class="epub-paper" data-epub-paper></article>
        </div>
      </div>
      <div class="epub-footer">
        <button class="epub-nav-btn" data-epub-prev>${icon('chevron-left')}上一章</button>
        <span data-epub-progress>1 / ${toc.length}</span>
        <button class="epub-nav-btn" data-epub-next>下一章</button>
        <span class="tb-sep"></span>
        <span>${escapeHtml(language || (info.ext || 'EPUB').toUpperCase())} · ${formatBytes(info.size)}</span>
      </div>
    </div>`;
  const paper = stage.querySelector('[data-epub-paper]');
  const tocHost = stage.querySelector('[data-epub-toc]');
  const progress = stage.querySelector('[data-epub-progress]');
  const prev = stage.querySelector('[data-epub-prev]');
  const next = stage.querySelector('[data-epub-next]');
  let current = 0;
  let objectUrls = [];
  let fontScale = Number(localStorage.getItem('filelens.epub.size') || 15);

  const updateFont = () => {
    fontScale = clamp(fontScale, 12, 24);
    paper.style.setProperty('--epub-size', `${fontScale}px`);
    paper.style.fontSize = `${fontScale}px`;
    localStorage.setItem('filelens.epub.size', String(fontScale));
  };
  updateFont();

  const renderChapter = async (index) => {
    current = clamp(index, 0, spine.length - 1);
    progress.textContent = `${current + 1} / ${spine.length}`;
    prev.disabled = current === 0;
    next.disabled = current === spine.length - 1;
    tocHost.querySelectorAll('[data-epub-index]').forEach((button) => {
      const entry = toc[Number(button.dataset.epubIndex)];
      button.classList.toggle('is-active', entry?.file === spine[current].href);
    });
    paper.innerHTML = '<div class="epub-empty">正在翻开这一页…</div>';
    objectUrls.forEach((url) => URL.revokeObjectURL(url));
    objectUrls = [];
    const item = spine[current];
    const file = zip.file(item.href);
    if (!file) {
      paper.innerHTML = '<div class="epub-empty">这一章的文件缺失。</div>';
      return;
    }
    let raw = await file.async('string');
    let doc;
    try {
      doc = new DOMParser().parseFromString(raw, 'application/xhtml+xml');
      if (doc.querySelector('parsererror')) throw new Error('xhtml');
    } catch (error) {
      doc = new DOMParser().parseFromString(raw, 'text/html');
    }
    doc.querySelectorAll('script, style, link, iframe, object, embed, form, input, button').forEach((node) => node.remove());
    const chapterBase = posixDir(item.href);
    for (const img of doc.querySelectorAll('img, image')) {
      const src = img.getAttribute('src') || img.getAttributeNS('http://www.w3.org/1999/xlink', 'href') || img.getAttribute('href');
      if (!src) continue;
      if (/^data:/i.test(src)) continue;
      if (/^https?:/i.test(src)) continue;
      const resolved = posixJoin(chapterBase, src);
      img.setAttribute('data-fl-img', resolved);
      img.removeAttribute('src');
      img.removeAttributeNS('http://www.w3.org/1999/xlink', 'href');
      img.removeAttribute('href');
      img.removeAttribute('srcset');
    }
    for (const anchor of doc.querySelectorAll('a[href]')) {
      const href = anchor.getAttribute('href');
      if (!href) continue;
      if (/^https?:/i.test(href)) {
        anchor.target = '_blank';
        anchor.rel = 'noopener noreferrer';
        continue;
      }
      if (href.startsWith('#')) continue;
      const [filePart] = href.split('#');
      const targetPath = posixJoin(chapterBase, filePart);
      const targetIndex = spine.findIndex((entry) => entry.href === targetPath);
      if (targetIndex >= 0) {
        anchor.setAttribute('data-fl-chapter', String(targetIndex));
        anchor.setAttribute('href', '#');
      }
    }
    const safe = window.DOMPurify
      ? window.DOMPurify.sanitize(doc.body ? doc.body.innerHTML : raw, { FORBID_TAGS: ['script', 'iframe', 'object', 'embed', 'form'] })
      : (doc.body ? doc.body.innerHTML : raw);
    paper.innerHTML = safe;
    for (const img of paper.querySelectorAll('[data-fl-img]')) {
      const imageFile = zip.file(img.getAttribute('data-fl-img'));
      if (!imageFile) { img.remove(); continue; }
      const blob = await imageFile.async('blob');
      const url = URL.createObjectURL(blob);
      objectUrls.push(url);
      if (img.tagName.toLowerCase() === 'image') {
        img.setAttributeNS('http://www.w3.org/1999/xlink', 'xlink:href', url);
      } else {
        img.setAttribute('src', url);
      }
      img.loading = 'lazy';
      img.decoding = 'async';
    }
    paper.querySelectorAll('[data-fl-chapter]').forEach((anchor) => {
      anchor.addEventListener('click', (event) => {
        event.preventDefault();
        renderChapter(Number(anchor.getAttribute('data-fl-chapter')));
      });
    });
    paper.querySelectorAll('a[href^="http"]').forEach((a) => { a.target = '_blank'; a.rel = 'noopener noreferrer'; });
    const scroll = paper.closest('.epub-reader-scroll');
    if (scroll) scroll.scrollTop = 0;
  };

  tocHost.querySelectorAll('[data-epub-index]').forEach((button) => {
    button.addEventListener('click', () => renderChapter(Number(button.dataset.epubIndex)));
  });
  prev.addEventListener('click', () => renderChapter(current - 1));
  next.addEventListener('click', () => renderChapter(current + 1));
  stage.querySelector('[data-epub-font="up"]')?.addEventListener('click', () => { fontScale += 1; updateFont(); });
  stage.querySelector('[data-epub-font="down"]')?.addEventListener('click', () => { fontScale -= 1; updateFont(); });
  stage.querySelector('[data-epub-download]')?.addEventListener('click', () => { window.location.href = ctx.downloadUrl(info.path); });
  stage.querySelector('[data-epub-toc-toggle]')?.addEventListener('click', () => {
    tocHost.hidden = !tocHost.hidden;
  });

  await renderChapter(0);
  return () => {
    objectUrls.forEach((url) => URL.revokeObjectURL(url));
  };
}

async function fetchArrayBufferFromApi(path, ctx) {
  const response = await fetch(rawUrl(path), { signal: ctx.signal });
  if (!response.ok) throw new Error('无法读取 EPUB 文件');
  return response.arrayBuffer();
}

/* ================================================================
   Email
   ================================================================ */

export async function renderEmail(stage, info, ctx) {
  const mail = await emailContent(info.path);
  const headers = mail.headers || {};
  const subject = headers.subject || '(无主题)';
  const attachments = mail.attachments || [];
  stage.innerHTML = `
    <div class="email-viewer">
      <div class="email-toolbar">
        <button class="tb-btn is-active" data-mail="html" ${!mail.html ? 'disabled' : ''}>${icon('mail')}富文本</button>
        <button class="tb-btn" data-mail="text" ${!mail.text ? 'disabled' : ''}>${icon('text')}纯文本</button>
        <span class="tb-spacer"></span>
        <span class="tb-note">${attachments.length ? `${attachments.length} 个附件` : '无附件'}</span>
        <button class="tb-btn" data-mail-download>${icon('download')}下载邮件</button>
      </div>
      <div class="email-scroll">
        <article class="email-paper">
          <div class="email-head">
            <span class="eyebrow">EMAIL · ${escapeHtml((info.ext || 'EML').toUpperCase())}</span>
            <h2 class="email-subject">${escapeHtml(subject)}</h2>
            <div class="email-addresses">
              <div><b>发件人</b><span>${escapeHtml(headers.from || '—')}</span></div>
              <div><b>收件人</b><span>${escapeHtml(headers.to || '—')}</span></div>
              ${headers.cc ? `<div><b>抄送</b><span>${escapeHtml(headers.cc)}</span></div>` : ''}
            </div>
            <div class="email-date-line">${icon('clock')}${escapeHtml(headers.date || '')}</div>
          </div>
          <div class="email-body">
            <div class="email-html-host" data-mail-body></div>
            <pre class="email-text" data-mail-text hidden></pre>
          </div>
          ${attachments.length ? `<div class="email-attachments">
            <h4>ATTACHMENTS</h4>
            <div class="attachment-list">
              ${attachments.map((item) => `<a class="attachment" href="${emailAttachmentUrl(info.path, item.index)}" download="${escapeHtml(item.filename)}">${icon('file')}<span>${escapeHtml(item.filename)}<br><small>${formatBytes(item.size)} · ${escapeHtml(item.contentType || '文件')}</small></span></a>`).join('')}
            </div>
          </div>` : ''}
        </article>
      </div>
    </div>`;
  const bodyHost = stage.querySelector('[data-mail-body]');
  const textHost = stage.querySelector('[data-mail-text]');
  let htmlMounted = false;
  let blocked = 0;
  const switchTo = (mode) => {
    stage.querySelectorAll('[data-mail]').forEach((button) => button.classList.toggle('is-active', button.dataset.mail === mode));
    if (mode === 'text') {
      bodyHost.hidden = true;
      textHost.hidden = false;
      textHost.textContent = mail.text || '（没有纯文本正文）';
    } else {
      textHost.hidden = true;
      bodyHost.hidden = false;
      if (!htmlMounted) {
        const mounted = mountShadow(bodyHost, mail.html || '<p>（没有富文本正文）</p>', {
          baseDir: dirname(info.path),
          css: `.fl-shadow-body { padding: 2px 0 4px; font-size: 13px; line-height: 1.8; color: #2c3228; } .fl-shadow-body img { max-width: 100%; height: auto; }`,
        });
        blocked = mounted.blockedRemote;
        htmlMounted = true;
        if (blocked) {
          const note = document.createElement('div');
          note.className = 'email-remote-controls';
          note.innerHTML = `${icon('warning')}<span>为保护隐私，已拦截 ${blocked} 个远程图片。${mail.text ? '你可以切换到纯文本阅读。' : ''}</span>`;
          stage.querySelector('.email-body')?.prepend(note);
        }
      }
    }
  };
  if (mail.html) switchTo('html');
  else switchTo('text');
  stage.querySelectorAll('[data-mail]').forEach((button) => {
    button.addEventListener('click', () => switchTo(button.dataset.mail));
  });
  stage.querySelector('[data-mail-download]')?.addEventListener('click', () => { window.location.href = ctx.downloadUrl(info.path); });
  return () => {
    if (bodyHost.shadowRoot) bodyHost.shadowRoot.innerHTML = '';
  };
}

/* ================================================================
   Font
   ================================================================ */

export async function renderFont(stage, info, ctx) {
  const meta = info.details?.font || {};
  const family = `FileLensPreview_${uniqueId('f').replace(/[^a-z0-9]/gi, '')}`;
  let face;
  try {
    if (!window.FontFace) throw new Error('浏览器不支持字体预览');
    face = new FontFace(family, `url("${rawUrl(info.path)}")`);
    await face.load();
    document.fonts.add(face);
  } catch (error) {
    throw new Error(`无法加载字体：${error.message || error}`);
  }
  const glyphChars = Array.from('AaBbCcDdEeFfGgHhIiJjKkLlMmNnOoPpQqRrSsTtUuVvWwXxYyZz0123456789永天地玄黄宇宙洪荒日月盈昃辰宿列张，。！？、；：“”（）【】');
  const defaultText = '天地玄黄，宇宙洪荒。日月盈昃，辰宿列张。';
  stage.innerHTML = `
    <div class="font-viewer">
      <div class="font-toolbar">
        <span class="tb-title">${icon('font')}${escapeHtml(meta.family || info.name)}</span>
        <span class="tb-note">${meta.glyphs ? `${meta.glyphs.toLocaleString('zh-CN')} 个字形` : '字体样张'}</span>
        <span class="tb-spacer"></span>
        <label class="font-size-control">字号 <input type="range" min="32" max="180" value="88" data-font-size></label>
        <button class="tb-btn" data-font-download>${icon('download')}下载字体</button>
      </div>
      <div class="font-scroll">
        <div class="font-paper" data-font-paper style="--font-preview-size:88px;font-family:'${family}',var(--font-ui)">
          <div class="font-head">
            <div>
              <h2 class="font-family" style="font-family:'${family}',var(--font-ui)">${escapeHtml(meta.fullName || meta.family || info.name.replace(/\.[^.]+$/, ''))}</h2>
              <div class="font-sub">${escapeHtml([meta.subfamily, meta.postscriptName, meta.version].filter(Boolean).join(' · ') || '字体样张')}</div>
            </div>
            <div class="font-meta">
              ${meta.glyphs ? `<span>${Number(meta.glyphs).toLocaleString('zh-CN')} Glyphs</span>` : ''}
              ${meta.unitsPerEm ? `<span>${meta.unitsPerEm} UPM</span>` : ''}
              ${meta.weightClass ? `<span>Weight ${meta.weightClass}</span>` : ''}
              ${meta.fonts > 1 ? `<span>${meta.fonts} Faces</span>` : ''}
            </div>
          </div>
          <div class="font-specimen">
            <input class="font-sample-input" data-font-sample value="${escapeHtml(defaultText)}" aria-label="自定义样张文字" style="font-family:'${family}',var(--font-ui)">
            <div class="font-big" data-font-big>永</div>
            <div class="font-latin">Aa Bb Cc Dd Ee Ff Gg Hh Ii Jj Kk Ll Mm Nn Oo Pp Qq Rr Ss Tt Uu Vv Ww Xx Yy Zz</div>
            <div class="font-sizes">
              <div class="font-size-row"><span class="font-size-tag">72</span><p style="font-size:52px">${escapeHtml(defaultText)}</p></div>
              <div class="font-size-row"><span class="font-size-tag">36</span><p style="font-size:26px">设计不是装饰，而是让信息被看懂。</p></div>
              <div class="font-size-row"><span class="font-size-tag">18</span><p style="font-size:16px">The quick brown fox jumps over the lazy dog. 0123456789</p></div>
              <div class="font-size-row"><span class="font-size-tag">12</span><p style="font-size:12px">字体样张 · 正文预览 · ABCDEFGHIJKLMNOPQRSTUVWXYZ · abcdefghijklmnopqrstuvwxyz</p></div>
            </div>
          </div>
          <div class="font-glyphset">
            <h4>GLYPH SET</h4>
            <div class="glyph-grid">
              ${glyphChars.map((char) => `<div class="glyph-cell" title="U+${char.codePointAt(0).toString(16).toUpperCase().padStart(4, '0')}">${escapeHtml(char)}<small>${char.codePointAt(0).toString(16).toUpperCase()}</small></div>`).join('')}
            </div>
          </div>
        </div>
      </div>
    </div>`;
  const paper = stage.querySelector('[data-font-paper]');
  const sample = stage.querySelector('[data-font-sample]');
  const big = stage.querySelector('[data-font-big]');
  const size = stage.querySelector('[data-font-size]');
  sample.addEventListener('input', () => {
    big.textContent = sample.value.slice(0, 24) || '永';
  });
  size.addEventListener('input', () => {
    paper.style.setProperty('--font-preview-size', `${size.value}px`);
  });
  stage.querySelector('[data-font-download]')?.addEventListener('click', () => { window.location.href = ctx.downloadUrl(info.path); });
  return () => {
    try { document.fonts.delete(face); } catch (error) { /* ignore */ }
  };
}

/* ================================================================
   SQLite
   ================================================================ */

export async function renderSqlite(stage, info, ctx) {
  const first = await listDatabase(info.path);
  let data = first;
  const draw = () => {
    const tables = data.tables || [];
    const rows = data.rows || [];
    const columns = data.columns || [];
    stage.innerHTML = `
      <div class="sqlite-viewer">
        <div class="sqlite-toolbar">
          <span class="tb-title">${icon('database')}${escapeHtml(info.name)}</span>
          <span class="tb-note">${tables.length} 个表 / 视图</span>
          <span class="tb-spacer"></span>
          <span class="tb-note">${data.rowCount ? `${Number(data.rowCount).toLocaleString('zh-CN')} 行` : '只读'}</span>
        </div>
        <div class="sqlite-body">
          <div class="sqlite-tabs" data-sqlite-tabs>
            ${tables.map((table) => `<button class="sqlite-tab ${table.name === data.selected ? 'is-active' : ''}" data-sqlite-table="${escapeHtml(table.name)}">${escapeHtml(table.name)}</button>`).join('')}
          </div>
          ${data.schema ? `<div class="sqlite-schema" title="${escapeHtml(data.schema)}">${escapeHtml(data.schema.replace(/\s+/g, ' ').slice(0, 220))}</div>` : ''}
          <div class="data-table-scroll">
            ${columns.length ? `<table class="data-table"><thead><tr>${columns.map((column) => `<th>${escapeHtml(column)}</th>`).join('')}</tr></thead><tbody>
              ${rows.map((row) => `<tr>${row.map((value) => {
                if (value === null) return '<td class="null-cell">NULL</td>';
                if (typeof value === 'number') return `<td class="num-cell">${escapeHtml(String(value))}</td>`;
                return `<td>${escapeHtml(String(value))}</td>`;
              }).join('')}</tr>`).join('')}
            </tbody></table>` : '<div class="sqlite-empty">这个数据库还没有可显示的表。</div>'}
          </div>
        </div>
      </div>`;
    stage.querySelectorAll('[data-sqlite-table]').forEach((tab) => {
      tab.addEventListener('click', async () => {
        if (tab.dataset.sqliteTable === data.selected) return;
        try {
          data = await listDatabase(info.path, tab.dataset.sqliteTable);
          draw();
        } catch (error) {
          ctx.toast(error.message || '无法读取数据表', 'error');
        }
      });
    });
  };
  draw();
  return () => {};
}

/* ================================================================
   Binary / hex
   ================================================================ */

export async function renderBinary(stage, info, ctx) {
  const limit = 65536;
  const response = await fetch(rawUrl(info.path), {
    signal: ctx.signal,
    headers: { Range: `bytes=0-${limit - 1}` },
  });
  if (!response.ok && response.status !== 206) throw new Error('无法读取文件内容');
  const buffer = await response.arrayBuffer();
  const bytes = new Uint8Array(buffer);
  const rows = [];
  for (let offset = 0; offset < bytes.length; offset += 16) {
    const slice = bytes.slice(offset, offset + 16);
    const hex = [...slice].map((byte, index) => `<span class="${byte === 0 ? 'hex-byte-zero' : ''}">${byte.toString(16).padStart(2, '0')}</span>`).join('');
    const ascii = [...slice].map((byte) => byte >= 32 && byte < 127 ? escapeHtml(String.fromCharCode(byte)) : '<span class="dim">·</span>').join('');
    rows.push(`<tr><td class="hex-offset">${offset.toString(16).padStart(8, '0').toUpperCase()}</td><td class="hex-bytes">${hex}</td><td class="hex-ascii">${ascii}</td></tr>`);
  }
  stage.innerHTML = `
    <div class="binary-viewer">
      <div class="binary-toolbar">
        <span class="tb-title">${icon('binary')}${escapeHtml(info.name)}</span>
        <span class="tb-spacer"></span>
        <span>显示前 ${formatBytes(Math.min(limit, info.size))} / ${formatBytes(info.size)}</span>
        <button class="tb-btn" data-bin-download>${icon('download')}下载原文件</button>
      </div>
      <div class="hex-scroll">
        ${info.size > bytes.length ? `<div class="binary-note">这是二进制内容，仅加载文件头部 ${formatBytes(bytes.length)} 用于安全预览。Hex 视图不会执行文件中的任何内容。</div>` : ''}
        <table class="hex-table">
          <thead><tr><th>OFFSET</th><th>00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F</th><th>ASCII</th></tr></thead>
          <tbody>${rows.join('')}</tbody>
        </table>
      </div>
    </div>`;
  stage.querySelector('[data-bin-download]')?.addEventListener('click', () => { window.location.href = ctx.downloadUrl(info.path); });
  return () => {};
}

/* ================================================================
   Legacy binary Office text extraction
   ================================================================ */

export async function renderLegacy(stage, info, ctx) {
  const data = await legacyText(info.path);
  stage.innerHTML = `
    <div class="legacy-viewer">
      <div class="legacy-toolbar">
        <span class="tb-title">${icon('doc')}${escapeHtml(info.name)}</span>
        <span class="tb-note">旧版二进制格式 · 文本提取</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-legacy-external>${icon('external')}用默认应用打开</button>
        <button class="tb-btn" data-legacy-download>${icon('download')}下载</button>
      </div>
      <div class="legacy-scroll">
        <div class="legacy-notice">这是旧版二进制文档，FileLens 无法在不破坏版式的前提下完整还原它。下面是提取到的可读文本片段；要查看原貌，请使用默认应用打开。</div>
        <div class="legacy-paper">${escapeHtml(data.content || '没有可读取的文本。')}</div>
      </div>
    </div>`;
  stage.querySelector('[data-legacy-external]')?.addEventListener('click', async () => {
    try { await openExternal(info.path); } catch (error) { ctx.toast(error.message || '无法打开', 'error'); }
  });
  stage.querySelector('[data-legacy-download]')?.addEventListener('click', () => { window.location.href = ctx.downloadUrl(info.path); });
  return () => {};
}
