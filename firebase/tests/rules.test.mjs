// Emulator tests for the sl_ Firestore rules. Run with `npm run test:rules` in firebase/
// (starts the Firestore emulator; needs Java 11+). Each write below has the same shape as the
// batch the Unity client (Assets/Scripts/Online/OnlineService.cs) commits.
import { after, before, beforeEach, describe, it } from 'node:test';
import { readFileSync } from 'node:fs';
import { assertFails, assertSucceeds, initializeTestEnvironment } from '@firebase/rules-unit-testing';
import {
  collection, deleteDoc, doc, getDoc, getDocs, increment, limit, orderBy, query, serverTimestamp, setDoc, Timestamp, updateDoc, where, writeBatch,
} from 'firebase/firestore';

const RULES = process.env.SL_RULES ?? 'firestore.test.rules';
let env;

before(async () => {
  env = await initializeTestEnvironment({
    projectId: 'demo-siege-lines',
    firestore: { rules: readFileSync(new URL(`../${RULES}`, import.meta.url), 'utf8'), host: '127.0.0.1', port: 8180 },
  });
});
after(async () => { await env?.cleanup(); });
beforeEach(async () => { await env.clearFirestore(); });

// ── helpers mirroring the client ──
const expected = (a, d) => 1 / (1 + Math.pow(10, (d - a) / 400));
const delta = (a, d, stars) => {
  const x = 32 * (stars / 3 - expected(a, d));
  const r = Math.sign(x) * Math.round(Math.abs(x)); // C# MidpointRounding.AwayFromZero
  return Math.max(-32, Math.min(32, r));
};
const floor0 = (v) => (v < 0 ? 0 : v);
const STARTER = '3,0,62,1;0,-25,45,1;0,25,45,1;1,0,38,1;2,0,18,1';
const weekId = () => 'w' + Math.floor((Date.now() - 345600000) / 604800000);
const db = (uid) => env.authenticatedContext(uid).firestore();

async function seedPlayer(uid, over = {}) {
  await env.withSecurityRulesDisabled(async (ctx) => {
    const f = ctx.firestore();
    const p = { name: `Commander ${uid}`, trophies: 1000, best: 1000, tier: 40, clanId: '', lastAttack: '', lastDefense: '', createdAt: Timestamp.now(), updatedAt: Timestamp.fromMillis(Date.now() - 3600_000), ...over };
    await setDoc(doc(f, 'sl_players', uid), p);
    await setDoc(doc(f, 'sl_layouts', uid), { owner: uid, name: p.name, version: 1, code: STARTER, count: 5, points: 31, tier: p.tier, trophies: p.trophies, updatedAt: Timestamp.fromMillis(Date.now() - 3600_000) });
  });
}

function startAttack(f, me, opp, myTrophies = 1000, oppTrophies = 1000, version = 1, over = {}) {
  const id = `${me}_${opp}_${version}`;
  const loss = delta(myTrophies, oppTrophies, 0);
  const b = writeBatch(f);
  b.set(doc(f, 'sl_attacks', id), {
    attacker: me, attackerName: `Commander ${me}`, defender: opp, layoutVersion: version, layout: STARTER, defenderTier: 40, attackerTier: 40,
    attackerTrophies: myTrophies, defenderTrophies: oppTrophies, status: 'live', lossDelta: loss, atkDelta: loss, defDelta: -loss,
    stars: 0, destruction: 0, ticks: 0, hash: '', commands: '', applied: false, verified: false, createdAt: serverTimestamp(), ...over,
  });
  b.update(doc(f, 'sl_players', me), { trophies: floor0(myTrophies + loss), lastAttack: id, lastAttackAt: serverTimestamp(), updatedAt: serverTimestamp() });
  return { id, loss, commit: () => b.commit() };
}

function finishAttack(f, me, id, loss, current, stars, destruction, a = 1000, d = 1000, over = {}, playerOver = {}) {
  const dl = delta(a, d, stars);
  const target = floor0(current + dl - loss);
  const b = writeBatch(f);
  b.update(doc(f, 'sl_attacks', id), { status: 'done', stars, destruction, ticks: 2400, hash: '0123456789abcdef', commands: '30.0.7.20.0;90.1.8.10.0', atkDelta: dl, defDelta: -dl, finishedAt: serverTimestamp(), ...over });
  b.update(doc(f, 'sl_players', me), { trophies: target, best: Math.max(1000, target), lastAttack: id, updatedAt: serverTimestamp(), ...playerOver });
  return { dl, target, commit: () => b.commit() };
}

