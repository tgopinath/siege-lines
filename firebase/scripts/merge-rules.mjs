// Firestore rules in gopinath-apps are shared by several apps. This reads the LIVE rules
// (read-only), replaces only the SIEGE LINES block (or inserts it before the catch-all),
// and writes firebase/firestore.rules for testing/deploying. Neither that file nor the
// live backup is committed. Reading needs the Firebase CLI signed in; a temporary
// .firebaserc pointing at gopinath-apps is created and deleted again.
import { existsSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { spawn } from 'node:child_process';

const BEGIN = '    // ── SIEGE LINES (begin)';
const END = '    // ── SIEGE LINES (end)';
const here = new URL('..', import.meta.url).pathname;
const rc = new URL('../.firebaserc', import.meta.url);
const block = readFileSync(new URL('../sl.rules', import.meta.url), 'utf8').trimEnd();

async function withFirebaseMcp(fn) {
  const p = spawn('npx', ['firebase-tools', 'mcp'], { stdio: ['pipe', 'pipe', 'inherit'], cwd: here });
  let buf = '';
  let id = 0;
  const pending = new Map();
  p.stdout.on('data', (d) => {
    buf += d;
    let i;
    while ((i = buf.indexOf('\n')) >= 0) {
      const line = buf.slice(0, i);
      buf = buf.slice(i + 1);
      if (!line.trim()) continue;
      const msg = JSON.parse(line);
      const cb = pending.get(msg.id);
      if (cb) { pending.delete(msg.id); cb(msg); }
    }
  });
  const request = (method, params) => new Promise((resolve) => {
    const myId = ++id;
    pending.set(myId, resolve);
    p.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: myId, method, params }) + '\n');
  });
  await request('initialize', { protocolVersion: '2024-11-05', capabilities: {}, clientInfo: { name: 'sl-scripts', version: '1' } });
  p.stdin.write(JSON.stringify({ jsonrpc: '2.0', method: 'notifications/initialized' }) + '\n');
  const call = async (name, args = {}) => {
    const msg = await request('tools/call', { name, arguments: args });
    if (msg.error) throw new Error(JSON.stringify(msg.error));
    const text = (msg.result?.content ?? []).map((c) => c.text).join('\n');
    if (msg.result?.isError) throw new Error(text);
    return text;
  };
  try { return await fn(call); } finally { p.kill(); }
}

const hadRc = existsSync(rc);
if (!hadRc) writeFileSync(rc, JSON.stringify({ projects: { default: 'gopinath-apps' } }, null, 2));
let live;
try {
  live = await withFirebaseMcp((call) => call('firebase_get_security_rules', { type: 'firestore' }));
} finally {
  if (!hadRc) rmSync(rc, { force: true });
}
if (!live.includes('service cloud.firestore')) throw new Error('Could not read live rules:\n' + live);

let merged;
if (live.includes(BEGIN)) {
  const a = live.indexOf(BEGIN);
  const b = live.indexOf(END) + END.length;
  merged = live.slice(0, a) + block + live.slice(b);
} else {
  const anchor = live.indexOf('    match /{document=**}');
  if (anchor < 0) throw new Error('No catch-all anchor found in live rules');
  merged = live.slice(0, anchor) + block + '\n\n' + live.slice(anchor);
}
// every other app's block must be byte-for-byte unchanged
const strip = (s) => (s.includes(BEGIN) ? s.slice(0, s.indexOf(BEGIN)) + s.slice(s.indexOf(END) + END.length) : s).replace(/\s+/g, ' ');
if (strip(merged) !== strip(live)) throw new Error('Merge changed rules outside the SIEGE LINES block');
writeFileSync(new URL('../firestore.rules', import.meta.url), merged);
writeFileSync(new URL('../firestore.live-backup.rules', import.meta.url), live);
console.log('Wrote firebase/firestore.rules (live backup in firebase/firestore.live-backup.rules; neither is committed)');
