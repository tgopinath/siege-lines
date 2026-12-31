using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SiegeLines.Core;
using UnityEngine;

namespace SiegeLines.Online
{
    public class PlayerProfile
    {
        public string Uid, Name, ClanId = "";
        public int Trophies = Online.Trophies.Start, Best = Online.Trophies.Start, Tier = 1;
        public int LayoutVersion;
    }

    public class Opponent
    {
        public string Uid, Name;
        public int Trophies, Version, Tier;
        public DefenseLayout Layout;
        public string Code;
    }

    /// <summary>One attack in the attacker's hands: started (trophies already paid up front), not yet finished.</summary>
    public class AttackTicket
    {
        public string Id;
        public Opponent Defender;
        public int AttackerTrophies, AttackerTier, LossDelta;
        public ulong Seed;
    }

    /// <summary>An attack on the player's base, as the defence log shows it.</summary>
    public class DefenseRecord
    {
        public string Id, AttackerUid, AttackerName, Status;
        public int Stars, Destruction, Ticks, AttackerTrophies, DefenderTrophies, AtkDelta, DefDelta, AttackerTier, DefenderTier;
        public bool Applied, Verified;
        public DateTime When;
        public string Layout, Commands, Hash;
        public ulong Seed => OnlineBattle.SeedFor(Id);
        public bool Done => Status == "done";
    }

    public class ClanInfo
    {
        public string Id, Name, Leader;
        public bool Open;
        public int Members, Trophies;
    }

    public class ClanMember
    {
        public string Uid, Name, Role;
        public int Best;
    }

    public class ClanEmote
    {
        public string Uid, Name;
        public int Emote;
        public DateTime At;
    }

    public class TourneyEntry
    {
        public string Uid, Name;
        public int Attempts, Best;
    }

    public class TourneyTicket
    {
        public int Week, Attempt, PreviousBest;
        public string RunId;
    }

    /// <summary>
    /// Online battles, clans and the weekly tournament over an <see cref="IDocStore"/>. Every write
    /// is shaped to pass the sl_ rules in firebase/sl.rules (owner-only data, one attack per
    /// attacker and layout version, batched counters), so the same calls work on Firestore and on
    /// the in-memory store.
    /// </summary>
    public class OnlineService
    {
        public readonly IDocStore Store;
        public PlayerProfile Me { get; private set; }
        public string Uid => Store.Uid;

        public const int MaxClanMembers = 30;
        public static readonly string[] Emotes = { "Attack!", "Defend!", "Well done", "Thanks", "Good luck", "Wow", "Oops", "Ready" };
        public static readonly string[] Roles = { "leader", "co", "member" };

        public OnlineService(IDocStore store) { Store = store; }

        public static string PlayerPath(string uid) => "sl_players/" + uid;
        public static string LayoutPath(string uid) => "sl_layouts/" + uid;
        public static string AttackId(string attacker, string defender, int version) => $"{attacker}_{defender}_{version}";
        public static string ClanPath(string id) => "sl_clans/" + id;
        public static string MemberPath(string clan, string uid) => $"sl_clans/{clan}/members/{uid}";
        public static string TourneyEntry(int week, string uid) => $"sl_tourney/{TournamentWeek.DocId(week)}/entries/{uid}";
        public static string TourneyRun(int week, string uid, int n) => $"sl_tourney/{TournamentWeek.DocId(week)}/runs/{uid}_{n}";

        static Dictionary<string, object> D(params (string, object)[] kv)
        {
            var d = new Dictionary<string, object>();
            foreach (var (k, v) in kv) d[k] = v;
            return d;
        }

        public static string DefaultName(string uid) => "Commander " + (DetRandom.Hash(uid) % 9000 + 1000);

        // ───────────────────────────── profile ─────────────────────────────

