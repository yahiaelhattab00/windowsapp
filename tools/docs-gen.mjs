#!/usr/bin/env node
/* Writes docs/handbook/REFERENCE.md from the code itself, so it is never out of date.
   Run: node tools/docs-gen.mjs   (GitHub Actions runs it after every push to main: .github/workflows/docs.yml)
   No dependencies. Reads only; writes only docs/handbook/REFERENCE.md. */
import fs from 'node:fs';
import path from 'node:path';
import { execSync } from 'node:child_process';

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname), '..');
const rd = (p) => { try { return fs.readFileSync(path.join(root, p), 'utf8'); } catch { return ''; } };
const ls = (d) => { try { return fs.readdirSync(path.join(root, d)).sort(); } catch { return []; } };
const git = (c) => { try { return execSync('git ' + c, { cwd: root, encoding: 'utf8' }).trim(); } catch { return ''; } };
const cell = (s) => String(s || '').replace(/\|/g, '\\|').replace(/\s+/g, ' ').trim();
const tag = (x, t) => (x.match(new RegExp('<' + t + '>([^<]*)</' + t + '>')) || [])[1] || '';

/* what a file is: first /// <summary> (C#), first # comment block (py/ps1/cmd), or first /* *\/ block */
function blurb(file) {
  const t = rd(file);
  let s = '';
  const m = t.match(/\/\/\/\s*<summary>([\s\S]*?)<\/summary>/);
  if (m) s = m[1].replace(/^\s*\/\/\/\s?/gm, ' ');
  else if (/\.(py|ps1)$/.test(file)) {
    const b = t.replace(/^#!.*\n/, '');
    const doc = b.match(/^\s*(?:\"\"\"|''')([\s\S]*?)(?:\"\"\"|''')/);
    s = doc ? doc[1] : (b.match(/^((?:\s*#.*\n)+)/) || [, ''])[1].replace(/^\s*#\s?/gm, ' ');
  }
  else if (/\.cmd$/.test(file)) s = (t.match(/^(?:@echo off\s*\n)?((?:\s*(?:rem|::).*\n)+)/im) || [, ''])[1].replace(/^\s*(rem|::)\s?/gim, ' ');
  else s = (t.match(/\/\*+\s*([\s\S]*?)\*\//) || [, ''])[1];
  s = cell(s.replace(/<[^>]+>/g, ''));
  return s.length > 220 ? s.slice(0, 217) + '...' : s;
}

const out = [];
const P = (...l) => out.push(...l);
P('# Reference (generated)', '',
  '> Made by `tools/docs-gen.mjs` from the code on every push to `main`. Do not edit by hand: change the code or the',
  '> generator. The how-to guide is [HANDBOOK.md](HANDBOOK.md).', '',
  `Commit: \`${git('rev-parse --short HEAD')}\` · ${git('log -1 --format=%cd --date=short')}`, '');

/* apps: one per .csproj, matched to the workflow that builds it */
const seenApp = new Set();
const wfs = ls('.github/workflows').map((f) => ({ f, t: rd('.github/workflows/' + f) }));
P('## Apps and current versions', '', '| App | Folder | Version | Release tag | Download | Built by | What\'s new (first line) |', '|---|---|---|---|---|---|---|');
for (const d of ls('.').filter((d) => fs.existsSync(path.join(root, d)) && fs.statSync(path.join(root, d)).isDirectory())) {
  const proj = ls(d).find((f) => f.endsWith('.csproj'));
  if (!proj) continue;
  const x = rd(d + '/' + proj);
  const wf = wfs.find((w) => w.t.includes(d + '/' + proj));
  const tg = wf ? ((wf.t.match(/tag_name:\s*([\w-]*?)v\$\{\{/) || [, ''])[1] + 'v') : '';
  const zip = wf ? (wf.t.match(/files:\s*\|?\s*\n?\s*(\S+\.zip)\b/) || [, ''])[1] : '';
  const wfName = wf && (wf.t.match(/^name:\s*(.*?)\s*-\s*build/im) || [, ''])[1];
  const name = wfName && !seenApp.has(wfName) ? wfName : (tag(x, 'AssemblyName') || d) + (wfName ? ' (part of ' + wfName + ')' : '');
  if (wfName) seenApp.add(wfName);
  const wn = rd(d + '/whatsnew.txt').split('\n').map((l) => l.trim()).find(Boolean) || '';
  P(`| ${cell(name)} | \`${d}/\` | ${tag(x, 'Version')} | ${tg ? '`' + tg + '…`' : '(bundled)'} | ${zip ? '`' + zip + '`' : ''} | ${wf ? '`' + wf.f + '`' : ''} | ${cell(wn).slice(0, 120)} |`);
}
P('');

/* build checks the release workflows run */
P('## Checks run before each release (GitHub Actions)', '');
for (const w of wfs) {
  P(`### \`${w.f}\`: ${(w.t.match(/^name:\s*(.*)$/m) || [, ''])[1]}`, '');
  const on = (w.t.match(/branches:\s*\[([^\]]*)\]/) || [, ''])[1];
  if (on) P(`Runs on pushes to: ${on}`, '');
  P(...[...w.t.matchAll(/^\s*- name:\s*(.*)$/gm)].map((m) => '- ' + m[1]));
  P('');
}

/* command-line switches */
const prog = rd('XRay/Program.cs');
const sw = [...prog.matchAll(/\/\/\s*build check:\s*ElhattabXRay\.exe\s+(--[\w-]+)[^(]*\(([^)]*)\)/g)];
if (sw.length) { P('## Elhattab X-Ray self-tests (`ElhattabXRay.exe <switch> <folder>`, exit code 0 = passed)', '', '| Switch | Checks |', '|---|---|'); for (const m of sw) P(`| \`${m[1]}\` | ${cell(m[2])} |`); P(''); }

/* files */
for (const d of ['XRay', 'XRay/trainer', 'XRaySensor', 'KPHelper', 'ClinicBrowser', 'Montage', 'BeforeAfter', 'install']) {
  const files = ls(d).filter((f) => /\.(cs|py|ps1|cmd|gs)$/.test(f));
  if (!files.length) continue;
  P(`## \`${d}/\``, '', '| File | What it is |', '|---|---|');
  for (const f of files) P(`| \`${f}\`${/^Hataba/.test(f) ? ' (Hataba)' : ''} | ${blurb(d + '/' + f)} |`);
  P('');
}

P('## Last 15 commits', '');
P(...git('log -15 "--format=- %ad %s" --date=short').split('\n').filter(Boolean).map((l) => l.replace(/\s*\[skip ci\]/, '')));
P('');

const file = path.join(root, 'docs/handbook/REFERENCE.md');
fs.mkdirSync(path.dirname(file), { recursive: true });
const text = out.join('\n');
const old = fs.existsSync(file) ? fs.readFileSync(file, 'utf8') : '';
if (old !== text) { fs.writeFileSync(file, text); console.log('REFERENCE.md updated'); }
else console.log('REFERENCE.md already up to date');
