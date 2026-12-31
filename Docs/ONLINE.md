# Online play

Siege Lines plays online **asynchronously**, the way base-raiding games do: there is no real-time
game server. Every player publishes a defence layout, other players attack it while its owner is
away, and every attack is recorded so that the defender's phone can replay it and check it.

Backend: the shared Firebase project `gopinath-apps`, called over REST from Unity
(`UnityWebRequest`). Anonymous sign-in uses the Identity Toolkit REST API; data lives in Firestore
in collections prefixed `sl_`. All integrity checks are Firestore security rules
(`firebase/sl.rules`); there are no Cloud Functions.

Code: `Assets/Scripts/Online/` (simulation, store, service) and `Assets/Scripts/UI/OnlineScreens.cs`.

## How a battle works

- **The map.** The defender's buildings stand in the top half (`DefenseLayout`, up to 10 buildings).
  The attacker always gets the same kit at the bottom: a level-2 HQ with 40 troops, two barracks
  and three neutral buildings in no-man's-land (`LayoutRules.ToLevel`).
- **The defence** is an AI commander (Medium) holding the layout. It defends, upgrades and counter-attacks.
- **The attacker** plays normally (drag to send, double-tap to upgrade) with the troop kinds of
  their own campaign progress. A battle lasts at most 150 s.
- **Stars:** 1 for destroying (capturing) at least half the defence's buildings, 1 for its HQ,
  1 for all of them. Destruction is the share of the defence's buildings captured.
- **Giving up** ends the battle at once and counts what was taken so far.

## Determinism

`OnlineBattle` runs the battle in lockstep: the defence AI and the match advance together in fixed
1/30 s steps, and each attacker command is recorded with the step it was applied before. Replaying
the layout, the seed and the command log gives the same battle, step for step, and the same final
state hash. Tests check this for bot-played battles (edit mode), for a battle played through the
real frame loop and input (play mode) and through the REST round trip (emulator).

What was non-deterministic in the existing game, and how online battles avoid it:

| Source | Campaign behaviour | Online |
|---|---|---|
| AI decisions on frame time | `MatchController` ticks each AI with `Time.deltaTime`, so think timers depend on frame rate | The AI ticks exactly once per sim step |
| `System.Random` | Implementation-defined across runtimes (Mono, IL2CPP, .NET) | `DetRandom` (SplitMix64 + xoshiro128**), pure integer maths, pinned by a test |
| Sends by percentage | `floor(garrison × 25–100%)` depends on the exact garrison at that frame | The exact troop count is recorded and replayed |
| Wall-clock time limit | — | The limit is a step count |
| Commands after the end | — | The match is locked when the battle ends |
| Battle seed | Level seed + matches played | `FNV-1a("siege-lines/" + attack id)`: fixed by the attacker, defender and layout version; the attacker can't choose it |

Kept as is: the simulation itself uses `float`. Identical results are guaranteed for the same
compiled code; all Android phones run the same ARM64 IL2CPP binary from the APK. Two different app
versions (or the editor against a phone) could in principle drift by a rounding step if the
simulation code changes. Verification therefore compares the *result* (stars, destruction, length);
the state hash is shown as an exact-match bonus. If the simulation ever changes in a way that
alters battles, bump the layout code format or add a version field to attacks.

## Trophies (Elo)

Trophies are an Elo rating: start 1000, K = 32, a star is worth a third of a win.
`delta = round(32 × (stars/3 − E))`, `E = 1 / (1 + 10^((defender − attacker)/400))`. The defender
gets `−delta`. Example at equal ratings: 0★ −16, 1★ −5, 2★ +5, 3★ +16.

When an attack **starts**, the attacker pays the 0-star loss up front and the attack is reserved
(one attack per attacker per layout version). When it **finishes** (within 15 minutes), trophies move
by the difference to the real result. Quitting, crashing or retrying offline can't dodge the loss.

## Matchmaking

`FindOpponent` queries `sl_layouts` within ±100 trophies, then ±250, then ±600, skips your own base,
bases you already attacked at their current version, and any layout that fails the build rules.

## Defence log