        /// <summary>Signs in and loads (or creates) the player's profile and starter base.</summary>
        public async Task<PlayerProfile> Connect(int tier)
        {
            string uid = await Store.SignIn();
            var doc = await Store.Get(PlayerPath(uid));
            if (doc == null)
            {
                Me = new PlayerProfile { Uid = uid, Name = DefaultName(uid), Tier = Mathf.Clamp(tier, 1, GameConfig.CampaignLevelCount) };
                await Store.Commit(Write.Create(PlayerPath(uid), D(("name", Me.Name), ("trophies", (long)Trophies.Start), ("best", (long)Trophies.Start),
                    ("tier", (long)Me.Tier), ("clanId", ""), ("lastAttack", ""), ("lastDefense", ""), ("createdAt", ServerTimestamp.Value), ("updatedAt", ServerTimestamp.Value))));
            }
            else
            {
                Me = new PlayerProfile
                {
                    Uid = uid, Name = doc.Str("name", DefaultName(uid)), ClanId = doc.Str("clanId"),
                    Trophies = doc.Int("trophies", Trophies.Start), Best = doc.Int("best", Trophies.Start), Tier = doc.Int("tier", 1),
                };
                int newTier = Mathf.Clamp(tier, 1, GameConfig.CampaignLevelCount);
                if (newTier > Me.Tier)
                {
                    Me.Tier = newTier;
                    await Store.Commit(Write.Update(PlayerPath(uid), D(("tier", (long)newTier), ("updatedAt", ServerTimestamp.Value))));
                }
            }
            var layout = await Store.Get(LayoutPath(uid));
            if (layout == null) await PublishLayout(LayoutRules.Starter());
            else { Me.LayoutVersion = layout.Int("version"); await SyncLayoutTrophies(); }
            return Me;
        }

        public async Task<DefenseLayout> MyLayout()
        {
            var doc = await Store.Get(LayoutPath(Uid));
            return doc == null ? LayoutRules.Starter() : DefenseLayout.Decode(doc.Str("code")) ?? LayoutRules.Starter();
        }

        /// <summary>Validates with the game's build rules, then publishes as the next version.</summary>
        public async Task<List<string>> PublishLayout(DefenseLayout layout)
        {
            var errors = LayoutRules.Validate(layout, Me.Tier);
            if (errors.Count > 0) return errors;
            var old = await Store.Get(LayoutPath(Uid));
            int version = old == null ? 1 : old.Int("version") + 1;
            var data = D(("owner", Uid), ("name", Me.Name), ("version", (long)version), ("code", layout.Encode()),
                         ("count", (long)layout.buildings.Count), ("points", (long)LayoutRules.Points(layout)),
                         ("tier", (long)Me.Tier), ("trophies", (long)Me.Trophies), ("updatedAt", ServerTimestamp.Value));
            await Store.Commit(old == null ? Write.Create(LayoutPath(Uid), data) : Write.Update(LayoutPath(Uid), data));
            Me.LayoutVersion = version;
            return errors;
        }

        // ───────────────────────────── matchmaking and attacks ─────────────────────────────

        /// <summary>
        /// A real player's base near your trophies: ±100, then ±250, then ±600. Skips your own base,
        /// bases you already attacked at their current version, and any layout that fails the build rules.
        /// </summary>
        public async Task<Opponent> FindOpponent(ICollection<string> skip = null, System.Random pick = null)
        {
            pick = pick ?? new System.Random();
            foreach (int w in Trophies.SearchWindows)
            {
                var q = new Query("sl_layouts").Filter("trophies", ">=", (long)(Me.Trophies - w)).Filter("trophies", "<=", (long)(Me.Trophies + w)).Take(25);
                var docs = await Store.Run(q);
                var candidates = new List<Opponent>();
                foreach (var d in docs)
                {
                    if (d.Id == Uid) continue;
                    var o = new Opponent { Uid = d.Id, Name = d.Str("name", "Commander"), Trophies = d.Int("trophies"), Version = d.Int("version"), Tier = d.Int("tier", 1), Code = d.Str("code") };
                    if (skip != null && skip.Contains(AttackId(Uid, o.Uid, o.Version))) continue;
                    o.Layout = DefenseLayout.Decode(o.Code);
                    if (o.Layout == null || !LayoutRules.IsValid(o.Layout, o.Tier)) continue; // a tampered base is never served
                    candidates.Add(o);
                }
                for (int i = candidates.Count - 1; i >= 0; i--)
                {
                    var attacked = await Store.Get("sl_attacks/" + AttackId(Uid, candidates[i].Uid, candidates[i].Version));
                    if (attacked != null) candidates.RemoveAt(i);
                }
                if (candidates.Count > 0) return candidates[pick.Next(candidates.Count)];
            }
            return null;
        }