describe('profiles and layouts', () => {
  it('a player creates their own profile at 1000 trophies, not someone else\'s or a richer one', async () => {
    const p = { name: 'Commander 1234', trophies: 1000, best: 1000, tier: 12, clanId: '', lastAttack: '', lastDefense: '', createdAt: serverTimestamp(), updatedAt: serverTimestamp() };
    await assertSucceeds(setDoc(doc(db('alice'), 'sl_players', 'alice'), p));
    await assertFails(setDoc(doc(db('alice'), 'sl_players', 'bob'), p));
    await assertFails(setDoc(doc(db('carol'), 'sl_players', 'carol'), { ...p, trophies: 5000, best: 5000 }));
  });

  it('trophies cannot be edited directly', async () => {
    await seedPlayer('alice');
    await assertFails(updateDoc(doc(db('alice'), 'sl_players', 'alice'), { trophies: 1500, best: 1500, updatedAt: serverTimestamp() }));
    await assertSucceeds(updateDoc(doc(db('alice'), 'sl_players', 'alice'), { tier: 50, updatedAt: serverTimestamp() }));
    await assertFails(updateDoc(doc(db('alice'), 'sl_players', 'alice'), { tier: 10, updatedAt: serverTimestamp() }), 'tier never goes down');
  });

  it('layouts: owner only, size caps, versions go up by one', async () => {
    await seedPlayer('alice');
    const L = (over) => ({ owner: 'alice', name: 'Commander alice', version: 2, code: STARTER, count: 5, points: 31, tier: 40, trophies: 1000, updatedAt: serverTimestamp(), ...over });
    await assertFails(setDoc(doc(db('bob'), 'sl_layouts', 'alice'), L({ owner: 'bob' })), 'someone else');
    await assertFails(updateDoc(doc(db('alice'), 'sl_layouts', 'alice'), L({ points: 61 })), 'over budget');
    await assertFails(updateDoc(doc(db('alice'), 'sl_layouts', 'alice'), L({ count: 11 })), 'too many');
    await assertFails(updateDoc(doc(db('alice'), 'sl_layouts', 'alice'), L({ code: STARTER + ';0,1,1,1' })), 'count must match the code');
    await assertFails(updateDoc(doc(db('alice'), 'sl_layouts', 'alice'), L({ code: 'x'.repeat(201) })), 'length cap');
    await assertFails(updateDoc(doc(db('alice'), 'sl_layouts', 'alice'), L({ trophies: 400 })), 'trophies mirror the profile');
    await assertFails(updateDoc(doc(db('alice'), 'sl_layouts', 'alice'), L({ version: 5 })), 'skipping versions');
    await assertSucceeds(updateDoc(doc(db('alice'), 'sl_layouts', 'alice'), L({})));
    await assertFails(updateDoc(doc(db('alice'), 'sl_layouts', 'alice'), L({ version: 3 })), 'rate limit: 10 s between versions');
  });
});