`DefenseLog` lists attacks on you. On opening it, each finished attack is replayed on the phone
(`OnlineService.Verify`): commands must apply (right owner, range, troop count, unlocked kinds) and
the replay must give the posted stars, destruction, length and Elo delta. Verified attacks move the
defender's trophies by `−delta`; disputed ones are marked and don't move them. An attack left "live"
for 15 minutes counts as the attacker's up-front loss. Every attack can be watched as a replay.

## Build rules for a base (`LayoutRules`)

Exactly one HQ; 3–10 buildings; inside the top half (|x| ≤ 4, 0.6 ≤ z ≤ 6.9); at least 1.9 apart
(the generators' spacing); at most 3 towers and 2 of each ballista, bastion and beacon (as the
campaign generator); new structures only once unlocked by the owner's campaign level; every
building within sending range of another; a 60-point budget:

| Building | Level 1 | Level 2 | Level 3 |
|---|---|---|---|
| HQ | 0 | 8 | 16 |
| Barracks | 6 | 9 | 12 |
| Factory / Beacon | 9 | 13 | 18 |
| Tower | 10 | 15 | 20 |
| Bastion | 11 | 16 | 22 |
| Ballista | 12 | 18 | 24 |

Garrisons start at half capacity; the player doesn't choose them. Layouts are re-validated when
published, when served by matchmaking and when replayed.

## Clans

Create (open, or "code only" with a 6-letter join code) or join; at most 30 members; roles leader,
co-leader, member. The leader promotes/demotes and hands over leadership; co-leaders remove members;
the leader can leave only after handing over (or as the last member). Clan trophies = the sum of the
members' best trophies, kept in step in the same write as each member's best. Clan ranking = clans by
trophies. Communication is eight fixed emotes (one every 5 s), no chat.

## Weekly tournament

One enemy base per ISO week (Monday 00:00 UTC to Sunday), generated from the week's seed
(`TournamentWeek.Seed("siege-lines/tournament/2026-W53")`), the same for everyone, with the same
defence AI stream. Three attempts, the best counts:
`score = stars × 1000 + destruction × 5 + speed (0–49, only with a star)`. The weekly board shows
the top 50.

## Data layout (Firestore, all `sl_`)

| Path | Fields | Who writes |
|---|---|---|
| `sl_players/{uid}` | name, trophies, best, tier, clanId, lastAttack, lastAttackAt, lastDefense, createdAt, updatedAt | the player |
| `sl_layouts/{uid}` | owner, name, version, code (`"type,x10,z10,level;…"`), count, points, tier, trophies, updatedAt | the player |
| `sl_attacks/{attacker}_{defender}_{version}` | attacker, attackerName, defender, layoutVersion, layout, defenderTier, attackerTier, attackerTrophies, defenderTrophies, status (live/done), lossDelta, atkDelta, defDelta, stars, destruction, ticks, hash, commands, applied, verified, createdAt, finishedAt | attacker creates and finishes; defender sets applied/verified |
| `sl_clans/{id}` | name, open, leader, memberCount, trophies, lastLeft, createdAt | members, in batches |
| `sl_clans/{id}/members/{uid}` | name, role, best, code, joinedAt, lastEmoteAt | the member; leader/co for roles and removal |
| `sl_clans/{id}/emotes/{uid}_{ticks}` | uid, name, emote (0–7), at | members |
| `sl_clan_codes/{code}` | clanId, by | the leader, at creation |
| `sl_tourney/w{week}/entries/{uid}` | name, attempts, best, lastRun, updatedAt | the player |
| `sl_tourney/w{week}/runs/{uid}_{n}` | uid, n, status, score, stars, destruction, ticks, hash, commands, createdAt, finishedAt | the player |

`{week}` is weeks since Monday 1970-01-05 UTC; the rules compute it from `request.time`. No
composite indexes are needed: every query is a single-field filter or order.

## Rules summary (`firebase/sl.rules`)

- Signed-in users only; everything outside `sl_` is untouched.
- Players and layouts: owner-only writes. A new profile starts at exactly 1000 trophies. Trophies
  can change only in the same batch that starts, finishes or applies one attack, by exactly that
  attack's delta; `best` is always `max(best, trophies)`; the tier never goes down.