        /// <summary>
        /// Reserves the one attack allowed on this layout version and pays the "no stars" trophy loss
        /// up front, so quitting mid-battle (or retrying offline) can't dodge it.
        /// </summary>
        public async Task<AttackTicket> StartAttack(Opponent o)
        {
            var t = new AttackTicket
            {
                Id = AttackId(Uid, o.Uid, o.Version), Defender = o, AttackerTrophies = Me.Trophies, AttackerTier = Me.Tier,
                LossDelta = Trophies.LossUpFront(Me.Trophies, o.Trophies),
            };
            t.Seed = OnlineBattle.SeedFor(t.Id);
            int after = Trophies.Apply(Me.Trophies, t.LossDelta);
            await Store.Commit(
                Write.Create("sl_attacks/" + t.Id, D(("attacker", Uid), ("attackerName", Me.Name), ("defender", o.Uid), ("layoutVersion", (long)o.Version),
                    ("layout", o.Code), ("defenderTier", (long)o.Tier), ("attackerTier", (long)Me.Tier),
                    ("attackerTrophies", (long)Me.Trophies), ("defenderTrophies", (long)o.Trophies),
                    ("status", "live"), ("lossDelta", (long)t.LossDelta), ("atkDelta", (long)t.LossDelta), ("defDelta", (long)-t.LossDelta),
                    ("stars", 0L), ("destruction", 0L), ("ticks", 0L), ("hash", ""), ("commands", ""),
                    ("applied", false), ("verified", false), ("createdAt", ServerTimestamp.Value))),
                Write.Update(PlayerPath(Uid), D(("trophies", (long)after), ("lastAttack", t.Id), ("lastAttackAt", ServerTimestamp.Value), ("updatedAt", ServerTimestamp.Value))));
            Me.Trophies = after;
            return t;
        }

        /// <summary>Posts the result and the command log; trophies move from the up-front loss to the real result.</summary>
        public async Task<int> FinishAttack(AttackTicket t, BattleOutcome outcome, IList<BattleCommand> commands)
        {
            int delta = Trophies.Delta(t.AttackerTrophies, t.Defender.Trophies, outcome.stars);
            // relative to now (the up-front loss is already paid; a defence may have landed meanwhile)
            int target = Trophies.Apply(Me.Trophies, delta - t.LossDelta);
            int best = Math.Max(Me.Best, target);
            await Store.Commit(
                Write.Update("sl_attacks/" + t.Id, D(("status", "done"), ("stars", (long)outcome.stars), ("destruction", (long)outcome.destruction),
                    ("ticks", (long)outcome.ticks), ("hash", outcome.hash), ("commands", CommandLog.Encode(commands)),
                    ("atkDelta", (long)delta), ("defDelta", (long)-delta), ("finishedAt", ServerTimestamp.Value))),
                Write.Update(PlayerPath(Uid), D(("trophies", (long)target), ("best", (long)best), ("lastAttack", t.Id), ("updatedAt", ServerTimestamp.Value))));
            Me.Trophies = target; Me.Best = best;
            await SyncLayoutTrophies();
            await SyncClanBest();
            return delta;
        }

        /// <summary>Matchmaking reads trophies (and the tier) from the layout doc; keep it in step with the profile.</summary>
        async Task SyncLayoutTrophies()
        {
            var l = await Store.Get(LayoutPath(Uid));
            if (l != null && (l.Int("trophies") != Me.Trophies || l.Int("tier") != Me.Tier || l.Str("name") != Me.Name))
                await Store.Commit(Write.Update(LayoutPath(Uid), D(("trophies", (long)Me.Trophies), ("tier", (long)Me.Tier), ("name", Me.Name), ("updatedAt", ServerTimestamp.Value))));
        }

