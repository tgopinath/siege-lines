using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace SiegeLines.Online
{
    /// <summary>Where the game's Firebase lives. The web API key is public by design (it only names the project).</summary>
    public static class FirebaseConfig
    {
        public const string ProjectId = "gopinath-apps";
        public const string ApiKey = "AIzaSyAAfa2HyBS5G2Jduael4xCK-Dx2QNncWms";
    }

    /// <summary>Plain HTTP so the REST code can be pointed at the emulator or replaced in tests.</summary>
    public interface IHttp
    {
        Task<(int status, string body)> Send(string method, string url, string body, string contentType, string bearer);
    }

    /// <summary>UnityWebRequest transport (works on Android, in the editor and in batch-mode tests).</summary>
    public class UnityHttp : IHttp
    {
        public int TimeoutSeconds = 15;

        public Task<(int, string)> Send(string method, string url, string body, string contentType, string bearer)
        {
            var tcs = new TaskCompletionSource<(int, string)>();
            var req = new UnityWebRequest(url, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = TimeoutSeconds };
            if (body != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                req.SetRequestHeader("Content-Type", contentType ?? "application/json");
            }
            if (!string.IsNullOrEmpty(bearer)) req.SetRequestHeader("Authorization", "Bearer " + bearer);
            var op = req.SendWebRequest();
            op.completed += _ =>
            {
                int status = req.result == UnityWebRequest.Result.ConnectionError ? 0 : (int)req.responseCode;
                string text = req.downloadHandler != null ? req.downloadHandler.text : "";
                req.Dispose();
                tcs.TrySetResult((status, text));
            };
            return tcs.Task;
        }
    }

    /// <summary>
    /// Firestore over REST with Firebase anonymous sign-in (Identity Toolkit REST API). No SDK:
    /// a few UnityWebRequests. Security comes from the rules block in firebase/sl.rules.
    /// </summary>
    public class FirestoreStore : IDocStore
    {
        readonly IHttp http;
        readonly string projectId, apiKey;
        readonly string emulatorHost; // e.g. "127.0.0.1" (Firestore on 8080, Auth on 9099) or null for production
        readonly int firestorePort, authPort;
        readonly bool persist;

        string idToken, refreshToken;
        DateTime tokenExpires;
        public string Uid { get; private set; }
        public bool SignedIn => !string.IsNullOrEmpty(idToken);

        const string PrefRefresh = "sl.refresh", PrefUid = "sl.uid";

        public FirestoreStore(IHttp http = null, string projectId = FirebaseConfig.ProjectId, string apiKey = FirebaseConfig.ApiKey,
                              string emulatorHost = null, int firestorePort = 8080, int authPort = 9099, bool persist = true)
        {
            this.http = http ?? new UnityHttp();
            this.projectId = projectId; this.apiKey = apiKey;
            this.emulatorHost = emulatorHost; this.firestorePort = firestorePort; this.authPort = authPort;
            this.persist = persist && emulatorHost == null;
        }

        string AuthBase => emulatorHost != null ? $"http://{emulatorHost}:{authPort}/identitytoolkit.googleapis.com/v1" : "https://identitytoolkit.googleapis.com/v1";
        string TokenUrl => (emulatorHost != null ? $"http://{emulatorHost}:{authPort}/securetoken.googleapis.com" : "https://securetoken.googleapis.com") + "/v1/token?key=" + apiKey;
        string Root => (emulatorHost != null ? $"http://{emulatorHost}:{firestorePort}" : "https://firestore.googleapis.com") + $"/v1/projects/{projectId}/databases/(default)/documents";
        string DocName(string path) => $"projects/{projectId}/databases/(default)/documents/{path}";

        // ───────────────────────────── auth ─────────────────────────────

        /// <summary>Anonymous account, kept across launches through its refresh token.</summary>
        public async Task<string> SignIn()
        {
            if (SignedIn && DateTime.UtcNow < tokenExpires) return Uid;
            if (refreshToken == null && persist) { refreshToken = PlayerPrefs.GetString(PrefRefresh, null); if (refreshToken == "") refreshToken = null; }
            if (refreshToken != null)
            {
                var (st, body) = await http.Send("POST", TokenUrl, "grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(refreshToken),
                                                 "application/x-www-form-urlencoded", null);
                if (st == 200 && Json.Parse(body) is Dictionary<string, object> r)
                {
                    idToken = (string)r["id_token"]; refreshToken = (string)r["refresh_token"]; Uid = (string)r["user_id"];
                    tokenExpires = DateTime.UtcNow.AddSeconds(Seconds(r, "expires_in") - 120);
                    Save();
                    return Uid;
                }
                if (st == 0) throw new StoreException(0, "No connection");
                refreshToken = null; // revoked or from another project: start a fresh account
            }
            var (status, text) = await http.Send("POST", AuthBase + "/accounts:signUp?key=" + apiKey, "{\"returnSecureToken\":true}", "application/json", null);
            if (status != 200) throw new StoreException(status, "Sign-in failed: " + Error(text));
            var res = (Dictionary<string, object>)Json.Parse(text);
            idToken = (string)res["idToken"]; refreshToken = (string)res["refreshToken"]; Uid = (string)res["localId"];
            tokenExpires = DateTime.UtcNow.AddSeconds(Seconds(res, "expiresIn") - 120);
            Save();
            return Uid;
        }

        static double Seconds(Dictionary<string, object> r, string k) =>
            r.TryGetValue(k, out var v) && double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 3600;

        void Save()
        {
            if (!persist) return;
            PlayerPrefs.SetString(PrefRefresh, refreshToken);
            PlayerPrefs.SetString(PrefUid, Uid);
            PlayerPrefs.Save();
        }

        async Task<string> Token()
        {
            if (!SignedIn || DateTime.UtcNow >= tokenExpires) await SignIn();
            return idToken;
        }

        static string Error(string body)
        {
            try
            {
                if (Json.Parse(body) is Dictionary<string, object> d && d.TryGetValue("error", out var e) && e is Dictionary<string, object> ed)
                    return Convert.ToString(ed.TryGetValue("message", out var m) ? m : ed, CultureInfo.InvariantCulture);
            }
            catch (Exception) { }
            return body != null && body.Length > 200 ? body.Substring(0, 200) : body;
        }

        // ───────────────────────────── documents ─────────────────────────────

        public async Task<Doc> Get(string path)
        {
            var (st, body) = await http.Send("GET", Root + "/" + path, null, null, await Token());
            if (st == 404) return null;
            if (st != 200) throw new StoreException(st, Error(body));
            return FromRest((Dictionary<string, object>)Json.Parse(body));
        }

        public async Task Commit(params Write[] writes)
        {
            var list = new List<object>();
            foreach (var w in writes) list.Add(ToRest(w));
            var payload = new Dictionary<string, object> { ["writes"] = list };
            var url = (emulatorHost != null ? $"http://{emulatorHost}:{firestorePort}" : "https://firestore.googleapis.com") + $"/v1/projects/{projectId}/databases/(default)/documents:commit";
            var (st, body) = await http.Send("POST", url, Json.Write(payload), "application/json", await Token());
            if (st != 200) throw new StoreException(st == 400 && body.Contains("FAILED_PRECONDITION") ? 409 : st, Error(body));
        }

        public async Task<List<Doc>> Run(Query q)
        {
            var sq = new Dictionary<string, object>
            {
                ["from"] = new List<object> { new Dictionary<string, object> { ["collectionId"] = q.Collection } },
                ["limit"] = q.Limit,
            };
            if (q.Where.Count > 0)
            {
                var filters = new List<object>();
                foreach (var f in q.Where)
                    filters.Add(new Dictionary<string, object>
                    {
                        ["fieldFilter"] = new Dictionary<string, object>
                        {
                            ["field"] = new Dictionary<string, object> { ["fieldPath"] = f.Field },
                            ["op"] = OpName(f.Op),
                            ["value"] = ToValue(f.Value),
                        }
                    });
                sq["where"] = filters.Count == 1 ? filters[0]
                    : new Dictionary<string, object> { ["compositeFilter"] = new Dictionary<string, object> { ["op"] = "AND", ["filters"] = filters } };
            }
            if (!string.IsNullOrEmpty(q.OrderBy))
                sq["orderBy"] = new List<object> { new Dictionary<string, object>
                {
                    ["field"] = new Dictionary<string, object> { ["fieldPath"] = q.OrderBy },
                    ["direction"] = q.Descending ? "DESCENDING" : "ASCENDING",
                } };
            string url = Root + (string.IsNullOrEmpty(q.Parent) ? "" : "/" + q.Parent) + ":runQuery";
            var (st, body) = await http.Send("POST", url, Json.Write(new Dictionary<string, object> { ["structuredQuery"] = sq }), "application/json", await Token());
            if (st != 200) throw new StoreException(st, Error(body));
            var result = new List<Doc>();
            foreach (var row in (List<object>)Json.Parse(body))
                if (row is Dictionary<string, object> r && r.TryGetValue("document", out var d) && d is Dictionary<string, object> dd)
                    result.Add(FromRest(dd));
            return result;
        }

        static string OpName(string op)
        {
            switch (op)
            {
                case "==": return "EQUAL";
                case ">=": return "GREATER_THAN_OR_EQUAL";
                case "<=": return "LESS_THAN_OR_EQUAL";
                case ">": return "GREATER_THAN";
                case "<": return "LESS_THAN";
                default: throw new ArgumentException("unsupported operator " + op);
            }
        }

        // ───────────────────────────── value mapping ─────────────────────────────

        Dictionary<string, object> ToRest(Write w)
        {
            if (w.Kind == WriteKind.Delete) return new Dictionary<string, object> { ["delete"] = DocName(w.Path) };
            var fields = new Dictionary<string, object>();
            var transforms = new List<object>();
            var mask = new List<object>();
            foreach (var kv in w.Data)
            {
                if (kv.Value is ServerTimestamp)
                    transforms.Add(new Dictionary<string, object> { ["fieldPath"] = kv.Key, ["setToServerValue"] = "REQUEST_TIME" });
                else if (kv.Value is Increment inc)
                    transforms.Add(new Dictionary<string, object> { ["fieldPath"] = kv.Key, ["increment"] = ToValue(inc.By) });
                else { fields[kv.Key] = ToValue(kv.Value); mask.Add(kv.Key); }
            }
            var o = new Dictionary<string, object> { ["update"] = new Dictionary<string, object> { ["name"] = DocName(w.Path), ["fields"] = fields } };
            if (w.Kind == WriteKind.Update) o["updateMask"] = new Dictionary<string, object> { ["fieldPaths"] = mask };
            if (w.Kind == WriteKind.Create) o["currentDocument"] = new Dictionary<string, object> { ["exists"] = false };
            if (w.Kind == WriteKind.Update) o["currentDocument"] = new Dictionary<string, object> { ["exists"] = true };
            if (transforms.Count > 0) o["updateTransforms"] = transforms;
            return o;
        }

        public static Dictionary<string, object> ToValue(object v)
        {
            switch (v)
            {
                case null: return new Dictionary<string, object> { ["nullValue"] = null };
                case string s: return new Dictionary<string, object> { ["stringValue"] = s };
                case bool b: return new Dictionary<string, object> { ["booleanValue"] = b };
                case int i: return new Dictionary<string, object> { ["integerValue"] = i.ToString(CultureInfo.InvariantCulture) };
                case long l: return new Dictionary<string, object> { ["integerValue"] = l.ToString(CultureInfo.InvariantCulture) };
                case double d: return new Dictionary<string, object> { ["doubleValue"] = d };
                case float f: return new Dictionary<string, object> { ["doubleValue"] = (double)f };
                case DateTime t: return new Dictionary<string, object> { ["timestampValue"] = t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture) };
                case IDictionary<string, object> m:
                    {
                        var f = new Dictionary<string, object>();
                        foreach (var kv in m) f[kv.Key] = ToValue(kv.Value);
                        return new Dictionary<string, object> { ["mapValue"] = new Dictionary<string, object> { ["fields"] = f } };
                    }
                case System.Collections.IEnumerable e:
                    {
                        var vals = new List<object>();
                        foreach (var x in e) vals.Add(ToValue(x));
                        return new Dictionary<string, object> { ["arrayValue"] = new Dictionary<string, object> { ["values"] = vals } };
                    }
                default: return new Dictionary<string, object> { ["stringValue"] = Convert.ToString(v, CultureInfo.InvariantCulture) };
            }
        }

        public static object FromValue(Dictionary<string, object> v)
        {
            foreach (var kv in v)
            {
                switch (kv.Key)
                {
                    case "nullValue": return null;
                    case "stringValue": return (string)kv.Value;
                    case "booleanValue": return (bool)kv.Value;
                    case "integerValue": return long.Parse(Convert.ToString(kv.Value, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                    case "doubleValue": return Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
                    case "timestampValue": return DateTime.Parse((string)kv.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                    case "mapValue":
                        {
                            var m = new Dictionary<string, object>();
                            if (kv.Value is Dictionary<string, object> mv && mv.TryGetValue("fields", out var fo) && fo is Dictionary<string, object> fields)
                                foreach (var f in fields) m[f.Key] = FromValue((Dictionary<string, object>)f.Value);
                            return m;
                        }
                    case "arrayValue":
                        {
                            var l = new List<object>();
                            if (kv.Value is Dictionary<string, object> av && av.TryGetValue("values", out var vo) && vo is List<object> vals)
                                foreach (var x in vals) l.Add(FromValue((Dictionary<string, object>)x));
                            return l;
                        }
                }
            }
            return null;
        }

        static Doc FromRest(Dictionary<string, object> d)
        {
            string name = (string)d["name"];
            int i = name.IndexOf("/documents/", StringComparison.Ordinal);
            var doc = new Doc { Path = i >= 0 ? name.Substring(i + "/documents/".Length) : name };
            if (d.TryGetValue("fields", out var f) && f is Dictionary<string, object> fields)
                foreach (var kv in fields) doc.Data[kv.Key] = FromValue((Dictionary<string, object>)kv.Value);
            return doc;
        }
    }
}
