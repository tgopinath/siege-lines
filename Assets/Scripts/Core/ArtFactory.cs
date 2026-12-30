using System.Collections.Generic;
using UnityEngine;

namespace SiegeLines.Core
{
    /// <summary>
    /// Original procedural low-poly art: buildings per type and level, soldiers, rings.
    /// Meshes are built once and cached. No imported models are needed.
    /// </summary>
    public static class ArtFactory
    {
        static readonly Dictionary<int, Mesh> buildingCache = new Dictionary<int, Mesh>();
        static Mesh ring, pad, cube;

        static readonly Color Stone = new Color(0.86f, 0.84f, 0.80f, 1f);
        static readonly Color StoneDark = new Color(0.66f, 0.64f, 0.62f, 1f);
        static readonly Color Wood = new Color(0.55f, 0.36f, 0.22f, 1f);
        static readonly Color Door = new Color(0.30f, 0.20f, 0.14f, 1f);
        static readonly Color Gold = new Color(0.98f, 0.80f, 0.30f, 1f);
        static readonly Color Skin = new Color(0.98f, 0.82f, 0.68f, 1f);

        public static Mesh Building(BuildingType type, int level)
        {
            level = Mathf.Clamp(level, 1, GameConfig.MaxBuildingLevel);
            int key = (int)type * 10 + level;
            if (buildingCache.TryGetValue(key, out var m) && m != null) return m;
            var b = new MeshBuilder();
            switch (type)
            {
                case BuildingType.Factory: BuildFactory(b, level); break;
                case BuildingType.Tower: BuildTower(b, level); break;
                case BuildingType.Headquarters: BuildHeadquarters(b, level); break;
                case BuildingType.Ballista: BuildBallista(b, level); break;
                case BuildingType.Bastion: BuildBastion(b, level); break;
                case BuildingType.Beacon: BuildBeacon(b, level); break;
                default: BuildBarracks(b, level); break;
            }
            m = b.ToMesh($"{type}_L{level}");
            buildingCache[key] = m;
            return m;
        }