        // ───────────────────────────── defence log ─────────────────────────────

        public async Task<List<DefenseRecord>> DefenseLog(int limit = 30)
        {
            var docs = await Store.Run(new Query("sl_attacks").Filter("defender", "==", Uid).Take(limit));
            var list = new List<DefenseRecord>();
            foreach (var d in docs) list.Add(ToRecord(d));
            list.Sort((a, b) => b.When.CompareTo(a.When));
            return list;
        }

        static DefenseRecord ToRecord(Doc d) => new DefenseRecord
        {
            Id = d.Id, AttackerUid = d.Str("attacker"), AttackerName = d.Str("attackerName", "Commander"), Status = d.Str("status"),
            Stars = d.Int("stars"), Destruction = d.Int("destruction"), Ticks = d.Int("ticks"),
            AttackerTrophies = d.Int("attackerTrophies"), DefenderTrophies = d.Int("defenderTrophies"),
            AtkDelta = d.Int("atkDelta"), DefDelta = d.Int("defDelta"), AttackerTier = d.Int("attackerTier", 1), DefenderTier = d.Int("defenderTier", 1),
            Applied = d.Bool("applied"), Verified = d.Bool("verified"), When = d.Time("createdAt"),
            Layout = d.Str("layout"), Commands = d.Str("commands"), Hash = d.Str("hash"),
        };

        /// <summary>
        /// Re-runs an attack on this phone and compares it with what the attacker posted. A match
        /// means the result is genuine; anything else (bad commands, different result) is disputed.
        /// </summary>
        public static bool Verify(DefenseRecord r, out BattleOutcome replayed)
        {
            replayed = default;
            var layout = DefenseLayout.Decode(r.Layout);
            var cmds = CommandLog.Decode(r.Commands);
            if (layout == null || cmds == null || !r.Done) return false;
            replayed = OnlineBattle.Replay(layout, r.DefenderTier, r.AttackerTier, r.Seed, cmds, r.Ticks);
            int expected = Trophies.Delta(r.AttackerTrophies, r.DefenderTrophies, replayed.stars);
            return replayed.valid && replayed.stars == r.Stars && replayed.destruction == r.Destruction && replayed.ticks == r.Ticks
                   && expected == r.AtkDelta && r.DefDelta == -r.AtkDelta;
        }

        /// <summary>
        /// Applies finished defences to the player's trophies, one write per attack (the rules match
        /// each change to its attack). Verified results move trophies; disputed ones are marked and don't.
        /// Attacks left "live" for over 15 minutes count as the attacker's up-front loss.
        /// </summary>
        public async Task<int> ApplyDefenses(List<DefenseRecord> log, DateTime nowUtc)
        {
            int total = 0;
            foreach (var r in log)
            {
                if (r.Applied) continue;
                bool stale = !r.Done && r.When != DateTime.MinValue && nowUtc - r.When > TimeSpan.FromMinutes(15);
                if (!r.Done && !stale) continue;
                bool ok = r.Done && Verify(r, out _);
                int delta = ok ? r.DefDelta : stale ? r.DefDelta : 0;
                int target = Trophies.Apply(Me.Trophies, delta);
                await Store.Commit(
                    Write.Update("sl_attacks/" + r.Id, D(("applied", true), ("verified", ok))),
                    Write.Update(PlayerPath(Uid), D(("trophies", (long)target), ("best", (long)Math.Max(Me.Best, target)), ("lastDefense", r.Id), ("updatedAt", ServerTimestamp.Value))));
                total += target - Me.Trophies;
                Me.Trophies = target; Me.Best = Math.Max(Me.Best, target);
                r.Applied = true; r.Verified = ok;
            }
            if (total != 0) { await SyncLayoutTrophies(); await SyncClanBest(); }
            return total;
        }

        // ───────────────────────────── clans ─────────────────────────────

