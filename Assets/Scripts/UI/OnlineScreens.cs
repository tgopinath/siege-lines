using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SiegeLines.Core;
using SiegeLines.Gameplay;
using SiegeLines.Online;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SiegeLines.UI
{
    /// <summary>
    /// Base for the online pages: a dark backdrop over the menu battle, a back arrow, a title, a
    /// status line, and a helper that runs a network call with "working…" and friendly errors.
    /// </summary>
    public abstract class OnlinePage : UiScreen
    {
        protected Text StatusText;
        protected Text TitleText;
        public bool Busy { get; private set; }
        public string Status => StatusText != null ? StatusText.text : "";

        protected abstract string Title { get; }

        protected override void Build()
        {
            var bg = Ui.Image("Backdrop", Root, null, new Color(0.07f, 0.09f, 0.17f, 1f), raycast: true);
            bg.rectTransform.Fill();
            var back = Ui.IconButton("Back", Safe, UiSprites.Back(), Theme.Neutral, () => Flow.Back());
            ((RectTransform)back.transform).Place(new Vector2(0f, 1f), new Vector2(28f, -28f), new Vector2(140f, 140f), new Vector2(0f, 1f));
            TitleText = Ui.Label("Title", Safe, Title, Theme.H1);
            TitleText.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(40f, -40f), new Vector2(760f, 120f), new Vector2(0.5f, 1f));
            StatusText = Ui.Label("Status", Safe, "", Theme.Small, Theme.TextDim, bold: false);
            StatusText.rectTransform.Place(new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(1000f, 64f), new Vector2(0.5f, 0f));
            BuildPage();
        }

        protected abstract void BuildPage();

        /// <summary>Runs a network step; shows progress, turns failures into plain words.</summary>
        protected async void Do(Func<Task> work, string busy = "Working…")
        {
            if (Busy) return;
            Busy = true;
            StatusText.text = busy;
            try
            {
                await work();
                if (this != null && StatusText.text == busy) StatusText.text = "";
            }
            catch (Exception e)
            {
                if (this != null) StatusText.text = OnlineErrors.Describe(e);
                Debug.LogWarning("[SiegeLines] Online: " + e.Message);
            }
            finally { Busy = false; }
        }

        /// <summary>A vertical scrolling list. Rows are added with <see cref="Row"/>.</summary>
        protected static RectTransform List(string name, RectTransform parent, Vector2 pos, Vector2 size, Vector2 anchor)
        {
            var view = Ui.Image(name, parent, UiSprites.Rounded(30), new Color(0f, 0f, 0f, 0.22f), raycast: true);
            view.rectTransform.Place(anchor, pos, size, new Vector2(0.5f, anchor.y));
            view.gameObject.AddComponent<RectMask2D>();
            var content = Ui.Rect("Content", view.transform);
            content.anchorMin = new Vector2(0f, 1f); content.anchorMax = new Vector2(1f, 1f); content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = content.offsetMax = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 12f; layout.padding = new RectOffset(16, 16, 16, 16);
            layout.childControlHeight = true; layout.childControlWidth = true; layout.childForceExpandHeight = false; layout.childForceExpandWidth = true;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var sr = view.gameObject.AddComponent<ScrollRect>();
            sr.content = content; sr.viewport = view.rectTransform; sr.horizontal = false; sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 40f;
            return content;
        }

        protected static RectTransform Row(RectTransform list, float height = 140f, Color? color = null)
        {
            var row = Ui.Panel("Row", list, color ?? new Color(1f, 1f, 1f, 0.07f), 26);
            row.raycastTarget = false;
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = height; le.minHeight = height;
            return row.rectTransform;
        }

        protected static void Clear(RectTransform list)
        {
            for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);
        }

        protected static Text Cell(RectTransform row, string text, float x, float w, int size = Theme.Small, TextAnchor align = TextAnchor.MiddleLeft, Color? color = null, bool bold = false)
        {
            var t = Ui.Label("Cell", row, text, size, color ?? Theme.Text, align, bold, shadow: false);
            t.rectTransform.anchorMin = new Vector2(0f, 0f); t.rectTransform.anchorMax = new Vector2(0f, 1f);
            t.rectTransform.pivot = new Vector2(0f, 0.5f);
            t.rectTransform.anchoredPosition = new Vector2(x, 0f);
            t.rectTransform.sizeDelta = new Vector2(w, 0f);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.resizeTextForBestFit = true; t.resizeTextMinSize = Theme.Tiny - 6; t.resizeTextMaxSize = size;
            return t;
        }

        protected static Button SmallButton(string name, RectTransform row, string label, Color c, Action a, float rightInset, float w = 200f)
        {
            var b = Ui.Button(name, row, label, c, a, fontSize: Theme.Tiny);
            ((RectTransform)b.transform).Place(new Vector2(1f, 0.5f), new Vector2(-rightInset, 0f), new Vector2(w, 104f), new Vector2(1f, 0.5f));
            return b;
        }

        protected static InputField Input(string name, Transform parent, string placeholder, int limit)
        {
            var bg = Ui.Panel(name, parent, new Color(1f, 1f, 1f, 0.12f), 28);
            var field = bg.gameObject.AddComponent<InputField>();
            var text = Ui.Label("Text", bg.transform, "", Theme.Body, Theme.Text, TextAnchor.MiddleLeft, bold: false, shadow: false);
            text.rectTransform.Fill(30, 0, 30, 0);
            text.supportRichText = false;
            ((Baniantree.LangText)text).Fixed = "en"; // what the player types stays as typed
            var ph = Ui.Label("Placeholder", bg.transform, placeholder, Theme.Body, new Color(1f, 1f, 1f, 0.4f), TextAnchor.MiddleLeft, bold: false, shadow: false);
            ph.rectTransform.Fill(30, 0, 30, 0);
            field.textComponent = text; field.placeholder = ph; field.characterLimit = limit; field.targetGraphic = bg;
            field.lineType = InputField.LineType.SingleLine;
            return field;
        }

        protected static string Stars(int n) => new string('★', Mathf.Clamp(n, 0, 3)) + new string('☆', 3 - Mathf.Clamp(n, 0, 3));

        protected static string Ago(DateTime when)
        {
            if (when == DateTime.MinValue) return "";
            var d = DateTime.UtcNow - when;
            if (d.TotalMinutes < 1) return "just now";
            if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
            if (d.TotalDays < 1) return $"{(int)d.TotalHours} h ago";
            return $"{(int)d.TotalDays} d ago";
        }
    }

    public static class OnlineErrors
    {
        public static string Describe(Exception e)
        {
            if (e is AggregateException ag && ag.InnerException != null) e = ag.InnerException;
            if (e is StoreException se)
            {
                if (se.Offline) return "No connection. Check your internet and try again.";
                if (se.Denied) return "The server refused that change.";
                if (se.Status == 409) return "That was already done.";
                return "Server error " + se.Status + ". Try again in a moment.";
            }
            if (e is InvalidOperationException || e is ArgumentException) return e.Message;
            return "Something went wrong. Try again.";
        }
    }

    // ───────────────────────────── mini map ─────────────────────────────

    /// <summary>
    /// The defence half of the battle map drawn in the UI: one marker per building (type letter or
    /// icon, level pips). Tapping reports the ground position, so the base editor can select and move.
    /// </summary>
    public class MiniMap : MonoBehaviour, IPointerClickHandler
    {
        public const float MinX = -4.6f, MaxX = 4.6f, MinZ = -0.4f, MaxZ = 7.5f;
        RectTransform rt;
        readonly List<GameObject> markers = new List<GameObject>();
        public Action<Vector2> Tapped;
        public int Selected = -1;

        public static MiniMap Create(string name, RectTransform parent, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var bg = Ui.Image(name, parent, UiSprites.Rounded(34), new Color(0.30f, 0.42f, 0.27f, 1f), raycast: true);
            bg.rectTransform.Place(anchor, pos, size, new Vector2(0.5f, anchor.y));
            var m = bg.gameObject.AddComponent<MiniMap>();
            m.rt = bg.rectTransform;
            // the attacker comes from the bottom edge
            var edge = Ui.Image("Front", bg.transform, UiSprites.Gradient(0.5f, 0f), new Color(0.85f, 0.3f, 0.25f, 0.5f));
            edge.rectTransform.anchorMin = new Vector2(0f, 0f); edge.rectTransform.anchorMax = new Vector2(1f, 0f);
            edge.rectTransform.pivot = new Vector2(0.5f, 0f); edge.rectTransform.sizeDelta = new Vector2(0f, 60f);
            var lbl = Ui.Label("FrontLabel", bg.transform, "attackers come from here", Theme.Tiny, new Color(1f, 1f, 1f, 0.6f), bold: false, shadow: false);
            lbl.rectTransform.Place(new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(700f, 44f), new Vector2(0.5f, 0f));
            return m;
        }

        public Vector2 ToLocal(Vector2 world)
        {
            var r = rt.rect;
            return new Vector2(Mathf.Lerp(r.xMin, r.xMax, Mathf.InverseLerp(MinX, MaxX, world.x)), Mathf.Lerp(r.yMin, r.yMax, Mathf.InverseLerp(MinZ, MaxZ, world.y)));
        }

        public Vector2 ToWorld(Vector2 local)
        {
            var r = rt.rect;
            return new Vector2(Mathf.Lerp(MinX, MaxX, Mathf.InverseLerp(r.xMin, r.xMax, local.x)), Mathf.Lerp(MinZ, MaxZ, Mathf.InverseLerp(r.yMin, r.yMax, local.y)));
        }

        public static Color ColorOf(BuildingType t)
        {
            switch (t)
            {
                case BuildingType.Headquarters: return new Color(0.95f, 0.72f, 0.18f);
                case BuildingType.Factory: return new Color(0.35f, 0.70f, 0.40f);
                case BuildingType.Tower: return new Color(0.55f, 0.58f, 0.66f);
                case BuildingType.Ballista: return new Color(0.92f, 0.52f, 0.22f);
                case BuildingType.Bastion: return new Color(0.58f, 0.42f, 0.86f);
                case BuildingType.Beacon: return new Color(0.92f, 0.34f, 0.30f);
                default: return new Color(0.30f, 0.52f, 0.92f);
            }
        }

        public static string ShortName(BuildingType t)
        {
            switch (t)
            {
                case BuildingType.Headquarters: return "HQ";
                case BuildingType.Factory: return "F";
                case BuildingType.Tower: return "T";
                case BuildingType.Barracks: return "B";
                default: return "";
            }
        }

        public static Sprite IconOf(BuildingType t)
        {
            switch (t)
            {
                case BuildingType.Ballista: return UiSprites.Ballista();
                case BuildingType.Bastion: return UiSprites.Bastion();
                case BuildingType.Beacon: return UiSprites.Beacon();
                default: return null;
            }
        }

        public void Show(DefenseLayout layout)
        {
            foreach (var g in markers) Destroy(g);
            markers.Clear();
            if (layout == null) return;
            float size = Mathf.Min(rt.rect.width, rt.rect.height) * 0.12f;
            if (size <= 1f) size = 90f;
            for (int i = 0; i < layout.buildings.Count; i++)
            {
                var b = layout.buildings[i];
                var root = Ui.Rect("B" + i, rt);
                root.Place(new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(size, size));
                root.anchoredPosition = ToLocal(b.Position) - rt.rect.center;
                if (i == Selected)
                {
                    var ring = Ui.Image("Ring", root, UiSprites.Circle(), Theme.Gold);
                    ring.rectTransform.Fill(-12, -12, -12, -12);
                }
                var disc = Ui.Image("Disc", root, UiSprites.Circle(), ColorOf(b.type));
                disc.rectTransform.Fill();
                var icon = IconOf(b.type);
                if (icon != null)
                {
                    var ic = Ui.Image("Icon", root, icon, Theme.Text);
                    ic.preserveAspect = true; ic.rectTransform.Fill(size * 0.18f, size * 0.18f, size * 0.18f, size * 0.18f);
                }
                else
                {
                    var t = Ui.Label("Type", root, ShortName(b.type), Mathf.RoundToInt(size * 0.42f), Theme.Text);
                    t.rectTransform.Fill();
                }
                for (int l = 0; l < b.level; l++)
                {
                    var pip = Ui.Image("Pip", root, UiSprites.Circle(), Theme.Text);
                    pip.rectTransform.Place(new Vector2(0.5f, 0f), new Vector2((l - (b.level - 1) * 0.5f) * size * 0.26f, -size * 0.2f), new Vector2(size * 0.2f, size * 0.2f));
                }
                markers.Add(root.gameObject);
            }
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (Tapped == null) return;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.position, e.pressEventCamera, out var local))
                Tapped(ToWorld(local));
        }

        /// <summary>Same as a tap at a ground position (tests).</summary>
        public void TapAt(Vector2 world) => Tapped?.Invoke(world);
    }

    // ───────────────────────────── hub ─────────────────────────────

    /// <summary>Online home: your trophies and clan, find an opponent, your base, defence log, clan, tournament.</summary>
    public class OnlineHubScreen : OnlinePage
    {
        protected override string Title => "ONLINE";
        Text nameText, trophyText, clanText, logBadge;
        GameObject badge;

        protected override void BuildPage()
        {
            var card = Ui.Panel("Profile", Safe, Theme.Panel, 36);
            card.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -200f), new Vector2(980f, 250f), new Vector2(0.5f, 1f));
            nameText = Ui.Label("Name", card.transform, "Connecting…", Theme.H2, Theme.Text, TextAnchor.MiddleLeft);
            nameText.rectTransform.Place(new Vector2(0f, 1f), new Vector2(40f, -30f), new Vector2(620f, 90f), new Vector2(0f, 1f));
            clanText = Ui.Label("Clan", card.transform, "", Theme.Small, Theme.TextDim, TextAnchor.MiddleLeft, bold: false);
            clanText.rectTransform.Place(new Vector2(0f, 0f), new Vector2(40f, 34f), new Vector2(620f, 70f), new Vector2(0f, 0f));
            var tIcon = Ui.Image("TrophyIcon", card.transform, UiSprites.Trophy(), Theme.Gold);
            tIcon.rectTransform.Place(new Vector2(1f, 0.5f), new Vector2(-250f, 0f), new Vector2(90f, 90f), new Vector2(1f, 0.5f));
            trophyText = Ui.Label("Trophies", card.transform, "—", Theme.H1, Theme.Gold, TextAnchor.MiddleLeft);
            trophyText.rectTransform.Place(new Vector2(1f, 0.5f), new Vector2(-30f, 0f), new Vector2(220f, 110f), new Vector2(1f, 0.5f));

            var find = Ui.Button("FindOpponent", Safe, "FIND OPPONENT", Theme.Primary, () => Flow.ShowOpponent(), UiSprites.Swords(), Theme.H2);
            ((RectTransform)find.transform).Place(new Vector2(0.5f, 1f), new Vector2(0f, -490f), new Vector2(940f, 220f), new Vector2(0.5f, 1f));
            var hint = Ui.Label("FindHint", Safe, "Attack a real player's base near your trophies. Your own base defends itself while you're away.",
                                Theme.Tiny, Theme.TextDim, bold: false);
            hint.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -722f), new Vector2(940f, 90f), new Vector2(0.5f, 1f));

            float w = 460f, h = 250f, gap = 20f;
            Button Tile(string name, string label, Sprite icon, Color c, Action a, int col, int row)
            {
                var b = Ui.Button(name, Safe, "", c, a);
                ((RectTransform)b.transform).Place(new Vector2(0.5f, 1f), new Vector2((col == 0 ? -1 : 1) * (w + gap) * 0.5f, -830f - row * (h + gap)), new Vector2(w, h), new Vector2(0.5f, 1f));
                var content = b.transform.Find("Content");
                var ic = Ui.Image("Icon", content, icon, Theme.Text);
                ic.preserveAspect = true;
                ic.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(100f, 100f), new Vector2(0.5f, 1f));
                var l = content.Find("Label").GetComponent<Text>();
                l.text = label; l.fontSize = Theme.Body;
                l.rectTransform.Place(new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(w - 30f, 70f), new Vector2(0.5f, 0f));
                return b;
            }
            Tile("MyBase", "My base", UiSprites.Castle(), Theme.Secondary, () => Flow.ShowBaseEditor(), 0, 0);
            var log = Tile("DefenseLog", "Defense log", UiSprites.Scroll(), Theme.Secondary, () => Flow.ShowDefenseLog(), 1, 0);
            Tile("Clan", "Clan", UiSprites.Crest(), Theme.Secondary, () => Flow.ShowClan(), 0, 1);
            Tile("Tournament", "Tournament", UiSprites.Trophy(), Theme.Secondary, () => Flow.ShowTournament(), 1, 1);
            var bimg = Ui.Image("Badge", log.transform, UiSprites.Circle(), Theme.Bad);
            bimg.rectTransform.Place(new Vector2(1f, 1f), new Vector2(8f, 8f), new Vector2(64f, 64f), new Vector2(1f, 1f));
            badge = bimg.gameObject;
            logBadge = Ui.Label("Count", bimg.transform, "", Theme.Tiny);
            logBadge.rectTransform.Fill();
            badge.SetActive(false);

            var retry = Ui.Button("Retry", Safe, "Retry", Theme.Neutral, () => Refresh(), fontSize: Theme.Small);
            ((RectTransform)retry.transform).Place(new Vector2(0.5f, 0f), new Vector2(0f, 100f), new Vector2(300f, 110f), new Vector2(0.5f, 0f));
            retry.gameObject.SetActive(false);
            retryButton = retry.gameObject;
        }

        GameObject retryButton;

        protected override void OnShow() => Refresh();

        public void Refresh()
        {
            retryButton.SetActive(false);
            Do(async () =>
            {
                try { await Flow.ConnectOnline(); }
                catch (Exception) { if (this != null) retryButton.SetActive(true); throw; }
                var me = Flow.Online.Me;
                nameText.text = me.Name;
                trophyText.text = me.Trophies.ToString("N0");
                var clan = await Flow.Online.MyClan();
                clanText.text = clan != null ? $"Clan: {clan.Name}" : "No clan yet";
                var log = await Flow.Online.DefenseLog();
                int fresh = 0;
                foreach (var r in log) if (!r.Applied && r.Done) fresh++;
                badge.SetActive(fresh > 0);
                logBadge.text = fresh.ToString();
            }, "Connecting…");
        }
    }

    // ───────────────────────────── find opponent ─────────────────────────────

    public class OpponentScreen : OnlinePage
    {
        protected override string Title => "OPPONENT";
        Text nameText, infoText, stakesText;
        MiniMap map;
        Button attack, next;
        public Opponent Current { get; private set; }
        readonly HashSet<string> skipped = new HashSet<string>();

        protected override void BuildPage()
        {
            var card = Ui.Panel("Card", Safe, Theme.Panel, 36);
            card.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -190f), new Vector2(980f, 250f), new Vector2(0.5f, 1f));
            nameText = Ui.Label("Name", card.transform, "Searching…", Theme.H2, Theme.Text, TextAnchor.MiddleLeft);
            nameText.rectTransform.Place(new Vector2(0f, 1f), new Vector2(40f, -24f), new Vector2(900f, 90f), new Vector2(0f, 1f));
            infoText = Ui.Label("Info", card.transform, "", Theme.Small, Theme.TextDim, TextAnchor.MiddleLeft, bold: false);
            infoText.rectTransform.Place(new Vector2(0f, 1f), new Vector2(40f, -112f), new Vector2(900f, 56f), new Vector2(0f, 1f));
            stakesText = Ui.Label("Stakes", card.transform, "", Theme.Small, Theme.Gold, TextAnchor.MiddleLeft);
            stakesText.rectTransform.Place(new Vector2(0f, 1f), new Vector2(40f, -172f), new Vector2(900f, 56f), new Vector2(0f, 1f));

            map = MiniMap.Create("Map", Safe, new Vector2(0.5f, 1f), new Vector2(0f, -470f), new Vector2(980f, 780f));

            attack = Ui.Button("Attack", Safe, "ATTACK", Theme.Primary, () => Attack(), UiSprites.Swords(), Theme.H2);
            ((RectTransform)attack.transform).Place(new Vector2(0.5f, 0f), new Vector2(-170f, 110f), new Vector2(600f, 200f), new Vector2(0.5f, 0f));
            next = Ui.Button("Next", Safe, "Next", Theme.Secondary, () => Find(), UiSprites.Restart(), Theme.Body);
            ((RectTransform)next.transform).Place(new Vector2(0.5f, 0f), new Vector2(330f, 110f), new Vector2(320f, 200f), new Vector2(0.5f, 0f));
            var note = Ui.Label("Note", Safe, "One attack per version of each base. Leaving a battle counts as the result so far.", Theme.Tiny, Theme.TextDim, bold: false);
            note.rectTransform.Place(new Vector2(0.5f, 0f), new Vector2(0f, 320f), new Vector2(960f, 80f), new Vector2(0.5f, 0f));
        }

        protected override void OnShow() { skipped.Clear(); Find(); }

        public void Find()
        {
            if (Current != null) skipped.Add(OnlineService.AttackId(Flow.Online.Uid, Current.Uid, Current.Version));
            Current = null;
            attack.interactable = false;
            Do(async () =>
            {
                await Flow.ConnectOnline();
                var o = await Flow.Online.FindOpponent(skipped);
                Current = o;
                if (o == null)
                {
                    nameText.text = "No opponent found";
                    infoText.text = "Nobody near your trophies has a base you haven't attacked yet.";
                    stakesText.text = "";
                    map.Show(null);
                    return;
                }
                var me = Flow.Online.Me;
                nameText.text = o.Name;
                infoText.text = $"{o.Trophies:N0} trophies · {o.Layout.buildings.Count} buildings · base v{o.Version}";
                stakesText.text = $"3★ +{Trophies.Delta(me.Trophies, o.Trophies, 3)}   ·   0★ {Trophies.Delta(me.Trophies, o.Trophies, 0)} trophies";
                map.Show(o.Layout);
                attack.interactable = true;
            }, "Searching…");
        }

        void Attack()
        {
            var o = Current;
            if (o == null) return;
            attack.interactable = false;
            Do(async () =>
            {
                var ticket = await Flow.Online.StartAttack(o);
                Flow.PlayOnlineAttack(ticket);
            }, "Starting the attack…");
        }
    }

    // ───────────────────────────── base editor ─────────────────────────────

    public class BaseEditorScreen : OnlinePage
    {
        protected override string Title => "MY BASE";
        MiniMap map;
        Text budgetText, typeText, levelText, errorText, versionText;
        public DefenseLayout Layout { get; private set; } = LayoutRules.Starter();
        public int Selected => map.Selected;
        static readonly BuildingType[] Types =
            { BuildingType.Barracks, BuildingType.Factory, BuildingType.Tower, BuildingType.Ballista, BuildingType.Bastion, BuildingType.Beacon, BuildingType.Headquarters };

        protected override void BuildPage()
        {
            budgetText = Ui.Label("Budget", Safe, "", Theme.Body, Theme.Gold);
            budgetText.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -170f), new Vector2(980f, 70f), new Vector2(0.5f, 1f));
            map = MiniMap.Create("Map", Safe, new Vector2(0.5f, 1f), new Vector2(0f, -250f), new Vector2(1000f, 790f));
            map.Tapped = OnTap;
            var hint = Ui.Label("Hint", Safe, "Tap a building to pick it. Tap open ground to move it there.", Theme.Tiny, Theme.TextDim, bold: false);
            hint.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -1048f), new Vector2(980f, 50f), new Vector2(0.5f, 1f));

            // type row
            float y = -1110f;
            var prev = Ui.Button("TypePrev", Safe, "<", Theme.Neutral, () => CycleType(-1), fontSize: Theme.Body);
            ((RectTransform)prev.transform).Place(new Vector2(0.5f, 1f), new Vector2(-400f, y), new Vector2(160f, 130f), new Vector2(0.5f, 1f));
            typeText = Ui.Label("Type", Safe, "", Theme.Body);
            typeText.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(-160f, y), new Vector2(300f, 130f), new Vector2(0.5f, 1f));
            var nxt = Ui.Button("TypeNext", Safe, ">", Theme.Neutral, () => CycleType(1), fontSize: Theme.Body);
            ((RectTransform)nxt.transform).Place(new Vector2(0.5f, 1f), new Vector2(80f, y), new Vector2(160f, 130f), new Vector2(0.5f, 1f));
            var down = Ui.Button("LevelDown", Safe, "−", Theme.Neutral, () => ChangeLevel(-1), fontSize: Theme.H2);
            ((RectTransform)down.transform).Place(new Vector2(0.5f, 1f), new Vector2(220f, y), new Vector2(110f, 130f), new Vector2(0.5f, 1f));
            levelText = Ui.Label("Level", Safe, "", Theme.Small);
            levelText.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(325f, y), new Vector2(100f, 130f), new Vector2(0.5f, 1f));
            var up = Ui.Button("LevelUp", Safe, "+", Theme.Neutral, () => ChangeLevel(1), fontSize: Theme.H2);
            ((RectTransform)up.transform).Place(new Vector2(0.5f, 1f), new Vector2(430f, y), new Vector2(110f, 130f), new Vector2(0.5f, 1f));

            y -= 160f;
            var add = Ui.Button("Add", Safe, "Add", Theme.Secondary, () => Add(), fontSize: Theme.Body);
            ((RectTransform)add.transform).Place(new Vector2(0.5f, 1f), new Vector2(-330f, y), new Vector2(300f, 130f), new Vector2(0.5f, 1f));
            var rem = Ui.Button("Remove", Safe, "Remove", Theme.Bad, () => Remove(), fontSize: Theme.Body);
            ((RectTransform)rem.transform).Place(new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(300f, 130f), new Vector2(0.5f, 1f));
            var reset = Ui.Button("Reset", Safe, "Starter", Theme.Neutral, () => { Layout = LayoutRules.Starter(); map.Selected = -1; Redraw(); }, fontSize: Theme.Body);
            ((RectTransform)reset.transform).Place(new Vector2(0.5f, 1f), new Vector2(330f, y), new Vector2(300f, 130f), new Vector2(0.5f, 1f));

            errorText = Ui.Label("Errors", Safe, "", Theme.Tiny, Theme.Bad, bold: false);
            errorText.rectTransform.Place(new Vector2(0.5f, 0f), new Vector2(0f, 330f), new Vector2(980f, 80f), new Vector2(0.5f, 0f));
            var publish = Ui.Button("Publish", Safe, "PUBLISH", Theme.Primary, () => Publish(), UiSprites.Check(), Theme.H2);
            ((RectTransform)publish.transform).Place(new Vector2(0.5f, 0f), new Vector2(0f, 120f), new Vector2(700f, 190f), new Vector2(0.5f, 0f));
            versionText = Ui.Label("Version", Safe, "", Theme.Tiny, Theme.TextDim, bold: false);
            versionText.rectTransform.Place(new Vector2(0.5f, 0f), new Vector2(0f, 84f), new Vector2(980f, 40f), new Vector2(0.5f, 0f));
        }

        protected override void OnShow()
        {
            map.Selected = -1;
            Redraw();
            Do(async () =>
            {
                await Flow.ConnectOnline();
                Layout = await Flow.Online.MyLayout();
                Redraw();
            }, "Loading your base…");
        }

        int Tier => Flow.Online != null && Flow.Online.Me != null ? Flow.Online.Me.Tier : Unlocks.PlayerTier;

        void Redraw()
        {
            map.Show(Layout);
            budgetText.text = $"Points {LayoutRules.Points(Layout)} / {LayoutRules.Budget}   ·   {Layout.buildings.Count} / {LayoutRules.MaxBuildings} buildings";
            if (map.Selected >= 0 && map.Selected < Layout.buildings.Count)
            {
                var b = Layout.buildings[map.Selected];
                typeText.text = b.type == BuildingType.Headquarters ? "HQ" : b.type.ToString();
                levelText.text = "Lv " + b.level;
            }
            else { typeText.text = "—"; levelText.text = ""; }
            var errs = LayoutRules.Validate(Layout, Tier);
            errorText.text = errs.Count == 0 ? "" : errs[0] + (errs.Count > 1 ? $" (+{errs.Count - 1} more)" : "");
            int v = Flow.Online != null && Flow.Online.Me != null ? Flow.Online.Me.LayoutVersion : 0;
            versionText.text = v > 0 ? $"Published: version {v}. Publishing again lets everyone attack the new version." : "";
        }

        void OnTap(Vector2 world)
        {
            // pick the nearest building under the finger, else move the selected one there
            int hit = -1; float best = 0.6f * 0.6f;
            for (int i = 0; i < Layout.buildings.Count; i++)
            {
                float d = (Layout.buildings[i].Position - world).sqrMagnitude;
                if (d < best) { best = d; hit = i; }
            }
            if (hit >= 0) map.Selected = hit;
            else if (map.Selected >= 0)
            {
                var b = Layout.buildings[map.Selected];
                b.x10 = Mathf.Clamp(Mathf.RoundToInt(world.x * 10f), LayoutRules.MinX10, LayoutRules.MaxX10);
                b.z10 = Mathf.Clamp(Mathf.RoundToInt(world.y * 10f), LayoutRules.MinZ10, LayoutRules.MaxZ10);
                Layout.buildings[map.Selected] = b;
            }
            Redraw();
        }

        public void Select(int i) { map.Selected = i; Redraw(); }

        void CycleType(int dir)
        {
            if (map.Selected < 0) return;
            var b = Layout.buildings[map.Selected];
            if (b.type == BuildingType.Headquarters) { Flow.ShowToast("Every base keeps its HQ"); return; }
            int i = Array.IndexOf(Types, b.type);
            for (int k = 0; k < Types.Length; k++)
            {
                i = (i + dir + Types.Length) % Types.Length;
                if (Types[i] != BuildingType.Headquarters && Unlocks.StructureAt(Types[i], Tier)) break;
            }
            b.type = Types[i];
            Layout.buildings[map.Selected] = b;
            Redraw();
        }

        void ChangeLevel(int d)
        {
            if (map.Selected < 0) return;
            var b = Layout.buildings[map.Selected];
            b.level = Mathf.Clamp(b.level + d, 1, GameConfig.MaxBuildingLevel);
            Layout.buildings[map.Selected] = b;
            Redraw();
        }

        public void Add()
        {
            if (Layout.buildings.Count >= LayoutRules.MaxBuildings) { Flow.ShowToast($"At most {LayoutRules.MaxBuildings} buildings"); return; }
            // first free spot on a coarse grid, front rows first
            for (int z = 12; z <= 66; z += 6)
                for (int x = 0; x <= 40; x += 5)
                    foreach (int sx in new[] { x, -x })
                    {
                        var c = new DefenseBuilding(BuildingType.Barracks, sx, z);
                        bool free = true;
                        foreach (var o in Layout.buildings)
                            if ((o.Position - c.Position).sqrMagnitude < LevelGenerator.MinSpacing * LevelGenerator.MinSpacing) { free = false; break; }
                        if (!free) continue;
                        Layout.buildings.Add(c);
                        map.Selected = Layout.buildings.Count - 1;
                        Redraw();
                        return;
                    }
            Flow.ShowToast("No free spot left");
        }

        void Remove()
        {
            if (map.Selected < 0) return;
            if (Layout.buildings[map.Selected].type == BuildingType.Headquarters) { Flow.ShowToast("Every base keeps its HQ"); return; }
            Layout.buildings.RemoveAt(map.Selected);
            map.Selected = -1;
            Redraw();
        }

        public void Publish()
        {
            Do(async () =>
            {
                var errs = await Flow.Online.PublishLayout(Layout);
                if (errs.Count > 0) { errorText.text = errs[0]; StatusText.text = "Fix the base first"; return; }
                Redraw();
                StatusText.text = $"Published version {Flow.Online.Me.LayoutVersion}";
            }, "Publishing…");
        }
    }

    // ───────────────────────────── defence log ─────────────────────────────

    public class DefenseLogScreen : OnlinePage
    {
        protected override string Title => "DEFENSE LOG";
        RectTransform list;
        Text summary;
        public List<DefenseRecord> Records { get; private set; } = new List<DefenseRecord>();

        protected override void BuildPage()
        {
            summary = Ui.Label("Summary", Safe, "", Theme.Small, Theme.TextDim, bold: false);
            summary.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -175f), new Vector2(980f, 110f), new Vector2(0.5f, 1f));
            list = List("List", Safe, new Vector2(0f, -300f), new Vector2(1000f, 1460f), new Vector2(0.5f, 1f));
        }

        protected override void OnShow() => Reload();

        public void Reload()
        {
            Do(async () =>
            {
                await Flow.ConnectOnline();
                var log = await Flow.Online.DefenseLog();
                int moved = await Flow.Online.ApplyDefenses(log, DateTime.UtcNow);
                Records = log;
                int disputed = 0;
                foreach (var r in log) if (r.Applied && !r.Verified && r.Done) disputed++;
                summary.text = log.Count == 0 ? "Nobody has attacked your base yet."
                    : $"Every attack is replayed on this phone before it counts.\nTrophies now {Flow.Online.Me.Trophies:N0}" + (moved != 0 ? $" ({moved:+#;-#} from new defenses)" : "")
                      + (disputed > 0 ? $" · {disputed} disputed" : "");
                Fill();
            }, "Checking attacks…");
        }

        void Fill()
        {
            Clear(list);
            foreach (var r in Records)
            {
                var row = Row(list, 150f);
                Cell(row, $"<b>{r.AttackerName}</b>\n<size={Theme.Tiny}>{Ago(r.When)}</size>", 24f, 330f, Theme.Small);
                Cell(row, $"<color=#FFC32E>{Stars(r.Stars)}</color>\n{r.Destruction}%", 360f, 170f, Theme.Small, TextAnchor.MiddleCenter);
                string state = !r.Done ? "In progress" : !r.Applied ? "New" : r.Verified ? "Checked" : "Disputed";
                int change = r.Applied ? (r.Verified || !r.Done ? r.DefDelta : 0) : r.DefDelta;
                string col = change >= 0 ? "#7CE07F" : "#FF7A7A";
                Cell(row, $"<color={col}>{change:+#;-#;0}</color>\n<size={Theme.Tiny}>{state}</size>", 540f, 190f, Theme.Small, TextAnchor.MiddleCenter);
                var rec = r;
                var b = SmallButton("Replay", row, "Replay", Theme.Secondary, () => Flow.WatchReplay(rec), 18f, 200f);
                b.interactable = r.Done;
            }
        }
    }

    // ───────────────────────────── clan ─────────────────────────────

    public class ClanScreen : OnlinePage
    {
        protected override string Title => "CLAN";
        RectTransform noClan, inClan, list;
        InputField nameField, codeField;
        bool createOpen = true;
        Text clanName, clanInfo, emoteFeed;
        Button leave;
        bool showRanking;
        Action<int> tabHighlight;
        public ClanInfo Clan { get; private set; }
        public List<ClanMember> MemberList { get; private set; } = new List<ClanMember>();

        protected override void BuildPage()
        {
            // ── not in a clan: create or join
            noClan = Ui.Rect("NoClan", Safe);
            noClan.Fill(0, 0, 0, 170);
            SectionLabel(noClan, "CREATE A CLAN", new Vector2(0f, -10f), 980f);
            nameField = Input("ClanName", noClan, "Clan name (3–20 letters)", 20);
            ((RectTransform)nameField.transform).Place(new Vector2(0.5f, 1f), new Vector2(-150f, -80f), new Vector2(680f, 130f), new Vector2(0.5f, 1f));
            Chips("OpenChips", noClan, new[] { "Open", "Code only" }, 0, i => createOpen = i == 0, new Vector2(-150f, -230f), 680f, 110f, Theme.Small);
            var create = Ui.Button("Create", noClan, "Create", Theme.Primary, () => Create(), fontSize: Theme.Body);
            ((RectTransform)create.transform).Place(new Vector2(0.5f, 1f), new Vector2(345f, -80f), new Vector2(290f, 260f), new Vector2(0.5f, 1f));

            SectionLabel(noClan, "JOIN WITH A CODE OR CLAN ID", new Vector2(0f, -380f), 980f);
            codeField = Input("JoinCode", noClan, "Code", 10);
            ((RectTransform)codeField.transform).Place(new Vector2(0.5f, 1f), new Vector2(-150f, -450f), new Vector2(680f, 130f), new Vector2(0.5f, 1f));
            var join = Ui.Button("Join", noClan, "Join", Theme.Secondary, () => Join(codeField.text), fontSize: Theme.Body);
            ((RectTransform)join.transform).Place(new Vector2(0.5f, 1f), new Vector2(345f, -450f), new Vector2(290f, 130f), new Vector2(0.5f, 1f));
            SectionLabel(noClan, "TOP CLANS", new Vector2(0f, -610f), 980f);

            // ── in a clan
            inClan = Ui.Rect("InClan", Safe);
            inClan.Fill(0, 0, 0, 170);
            var card = Ui.Panel("Card", inClan, Theme.Panel, 36);
            card.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(980f, 220f), new Vector2(0.5f, 1f));
            clanName = Ui.Label("ClanName", card.transform, "", Theme.H2, Theme.Text, TextAnchor.MiddleLeft);
            clanName.rectTransform.Place(new Vector2(0f, 1f), new Vector2(36f, -20f), new Vector2(640f, 90f), new Vector2(0f, 1f));
            clanInfo = Ui.Label("ClanInfo", card.transform, "", Theme.Small, Theme.TextDim, TextAnchor.UpperLeft, bold: false);
            clanInfo.rectTransform.Place(new Vector2(0f, 1f), new Vector2(36f, -110f), new Vector2(900f, 100f), new Vector2(0f, 1f));
            leave = Ui.Button("Leave", card.transform, "Leave", Theme.Bad, () => Flow.Ask("Leave the clan?", "Your best trophies leave with you.", "Leave", () => Leave()), fontSize: Theme.Small);
            ((RectTransform)leave.transform).Place(new Vector2(1f, 1f), new Vector2(-24f, -24f), new Vector2(230f, 100f), new Vector2(1f, 1f));

            SectionLabel(inClan, "SEND AN EMOTE", new Vector2(0f, -232f), 980f);
            float ew = (980f - 3 * 14f) / 4f;
            for (int i = 0; i < OnlineService.Emotes.Length; i++)
            {
                int k = i;
                var b = Ui.Button("Emote" + i, inClan, OnlineService.Emotes[i], Theme.Neutral, () => Emote(k), fontSize: Theme.Tiny);
                ((RectTransform)b.transform).Place(new Vector2(0.5f, 1f), new Vector2(-490f + (i % 4) * (ew + 14f), -292f - (i / 4) * 112f), new Vector2(ew, 100f), new Vector2(0f, 1f));
            }
            emoteFeed = Ui.Label("Feed", inClan, "", Theme.Tiny, Theme.TextDim, TextAnchor.UpperLeft, bold: false);
            emoteFeed.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -530f), new Vector2(980f, 130f), new Vector2(0.5f, 1f));
            tabHighlight = Chips("Tabs", inClan, new[] { "Members", "Top clans" }, 0, i => { showRanking = i == 1; Reload(); }, new Vector2(0f, -670f), 980f, 100f, Theme.Small);

            list = List("List", Safe, new Vector2(0f, 120f), new Vector2(1000f, 800f), new Vector2(0.5f, 0f));
        }

        protected override void OnShow() { showRanking = false; tabHighlight(0); Reload(); }

        public void Reload() => Do(ReloadAsync, "Loading clan…");

        async Task ReloadAsync()
        {
            {
                await Flow.ConnectOnline();
                var svc = Flow.Online;
                Clan = await svc.MyClan();
                noClan.gameObject.SetActive(Clan == null);
                inClan.gameObject.SetActive(Clan != null);
                var lrt = (RectTransform)list.parent;
                lrt.sizeDelta = new Vector2(1000f, Clan == null ? 840f : 800f);
                Clear(list);
                if (Clan == null || showRanking) { await FillRanking(); return; }
                await svc.SyncClanBest();
                Clan = await svc.MyClan();
                MemberList = await svc.Members(Clan.Id);
                string myRole = MemberList.Find(m => m.Uid == svc.Uid)?.Role ?? "member";
                clanName.text = Clan.Name;
                clanInfo.text = $"{Clan.Members}/{OnlineService.MaxClanMembers} members · {Clan.Trophies:N0} clan trophies · {(Clan.Open ? "open" : "code only")}\nClan ID {Clan.Id}"
                                + (!Clan.Open && myRole != "member" && !string.IsNullOrEmpty(Flow.LastClanCode) ? $" · code {Flow.LastClanCode}" : "");
                var emotes = await svc.RecentEmotes(4);
                var lines = new List<string>();
                foreach (var e in emotes) lines.Add($"<b>{e.Name}</b>: {OnlineService.Emotes[Mathf.Clamp(e.Emote, 0, OnlineService.Emotes.Length - 1)]}  <size={Theme.Tiny - 6}>{Ago(e.At)}</size>");
                emoteFeed.text = lines.Count > 0 ? string.Join("\n", lines) : "No emotes yet. Fixed emotes only: there is no chat.";
                foreach (var m in MemberList)
                {
                    var row = Row(list, 128f);
                    string role = m.Role == "leader" ? "Leader" : m.Role == "co" ? "Co-leader" : "Member";
                    Cell(row, $"<b>{m.Name}</b>{(m.Uid == svc.Uid ? " (you)" : "")}\n<size={Theme.Tiny}>{role}</size>", 24f, 420f, Theme.Small);
                    Cell(row, $"{m.Best:N0}", 450f, 150f, Theme.Small, TextAnchor.MiddleRight, Theme.Gold);
                    var mm = m;
                    if (m.Uid != svc.Uid && myRole == "leader")
                        SmallButton("Promote", row, m.Role == "co" ? "Demote" : "Promote", Theme.Secondary, () => Do(async () => { await svc.SetRole(mm.Uid, mm.Role == "co" ? "member" : "co"); await ReloadAsync(); }), 200f, 170f);
                    if (m.Uid != svc.Uid && m.Role != "leader" && (myRole == "leader" || (myRole == "co" && m.Role == "member")))
                        SmallButton("Kick", row, "Remove", Theme.Bad, () => Do(async () => { await svc.Kick(mm); await ReloadAsync(); }), 16f, 170f);
                }
                leave.gameObject.SetActive(true);
            }
        }

        async Task FillRanking()
        {
            var top = await Flow.Online.ClanRanking();
            int rank = 1;
            foreach (var c in top)
            {
                var row = Row(list, 120f);
                Cell(row, $"#{rank++}", 20f, 90f, Theme.Small, TextAnchor.MiddleCenter, Theme.TextDim, bold: true);
                Cell(row, $"<b>{c.Name}</b>\n<size={Theme.Tiny}>{c.Members}/30 · {(c.Open ? "open" : "code only")}</size>", 120f, 420f, Theme.Small);
                Cell(row, $"{c.Trophies:N0}", 540f, 170f, Theme.Small, TextAnchor.MiddleRight, Theme.Gold);
                var cc = c;
                if (Clan == null && c.Open && c.Members < OnlineService.MaxClanMembers)
                    SmallButton("JoinRow", row, "Join", Theme.Secondary, () => Join(cc.Id), 16f, 160f);
            }
            if (top.Count == 0) Cell(Row(list, 120f), "No clans yet. Start the first one!", 24f, 900f);
        }

        void Create()
        {
            Do(async () =>
            {
                var (_, code) = await Flow.Online.CreateClan(nameField.text, createOpen);
                Flow.LastClanCode = code;
                await ReloadAsync();
            }, "Creating…");
        }

        void Join(string key)
        {
            Do(async () => { await Flow.Online.JoinClan(key); await ReloadAsync(); }, "Joining…");
        }

        void Leave() => Do(async () => { await Flow.Online.LeaveClan(); await ReloadAsync(); }, "Leaving…");

        void Emote(int i) => Do(async () => { await Flow.Online.SendEmote(i); await ReloadAsync(); }, "Sending…");
    }

    // ───────────────────────────── tournament ─────────────────────────────

    public class TournamentScreen : OnlinePage
    {
        protected override string Title => "TOURNAMENT";
        Text weekText, attemptsText;
        MiniMap map;
        RectTransform board;
        Button play;
        public int Week { get; private set; }
        public int AttemptsLeft { get; private set; }

        protected override void BuildPage()
        {
            var card = Ui.Panel("Card", Safe, Theme.Panel, 36);
            card.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -180f), new Vector2(980f, 200f), new Vector2(0.5f, 1f));
            weekText = Ui.Label("Week", card.transform, "", Theme.H2, Theme.Text, TextAnchor.MiddleLeft);
            weekText.rectTransform.Place(new Vector2(0f, 1f), new Vector2(36f, -18f), new Vector2(640f, 90f), new Vector2(0f, 1f));
            attemptsText = Ui.Label("Attempts", card.transform, "", Theme.Small, Theme.TextDim, TextAnchor.MiddleLeft, bold: false);
            attemptsText.rectTransform.Place(new Vector2(0f, 1f), new Vector2(36f, -112f), new Vector2(640f, 70f), new Vector2(0f, 1f));
            play = Ui.Button("PlayRun", card.transform, "PLAY", Theme.Primary, () => Play(), UiSprites.Play(), Theme.Body);
            ((RectTransform)play.transform).Place(new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(270f, 160f), new Vector2(1f, 0.5f));

            map = MiniMap.Create("Map", Safe, new Vector2(0.5f, 1f), new Vector2(0f, -400f), new Vector2(980f, 600f));
            var note = Ui.Label("Note", Safe, "Same enemy base for everyone this week · 3 attempts · best one counts", Theme.Tiny, Theme.TextDim, bold: false);
            note.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -1010f), new Vector2(980f, 50f), new Vector2(0.5f, 1f));
            board = List("Board", Safe, new Vector2(0f, 110f), new Vector2(1000f, 700f), new Vector2(0.5f, 0f));
        }

        protected override void OnShow() => Reload();

        public void Reload()
        {
            var now = DateTime.UtcNow;
            Week = TournamentWeek.Index(now);
            int days = Mathf.Max(1, (int)Math.Ceiling((TournamentWeek.StartOf(Week + 1) - now).TotalDays));
            weekText.text = $"Week {TournamentWeek.IsoLabel(Week)}";
            map.Show(TournamentWeek.Layout(Week));
            Do(async () =>
            {
                await Flow.ConnectOnline();
                var me = await Flow.Online.MyEntry(Week);
                AttemptsLeft = TournamentWeek.Attempts - (me?.Attempts ?? 0);
                attemptsText.text = $"{AttemptsLeft} of {TournamentWeek.Attempts} attempts left · best {(me?.Best ?? 0):N0} · ends in {days} day{(days == 1 ? "" : "s")}";
                play.interactable = AttemptsLeft > 0;
                Clear(board);
                var top = await Flow.Online.Board(Week);
                int rank = 1;
                foreach (var e in top)
                {
                    var row = Row(board, 110f, e.Uid == Flow.Online.Uid ? new Color(1f, 0.76f, 0.18f, 0.18f) : (Color?)null);
                    Cell(row, $"#{rank++}", 20f, 100f, Theme.Small, TextAnchor.MiddleCenter, Theme.TextDim, bold: true);
                    Cell(row, e.Name, 130f, 520f, Theme.Small);
                    Cell(row, $"{e.Best:N0}", 660f, 280f, Theme.Small, TextAnchor.MiddleRight, Theme.Gold, bold: true);
                }
                if (top.Count == 0) Cell(Row(board, 110f), "No scores yet this week. Be the first!", 24f, 900f);
            }, "Loading the board…");
        }

        void Play()
        {
            if (AttemptsLeft <= 0) return;
            play.interactable = false;
            Do(async () =>
            {
                var t = await Flow.Online.StartRun(Week);
                Flow.PlayTournamentRun(t);
            }, "Starting…");
        }
    }

    // ───────────────────────────── result ─────────────────────────────

    /// <summary>After an online attack, a tournament run or a replay.</summary>
    public class OnlineResultScreen : UiScreen
    {
        protected override bool PopIn => true;
        Text title, starsText, detail, change;
        Button primary;
        Text primaryLabel;
        Action primaryAction;

        protected override void Build()
        {
            Scrim();
            var panel = Ui.Panel("Panel", Safe);
            panel.rectTransform.Place(new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(900f, 1100f));
            var p = panel.rectTransform;
            title = Ui.Label("Title", p, "", Theme.H1);
            title.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -60f), new Vector2(820f, 120f), new Vector2(0.5f, 1f));
            starsText = Ui.Label("Stars", p, "", Theme.Display, Theme.Gold);
            starsText.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -190f), new Vector2(820f, 170f), new Vector2(0.5f, 1f));
            detail = Ui.Label("Detail", p, "", Theme.Body, Theme.Text, bold: false);
            detail.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -380f), new Vector2(820f, 200f), new Vector2(0.5f, 1f));
            change = Ui.Label("Change", p, "", Theme.H2, Theme.Good);
            change.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0f, -560f), new Vector2(820f, 100f), new Vector2(0.5f, 1f));
            primary = Ui.Button("Primary", p, "Find next", Theme.Primary, () => primaryAction?.Invoke(), UiSprites.Swords(), Theme.H2);
            ((RectTransform)primary.transform).Place(new Vector2(0.5f, 0f), new Vector2(0f, 240f), new Vector2(700f, 180f), new Vector2(0.5f, 0f));
            primaryLabel = primary.transform.Find("Content/Label").GetComponent<Text>();
            var online = Ui.Button("Online", p, "Online home", Theme.Secondary, () => Flow.ShowOnline(), UiSprites.Globe(), Theme.Body);
            ((RectTransform)online.transform).Place(new Vector2(0.5f, 0f), new Vector2(0f, 60f), new Vector2(700f, 150f), new Vector2(0.5f, 0f));
        }

        public string Title => title.text;
        public string Change => change.text;

        public void Present(string heading, BattleOutcome o, string changeLine, bool good, string next, Action nextAction)
        {
            title.text = heading;
            starsText.text = new string('★', o.stars) + new string('☆', 3 - o.stars);
            int s = Mathf.RoundToInt(o.Seconds);
            detail.text = $"{o.destruction}% destroyed · HQ {(o.hqTaken ? "taken" : "held")}\nTime {s / 60}:{s % 60:00}";
            change.text = changeLine;
            change.color = good ? Theme.Good : Theme.Bad;
            primaryLabel.text = next;
            primaryAction = nextAction;
            primary.gameObject.SetActive(nextAction != null);
        }
    }
}