describe('attacks', () => {
  it('start: one per attacker and layout version, loss paid up front', async () => {
    await seedPlayer('alice'); await seedPlayer('bob');
    const a = startAttack(db('alice'), 'alice', 'bob');
    await assertSucceeds(a.commit());
    const p = (await getDoc(doc(db('alice'), 'sl_players', 'alice'))).data();
    if (p.trophies !== 1000 + a.loss) throw new Error('loss not applied');
    // the same layout version again (even later) is refused: the id already exists
    await env.withSecurityRulesDisabled(async (ctx) => updateDoc(doc(ctx.firestore(), 'sl_players', 'alice'), { lastAttackAt: Timestamp.fromMillis(Date.now() - 60_000), lastAttack: 'x' }));
    await assertFails(startAttack(db('alice'), 'alice', 'bob', 1000 + a.loss).commit());
  });

  it('start: no attacking yourself, no fake Elo, no free trophies, no rapid-fire attacks', async () => {
    await seedPlayer('alice'); await seedPlayer('bob'); await seedPlayer('carol');
    await assertFails(startAttack(db('alice'), 'alice', 'alice').commit(), 'self');
    await assertFails(startAttack(db('alice'), 'alice', 'bob', 1000, 1000, 1, { lossDelta: -1, atkDelta: -1, defDelta: 1 }).commit(), 'Elo must match');
    await assertFails(startAttack(db('alice'), 'alice', 'bob', 1000, 1000, 2).commit(), 'layout version must be current');
    await assertFails(startAttack(db('alice'), 'alice', 'bob', 1000, 900).commit(), 'defender trophies from the layout');
    await assertSucceeds(startAttack(db('alice'), 'alice', 'bob').commit());
    await assertFails(startAttack(db('alice'), 'alice', 'carol', 984).commit(), 'a second attack within 20 s');
  });

  it('finish: once, consistent stars, Elo delta checked, trophies move by exactly the difference', async () => {
    await seedPlayer('alice'); await seedPlayer('bob');
    const a = startAttack(db('alice'), 'alice', 'bob');
    await a.commit();
    const cur = 1000 + a.loss;
    await assertFails(finishAttack(db('alice'), 'alice', a.id, a.loss, cur, 3, 40).commit(), '3 stars need 100%');
    await assertFails(finishAttack(db('alice'), 'alice', a.id, a.loss, cur, 2, 60, 1000, 1000, { atkDelta: 32, defDelta: -32 }).commit(), 'inflated delta');
    await assertFails(finishAttack(db('alice'), 'alice', a.id, a.loss, cur, 2, 60, 1000, 1000, {}, { trophies: 1200, best: 1200 }).commit(), 'trophies beyond the delta');
    await assertFails(finishAttack(db('bob'), 'bob', a.id, a.loss, 1000, 2, 60).commit(), 'only the attacker finishes');
    const f = finishAttack(db('alice'), 'alice', a.id, a.loss, cur, 2, 60);
    await assertSucceeds(f.commit());
    await assertFails(finishAttack(db('alice'), 'alice', a.id, f.dl, f.target, 3, 100).commit(), 'finishing twice');
  });

  it('finish: only within 15 minutes of the start', async () => {
    await seedPlayer('alice'); await seedPlayer('bob');
    const a = startAttack(db('alice'), 'alice', 'bob');
    await a.commit();
    await env.withSecurityRulesDisabled(async (ctx) => updateDoc(doc(ctx.firestore(), 'sl_attacks', a.id), { createdAt: Timestamp.fromMillis(Date.now() - 16 * 60_000) }));
    await assertFails(finishAttack(db('alice'), 'alice', a.id, a.loss, 1000 + a.loss, 1, 50).commit());
  });

  it('attacks are private to the two players; the defence log query works', async () => {
    await seedPlayer('alice'); await seedPlayer('bob'); await seedPlayer('carol');
    const a = startAttack(db('alice'), 'alice', 'bob');
    await a.commit();
    await assertSucceeds(getDoc(doc(db('bob'), 'sl_attacks', a.id)));
    await assertFails(getDoc(doc(db('carol'), 'sl_attacks', a.id)));
    await assertSucceeds(getDoc(doc(db('carol'), 'sl_attacks', 'nobody_nothing_1')), 'missing ids can be checked');
    await assertSucceeds(getDocs(query(collection(db('bob'), 'sl_attacks'), where('defender', '==', 'bob'))));
    await assertFails(getDocs(query(collection(db('carol'), 'sl_attacks'), where('defender', '==', 'bob'))));
  });

  it('defence: applied once by the defender, by exactly the posted delta (or 0 when disputed)', async () => {
    await seedPlayer('alice'); await seedPlayer('bob');
    const a = startAttack(db('alice'), 'alice', 'bob');
    await a.commit();
    const f = finishAttack(db('alice'), 'alice', a.id, a.loss, 1000 + a.loss, 2, 80);
    await f.commit();
    const apply = (uid, trophies, verified) => {
      const f = db(uid);
      const b = writeBatch(f);
      b.update(doc(f, 'sl_attacks', a.id), { applied: true, verified });
      b.update(doc(f, 'sl_players', uid), { trophies, best: Math.max(1000, trophies), lastDefense: a.id, updatedAt: serverTimestamp() });
      return b.commit();
    };
    await assertFails(apply('alice', 1000 - f.dl, true), 'not the defender');
    await assertFails(apply('bob', 1000 + 30, true), 'wrong amount');
    await assertFails(apply('bob', 1000 - f.dl + 1, false), 'disputed means no change');
    await assertSucceeds(apply('bob', floor0(1000 - f.dl), true));
    await assertFails(apply('bob', floor0(1000 - 2 * f.dl), true), 'applying twice');
  });

  it('defence: an attack abandoned for 15 minutes counts as the up-front loss', async () => {
    await seedPlayer('alice'); await seedPlayer('bob');
    const a = startAttack(db('alice'), 'alice', 'bob');
    await a.commit();
    const apply = (trophies) => {
      const f = db('bob');
      const b = writeBatch(f);
      b.update(doc(f, 'sl_attacks', a.id), { applied: true, verified: false });
      b.update(doc(f, 'sl_players', 'bob'), { trophies, best: Math.max(1000, trophies), lastDefense: a.id, updatedAt: serverTimestamp() });
      return b.commit();
    };
    await assertFails(apply(1000 - a.loss), 'not stale yet');
    await env.withSecurityRulesDisabled(async (ctx) => updateDoc(doc(ctx.firestore(), 'sl_attacks', a.id), { createdAt: Timestamp.fromMillis(Date.now() - 20 * 60_000) }));
    await assertSucceeds(apply(1000 - a.loss));
  });
});