        static string Code(System.Random r, int n)
        {
            const string a = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var c = new char[n];
            for (int i = 0; i < n; i++) c[i] = a[r.Next(a.Length)];
            return new string(c);
        }

        public async Task<ClanInfo> MyClan()
        {
            if (string.IsNullOrEmpty(Me.ClanId)) return null;
            var c = await Store.Get(ClanPath(Me.ClanId));
            var m = await Store.Get(MemberPath(Me.ClanId, Uid));
            if (c == null || m == null)
            {
                // kicked (or the clan is gone): membership is the source of truth, so clear our pointer
                await Store.Commit(Write.Update(PlayerPath(Uid), D(("clanId", ""), ("updatedAt", ServerTimestamp.Value))));
                Me.ClanId = "";
                return null;
            }
            return ToClan(c);
        }

        static ClanInfo ToClan(Doc c) => new ClanInfo
        {
            Id = c.Id, Name = c.Str("name"), Leader = c.Str("leader"), Open = c.Bool("open"),
            Members = c.Int("memberCount"), Trophies = c.Int("trophies"),
        };

        /// <summary>New clan with you as leader. Closed clans get a join code (returned).</summary>
        public async Task<(ClanInfo clan, string code)> CreateClan(string name, bool open, System.Random rng = null)
        {
            rng = rng ?? new System.Random();
            name = (name ?? "").Trim();
            if (name.Length < 3 || name.Length > 20) throw new ArgumentException("Clan names are 3 to 20 characters");
            if (!string.IsNullOrEmpty(Me.ClanId)) throw new InvalidOperationException("Leave your clan first");
            string id = Code(rng, 10), code = open ? "" : Code(rng, 6);
            var writes = new List<Write>
            {
                Write.Create(ClanPath(id), D(("name", name), ("open", open), ("leader", Uid), ("memberCount", 1L), ("trophies", (long)Me.Best), ("createdAt", ServerTimestamp.Value))),
                Write.Create(MemberPath(id, Uid), D(("name", Me.Name), ("role", "leader"), ("best", (long)Me.Best), ("code", ""), ("joinedAt", ServerTimestamp.Value))),
                Write.Update(PlayerPath(Uid), D(("clanId", id), ("updatedAt", ServerTimestamp.Value))),
            };
            if (!open) writes.Add(Write.Create("sl_clan_codes/" + code, D(("clanId", id), ("by", Uid))));
            await Store.Commit(writes.ToArray());
            Me.ClanId = id;
            return (new ClanInfo { Id = id, Name = name, Open = open, Leader = Uid, Members = 1, Trophies = Me.Best }, code);
        }

        /// <summary>Joins an open clan by id, or a closed one with its code.</summary>
        public async Task<ClanInfo> JoinClan(string clanIdOrCode)
        {
            if (!string.IsNullOrEmpty(Me.ClanId)) throw new InvalidOperationException("Leave your clan first");
            string key = (clanIdOrCode ?? "").Trim().ToUpperInvariant();
            string clanId = key, code = "";
            var c = key.Length == 10 ? await Store.Get(ClanPath(key)) : null;
            if (c == null)
            {
                var codeDoc = key.Length == 6 ? await Store.Get("sl_clan_codes/" + key) : null;
                if (codeDoc == null) throw new InvalidOperationException("No clan with that code");
                clanId = codeDoc.Str("clanId"); code = key;
                c = await Store.Get(ClanPath(clanId));
                if (c == null) throw new InvalidOperationException("That clan is gone");
            }
            else if (!c.Bool("open")) throw new InvalidOperationException("This clan needs a join code");
            if (c.Int("memberCount") >= MaxClanMembers) throw new InvalidOperationException("That clan is full (30 members)");
            await Store.Commit(
                Write.Create(MemberPath(clanId, Uid), D(("name", Me.Name), ("role", "member"), ("best", (long)Me.Best), ("code", code), ("joinedAt", ServerTimestamp.Value))),
                Write.Update(ClanPath(clanId), D(("memberCount", new Increment(1)), ("trophies", new Increment(Me.Best)))),
                Write.Update(PlayerPath(Uid), D(("clanId", clanId), ("updatedAt", ServerTimestamp.Value))));
            Me.ClanId = clanId;
            var after = await Store.Get(ClanPath(clanId));
            return ToClan(after);
        }

