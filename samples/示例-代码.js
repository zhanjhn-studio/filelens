// FileLens sample: a tiny, dependency-free preview router.
const VIEWERS = {
  image: /\.(png|jpe?g|webp|heic|tiff?|psd)$/i,
  document: /\.(docx?|odt|rtf)$/i,
  spreadsheet: /\.(xlsx?|ods|csv)$/i,
};

export function chooseViewer(name) {
  for (const [mode, pattern] of Object.entries(VIEWERS)) {
    if (pattern.test(name)) return mode;
  }
  return 'binary';
}

export function humanSize(bytes) {
  const units = ['B', 'KB', 'MB', 'GB'];
  let n = Number(bytes);
  let i = 0;
  while (n >= 1024 && i < units.length - 1) { n /= 1024; i += 1; }
  return `${n.toFixed(i ? 1 : 0)} ${units[i]}`;
}
