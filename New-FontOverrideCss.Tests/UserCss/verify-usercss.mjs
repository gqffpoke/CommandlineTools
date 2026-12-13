// 任意実行。通常のテストやPublishからは呼び出さない。
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, readFileSync, writeFileSync, existsSync } from 'node:fs';
import { resolve } from 'node:path';
import vm from 'node:vm';

const version = 'v2.4.19';
const releases = {
  firefox: ['firefox', '991855a07c90cebb9b335c0b62942c3b85b33a4ef04e00a6ac9c93ce2719cbf4'],
  chromium: ['chrome-mv3', '5fa0e9ea2e499f8afb5da279d4be4c4bf0d6c4d484d8b3be3c7b4ff3341c534b'],
};
const cache = resolve(import.meta.dirname, '../obj/usercss', version);
const sample = resolve(import.meta.dirname, '../../New-FontOverrideCss/output.example');
const source = readFileSync(sample + '.user.css', 'utf8');

// vm はブラウザの Worker API を模倣するために使用。実行前に配布物のハッシュを照合する。
async function worker(browser) {
  const [platform, digest] = releases[browser];
  const file = resolve(cache, browser + '.zip');
  mkdirSync(cache, { recursive: true });
  let bytes;
  if (existsSync(file)) {
    bytes = readFileSync(file);
  } else {
    const zip = 'stylus-' + platform + '-' + version + (browser === 'firefox' ? '' : '-id') + '.zip';
    const response = await fetch('https://github.com/openstyles/stylus/releases/download/' + version + '/' + zip);
    assert(response.ok, 'Download failed: ' + response.status);
    bytes = Buffer.from(await response.arrayBuffer());
  }
  assert.equal(createHash('sha256').update(bytes).digest('hex'), digest, 'SHA-256 mismatch: ' + file);
  if (!existsSync(file)) writeFileSync(file, bytes, { flag: 'wx' });

  const ctx = vm.createContext({
    console, location: { pathname: '/js/worker.js' }, navigator: {}, performance,
    setTimeout: () => 0, clearTimeout, close() {}, URL, TextDecoder, TextEncoder,
  });
  ctx.self = ctx;
  ctx.importScripts = name => {
    assert(['worker.js', 'less.js', 'parserlib.js'].includes(name), name);
    const script = execFileSync('tar.exe', ['-xOf', '-', 'js/' + name],
      { input: bytes, encoding: 'utf8', maxBuffer: 8 * 1024 * 1024, windowsHide: true });
    vm.runInContext(script, ctx, { filename: name });
  };
  ctx.importScripts('worker.js');
  return (...args) => new Promise((ok, fail) => {
    const port = { postMessage: ({ err, res }) => err ? fail(err[0]) : ok(structuredClone(res)) };
    ctx.onmessage({ ports: [port], data: { id: 1, args } });
  });
}

// 出力対象のCSS文法だけを受理し、文字列内の空白、候補順、ルール順は保持する。
function parse(css) {
  const token = /(?:\s+|\/\*[^]*?\*\/)*("(?:\\[^\r\n]|[^"\\])*"|[@\w-]+|[{}:;,()])/y;
  let pos = 0;
  function take(expected) {
    token.lastIndex = pos;
    const match = token.exec(css);
    if (!match) throw Error('Unexpected CSS: ' + css.slice(pos, pos + 80));
    pos = token.lastIndex;
    if (expected) assert.equal(match[1], expected);
    return match[1];
  }
  function quoted() {
    const value = take();
    assert(value.startsWith('"'));
    return value.slice(1, -1).replace(/\\(?:([0-9a-f]{1,6})\s?|(.))/gi,
      (_, hex, char) => hex ? String.fromCodePoint(parseInt(hex, 16)) : char);
  }
  const rows = [];
  css = css.trim();
  while (pos < css.length) {
    take('@font-face'); take('{'); take('font-family'); take(':');
    const family = quoted();
    take(';'); take('src'); take(':');
    const sources = [];
    do {
      take('local'); take('('); sources.push(quoted()); take(')');
    } while (takeDelimiter() === ',');
    take('font-weight'); take(':');
    let weight = take();
    const end = take();
    if (end !== ';') { weight += ' ' + end; take(';'); }
    take('font-style'); take(':');
    const style = take();
    const last = take();
    if (last === ';') take('}');
    else assert.equal(last, '}');
    rows.push([family, weight, style, ...sources]);
  }
  return rows;

  function takeDelimiter() {
    const separator = take();
    assert(separator === ',' || separator === ';');
    return separator;
  }
}