        // Military base: square keep, battlements, team pyramid roof, flag pole from level 2.
        static void BuildBarracks(MeshBuilder b, int level)
        {
            float h = 0.55f + 0.12f * level;
            b.AddBox(new Vector3(0, h * 0.5f, 0), new Vector3(0.9f, h, 0.9f), Stone);
            b.AddBox(new Vector3(0, 0.16f, -0.46f), new Vector3(0.26f, 0.32f, 0.04f), Door);
            b.AddBox(new Vector3(0, h + 0.04f, 0), new Vector3(1.0f, 0.08f, 1.0f), StoneDark);
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 == 0 ? -1 : 1) * 0.42f, z = (i < 2 ? -1 : 1) * 0.42f;
                b.AddBox(new Vector3(x, h + 0.16f, z), new Vector3(0.16f, 0.16f, 0.16f), StoneDark);
            }
            b.AddCone(new Vector3(0, h + 0.08f, 0), 0.5f, 0.42f + 0.06f * level, 4, MeshBuilder.Team(), 45f);
            if (level >= 2) AddFlag(b, new Vector3(0, h + 0.5f + 0.06f * level, 0), 0.35f);
            if (level >= 3) b.AddBox(new Vector3(0, h * 0.62f, -0.455f), new Vector3(0.5f, 0.06f, 0.03f), Gold);
        }

        // Production factory: long hall, team roof stripes, chimneys.
        static void BuildFactory(MeshBuilder b, int level)
        {
            b.AddBox(new Vector3(0, 0.25f, 0), new Vector3(1.1f, 0.5f, 0.8f), Stone);
            b.AddBox(new Vector3(0, 0.16f, -0.41f), new Vector3(0.32f, 0.32f, 0.04f), Door);
            // saw-tooth roof
            for (int i = 0; i < 3; i++)
            {
                float x = -0.37f + i * 0.37f;
                // sloped team roof (faces up/-x) and vertical glass face (faces +x)
                b.AddQuad(new Vector3(x - 0.18f, 0.5f, -0.4f), new Vector3(x - 0.18f, 0.5f, 0.4f),
                          new Vector3(x + 0.18f, 0.72f, 0.4f), new Vector3(x + 0.18f, 0.72f, -0.4f), MeshBuilder.Team());
                b.AddQuad(new Vector3(x + 0.18f, 0.5f, 0.4f), new Vector3(x + 0.18f, 0.5f, -0.4f),
                          new Vector3(x + 0.18f, 0.72f, -0.4f), new Vector3(x + 0.18f, 0.72f, 0.4f), StoneDark);
                // triangular gable ends
                b.AddTriangle(new Vector3(x - 0.18f, 0.5f, -0.4f), new Vector3(x + 0.18f, 0.72f, -0.4f), new Vector3(x + 0.18f, 0.5f, -0.4f), Stone);
                b.AddTriangle(new Vector3(x - 0.18f, 0.5f, 0.4f), new Vector3(x + 0.18f, 0.5f, 0.4f), new Vector3(x + 0.18f, 0.72f, 0.4f), Stone);
            }
            int chimneys = level;
            for (int i = 0; i < chimneys; i++)
            {
                float x = 0.35f - i * 0.25f;
                b.AddCylinder(new Vector3(x, 0.5f, 0.25f), 0.08f, 0.45f + 0.1f * i, 6, StoneDark);
                b.AddCylinder(new Vector3(x, 0.95f + 0.1f * i, 0.25f), 0.095f, 0.05f, 6, MeshBuilder.Team(0.8f));
            }
        }

        // Defensive tower: tall octagonal stone tower, battlements, pointed team roof.
        static void BuildTower(MeshBuilder b, int level)
        {
            float h = 0.95f + 0.18f * level;
            b.AddCylinder(Vector3.zero, 0.42f, h, 8, Stone, false, 0.36f);
            b.AddBox(new Vector3(0, 0.15f, -0.38f), new Vector3(0.2f, 0.3f, 0.06f), Door);
            b.AddCylinder(new Vector3(0, h, 0), 0.46f, 0.1f, 8, StoneDark);
            b.AddCrenellations(new Vector3(0, h + 0.1f, 0), 0.4f, 8, 0.12f, StoneDark);
            b.AddCone(new Vector3(0, h + 0.1f, 0), 0.34f, 0.55f + 0.05f * level, 8, MeshBuilder.Team());
            // arrow slits
            b.AddBox(new Vector3(0, h * 0.6f, -0.385f), new Vector3(0.06f, 0.16f, 0.03f), Door);
            if (level >= 2) AddFlag(b, new Vector3(0, h + 0.65f + 0.05f * level, 0), 0.3f);
            if (level >= 3) b.AddCylinder(new Vector3(0, h * 0.45f, 0), 0.405f, 0.05f, 8, Gold);
        }

        // Headquarters: central keep with four corner turrets and gold trim.
        static void BuildHeadquarters(MeshBuilder b, int level)
        {
            b.AddBox(new Vector3(0, 0.35f, 0), new Vector3(1.2f, 0.7f, 1.2f), Stone);
            b.AddBox(new Vector3(0, 0.2f, -0.61f), new Vector3(0.34f, 0.4f, 0.04f), Door);
            b.AddBox(new Vector3(0, 0.74f, 0), new Vector3(1.28f, 0.08f, 1.28f), Gold);
            float keepH = 0.55f + 0.15f * level;
            b.AddBox(new Vector3(0, 0.78f + keepH * 0.5f, 0), new Vector3(0.6f, keepH, 0.6f), Stone);
            b.AddCone(new Vector3(0, 0.78f + keepH, 0), 0.42f, 0.55f, 4, MeshBuilder.Team(), 45f);
            AddFlag(b, new Vector3(0, 0.78f + keepH + 0.55f, 0), 0.4f);
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 == 0 ? -1 : 1) * 0.6f, z = (i < 2 ? -1 : 1) * 0.6f;
                b.AddCylinder(new Vector3(x, 0, z), 0.2f, 1.0f, 6, Stone);
                b.AddCone(new Vector3(x, 1.0f, z), 0.24f, 0.36f, 6, MeshBuilder.Team());
            }
        }

        // Ballista: low round stone emplacement with a big crossbow on a turntable, team-coloured bow arms,
        // aimed up the field. Wide and flat, so it never reads as a tower.
        static void BuildBallista(MeshBuilder b, int level)
        {
            float h = 0.28f + 0.06f * level;
            b.AddCylinder(Vector3.zero, 0.56f, h, 8, Stone, false, 0.5f);
            b.AddCylinder(new Vector3(0, h, 0), 0.54f, 0.06f, 8, StoneDark);
            b.AddBox(new Vector3(0, 0.12f, -0.5f), new Vector3(0.22f, 0.24f, 0.05f), Door);
            b.AddCylinder(new Vector3(0, h + 0.06f, 0), 0.2f, 0.16f, 6, Wood);
            // two posts holding the weapon
            b.AddBox(new Vector3(-0.13f, h + 0.26f, 0f), new Vector3(0.07f, 0.3f, 0.12f), Wood);
            b.AddBox(new Vector3(0.13f, h + 0.26f, 0f), new Vector3(0.07f, 0.3f, 0.12f), Wood);
            b.Transform = Matrix4x4.TRS(new Vector3(0, h + 0.44f, 0), Quaternion.Euler(-14f, 0, 0), Vector3.one);
            b.AddBox(new Vector3(0, 0, -0.02f), new Vector3(0.16f, 0.12f, 1.05f), Wood);              // stock
            b.AddBox(new Vector3(0, 0.03f, 0.4f), new Vector3(1.12f, 0.12f, 0.13f), MeshBuilder.Team()); // bow arms
            b.AddBox(new Vector3(-0.58f, 0.03f, 0.33f), new Vector3(0.1f, 0.16f, 0.2f), StoneDark);
            b.AddBox(new Vector3(0.58f, 0.03f, 0.33f), new Vector3(0.1f, 0.16f, 0.2f), StoneDark);
            b.AddBox(new Vector3(-0.3f, 0.05f, 0.12f), new Vector3(0.58f, 0.025f, 0.025f), Skin);        // bowstring, drawn back
            b.AddBox(new Vector3(0.3f, 0.05f, 0.12f), new Vector3(0.58f, 0.025f, 0.025f), Skin);
            b.AddBox(new Vector3(0, 0.1f, 0.2f), new Vector3(0.05f, 0.05f, 0.95f), Door);               // bolt
            b.AddBox(new Vector3(0, 0.1f, 0.72f), new Vector3(0.11f, 0.11f, 0.12f), Stone);             // bolt head
            b.Transform = Matrix4x4.identity;
            if (level >= 2) AddFlag(b, new Vector3(-0.42f, h, -0.3f), 0.55f);
            if (level >= 3) b.AddCylinder(new Vector3(0, h * 0.5f, 0), 0.535f, 0.05f, 8, Gold);
        }

        // Bastion: squat round curtain wall with a team dome and a big shield on its face.
        static void BuildBastion(MeshBuilder b, int level)
        {
            float h = 0.45f + 0.08f * level;
            b.AddCylinder(Vector3.zero, 0.62f, h, 10, Stone, false, 0.58f);
            b.AddCylinder(new Vector3(0, h, 0), 0.6f, 0.07f, 10, StoneDark);
            b.AddCrenellations(new Vector3(0, h + 0.07f, 0), 0.55f, 10, 0.11f, StoneDark);
            // dome: a frustum then a cone, both in team colour
            b.AddCylinder(new Vector3(0, h + 0.07f, 0), 0.42f, 0.16f, 10, MeshBuilder.Team(0.9f), false, 0.36f);
            b.AddCone(new Vector3(0, h + 0.23f, 0), 0.36f, 0.3f, 10, MeshBuilder.Team());
            b.AddCylinder(new Vector3(0, h + 0.5f, 0), 0.06f, 0.08f, 6, Gold);
            // the shield emblem on the front (-z faces the camera)
            b.AddBox(new Vector3(0, h * 0.52f, -0.6f), new Vector3(0.44f, 0.4f, 0.06f), MeshBuilder.Team(0.75f));
            b.AddTriangle(new Vector3(-0.22f, h * 0.52f - 0.2f, -0.635f), new Vector3(0f, h * 0.52f - 0.4f, -0.635f), new Vector3(0.22f, h * 0.52f - 0.2f, -0.635f), MeshBuilder.Team(0.75f));
            b.AddBox(new Vector3(0, h * 0.52f - 0.02f, -0.64f), new Vector3(0.1f, 0.1f, 0.03f), Gold);
            if (level >= 2) AddFlag(b, new Vector3(0, h + 0.58f, 0), 0.3f);
            if (level >= 3) b.AddCylinder(new Vector3(0, h * 0.2f, 0), 0.625f, 0.05f, 10, Gold);
        }

        // Beacon: tall open timber mast with a stone brazier and a team-coloured fire on top.
        static void BuildBeacon(MeshBuilder b, int level)
        {
            float h = 1.15f + 0.15f * level;
            b.AddCylinder(Vector3.zero, 0.36f, 0.14f, 6, StoneDark);
            for (int i = 0; i < 4; i++)
            {
                float sx = i % 2 == 0 ? -1f : 1f, sz = i < 2 ? -1f : 1f;
                var foot = new Vector3(sx * 0.27f, 0.14f, sz * 0.27f);
                var top = new Vector3(sx * 0.11f, h, sz * 0.11f);
                var mid = (foot + top) * 0.5f;
                var dir = top - foot;
                b.Transform = Matrix4x4.TRS(mid, Quaternion.FromToRotation(Vector3.up, dir), Vector3.one);
                b.AddBox(Vector3.zero, new Vector3(0.06f, dir.magnitude, 0.06f), Wood);
            }
            b.Transform = Matrix4x4.identity;
            // cross braces
            b.AddBox(new Vector3(0, h * 0.4f, -0.2f), new Vector3(0.4f, 0.05f, 0.04f), Wood);
            b.AddBox(new Vector3(0, h * 0.7f, -0.15f), new Vector3(0.3f, 0.05f, 0.04f), Wood);
            // brazier and fire
            b.AddCylinder(new Vector3(0, h, 0), 0.16f, 0.16f, 8, StoneDark, true, 0.24f);
            b.AddCone(new Vector3(0, h + 0.16f, 0), 0.2f, 0.42f, 6, MeshBuilder.Team(1.1f));
            b.AddCone(new Vector3(0, h + 0.16f, 0), 0.11f, 0.28f, 5, Gold, 30f);
            if (level >= 2) AddFlag(b, new Vector3(0.3f, 0.14f, 0.3f), 0.7f);
            if (level >= 3) b.AddBox(new Vector3(0, h * 0.55f, 0), new Vector3(0.3f, 0.06f, 0.3f), Gold);
        }

        static void AddFlag(MeshBuilder b, Vector3 top, float poleHeight)
        {
            b.AddBox(top + Vector3.up * poleHeight * 0.5f, new Vector3(0.03f, poleHeight, 0.03f), Wood);
            Vector3 p = top + Vector3.up * poleHeight;
            Vector3 a = p + new Vector3(0.015f, 0, 0), c = p + new Vector3(0.26f, -0.07f, 0), d = p + new Vector3(0.015f, -0.14f, 0);
            b.AddTriangle(a, c, d, MeshBuilder.Team());       // front
            b.AddTriangle(a, d, c, MeshBuilder.Team(0.85f));  // back (flag is two-sided)
        }

        /// <summary>Hexagonal sand pad under each building.</summary>
        public static Mesh Pad(Color sand)
        {
            var b = new MeshBuilder();
            b.AddCylinder(new Vector3(0, -0.02f, 0), 0.82f, 0.06f, 6, new Color(sand.r, sand.g, sand.b, 1f));
            return b.ToMesh("Pad");
        }

        static readonly Dictionary<int, Mesh> soldierCache = new Dictionary<int, Mesh>();
        public const int HelmetStyles = 4;
        static readonly Color Legs = new Color(0.25f, 0.22f, 0.25f, 1f);

        /// <summary>
        /// Unit-height soldier with team tunic and helmet. Skins change the helmet:
        /// 0 iron cap, 1 knight's plume, 2 horned helm, 3 royal crown.
        /// Each troop kind has its own silhouette so columns read at phone size:
        /// infantry carry a spear and side shield; runners are slim, mid-stride, with a streaming team scarf;
        /// shield troops hide behind a big team-coloured tower shield; rams are a roofed battering ram on wheels.
        /// </summary>
        public static Mesh Soldier(int skin = 0, TroopKind kind = TroopKind.Infantry)
        {
            skin = Mathf.Clamp(skin, 0, HelmetStyles - 1);
            int key = skin * 8 + (int)kind;
            if (soldierCache.TryGetValue(key, out var cached) && cached != null) return cached;
            var b = new MeshBuilder();
            if (kind == TroopKind.Ram)
            {
                BuildRam(b);
                var rm = b.ToMesh("Ram");
                soldierCache[key] = rm;
                return rm;
            }
            if (kind == TroopKind.Runner)
            {
                b.AddBox(new Vector3(-0.1f, 0.15f, 0.1f), new Vector3(0.13f, 0.3f, 0.15f), Legs);   // legs mid-stride
                b.AddBox(new Vector3(0.1f, 0.15f, -0.1f), new Vector3(0.13f, 0.3f, 0.15f), Legs);
                b.AddBox(new Vector3(0, 0.5f, 0.03f), new Vector3(0.36f, 0.4f, 0.24f), MeshBuilder.Team());            // light tunic
                b.AddBox(new Vector3(0, 0.82f, 0.05f), new Vector3(0.28f, 0.26f, 0.26f), Skin);                     // head
                b.AddBox(new Vector3(0, 0.66f, -0.3f), new Vector3(0.2f, 0.07f, 0.4f), MeshBuilder.Team(1.15f));     // scarf streaming back
                b.AddBox(new Vector3(0.24f, 0.55f, 0.12f), new Vector3(0.05f, 0.3f, 0.05f), Wood);                   // short dagger
            }
            else
            {
                b.AddBox(new Vector3(-0.12f, 0.15f, 0), new Vector3(0.16f, 0.3f, 0.18f), Legs); // legs
                b.AddBox(new Vector3(0.12f, 0.15f, 0), new Vector3(0.16f, 0.3f, 0.18f), Legs);
                b.AddBox(new Vector3(0, 0.5f, 0), new Vector3(0.46f, 0.42f, 0.3f), MeshBuilder.Team());               // tunic
                b.AddBox(new Vector3(0, 0.84f, 0), new Vector3(0.3f, 0.28f, 0.28f), Skin);                           // head
                if (kind == TroopKind.Shield)
                {
                    // big tower shield carried in front (+z is the marching direction)
                    b.AddBox(new Vector3(0, 0.5f, 0.27f), new Vector3(0.66f, 0.78f, 0.07f), MeshBuilder.Team(0.7f));
                    b.AddBox(new Vector3(0, 0.5f, 0.31f), new Vector3(0.14f, 0.14f, 0.04f), Gold);
                    b.AddBox(new Vector3(0, 0.9f, 0.27f), new Vector3(0.7f, 0.05f, 0.08f), StoneDark);
                }
                else
                {
                    b.AddBox(new Vector3(0.3f, 0.6f, 0.05f), new Vector3(0.05f, 0.9f, 0.05f), Wood);                     // spear
                    b.AddCone(new Vector3(0.3f, 1.05f, 0.05f), 0.06f, 0.14f, 4, Stone);
                    b.AddBox(new Vector3(-0.27f, 0.5f, 0.02f), new Vector3(0.06f, 0.34f, 0.3f), MeshBuilder.Team(0.6f)); // shield
                }
            }
            switch (skin)
            {
                case 1: // plume
                    b.AddBox(new Vector3(0, 1.0f, 0), new Vector3(0.34f, 0.1f, 0.32f), StoneDark);
                    b.AddBox(new Vector3(0, 1.16f, -0.02f), new Vector3(0.07f, 0.24f, 0.3f), MeshBuilder.Team(1.1f));
                    break;
                case 2: // horns
                    b.AddBox(new Vector3(0, 1.0f, 0), new Vector3(0.34f, 0.12f, 0.32f), StoneDark);
                    b.Transform = Matrix4x4.TRS(new Vector3(0.2f, 1.04f, 0), Quaternion.Euler(0, 0, -55f), Vector3.one);
                    b.AddCone(Vector3.zero, 0.05f, 0.2f, 5, new Color(0.95f, 0.92f, 0.82f, 1f));
                    b.Transform = Matrix4x4.TRS(new Vector3(-0.2f, 1.04f, 0), Quaternion.Euler(0, 0, 55f), Vector3.one);
                    b.AddCone(Vector3.zero, 0.05f, 0.2f, 5, new Color(0.95f, 0.92f, 0.82f, 1f));
                    b.Transform = Matrix4x4.identity;
                    break;
                case 3: // crown
                    b.AddBox(new Vector3(0, 1.0f, 0), new Vector3(0.32f, 0.08f, 0.3f), Gold);
                    b.AddCrenellations(new Vector3(0, 1.04f, 0), 0.13f, 5, 0.07f, Gold);
                    break;
                default: // iron cap in team colour
                    b.AddBox(new Vector3(0, 1.0f, 0), new Vector3(0.34f, 0.1f, 0.32f), MeshBuilder.Team(0.75f));
                    break;
            }
            var m = b.ToMesh("Soldier" + skin + kind);
            soldierCache[key] = m;
            return m;
        }

        // Battering ram: a wheeled shed with a team roof and an iron-capped log sticking out the front (+z).
        static void BuildRam(MeshBuilder b)
        {
            b.AddBox(new Vector3(0, 0.32f, 0), new Vector3(0.62f, 0.3f, 1.0f), Wood);
            // pitched team roof
            b.AddQuad(new Vector3(-0.36f, 0.47f, -0.52f), new Vector3(-0.36f, 0.47f, 0.52f), new Vector3(0f, 0.78f, 0.52f), new Vector3(0f, 0.78f, -0.52f), MeshBuilder.Team());
            b.AddQuad(new Vector3(0.36f, 0.47f, 0.52f), new Vector3(0.36f, 0.47f, -0.52f), new Vector3(0f, 0.78f, -0.52f), new Vector3(0f, 0.78f, 0.52f), MeshBuilder.Team(0.85f));
            b.AddTriangle(new Vector3(-0.36f, 0.47f, -0.52f), new Vector3(0f, 0.78f, -0.52f), new Vector3(0.36f, 0.47f, -0.52f), MeshBuilder.Team(0.7f));
            b.AddTriangle(new Vector3(-0.36f, 0.47f, 0.52f), new Vector3(0.36f, 0.47f, 0.52f), new Vector3(0f, 0.78f, 0.52f), MeshBuilder.Team(0.7f));
            // the log
            b.Transform = Matrix4x4.TRS(new Vector3(0, 0.36f, 0.2f), Quaternion.Euler(90f, 0, 0), Vector3.one);
            b.AddCylinder(Vector3.zero, 0.1f, 0.72f, 6, new Color(0.45f, 0.3f, 0.18f, 1f));
            b.AddCylinder(new Vector3(0, 0.72f, 0), 0.13f, 0.14f, 6, StoneDark);
            // wheels (axis along x)
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -0.34f : 0.34f, z = i < 2 ? -0.32f : 0.32f;
                b.Transform = Matrix4x4.TRS(new Vector3(x, 0.16f, z), Quaternion.Euler(0, 0, 90f), Vector3.one);
                b.AddCylinder(new Vector3(0, -0.05f, 0), 0.16f, 0.1f, 8, Door);
            }
            b.Transform = Matrix4x4.identity;
        }

        public static Mesh Ring
        {
            get
            {
                if (ring != null) return ring;
                var b = new MeshBuilder();
                b.AddRing(Vector3.zero, 0.85f, 1f, 40, Color.white);
                ring = b.ToMesh("Ring");
                return ring;
            }
        }

        public static Mesh Cube
        {
            get
            {
                if (cube != null) return cube;
                var b = new MeshBuilder();
                b.AddBox(Vector3.zero, Vector3.one, MeshBuilder.Team(), true);
                cube = b.ToMesh("Cube");
                return cube;
            }
        }

        public static Mesh SandPad
        {
            get
            {
                if (pad == null) pad = Pad(new Color(0.93f, 0.82f, 0.52f));
                return pad;
            }
        }
    }
}