describe('clans', () => {
  async function createClan(uid, id = 'ABCDEFGH23', open = true, code = 'XYZ234') {
    const f = db(uid);
    const b = writeBatch(f);
    b.set(doc(f, 'sl_clans', id), { name: 'Iron Wall', open, leader: uid, memberCount: 1, trophies: 1000, createdAt: serverTimestamp() });
    b.set(doc(f, 'sl_clans', id, 'members', uid), { name: `Commander ${uid}`, role: 'leader', best: 1000, code: '', joinedAt: serverTimestamp() });
    b.update(doc(f, 'sl_players', uid), { clanId: id, updatedAt: serverTimestamp() });
    if (!open) b.set(doc(f, 'sl_clan_codes', code), { clanId: id, by: uid });
    return b.commit();
  }
  function join(uid, id = 'ABCDEFGH23', code = '', best = 1000, over = {}) {
    const f = db(uid);
    const b = writeBatch(f);
    b.set(doc(f, 'sl_clans', id, 'members', uid), { name: `Commander ${uid}`, role: 'member', best, code, joinedAt: serverTimestamp(), ...over });
    b.update(doc(f, 'sl_clans', id), { memberCount: increment(1), trophies: increment(best) });
    b.update(doc(f, 'sl_players', uid), { clanId: id, updatedAt: serverTimestamp() });
    return b.commit();
  }
  function leave(uid, who, best = 1000, id = 'ABCDEFGH23', self = true) {
    const f = db(uid);
    const b = writeBatch(f);
    b.delete(doc(f, 'sl_clans', id, 'members', who));
    b.update(doc(f, 'sl_clans', id), { memberCount: increment(-1), trophies: increment(-best), lastLeft: who });
    if (self) b.update(doc(f, 'sl_players', uid), { clanId: '', updatedAt: serverTimestamp() });
    return b.commit();
  }

  it('create, join an open clan, trophies = sum of bests', async () => {
    await seedPlayer('alice'); await seedPlayer('bob', { best: 1100, trophies: 1100 });
    await assertSucceeds(createClan('alice'));
    await assertFails(join('bob', 'ABCDEFGH23', '', 2000), 'best must be the real best');
    await assertSucceeds(join('bob', 'ABCDEFGH23', '', 1100));
    const c = (await getDoc(doc(db('bob'), 'sl_clans', 'ABCDEFGH23'))).data();
    if (c.trophies !== 2100 || c.memberCount !== 2) throw new Error(JSON.stringify(c));
    await assertFails(join('bob'), 'joining twice');
  });

  it('closed clans need the code; codes can be read by id but not listed', async () => {
    await seedPlayer('alice'); await seedPlayer('bob'); await seedPlayer('carol');
    await assertSucceeds(createClan('alice', 'ABCDEFGH23', false));
    await assertFails(join('bob'), 'no code');
    await assertFails(join('bob', 'ABCDEFGH23', 'WRONG2'), 'wrong code');
    await assertSucceeds(getDoc(doc(db('carol'), 'sl_clan_codes', 'XYZ234')));
    await assertFails(getDocs(collection(db('carol'), 'sl_clan_codes')));
    await assertSucceeds(join('bob', 'ABCDEFGH23', 'XYZ234'));
  });

  it('no more than 30 members', async () => {
    await seedPlayer('alice'); await seedPlayer('bob');
    await createClan('alice');
    await env.withSecurityRulesDisabled(async (ctx) => updateDoc(doc(ctx.firestore(), 'sl_clans', 'ABCDEFGH23'), { memberCount: 30 }));
    await assertFails(join('bob'));
  });

  it('roles: leader promotes, co-leader kicks members only, nobody else kicks', async () => {
    for (const u of ['alice', 'bob', 'carol', 'dave']) await seedPlayer(u);
    await createClan('alice'); await join('bob'); await join('carol'); await join('dave');
    await assertFails(updateDoc(doc(db('bob'), 'sl_clans/ABCDEFGH23/members/carol'), { role: 'co' }), 'members cannot promote');
    await assertSucceeds(updateDoc(doc(db('alice'), 'sl_clans/ABCDEFGH23/members/bob'), { role: 'co' }));
    await assertFails(leave('dave', 'carol', 1000, 'ABCDEFGH23', false), 'a member cannot kick');
    await assertFails(leave('bob', 'alice', 1000, 'ABCDEFGH23', false), 'nobody kicks the leader');
    await assertSucceeds(leave('bob', 'carol', 1000, 'ABCDEFGH23', false));
    const c = (await getDoc(doc(db('bob'), 'sl_clans', 'ABCDEFGH23'))).data();
    if (c.memberCount !== 3 || c.trophies !== 3000) throw new Error(JSON.stringify(c));
  });

  it('member counts and sums cannot drift', async () => {
    await seedPlayer('alice'); await seedPlayer('bob');
    await createClan('alice'); await join('bob');
    await assertFails(updateDoc(doc(db('bob'), 'sl_clans', 'ABCDEFGH23'), { trophies: 99999 }));
    await assertFails(updateDoc(doc(db('bob'), 'sl_clans', 'ABCDEFGH23'), { memberCount: 1 }));
    // best sync: member best and clan sum move together, and best can't pass the profile's
    await env.withSecurityRulesDisabled(async (ctx) => updateDoc(doc(ctx.firestore(), 'sl_players', 'bob'), { best: 1050 }));
    const sync = (best) => { const f = db('bob'); const b = writeBatch(f); b.update(doc(f, 'sl_clans/ABCDEFGH23/members/bob'), { best }); b.update(doc(f, 'sl_clans', 'ABCDEFGH23'), { trophies: increment(best - 1000) }); return b.commit(); };
    await assertFails(sync(1200));
    await assertSucceeds(sync(1050));
  });

  it('the leader hands over before leaving; members leave freely', async () => {
    await seedPlayer('alice'); await seedPlayer('bob');
    await createClan('alice'); await join('bob');
    await assertFails(leave('alice', 'alice'), 'leader cannot walk out on members');
    const f = db('alice');
    const b = writeBatch(f);
    b.update(doc(f, 'sl_clans/ABCDEFGH23/members/bob'), { role: 'leader' });
    b.update(doc(f, 'sl_clans/ABCDEFGH23/members/alice'), { role: 'co' });
    b.update(doc(f, 'sl_clans', 'ABCDEFGH23'), { leader: 'bob' });
    await assertSucceeds(b.commit());
    await assertSucceeds(leave('alice', 'alice'));
  });

  it('fixed emotes only, members only, rate-limited; no chat', async () => {
    await seedPlayer('alice'); await seedPlayer('eve');
    await createClan('alice');
    const emote = (uid, e, extra = {}) => {
      const f = db(uid);
      const b = writeBatch(f);
      b.set(doc(f, 'sl_clans/ABCDEFGH23/emotes', `${uid}_${Date.now()}${Math.floor(Math.random() * 1000)}`), { uid, name: `Commander ${uid}`, emote: e, at: serverTimestamp(), ...extra });
      b.update(doc(f, 'sl_clans/ABCDEFGH23/members', uid), { lastEmoteAt: serverTimestamp() });
      return b.commit();
    };
    await assertFails(emote('alice', 9), 'not one of the 8');
    await assertFails(emote('alice', 1, { text: 'hello' }), 'no free text');
    await assertFails(emote('eve', 1), 'not a member');
    await assertSucceeds(emote('alice', 1));
    await assertFails(emote('alice', 2), 'one every 5 s');
    await assertSucceeds(getDocs(query(collection(db('alice'), 'sl_clans/ABCDEFGH23/emotes'), orderBy('at', 'desc'), limit(10))));
  });

  it('clan ranking query', async () => {
    await seedPlayer('alice');
    await createClan('alice');
    await assertSucceeds(getDocs(query(collection(db('alice'), 'sl_clans'), orderBy('trophies', 'desc'), limit(50))));
  });
});