// 既定値は通常CSSから、追加候補はサンプル固有の独立した期待値から組み立てる。
const normal = parse(readFileSync(sample + '.css', 'utf8'));
const alternatives = {
  font_gen_interface_jp: ['Thin', 'ExtraLight', 'Light', 'Regular', 'Medium', 'SemiBold', 'Bold', 'ExtraBold']
    .map((name, i) => [i === 7 ? '800 900' : String(100 * (i + 1)), 'normal', 'GenInterfaceJP-' + name]),
  font_noto_sans_jp: ['Thin', 'Light', 'DemiLight', '', 'Medium', 'Bold', 'Black']
    .map((name, i) => [['100', '200', '300', '400', '500 600', '700', '800 900'][i],
      'normal', 'Noto-Sans-JP' + (name && '-' + name)]),
  font_noto_serif_jp: ['ExtraLight', 'Light', '', 'Medium', 'SemiBold', 'Bold', 'Black']
    .map((name, i) => [['100 200', '300', '400', '500', '600', '700', '800 900'][i],
      'normal', 'Noto-Serif-JP' + (name && '-' + name)]),
  font_cascadia_mono: [['400', 'normal', 'CascadiaMonoRoman'], ['700', 'normal', 'CascadiaMonoRoman-Bold']],
};
const groups = [
  ['group_japanese_sans', 'MS PGothic', 'font_ud_shin_go_nt', 'font_gen_interface_jp', 'font_noto_sans_jp'],
  ['group_latin_sans', 'Arial', 'font_inter'],
  ['group_japanese_serif', 'MS P明朝', 'font_ud_reimin', 'font_noto_serif_jp'],
  ['group_latin_serif', 'Times', 'font_garamond'],
  ['group_monospace', 'MS Gothic', 'font_udev_gothic_nf', 'font_cascadia_mono'],
];
const starts = groups.map(([, first]) => normal.findIndex(([family]) => family === first));
assert.equal(starts[0], 0);
const cases = groups.map(([key, , target, ...extra], i) => {
  const rows = normal.slice(starts[i], starts[i + 1]);
  assert(rows.length, key);
  const names = [...new Set(rows.map(row => row[0]))];
  const options = new Map([[target, rows]]);
  for (const id of extra) {
    options.set(id, names.flatMap(name => alternatives[id].map(face => [name, ...face])));
  }
  options.set('off', []);
  return options;
});

function combinations(options) {
  if (options.reduce((n, map) => n * map.size, 1) <= 256) {
    return options.reduce((acc, map) => acc.flatMap(prefix =>
      [...map.keys()].map(id => [...prefix, id])), [[]]);
  }
  const defaults = options.map(map => map.keys().next().value);
  return [defaults, defaults.map(() => 'off'), ...options.flatMap((map, i) =>
    [...map.keys()].slice(1).map(id => defaults.with(i, id)))];
}

const combos = combinations(cases);
for (const browser of Object.keys(releases)) {
  const call = await worker(browser);
  const { metadata, errors } = await call('metaParse', source);
  assert.deepEqual(errors, []);
  assert.equal(metadata.preprocessor, 'less');
  assert.deepEqual(Object.keys(metadata.vars), groups.map(g => g[0]));
  groups.forEach(([key, , target], i) => {
    const variable = metadata.vars[key];
    assert.equal(variable.default, target);
    assert.deepEqual(variable.options.map(o => o.name), [...cases[i].keys()]);
    assert.equal(variable.options.at(-1).label, 'Disabled');
  });
  for (const combo of combos) {
    const vars = structuredClone(metadata.vars);
    const expected = combo.flatMap((id, i) => {
      const variable = vars[groups[i][0]];
      if (id !== variable.default) variable.value = id;
      return cases[i].get(id);
    });
    const [sections] = await call('compileUsercss', source, 'less', vars, 1, true);
    const css = sections.map(s => s.code).join('\n');
    if (expected.length) {
      assert.deepEqual(parse(css), expected, browser + ': ' + combo.join(', '));
    } else {
      assert.equal(css.replace(/\s/g, ''), '@medianotall{:root{color:inherit;}}');
    }
  }
  console.log(browser + ': ' + combos.length + ' combinations passed');
}
