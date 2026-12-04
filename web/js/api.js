const tokenMeta = document.querySelector('meta[name="filelens-token"]');
export const TOKEN = tokenMeta ? tokenMeta.getAttribute('content') || '' : '';
export const VERSION = document.querySelector('meta[name="filelens-version"]')?.getAttribute('content') || '1.0.0';

export class ApiError extends Error {
  constructor(message, status = 0, detail = '') {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.detail = detail;
  }
}

function withToken(params) {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params || {})) {
    if (value === undefined || value === null || value === '') continue;
    search.set(key, String(value));
  }
  if (TOKEN) search.set('t', TOKEN);
  return search;
}

export function apiUrl(endpoint, params = {}) {
  const search = withToken(params);
  return `${endpoint}?${search.toString()}`;
}

export async function apiGet(endpoint, params = {}, { signal } = {}) {
  let response;
  try {
    response = await fetch(apiUrl(endpoint, params), {
      signal,
      headers: { 'X-FileLens-Token': TOKEN },
      cache: 'no-store',
    });
  } catch (error) {
    if (error.name === 'AbortError') throw error;
    throw new ApiError('无法连接本地预览服务。', 0, String(error));
  }
  let payload = null;
  try {
    payload = await response.json();
  } catch (error) {
    /* not json */
  }
  if (!response.ok) {
    throw new ApiError(payload?.error || `请求失败 (${response.status})`, response.status, payload?.detail || '');
  }
  return payload;
}

export async function apiPost(endpoint, body = {}) {
  const response = await fetch(apiUrl(endpoint), {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'X-FileLens-Token': TOKEN,
    },
    body: JSON.stringify(body || {}),
  });
  let payload = null;
  try {
    payload = await response.json();
  } catch (error) {
    /* ignore */
  }
  if (!response.ok) {
    throw new ApiError(payload?.error || `请求失败 (${response.status})`, response.status, payload?.detail || '');
  }
  return payload;
}

export function rawUrl(path, { download = false, cacheKey = null } = {}) {
  const params = { path };
  if (cacheKey) params.v = cacheKey;
  return apiUrl(download ? '/api/download' : '/api/raw', params);
}

export function downloadUrl(path) {
  return rawUrl(path, { download: true });
}

export function thumbUrl(path, width = 420, cacheKey = null) {
  return apiUrl('/api/thumb', { path, w: width, ...(cacheKey ? { v: cacheKey } : {}) });
}

export function imageUrl(path, { max = 7000, frame = 0, cacheKey = null } = {}) {
  return apiUrl('/api/image', { path, max, frame, ...(cacheKey ? { v: cacheKey } : {}) });
}

export function coverUrl(path) {
  return apiUrl('/api/cover', { path });
}

export function emailAttachmentUrl(path, index) {
  return apiUrl('/api/email/attachment', { path, index });
}

export async function fetchTextFile(path, { signal } = {}) {
  return apiGet('/api/text', { path }, { signal });
}

export async function fetchInfo(path, { signal } = {}) {
  return apiGet('/api/info', { path }, { signal });
}

export async function fetchList(path, { hidden = false, signal } = {}) {
  return apiGet('/api/list', { path, hidden: hidden ? 1 : undefined }, { signal });
}

export async function searchFiles(path, query, { signal } = {}) {
  return apiGet('/api/search', { path, q: query }, { signal });
}

export async function fetchArrayBuffer(path, { signal } = {}) {
  const response = await fetch(rawUrl(path), { signal });
  if (!response.ok) {
    let detail = '';
    try {
      detail = (await response.json())?.error || '';
    } catch (error) {
      /* ignore */
    }
    throw new ApiError(detail || '无法读取文件内容。', response.status);
  }
  return response.arrayBuffer();
}

export async function fetchBlob(path, { signal } = {}) {
  const response = await fetch(rawUrl(path), { signal });
  if (!response.ok) throw new ApiError('无法读取文件内容。', response.status);
  return response.blob();
}

export function uploadFile(file, { batch = '', onProgress, signal } = {}) {
  return new Promise((resolve, reject) => {
    const params = { name: file.name || 'upload.bin' };
    if (batch) params.batch = batch;
    const xhr = new XMLHttpRequest();
    xhr.open('POST', apiUrl('/api/upload', params));
    xhr.setRequestHeader('X-FileLens-Token', TOKEN);
    xhr.responseType = 'json';
    xhr.upload.addEventListener('progress', (event) => {
      if (event.lengthComputable && onProgress) onProgress(event.loaded / event.total);
    });
    xhr.addEventListener('load', () => {
      const payload = xhr.response || {};
      if (xhr.status >= 200 && xhr.status < 300 && payload.ok) resolve(payload);
      else reject(new ApiError(payload.error || '上传失败。', xhr.status, payload.detail || ''));
    });
    xhr.addEventListener('error', () => reject(new ApiError('上传失败，请检查本地服务。', 0)));
    xhr.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')));
    if (signal) {
      signal.addEventListener('abort', () => xhr.abort(), { once: true });
    }
    xhr.send(file);
  });
}

export async function revealPath(path) {
  return apiPost('/api/reveal', { path });
}

export async function openExternal(path) {
  return apiPost('/api/open-external', { path });
}

export async function listDatabase(path, table = '') {
  return apiGet('/api/sqlite', { path, table });
}

export async function legacyText(path) {
  return apiGet('/api/legacy-text', { path });
}

export async function emailContent(path) {
  return apiGet('/api/email', { path });
}