describe('weekly tournament', () => {
  const start = (uid, n, best = 0, week = weekId(), fresh = n === 1) => {
    const f = db(uid);
    const b = writeBatch(f);
    const entry = { name: `Commander ${uid}`, attempts: n, best, updatedAt: serverTimestamp() };
    if (fresh) b.set(doc(f, `sl_tourney/${week}/entries`, uid), entry); else b.update(doc(f, `sl_tourney/${week}/entries`, uid), entry);
    b.set(doc(f, `sl_tourney/${week}/runs`, `${uid}_${n}`), { uid, n, status: 'live', score: 0, stars: 0, destruction: 0, ticks: 0, hash: '', commands: '', createdAt: serverTimestamp() });
    return b.commit();
  };
  const finish = (uid, n, score, stars, destruction, best) => {
    const f = db(uid);
    const b = writeBatch(f);
    b.update(doc(f, `sl_tourney/${weekId()}/runs`, `${uid}_${n}`), { status: 'done', score, stars, destruction, ticks: 3000, hash: 'fedcba9876543210', commands: '1.0.7.5.0', finishedAt: serverTimestamp() });
    b.update(doc(f, `sl_tourney/${weekId()}/entries`, uid), { best, lastRun: n, updatedAt: serverTimestamp() });
    return b.commit();
  };

  it('three attempts, best counts, only this week', async () => {
    await seedPlayer('alice');
    await assertFails(start('alice', 1, 0, 'w1'), 'another week');
    await assertSucceeds(start('alice', 1));
    await assertFails(finish('alice', 1, 2350, 2, 60, 2350), 'score must match stars and destruction');
    await assertFails(finish('alice', 1, 3000, 3, 40, 3000), 'three stars need everything taken');
    await assertSucceeds(finish('alice', 1, 1300, 1, 60, 1300));
    await assertFails(finish('alice', 1, 3600, 3, 100, 3600), 'a run finishes once');
    await assertSucceeds(start('alice', 2, 1300, weekId(), false));
    await assertFails(finish('alice', 2, 1000, 1, 0, 1000), 'best can only keep the max');
    await assertSucceeds(finish('alice', 2, 1000, 1, 0, 1300));
    await assertSucceeds(start('alice', 3, 1300, weekId(), false));
    await assertFails(start('alice', 4, 1300, weekId(), false), 'no fourth attempt');
  });

  it('nobody writes someone else\'s entry; the board is public', async () => {
    await seedPlayer('alice'); await seedPlayer('bob');
    await assertSucceeds(start('bob', 1));
    await assertFails(setDoc(doc(db('bob'), `sl_tourney/${weekId()}/entries`, 'alice'), { name: 'Commander alice', attempts: 1, best: 3698, updatedAt: serverTimestamp() }));
    await assertSucceeds(getDocs(query(collection(db('alice'), `sl_tourney/${weekId()}/entries`), orderBy('best', 'desc'), limit(50))));
  });
});
