using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

namespace SiegeLines.Online
{
    /// <summary>A Firestore document: its path ("sl_players/abc") and fields.</summary>
    public class Doc
    {
        public string Path;
        public Dictionary<string, object> Data = new Dictionary<string, object>();

        public string Id { get { int i = Path.LastIndexOf('/'); return i < 0 ? Path : Path.Substring(i + 1); } }

        public long Long(string k, long d = 0)
        {
            if (!Data.TryGetValue(k, out var v) || v == null) return d;
            if (v is long l) return l;
            if (v is int i) return i;
            if (v is double x) return (long)x;
            return long.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : d;
        }
        public int Int(string k, int d = 0) => (int)Long(k, d);
        public string Str(string k, string d = "") => Data.TryGetValue(k, out var v) && v is string s ? s : d;
        public bool Bool(string k, bool d = false) => Data.TryGetValue(k, out var v) && v is bool b ? b : d;
        public DateTime Time(string k) => Data.TryGetValue(k, out var v) && v is DateTime t ? t : DateTime.MinValue;
    }

    /// <summary>Put this in a write's data to have the server stamp its own clock (rules compare it with request.time).</summary>
    public sealed class ServerTimestamp
    {
        public static readonly ServerTimestamp Value = new ServerTimestamp();
        ServerTimestamp() { }
    }

    /// <summary>Firestore's "increment by" transform.</summary>
    public sealed class Increment
    {
        public readonly long By;
        public Increment(long by) { By = by; }
    }

    public enum WriteKind { Create, Set, Update, Delete }

    /// <summary>One write in an atomic commit. Update only touches the listed fields and needs the doc to exist.</summary>
    public class Write
    {
        public WriteKind Kind;
        public string Path;
        public Dictionary<string, object> Data;

        public static Write Create(string path, Dictionary<string, object> data) => new Write { Kind = WriteKind.Create, Path = path, Data = data };
        public static Write Set(string path, Dictionary<string, object> data) => new Write { Kind = WriteKind.Set, Path = path, Data = data };
        public static Write Update(string path, Dictionary<string, object> data) => new Write { Kind = WriteKind.Update, Path = path, Data = data };
        public static Write Delete(string path) => new Write { Kind = WriteKind.Delete, Path = path };
    }

    public class QueryFilter
    {
        public string Field, Op; // "==", ">=", "<=", "<", ">"
        public object Value;
    }

    /// <summary>A single-collection query (Firestore structuredQuery subset the game needs).</summary>
    public class Query
    {
        public string Parent = "";       // "" for top level, or a document path for a subcollection
        public string Collection;
        public readonly List<QueryFilter> Where = new List<QueryFilter>();
        public string OrderBy;
        public bool Descending;
        public int Limit = 50;

        public Query(string collection, string parent = "") { Collection = collection; Parent = parent ?? ""; }
        public Query Filter(string field, string op, object value) { Where.Add(new QueryFilter { Field = field, Op = op, Value = value }); return this; }
        public Query Order(string field, bool descending = false) { OrderBy = field; Descending = descending; return this; }
        public Query Take(int n) { Limit = n; return this; }
    }

    public class StoreException : Exception
    {
        public readonly int Status;
        public StoreException(int status, string message) : base(message) { Status = status; }
        public bool Denied => Status == 403;
        public bool Offline => Status == 0;
    }

    /// <summary>
    /// Where online data lives. <see cref="FirestoreStore"/> talks to Firebase over REST;
    /// <see cref="MemoryStore"/> keeps everything in memory (tests, screenshots, offline preview).
    /// </summary>
    public interface IDocStore
    {
        string Uid { get; }
        bool SignedIn { get; }
        Task<string> SignIn();
        Task<Doc> Get(string path);
        Task Commit(params Write[] writes);
        Task<List<Doc>> Run(Query q);
    }