- Layouts: code ≤ 200 characters of digits, commas, semicolons and minus signs; 3–10 buildings
  (count must match the code); ≤ 60 points; name, tier and trophies mirror the profile; version
  goes up by exactly 1, at most every 10 s.
- Attacks: id = attacker_defender_version, so one per layout version; the layout, tiers and
  trophies are copied from the server's docs; the Elo delta is checked against the formula
  (within ±0.51); stars must agree with destruction; a new attack at most every 20 s; finish once,
  within 15 minutes; command log ≤ 8000 characters; readable only by the two players.
- Clans: ≤ 30 members; member count and trophy sum change only together with the membership doc
  they describe; joining a closed clan needs a code whose doc points at that clan; codes can be read
  by id but not listed; role changes and removals follow the roles above; emotes are one of eight,
  members only, every 5 s.
- Tournament: entries and runs only for the current week; at most 3 runs; a run finishes once,
  within 15 minutes; the score must be consistent with stars and destruction; best is the max.

## Anti-cheat limits (no Cloud Functions)

What the rules can't stop, because a modified client can write anything its own rules allow:

- **Self-reported results.** An attacker can post a better result than they played. The rules
  bound it (Elo formula, at most +32 per attack, stars consistent with destruction, one attack per
  layout version, one every 20 s, the up-front loss), and the defender's replay catches it: the
  defender's trophies don't move and the attack is marked disputed. But the attacker keeps the
  trophies they wrote; nothing server-side can take them back.
- **Defenders can refuse losses.** A modified defender client can mark every attack disputed and
  never lose trophies. Disputes are stored on the attack, so they can be audited later.
- **Bots.** A bot that plays a valid command log is indistinguishable from a person.
- **Matchmaking trophies** come from the layout doc, which mirrors the profile (enforced), but a
  player can still avoid being found by never publishing a new version.
- **Tournament scores** are self-reported too. Runs (with command logs) are public, so a top score
  can be re-checked by anyone with the same replay code; the board does not do that automatically.
- **Clan trophies** are sums of self-maintained bests; each step is checked, but a cheated `best`
  flows into the clan total.
- **Timing** uses the client's battle length (`ticks`, capped at 150 s); the server only bounds
  how long an attack may stay open (15 minutes).

Closing these needs a trusted server step (for example a Cloud Function that replays every attack
before trophies change); the replay code is plain C# and could be ported or run headless.

## Testing

- `Tools/unity.sh test`: edit-mode tests, including determinism (same layout and attack, identical
  results across runs; live vs replay; frame pacing; surrender; tampered logs), layout validation,
  Elo maths, the weekly seed and ISO weeks, the command log, JSON, and the service flows on an
  in-memory store.
- `Tools/unity.sh playtest`: the online screens and battles in the real game (a battle played
  through frames and input is verified by the defender), and screenshots `Logs/online-*.png`.
- `cd firebase && npm install && npm run test:rules`: the sl_ rules in the Firestore emulator
  (Java 11+; set `JAVA_HOME`).
- `cd firebase && npm run test:unity-rest`: the Unity REST client (UnityWebRequest) against the
  Auth and Firestore emulators with the rules loaded: two anonymous players, an attack, its
  verification, a clan and a tournament run.

## Deploying (not done yet)

1. In the Firebase console for `gopinath-apps`, **enable Anonymous sign-in** (Authentication → Sign-in method).
2. Check the web API key's restrictions (Google Cloud console → Credentials). If it is limited to
   HTTP referrers, REST calls from the Android app are refused; add an Android-app restriction for
   `com.baniantreee.siegelines` with its signing SHA-1, or use a separate key for the game.
3. Rules: `cd firebase && npm run deploy:rules`. It reads the live shared rules, swaps in only the
   SIEGE LINES block, runs the tests against the merged file, then deploys. Never deploy
   `sl.rules` on its own: it would wipe every other app's rules.
4. Build and release the APK as in `Docs/RELEASE.md`.
