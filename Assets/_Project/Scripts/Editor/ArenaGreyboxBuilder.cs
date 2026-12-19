using System.Collections.Generic;
using System.IO;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using ZombieWaves.Level;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Builds the Phase 1 greybox of Arena01 out of simple boxes.
    /// Menu: ZombieWaves > Greybox > Rebuild Arena01.
    /// Running it again deletes the old greybox and builds a fresh one,
    /// so layout changes are made here, in code, and stay reproducible.
    ///
    /// Layout (metres, +Z is north):
    ///   Building: x -8..8, z 0..10, two storeys (ground 0-3.5, upper 3.8-7).
    ///     Start Room = ground floor, Room 2 = upper floor, linked by inside stairs.
    ///     Front door (south) and back door (north) are blocked with debris.
    ///     Barricade windows: W1, W2 (south), W3 (west) downstairs; W4, W5 (north) upstairs,
    ///     reached from outside by a back walkway and ramp.
    ///   Street: z -12..-2 running east-west. Town square: x -12..12, z -38..-12.
    ///   Buyable doors, area fences and window clips are added by <see cref="DoorsBuilder"/>.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class ArenaGreyboxBuilder
    {
        private const string ScenePath = "Assets/_Project/Scenes/Arena01.unity";
        private const string MaterialFolder = "Assets/_Project/Art/Materials/Greybox";
        private const string NavMeshFolder = "Assets/_Project/Scenes/Arena01";
        private const string NavMeshAssetPath = NavMeshFolder + "/NavMesh-Arena01.asset";

        private const float GroundTop = 3.5f;   // ground floor ceiling / slab bottom
        private const float UpperFloor = 3.8f;  // upper floor walking height
        private const float RoofBottom = 7.0f;
        private const float WallThick = 0.3f;

        private static readonly Dictionary<string, Material> Mats = new Dictionary<string, Material>();

        private struct Opening
        {
            public float Center, Width, Bottom, Top;
            public Opening(float center, float width, float bottom, float top)
            { Center = center; Width = width; Bottom = bottom; Top = top; }
        }

        [MenuItem("ZombieWaves/Greybox/Rebuild Arena01")]
        public static void Rebuild()
        {
            Scene arena = SceneManager.GetSceneByPath(ScenePath);
            if (!arena.IsValid() || !arena.isLoaded)
            {
                // Open additively so other open scenes (and their unsaved changes) are left alone.
                arena = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            }
            Scene previousActive = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(arena);

            foreach (var root in arena.GetRootGameObjects())
            {
                if (root.name == "Greybox" || root.name == "SpawnPoints" || root.name == "NavMesh" || root.name == "Phase0_TestCube")
                    Object.DestroyImmediate(root);
            }

            CreateMaterials();

            var greybox = new GameObject("Greybox").transform;
            BuildGround(greybox);
            BuildBuilding(greybox);
            BuildStreetAndSquare(greybox);
            BuildSurroundings(greybox);
            BuildSpawnPoints();
            DoorsBuilder.Apply(greybox, arena);
            SetupLightingAndCamera(arena);
            BakeNavMesh(greybox.gameObject);

            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
            if (previousActive.IsValid() && previousActive.isLoaded) SceneManager.SetActiveScene(previousActive);
            Debug.Log("[ArenaGreyboxBuilder] Arena01 greybox rebuilt, NavMesh baked and scene saved.");
        }

        // ---------------------------------------------------------------- materials

        internal static void CreateMaterials()
        {
            Directory.CreateDirectory(MaterialFolder);
            Mats.Clear();
            Mat("Ground", new Color(0.33f, 0.35f, 0.30f));
            Mat("Road", new Color(0.17f, 0.17f, 0.18f));
            Mat("Paving", new Color(0.50f, 0.48f, 0.45f));
            Mat("Wall", new Color(0.74f, 0.71f, 0.65f));
            Mat("Floor", new Color(0.45f, 0.37f, 0.29f));
            Mat("Roof", new Color(0.30f, 0.25f, 0.22f));
            Mat("Debris", new Color(0.38f, 0.29f, 0.20f));
            Mat("Boards", new Color(0.58f, 0.42f, 0.25f));
            Mat("Filler", new Color(0.52f, 0.53f, 0.56f));
            Mat("Prop", new Color(0.30f, 0.34f, 0.42f));
            Mat("Boundary", new Color(0.38f, 0.38f, 0.40f));
            AssetDatabase.SaveAssets();
        }

        private static void Mat(string name, Color color)
        {
            string path = $"{MaterialFolder}/M_Greybox_{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", 0.15f);
            EditorUtility.SetDirty(mat);
            Mats[name] = mat;
        }

        // ---------------------------------------------------------------- helpers

        internal static GameObject Box(string name, Transform parent, Vector3 center, Vector3 size, string mat, float yRotation = 0f)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.Euler(0f, yRotation, 0f);
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = Mats[mat];
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI);
            return go;
        }

        /// <summary>Box from min corner to max corner.</summary>
        internal static GameObject BoxMinMax(string name, Transform parent, Vector3 min, Vector3 max, string mat)
        {
            return Box(name, parent, (min + max) * 0.5f, max - min, mat);
        }

        internal static Transform Group(string name, Transform parent)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        internal static void IgnoreForNavMesh(GameObject go)
        {
            var mod = go.AddComponent<NavMeshModifier>();
            mod.ignoreFromBuild = true;
        }

        /// <summary>Still blocks the NavMesh, but nothing walkable is made on top of it (roofs, building blocks).</summary>
        private static void NotWalkable(GameObject go)
        {
            var mod = go.AddComponent<NavMeshModifier>();
            mod.overrideArea = true;
            mod.area = 1; // built-in "Not Walkable"
        }

        /// <summary>
        /// A straight wall with rectangular holes in it (doors / windows).
        /// alongX = true: the wall runs along X at fixed z = line. Otherwise along Z at fixed x = line.
        /// </summary>
        private static void Wall(string name, Transform parent, bool alongX, float line, float from, float to,
                                 float bottom, float top, params Opening[] openings)
        {
            var wall = Group(name, parent);
            var list = new List<Opening>(openings);
            list.Sort((a, b) => a.Center.CompareTo(b.Center));
            float cursor = from;
            int i = 0;

            void Piece(float a, float b, float y0, float y1)
            {
                if (b - a < 0.01f || y1 - y0 < 0.01f) return;
                Vector3 min = alongX ? new Vector3(a, y0, line - WallThick / 2) : new Vector3(line - WallThick / 2, y0, a);
                Vector3 max = alongX ? new Vector3(b, y1, line + WallThick / 2) : new Vector3(line + WallThick / 2, y1, b);
                BoxMinMax($"{name}_Piece{i++}", wall, min, max, "Wall");
            }

            foreach (var o in list)
            {
                float o0 = o.Center - o.Width / 2, o1 = o.Center + o.Width / 2;
                Piece(cursor, o0, bottom, top);       // solid part before the hole
                Piece(o0, o1, bottom, o.Bottom);      // below the hole (window sill)
                Piece(o0, o1, o.Top, top);            // above the hole (lintel)
                cursor = o1;
            }
            Piece(cursor, to, bottom, top);
        }

        // ---------------------------------------------------------------- ground

        private static void BuildGround(Transform root)
        {
            var g = Group("Ground", root);
            BoxMinMax("Ground", g, new Vector3(-45, -0.5f, -45), new Vector3(45, 0, 25), "Ground");
        }

        // ---------------------------------------------------------------- building

        private static void BuildBuilding(Transform root)
        {
            var b = Group("Building", root);
            float x0 = -8f, x1 = 8f, z0 = 0f, z1 = 10f;
            float e = WallThick / 2;

            // --- Ground floor (Start Room)
            var gf = Group("StartRoom_GroundFloor", b);
            BoxMinMax("Floor", gf, new Vector3(x0, 0f, z0), new Vector3(x1, 0.02f, z1), "Floor");
            Wall("Wall_South", gf, true, z0, x0 - e, x1 + e, 0f, GroundTop,
                 new Opening(0f, 2.0f, 0f, 2.4f),      // front door (blocked by debris)
                 new Opening(-5f, 1.6f, 0.9f, 2.2f),   // window W1
                 new Opening(3.5f, 1.6f, 0.9f, 2.2f)); // window W2
            Wall("Wall_North", gf, true, z1, x0 - e, x1 + e, 0f, GroundTop,
                 new Opening(0f, 2.0f, 0f, 2.4f));     // back door (blocked by debris)
            Wall("Wall_West", gf, false, x0, z0 + e, z1 - e, 0f, GroundTop,
                 new Opening(5f, 1.6f, 0.9f, 2.2f));   // window W3
            Wall("Wall_East", gf, false, x1, z0 + e, z1 - e, 0f, GroundTop);

            // --- Stairs up to Room 2 (along the east wall, climbing north)
            var stairs = Group("Stairs", gf);
            const int steps = 13;
            float rise = UpperFloor / steps, run = 0.5f, sx0 = 5.55f, sx1 = x1 - e, sz = 1.0f;
            for (int i = 0; i < steps; i++)
            {
                BoxMinMax($"Step{i:00}", stairs,
                          new Vector3(sx0, 0f, sz + run * i),
                          new Vector3(sx1, rise * (i + 1), sz + run * (i + 1)), "Floor");
            }
            float stairTopZ = sz + run * steps; // 7.5

            // --- Upper floor slab with a hole over the stairs
            var uf = Group("Room2_UpperFloor", b);
            BoxMinMax("Slab_Main", uf, new Vector3(x0 + e, GroundTop, z0 + e), new Vector3(sx0, UpperFloor, z1 - e), "Floor");
            BoxMinMax("Slab_StairLanding", uf, new Vector3(sx0, GroundTop, stairTopZ), new Vector3(x1 - e, UpperFloor, z1 - e), "Floor");
            BoxMinMax("Railing_Stairwell", uf, new Vector3(sx0 - 0.1f, UpperFloor, z0 + e), new Vector3(sx0, UpperFloor + 1.0f, stairTopZ - 0.05f), "Wall");

            Wall("Wall_South", uf, true, z0, x0 - e, x1 + e, UpperFloor, RoofBottom);
            Wall("Wall_North", uf, true, z1, x0 - e, x1 + e, UpperFloor, RoofBottom,
                 new Opening(-4f, 1.6f, 4.7f, 6.0f),   // window W4
                 new Opening(2f, 1.6f, 4.7f, 6.0f));   // window W5
            Wall("Wall_West", uf, false, x0, z0 + e, z1 - e, UpperFloor, RoofBottom);
            Wall("Wall_East", uf, false, x1, z0 + e, z1 - e, UpperFloor, RoofBottom);
            // Fill the strip between the two storeys on the outside.
            Wall("Band_South", uf, true, z0, x0 - e, x1 + e, GroundTop, UpperFloor);
            Wall("Band_North", uf, true, z1, x0 - e, x1 + e, GroundTop, UpperFloor);
            Wall("Band_West", uf, false, x0, z0 + e, z1 - e, GroundTop, UpperFloor);
            Wall("Band_East", uf, false, x1, z0 + e, z1 - e, GroundTop, UpperFloor);

            var roof = BoxMinMax("Roof", b, new Vector3(x0 - e, RoofBottom, z0 - e), new Vector3(x1 + e, RoofBottom + 0.3f, z1 + e), "Roof");
            NotWalkable(roof);

            // --- Back walkway + ramp so zombies can reach the upstairs windows
            var walk = Group("BackWalkway", b);
            float wz0 = z1 + e, wz1 = 12.5f;
            BoxMinMax("Walkway", walk, new Vector3(x0, GroundTop - 0.3f, wz0), new Vector3(x1, GroundTop, wz1), "Floor");
            foreach (float px in new[] { -7.6f, -3f, 3f, 7.6f })
                BoxMinMax($"Pillar_{px}", walk, new Vector3(px - 0.15f, 0f, wz1 - 0.35f), new Vector3(px + 0.15f, GroundTop - 0.3f, wz1 - 0.05f), "Wall");
            BoxMinMax("Railing_North", walk, new Vector3(x0, GroundTop, wz1 - 0.1f), new Vector3(x1, GroundTop + 1.0f, wz1), "Wall");
            BoxMinMax("Railing_West", walk, new Vector3(x0, GroundTop, wz0), new Vector3(x0 + 0.1f, GroundTop + 1.0f, wz1), "Wall");

            // Ramp from the walkway's east end (x=8, y=3.5) down to the alley (x=18, y=0).
            float run2 = 10f, len = Mathf.Sqrt(run2 * run2 + GroundTop * GroundTop);
            float angle = Mathf.Atan2(GroundTop, run2) * Mathf.Rad2Deg;
            Vector3 normal = new Vector3(GroundTop, run2, 0f) / len;
            Vector3 topCenter = new Vector3(x1 + run2 / 2, GroundTop / 2, (wz0 + wz1) / 2);
            var ramp = Box("Ramp", walk, topCenter - normal * 0.15f, new Vector3(len, 0.3f, wz1 - wz0), "Floor");
            ramp.transform.localRotation = Quaternion.Euler(0f, 0f, -angle);

            // --- Blocked doorways (debris piles; become buyable in a later phase)
            BuildDebris("Debris_FrontDoor", b, new Vector3(0f, 0f, z0), 0f);
            BuildDebris("Debris_BackDoor", b, new Vector3(0f, 0f, z1), 0f);

            // --- Barricade windows (boards on the outside face, facing out)
            BuildBarricade("Barricade_W1", b, new Vector3(-5f, 0.9f, z0), 180f, 0f, "StartRoom");
            BuildBarricade("Barricade_W2", b, new Vector3(3.5f, 0.9f, z0), 180f, 0f, "StartRoom");
            BuildBarricade("Barricade_W3", b, new Vector3(x0, 0.9f, 5f), 270f, 0f, "StartRoom");
            BuildBarricade("Barricade_W4", b, new Vector3(-4f, 4.7f, z1), 0f, UpperFloor, "Room2");
            BuildBarricade("Barricade_W5", b, new Vector3(2f, 4.7f, z1), 0f, UpperFloor, "Room2");

            // --- Interior lights
            AddPointLight("Light_StartRoom", b, new Vector3(-2f, 3.0f, 5f));
            AddPointLight("Light_Room2", b, new Vector3(-1f, 6.5f, 5f));
        }

        internal static void BuildDebris(string name, Transform parent, Vector3 doorBase, float yRot)
        {
            var d = Group(name, parent);
            d.localPosition = doorBase;
            d.localRotation = Quaternion.Euler(0f, yRot, 0f);
            var rng = new System.Random(name.GetHashCode());
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            // Visual junk (planks, crates, a fridge...)
            Box("Crate", d, new Vector3(-0.5f, 0.45f, 0f), new Vector3(0.9f, 0.9f, 0.9f), "Debris", R(-20, 20));
            Box("Crate2", d, new Vector3(0.45f, 0.35f, 0.1f), new Vector3(0.7f, 0.7f, 0.7f), "Debris", R(-30, 30));
            Box("Fridge", d, new Vector3(0.1f, 1.3f, -0.05f), new Vector3(0.8f, 0.9f, 0.6f), "Prop", R(-15, 15));
            for (int i = 0; i < 4; i++)
            {
                var plank = Box($"Plank{i}", d, new Vector3(R(-0.6f, 0.6f), R(0.6f, 2.1f), R(-0.2f, 0.2f)), new Vector3(2.0f, 0.15f, 0.05f), "Boards", R(-10, 10));
                plank.transform.localRotation *= Quaternion.Euler(0f, 0f, R(-35, 35));
            }
            // One clean collider that fills the doorway completely.
            var blocker = new GameObject("Blocker");
            blocker.transform.SetParent(d, false);
            blocker.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            var col = blocker.AddComponent<BoxCollider>();
            col.size = new Vector3(2.0f, 2.4f, 0.9f);
            var obstacle = blocker.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = col.size;
            obstacle.carving = true;
        }

        /// <param name="sillBase">window bottom point in the wall plane</param>
        /// <param name="outwardYaw">yaw that makes +Z point out of the building</param>
        /// <param name="insideFloorY">floor height on the inside (where the player stands)</param>
        private static void BuildBarricade(string name, Transform parent, Vector3 sillBase, float outwardYaw, float insideFloorY, string area)
        {
            var bar = Group(name, parent);
            bar.localPosition = sillBase;
            bar.localRotation = Quaternion.Euler(0f, outwardYaw, 0f);

            var boards = Group("Boards", bar);
            var rng = new System.Random(name.GetHashCode());
            for (int i = 0; i < 5; i++)
            {
                float y = 0.15f + i * 0.25f;
                var board = Box($"Board{i}", boards, new Vector3(0f, y, WallThick / 2 + 0.04f), new Vector3(1.9f, 0.18f, 0.05f), "Boards");
                board.transform.localRotation = Quaternion.Euler(0f, 0f, (float)(rng.NextDouble() * 16 - 8));
                GameObjectUtility.SetStaticEditorFlags(board, 0); // boards get torn off at runtime
                IgnoreForNavMesh(board);
            }

            // Where zombies stand to tear boards (outside, on the ground/walkway).
            var outside = new GameObject("ZombieAttackPoint").transform;
            outside.SetParent(bar, false);
            outside.localPosition = new Vector3(0f, -sillBase.y + (insideFloorY > 0 ? GroundTop : 0f), 1.0f);
            outside.localRotation = Quaternion.Euler(0f, 180f, 0f);

            // Where the player stands to repair (inside).
            var inside = new GameObject("PlayerRepairPoint").transform;
            inside.SetParent(bar, false);
            inside.localPosition = new Vector3(0f, -sillBase.y + insideFloorY, -1.0f);

            // Trigger on the inside: standing here (and looking at the window) shows the repair prompt.
            var zone = new GameObject("InteractZone");
            zone.layer = ProjectLayers.Layer("Interactable");
            zone.transform.SetParent(bar, false);
            zone.transform.localPosition = new Vector3(0f, -sillBase.y + insideFloorY + 1.1f, -0.8f);
            var zoneBox = zone.AddComponent<BoxCollider>();
            zoneBox.isTrigger = true;
            zoneBox.size = new Vector3(2.2f, 2.2f, 1.6f);
            IgnoreForNavMesh(zone); // triggers must not block zombies

            bar.gameObject.AddComponent<Barricade>().area = area;
        }

        private static void AddPointLight(string name, Transform parent, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 14f;
            l.intensity = 6f;
            l.color = new Color(1f, 0.85f, 0.65f);
            l.shadows = LightShadows.Soft;
        }

        // ---------------------------------------------------------------- street + square

        private static void BuildStreetAndSquare(Transform root)
        {
            var s = Group("Street", root);
            BoxMinMax("Road", s, new Vector3(-40, 0f, -12), new Vector3(40, 0.02f, -2), "Road");
            for (int i = -38; i <= 38; i += 6)
                BoxMinMax($"LaneMark{i}", s, new Vector3(i, 0.02f, -7.1f), new Vector3(i + 2.5f, 0.025f, -6.9f), "Paving");

            // Cover: wrecked cars, a bus, sandbags
            Box("Car_Wreck1", s, new Vector3(-20f, 0.75f, -9f), new Vector3(4.4f, 1.5f, 1.9f), "Prop", 12f);
            Box("Car_Wreck2", s, new Vector3(13f, 0.75f, -5f), new Vector3(4.4f, 1.5f, 1.9f), "Prop", 35f);
            Box("Bus_Burned", s, new Vector3(28f, 1.5f, -8f), new Vector3(10f, 3f, 2.6f), "Prop", -6f);
            Box("Sandbags1", s, new Vector3(-6f, 0.45f, -11f), new Vector3(3f, 0.9f, 0.8f), "Debris");
            Box("Sandbags2", s, new Vector3(6f, 0.45f, -11.3f), new Vector3(3f, 0.9f, 0.8f), "Debris", 10f);

            var sq = Group("TownSquare", root);
            BoxMinMax("Paving", sq, new Vector3(-12, 0f, -38), new Vector3(12, 0.02f, -12), "Paving");
            var basin = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            basin.name = "Fountain_Basin";
            basin.transform.SetParent(sq, false);
            basin.transform.localPosition = new Vector3(0f, 0.4f, -25f);
            basin.transform.localScale = new Vector3(5f, 0.4f, 5f);
            basin.GetComponent<MeshRenderer>().sharedMaterial = Mats["Wall"];
            var pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillar.name = "Fountain_Statue";
            pillar.transform.SetParent(sq, false);
            pillar.transform.localPosition = new Vector3(0f, 1.6f, -25f);
            pillar.transform.localScale = new Vector3(1f, 1.6f, 1f);
            pillar.GetComponent<MeshRenderer>().sharedMaterial = Mats["Filler"];
            foreach (var go in new[] { basin, pillar })
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI);

            Box("Bench1", sq, new Vector3(-7f, 0.25f, -20f), new Vector3(2f, 0.5f, 0.6f), "Debris");
            Box("Bench2", sq, new Vector3(7f, 0.25f, -30f), new Vector3(2f, 0.5f, 0.6f), "Debris");
            Box("Car_Wreck3", sq, new Vector3(-6f, 0.75f, -32f), new Vector3(4.4f, 1.5f, 1.9f), "Prop", 70f);
            Box("Kiosk", sq, new Vector3(8f, 1.3f, -17f), new Vector3(2.5f, 2.6f, 2.5f), "Filler");
            for (int i = 0; i < 4; i++)
            {
                var lamp = BoxMinMax($"LampPost{i}", sq, Vector3.zero, Vector3.one, "Boundary");
                float lx = (i % 2 == 0) ? -11f : 11f, lz = (i < 2) ? -13f : -37f;
                lamp.transform.localPosition = new Vector3(lx, 2f, lz);
                lamp.transform.localScale = new Vector3(0.2f, 4f, 0.2f);
            }
        }

        // ---------------------------------------------------------------- filler buildings + boundary

        private static void BuildSurroundings(Transform root)
        {
            var f = Group("FillerBuildings", root);
            NotWalkable(BoxMinMax("Block_NW", f, new Vector3(-40, 0, 0), new Vector3(-12, 9, 20), "Filler"));
            NotWalkable(BoxMinMax("Block_NE", f, new Vector3(12, 0, 0), new Vector3(40, 8, 8), "Filler"));
            NotWalkable(BoxMinMax("Block_SW", f, new Vector3(-40, 0, -40), new Vector3(-16, 10, -14), "Filler"));
            NotWalkable(BoxMinMax("Block_SE", f, new Vector3(16, 0, -40), new Vector3(40, 7, -14), "Filler"));

            var bnd = Group("Boundary", root);
            NotWalkable(BoxMinMax("Wall_W", bnd, new Vector3(-41, 0, -41), new Vector3(-40, 8, 21), "Boundary"));
            NotWalkable(BoxMinMax("Wall_E", bnd, new Vector3(40, 0, -41), new Vector3(41, 8, 21), "Boundary"));
            NotWalkable(BoxMinMax("Wall_S", bnd, new Vector3(-41, 0, -41), new Vector3(41, 8, -40), "Boundary"));
            NotWalkable(BoxMinMax("Wall_N", bnd, new Vector3(-41, 0, 20), new Vector3(41, 8, 21), "Boundary"));
        }

        // ---------------------------------------------------------------- spawn points

        private static void BuildSpawnPoints()
        {
            var root = new GameObject("SpawnPoints").transform;
            var players = Group("Players", root);
            Spawn(players, "PlayerSpawn_1", new Vector3(-4f, 0f, 6f), 180f, SpawnPoint.SpawnKind.Player, "StartRoom");
            Spawn(players, "PlayerSpawn_2", new Vector3(-1.5f, 0f, 6f), 180f, SpawnPoint.SpawnKind.Player, "StartRoom");

            var z = Group("Zombies", root);
            Spawn(z, "ZSpawn_StartRoom_StreetW", new Vector3(-30f, 0f, -6f), 90f, SpawnPoint.SpawnKind.Zombie, "StartRoom");
            Spawn(z, "ZSpawn_StartRoom_StreetE", new Vector3(30f, 0f, -4f), 270f, SpawnPoint.SpawnKind.Zombie, "StartRoom");
            Spawn(z, "ZSpawn_StartRoom_SideAlleyW", new Vector3(-10f, 0f, 18f), 180f, SpawnPoint.SpawnKind.Zombie, "StartRoom");
            Spawn(z, "ZSpawn_Room2_AlleyE", new Vector3(34f, 0f, 14f), 270f, SpawnPoint.SpawnKind.Zombie, "Room2");
            Spawn(z, "ZSpawn_Room2_AlleyMid", new Vector3(22f, 0f, 17f), 270f, SpawnPoint.SpawnKind.Zombie, "Room2");
            Spawn(z, "ZSpawn_Street_W", new Vector3(-38f, 0f, -10f), 90f, SpawnPoint.SpawnKind.Zombie, "Street");
            Spawn(z, "ZSpawn_Street_E", new Vector3(38f, 0f, -10f), 270f, SpawnPoint.SpawnKind.Zombie, "Street");
            Spawn(z, "ZSpawn_Square_SW", new Vector3(-14f, 0f, -38f), 0f, SpawnPoint.SpawnKind.Zombie, "Square");
            Spawn(z, "ZSpawn_Square_S", new Vector3(0f, 0f, -38.5f), 0f, SpawnPoint.SpawnKind.Zombie, "Square");
            Spawn(z, "ZSpawn_Square_SE", new Vector3(14f, 0f, -38f), 0f, SpawnPoint.SpawnKind.Zombie, "Square");
        }

        internal static void Spawn(Transform parent, string name, Vector3 pos, float yaw, SpawnPoint.SpawnKind kind, string area)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var sp = go.AddComponent<SpawnPoint>();
            sp.kind = kind;
            sp.area = area;
        }

        // ---------------------------------------------------------------- lighting, camera, navmesh

        private static void SetupLightingAndCamera(Scene arena)
        {
            foreach (var root in arena.GetRootGameObjects())
            {
                var light = root.GetComponent<Light>();
                if (light != null && light.type == LightType.Directional)
                {
                    root.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
                    light.shadows = LightShadows.Soft;
                    light.intensity = 1.2f;
                }
                var cam = root.GetComponent<Camera>();
                if (cam != null && root.name == "Main Camera")
                {
                    // Overview camera until the first-person player exists.
                    root.transform.position = new Vector3(0f, 28f, -52f);
                    root.transform.rotation = Quaternion.Euler(35f, 0f, 0f);
                    cam.farClipPlane = 300f;
                }
            }
        }

        internal static void BakeNavMesh(GameObject greybox)
        {
            // Only collect the greybox itself: other scenes that happen to be open
            // (e.g. GetStarted_Scene) must not leak into Arena01's NavMesh.
            var surface = greybox.GetComponent<NavMeshSurface>();
            if (surface == null) surface = greybox.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Children;
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            surface.agentTypeID = 0; // Humanoid
            surface.BuildNavMesh();

            Directory.CreateDirectory(NavMeshFolder);
            if (AssetDatabase.LoadAssetAtPath<NavMeshData>(NavMeshAssetPath) != null)
                AssetDatabase.DeleteAsset(NavMeshAssetPath);
            AssetDatabase.CreateAsset(surface.navMeshData, NavMeshAssetPath);
            AssetDatabase.SaveAssets();
        }
    }
}