    /// <summary>In-memory store with Firestore's write semantics (no security rules: those are tested in Node).</summary>
    public class MemoryStore : IDocStore
    {
        public readonly Dictionary<string, Doc> Docs = new Dictionary<string, Doc>();
        public string Uid { get; set; }
        public bool SignedIn => !string.IsNullOrEmpty(Uid);
        public DateTime Now = DateTime.UtcNow;
        /// <summary>Each commit moves the clock on a little, as real round trips would.</summary>
        public TimeSpan Tick = TimeSpan.FromSeconds(61);

        public MemoryStore(string uid = "local-player") { Uid = uid; }

        public Task<string> SignIn() => Task.FromResult(Uid);

        public Task<Doc> Get(string path) => Task.FromResult(Docs.TryGetValue(path, out var d) ? Copy(d) : null);

        public Task Commit(params Write[] writes)
        {
            foreach (var w in writes)
            {
                bool exists = Docs.ContainsKey(w.Path);
                if (w.Kind == WriteKind.Create && exists) throw new StoreException(409, $"{w.Path} already exists");
                if (w.Kind == WriteKind.Update && !exists) throw new StoreException(404, $"{w.Path} not found");
            }
            Now += Tick;
            foreach (var w in writes)
            {
                if (w.Kind == WriteKind.Delete) { Docs.Remove(w.Path); continue; }
                Doc d;
                if (w.Kind == WriteKind.Update) d = Docs[w.Path];
                else { d = new Doc { Path = w.Path }; Docs[w.Path] = d; }
                foreach (var kv in w.Data)
                {
                    object v = kv.Value;
                    if (v is ServerTimestamp) v = Now;
                    else if (v is Increment inc) v = (d.Data.TryGetValue(kv.Key, out var old) && old is long ol ? ol : 0L) + inc.By;
                    else if (v is int i) v = (long)i;
                    d.Data[kv.Key] = v;
                }
            }
            return Task.CompletedTask;
        }

        public Task<List<Doc>> Run(Query q)
        {
            string prefix = string.IsNullOrEmpty(q.Parent) ? q.Collection + "/" : q.Parent + "/" + q.Collection + "/";
            var list = new List<Doc>();
            foreach (var d in Docs.Values)
            {
                if (!d.Path.StartsWith(prefix, StringComparison.Ordinal) || d.Path.IndexOf('/', prefix.Length) >= 0) continue;
                bool ok = true;
                foreach (var f in q.Where) if (!Match(d, f)) { ok = false; break; }
                if (ok) list.Add(Copy(d));
            }
            if (!string.IsNullOrEmpty(q.OrderBy))
            {
                list.RemoveAll(d => !d.Data.ContainsKey(q.OrderBy));
                list.Sort((a, b) => Compare(a.Data[q.OrderBy], b.Data[q.OrderBy]) * (q.Descending ? -1 : 1));
            }
            if (list.Count > q.Limit) list.RemoveRange(q.Limit, list.Count - q.Limit);
            return Task.FromResult(list);
        }

        static bool Match(Doc d, QueryFilter f)
        {
            if (!d.Data.TryGetValue(f.Field, out var v)) return false;
            int c = Compare(v, f.Value is int i ? (long)i : f.Value);
            switch (f.Op)
            {
                case "==": return c == 0;
                case ">=": return c >= 0;
                case "<=": return c <= 0;
                case ">": return c > 0;
                case "<": return c < 0;
                default: return false;
            }
        }

        static int Compare(object a, object b)
        {
            if (a is long la && b is long lb) return la.CompareTo(lb);
            if (a is IConvertible && b is IConvertible && !(a is string) && !(b is string) && !(a is DateTime) && !(b is DateTime) && !(a is bool))
                return Convert.ToDouble(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(b, CultureInfo.InvariantCulture));
            if (a is DateTime ta && b is DateTime tb) return ta.CompareTo(tb);
            return string.CompareOrdinal(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture));
        }

        static Doc Copy(Doc d) => new Doc { Path = d.Path, Data = new Dictionary<string, object>(d.Data) };
    }
}