        public async Task LeaveClan()
        {
            if (string.IsNullOrEmpty(Me.ClanId)) return;
            var m = await Store.Get(MemberPath(Me.ClanId, Uid));
            var c = await Store.Get(ClanPath(Me.ClanId));
            if (m != null && c != null)
            {
                if (m.Str("role") == "leader" && c.Int("memberCount") > 1)
                    throw new InvalidOperationException("Make someone else leader before you leave");
                await Store.Commit(
                    Write.Delete(MemberPath(Me.ClanId, Uid)),
                    Write.Update(ClanPath(Me.ClanId), D(("memberCount", new Increment(-1)), ("trophies", new Increment(-m.Long("best"))), ("lastLeft", Uid))),
                    Write.Update(PlayerPath(Uid), D(("clanId", ""), ("updatedAt", ServerTimestamp.Value))));
            }
            else await Store.Commit(Write.Update(PlayerPath(Uid), D(("clanId", ""), ("updatedAt", ServerTimestamp.Value))));
            Me.ClanId = "";
        }

        public async Task<List<ClanMember>> Members(string clanId)
        {
            var docs = await Store.Run(new Query("members", ClanPath(clanId)).Take(MaxClanMembers));
            var list = new List<ClanMember>();
            foreach (var d in docs) list.Add(new ClanMember { Uid = d.Id, Name = d.Str("name"), Role = d.Str("role", "member"), Best = d.Int("best") });
            list.Sort((a, b) => RoleRank(a.Role) != RoleRank(b.Role) ? RoleRank(a.Role) - RoleRank(b.Role) : b.Best - a.Best);
            return list;
        }

        static int RoleRank(string r) => r == "leader" ? 0 : r == "co" ? 1 : 2;

        /// <summary>Leader promotes/demotes (co-leader ↔ member) or hands over leadership ("leader").</summary>
        public async Task SetRole(string memberUid, string role)
        {
            if (Array.IndexOf(Roles, role) < 0) throw new ArgumentException("unknown role");
            if (role == "leader")
                await Store.Commit(
                    Write.Update(MemberPath(Me.ClanId, memberUid), D(("role", "leader"))),
                    Write.Update(MemberPath(Me.ClanId, Uid), D(("role", "co"))),
                    Write.Update(ClanPath(Me.ClanId), D(("leader", memberUid))));
            else await Store.Commit(Write.Update(MemberPath(Me.ClanId, memberUid), D(("role", role))));
        }

        /// <summary>Leader (anyone but themselves) or co-leader (plain members only) removes a member.</summary>
        public async Task Kick(ClanMember m)
        {
            await Store.Commit(
                Write.Delete(MemberPath(Me.ClanId, m.Uid)),
                Write.Update(ClanPath(Me.ClanId), D(("memberCount", new Increment(-1)), ("trophies", new Increment(-m.Best)), ("lastLeft", m.Uid))));
        }

        /// <summary>Keeps the member's best (and so the clan's total) current. The rules require both to move together.</summary>
        public async Task SyncClanBest()
        {
            if (string.IsNullOrEmpty(Me.ClanId)) return;
            var m = await Store.Get(MemberPath(Me.ClanId, Uid));
            if (m == null) return;
            long old = m.Long("best");
            if (Me.Best <= old) return;
            await Store.Commit(
                Write.Update(MemberPath(Me.ClanId, Uid), D(("best", (long)Me.Best))),
                Write.Update(ClanPath(Me.ClanId), D(("trophies", new Increment(Me.Best - old)))));
        }

