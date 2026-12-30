using System.Collections;
using NUnit.Framework;
using SiegeLines.AI;
using SiegeLines.Core;
using SiegeLines.Gameplay;
using SiegeLines.UI;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace SiegeLines.Tests
{
    /// <summary>The troop-type picker, the unlock cards, and how the new structures and troops look on phones and tablets.</summary>
    public class StructuresTroopsPlayTests
    {
        GameFlow flow;

        [UnitySetUp]
        public IEnumerator Boot()
        {
            for (int i = 0; i < 120 && GameFlow.Instance == null; i++) yield return null;
            flow = GameFlow.Instance;
            Time.timeScale = 1f;
            Settings.ResetAll();
            Settings.TutorialDone = true;
            flow.ShowMenu();
            yield return Wait(UiScreen.FadeTime + 0.15f);
        }

        [TearDown] public void After() { Time.timeScale = 1f; }

        static IEnumerator Wait(float s) { float u = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < u) yield return null; }

        static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root) { var f = Find(c, name); if (f != null) return f; }
            return null;
        }

        static bool Tappable(Component screen, string name)
        {
            var t = Find(screen.transform, name);
            var b = t != null ? t.GetComponent<Button>() : null;
            return b != null && b.IsInteractable() && b.gameObject.activeInHierarchy;
        }

        static void Tap(Component screen, string name)
        {
            Assert.IsTrue(Tappable(screen, name), $"'{name}' can be tapped on {screen.name}");
            Find(screen.transform, name).GetComponent<Button>().onClick.Invoke();
        }

        [UnityTest]
        public IEnumerator Picker_OffAtTheStart_ThenShowsUnlockedKinds_AndDragsSendThem()
        {
            flow.PlayCampaign(1);
            yield return Wait(0.3f);
            Assert.IsFalse(flow.Hud.KindBarVisible, "a new player only has foot soldiers: no picker");

            Progress.UnlockThrough(25);
            flow.PlayCampaign(25);
            yield return Wait(0.3f);
            Assert.IsTrue(flow.Hud.KindBarVisible);
            Assert.IsTrue(Tappable(flow.Hud, "Kind.Foot"));
            Assert.IsTrue(Tappable(flow.Hud, "Kind.Runner"));
            Assert.IsTrue(Tappable(flow.Hud, "Kind.Shield"));
            Assert.IsFalse(Tappable(flow.Hud, "Kind.Ram"), "rams open at level 36");
            Assert.AreEqual(TroopKind.Infantry, flow.Hud.SelectedKind, "every battle starts with foot soldiers");

            Tap(flow.Hud, "Kind.Shield");
            Assert.AreEqual(TroopKind.Shield, flow.Matches.Controls.SendKind);
            var m = flow.Matches.Match;
            var hq = m.Buildings.Find(b => b.Owner == Owners.Player && b.Type == BuildingType.Headquarters);
            Building target = null;
            foreach (var b in m.Buildings) if (b.Owner == Owners.Neutral && Match.CanReach(hq, b)) { target = b; break; }
            var c = flow.Matches.Controls;
            c.PointerDown(hq.Position, Time.unscaledTime);
            c.PointerMove(target.Position);
            c.PointerUp(target.Position, Time.unscaledTime);
            yield return Wait(0.3f);
            Assert.IsTrue(m.Squads.Exists(s => s.Owner == Owners.Player && s.Kind == TroopKind.Shield), "the drag sent shield troops");
            Assert.Greater(flow.Matches.View.KindsDrawnLastFrame[(int)TroopKind.Shield], 0, "and they are drawn as shield troops");

            flow.Restart();
            yield return Wait(0.3f);
            Assert.AreEqual(TroopKind.Infantry, flow.Matches.Controls.SendKind, "a new battle resets the choice");
        }

        [UnityTest]
        public IEnumerator UnlockCards_ShowOnceEach_AfterTheLevelCard()
        {
            Progress.UnlockThrough(7);
            flow.PlayCampaign(7); // the ballista showcase
            yield return Wait(0.3f);
            Assert.IsNull(flow.Hud.ShownUnlock, "waits for the level card");
            Assert.AreEqual(1, flow.Hud.PendingUnlocks);
            yield return Wait(HudScreen.IntroSeconds + 0.3f);
            Assert.AreEqual(Feature.Ballista, flow.Hud.ShownUnlock);
            Assert.IsTrue(Tappable(flow.Hud, "UnlockGotIt"));
            Assert.IsTrue(Unlocks.Seen(Feature.Ballista));
            Assert.IsFalse(flow.Matches.Paused, "the card doesn't stop the battle");
            Tap(flow.Hud, "UnlockGotIt");
            Assert.IsNull(flow.Hud.ShownUnlock);

            flow.Restart();
            yield return Wait(HudScreen.IntroSeconds + 0.3f);
            Assert.IsNull(flow.Hud.ShownUnlock, "only the first time");
            Assert.AreEqual(0, flow.Hud.PendingUnlocks);
        }

        [UnityTest]
        public IEnumerator UnlockCards_ForAnOldSave_QueueEverythingAlreadyUnlocked()
        {
            Progress.UnlockThrough(40);   // a player far into the campaign before this update
            flow.PlayCampaign(30);         // beacons on this map
            yield return Wait(HudScreen.IntroSeconds + 0.3f);
            Assert.AreEqual(Feature.Runner, flow.Hud.ShownUnlock, "troop kinds and the map's beacon, in unlock order");
            Assert.AreEqual(3, flow.Hud.PendingUnlocks, "shields, beacon, rams still to come");
            Tap(flow.Hud, "UnlockGotIt");
            Assert.AreEqual(Feature.Shield, flow.Hud.ShownUnlock);
            Tap(flow.Hud, "UnlockGotIt");
            Tap(flow.Hud, "UnlockGotIt");
            Tap(flow.Hud, "UnlockGotIt");
            Assert.IsNull(flow.Hud.ShownUnlock);
            Assert.IsTrue(Unlocks.Seen(Feature.Ram) && Unlocks.Seen(Feature.Beacon));
            Assert.IsFalse(Unlocks.Seen(Feature.Bastion), "no bastion on this map, so its card waits for one");
        }

        // ───────────────────────────── layout and screenshots ─────────────────────────────

        /// <summary>Every visible HUD graphic must sit inside a w×h screen.</summary>
        IEnumerator AssertHudFits(int w, int h)
        {
            var rt = new RenderTexture(w, h, 24);
            flow.UiCamera.targetTexture = rt;
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            var canvasRect = flow.CanvasRect;
            var corners = new Vector3[4];
            var bounds = new Rect(canvasRect.rect.xMin - 1f, canvasRect.rect.yMin - 1f, canvasRect.rect.width + 2f, canvasRect.rect.height + 2f);
            foreach (var g in flow.Hud.GetComponentsInChildren<Graphic>())
            {
                if (!g.gameObject.activeInHierarchy || g.name.EndsWith("Shade")) continue;
                g.rectTransform.GetWorldCorners(corners);
                foreach (var cw in corners)
                {
                    Vector3 local = canvasRect.InverseTransformPoint(cw);
                    Assert.IsTrue(bounds.Contains(new Vector2(local.x, local.y)), $"Hud/{g.name} sticks out of a {w}x{h} screen at {local}");
                }
            }
            // the troop picker and the send picker never overlap
            var kind = (RectTransform)Find(flow.Hud.transform, "KindChips");
            var send = (RectTransform)Find(flow.Hud.transform, "Send.25%").parent;
            kind.GetWorldCorners(corners); float kindBottom = canvasRect.InverseTransformPoint(corners[0]).y;
            send.GetWorldCorners(corners); float sendTop = canvasRect.InverseTransformPoint(corners[1]).y;
            Assert.Greater(kindBottom, sendTop, "troop picker sits above the send picker");
            flow.UiCamera.targetTexture = null;
            rt.Release();
            Object.Destroy(rt);
        }

        /// <summary>Renders map and UI at an exact screen size, framing the map for that shape like a real device would.</summary>
        IEnumerator Shot(int w, int h, string file)
        {
            var cam = GameRoot.Instance.MainCamera;
            var rt = new RenderTexture(w, h, 24);
            cam.targetTexture = rt;
            flow.Matches.Reframe(HudScreen.DefaultBottomMargin);
            cam.targetTexture = null;
            rt.Release();
            Object.Destroy(rt);
            yield return GameLoopTests.CaptureFrame(cam, w, h, file, null);
        }

        [UnityTest]
        public IEnumerator Battle_FitsSmallPhoneAndTablet_WithEveryNewType()
        {
            // a late level with every unlock: picker with four kinds, ballistas, a bastion, a beacon, all troop kinds marching
            Progress.UnlockThrough(56);
            for (int f = 0; f < Unlocks.FeatureCount; f++) Unlocks.MarkSeen((Feature)f);
            flow.PlayCampaign(55); // a ballista, a bastion and a beacon on one map
            var m = flow.Matches.Match;
            Assert.IsTrue(flow.Hud.KindBarVisible);
            Assert.IsTrue(Tappable(flow.Hud, "Kind.Ram"));
            // hand the player the new structures so their team colours and the bastion ring show
            foreach (var b in m.Buildings)
                if (b.Type == BuildingType.Ballista || b.Type == BuildingType.Beacon || b.Type == BuildingType.Bastion) b.Owner = Owners.Player;
            var me = new AiController(m, Owners.Player, Difficulty.Hard, 3);
            Time.timeScale = 2f;
            float until = Time.realtimeSinceStartup + 7f;
            var hq = m.Buildings.Find(b => b.Owner == Owners.Player && b.Type == BuildingType.Headquarters);
            hq.Troops = 80f;
            int k = 1;
            while (Time.realtimeSinceStartup < until && m.Squads.Count < 22)
            {
                me.Tick(Time.deltaTime);
                // keep a mix of kinds on the field for the shot
                foreach (var b in m.Buildings)
                    if (b.Owner == Owners.Neutral && Match.CanReach(hq, b) && hq.TroopCount > 20 && Time.frameCount % 20 == 0)
                    { m.SendCount(Owners.Player, hq.Id, b.Id, 10, out _, (TroopKind)(k++ % 4)); break; }
                yield return null;
            }
            while (flow.Hud.IntroVisible) { me.Tick(Time.deltaTime); yield return null; }
            Time.timeScale = 0.15f;
            yield return Wait(0.3f);
            yield return Shot(360, 640, "units-360x640.png");
            yield return Shot(768, 1024, "units-768x1024.png");
            yield return Shot(1080, 1920, "units-1080x1920.png");
            Time.timeScale = 1f;
            yield return AssertHudFits(360, 640);
            yield return AssertHudFits(768, 1024);
            yield return AssertHudFits(1080, 2400);

            // the unlock card at both sizes
            flow.PlayCampaign(18);
            SaveSystem.Data.intros = "";
            flow.Restart();
            yield return Wait(HudScreen.IntroSeconds + 0.4f);
            Assert.IsNotNull(flow.Hud.ShownUnlock);
            yield return AssertHudFits(360, 640);
            yield return AssertHudFits(768, 1024);
            yield return Shot(360, 640, "units-card-360x640.png");
            yield return Shot(768, 1024, "units-card-768x1024.png");
            flow.Matches.Reframe(HudScreen.DefaultBottomMargin);

            // the four troop kinds side by side, to check they read apart at phone size
            var parade = new LevelData { name = "Parade", tier = 40 };
            for (int i = 0; i < 4; i++)
            {
                parade.buildings.Add(new BuildingSpec(BuildingType.Barracks, -3.3f + i * 2.2f, -5.5f, Owners.Player, 40));
                parade.buildings.Add(new BuildingSpec(BuildingType.Barracks, -3.3f + i * 2.2f, 1.5f, Owners.Neutral, 60));
            }
            parade.buildings.Add(new BuildingSpec(BuildingType.Headquarters, 0f, 6.5f, 2, 20));
            for (int f = 0; f < Unlocks.FeatureCount; f++) Unlocks.MarkSeen((Feature)f);
            flow.Play(parade, tutorial: false);
            var pm = flow.Matches.Match;
            for (int i = 0; i < 4; i++) pm.SendCount(Owners.Player, i * 2, i * 2 + 1, 20, out _, (TroopKind)i);
            yield return Wait(2.2f);
            Time.timeScale = 0f;
            yield return Shot(360, 640, "units-kinds-360x640.png");
            yield return Shot(768, 1024, "units-kinds-768x1024.png");
            for (int kk = 0; kk < TroopStats.KindCount; kk++) Assert.Greater(flow.Matches.View.KindsDrawnLastFrame[kk], 0, $"{(TroopKind)kk} on screen");
            Time.timeScale = 1f;
            Assert.Pass("screenshots written to Logs/units-*.png");
        }
    }
}