        public async Task SendEmote(int emote)
        {
            if (string.IsNullOrEmpty(Me.ClanId) || emote < 0 || emote >= Emotes.Length) return;
            string id = Uid + "_" + DateTime.UtcNow.Ticks;
            await Store.Commit(
                Write.Create($"{ClanPath(Me.ClanId)}/emotes/{id}", D(("uid", Uid), ("name", Me.Name), ("emote", (long)emote), ("at", ServerTimestamp.Value))),
                Write.Update(MemberPath(Me.ClanId, Uid), D(("lastEmoteAt", ServerTimestamp.Value))));
        }

        public async Task<List<ClanEmote>> RecentEmotes(int limit = 12)
        {
            var docs = await Store.Run(new Query("emotes", ClanPath(Me.ClanId)).Order("at", true).Take(limit));
            var list = new List<ClanEmote>();
            foreach (var d in docs) list.Add(new ClanEmote { Uid = d.Str("uid"), Name = d.Str("name"), Emote = d.Int("emote"), At = d.Time("at") });
            return list;
        }

        public async Task<List<ClanInfo>> ClanRanking(int limit = 50)
        {
            var docs = await Store.Run(new Query("sl_clans").Order("trophies", true).Take(limit));
            var list = new List<ClanInfo>();
            foreach (var d in docs) list.Add(ToClan(d));
            return list;
        }

        // ───────────────────────────── weekly tournament ─────────────────────────────

        public async Task<TourneyEntry> MyEntry(int week)
        {
            var d = await Store.Get(TourneyEntry(week, Uid));
            return d == null ? null : new TourneyEntry { Uid = Uid, Name = d.Str("name"), Attempts = d.Int("attempts"), Best = d.Int("best") };
        }

        /// <summary>Uses up one of the week's three attempts (before the battle, so quitting still counts).</summary>
        public async Task<TourneyTicket> StartRun(int week)
        {
            var e = await Store.Get(TourneyEntry(week, Uid));
            int attempts = e == null ? 0 : e.Int("attempts");
            if (attempts >= TournamentWeek.Attempts) throw new InvalidOperationException("No attempts left this week");
            int n = attempts + 1, best = e == null ? 0 : e.Int("best");
            var entry = D(("name", Me.Name), ("attempts", (long)n), ("best", (long)best), ("updatedAt", ServerTimestamp.Value));
            await Store.Commit(
                e == null ? Write.Create(TourneyEntry(week, Uid), entry) : Write.Update(TourneyEntry(week, Uid), entry),
                Write.Create(TourneyRun(week, Uid, n), D(("uid", Uid), ("n", (long)n), ("status", "live"), ("score", 0L), ("stars", 0L),
                    ("destruction", 0L), ("ticks", 0L), ("hash", ""), ("commands", ""), ("createdAt", ServerTimestamp.Value))));
            return new TourneyTicket { Week = week, Attempt = n, PreviousBest = best, RunId = $"{Uid}_{n}" };
        }

        public async Task<int> FinishRun(TourneyTicket t, BattleOutcome o, IList<BattleCommand> commands)
        {
            int score = TournamentWeek.Score(o);
            int best = Math.Max(t.PreviousBest, score);
            await Store.Commit(
                Write.Update(TourneyRun(t.Week, Uid, t.Attempt), D(("status", "done"), ("score", (long)score), ("stars", (long)o.stars),
                    ("destruction", (long)o.destruction), ("ticks", (long)o.ticks), ("hash", o.hash), ("commands", CommandLog.Encode(commands)), ("finishedAt", ServerTimestamp.Value))),
                Write.Update(TourneyEntry(t.Week, Uid), D(("best", (long)best), ("lastRun", (long)t.Attempt), ("updatedAt", ServerTimestamp.Value))));
            return score;
        }

        public async Task<List<TourneyEntry>> Board(int week, int limit = 50)
        {
            var docs = await Store.Run(new Query("entries", "sl_tourney/" + TournamentWeek.DocId(week)).Order("best", true).Take(limit));
            var list = new List<TourneyEntry>();
            foreach (var d in docs) list.Add(new TourneyEntry { Uid = d.Id, Name = d.Str("name"), Attempts = d.Int("attempts"), Best = d.Int("best") });
            return list;
        }
    }
}
