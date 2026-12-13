using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace VoyageRecorder
{
    /// <summary>
    /// Places matte weathered-timber Chartroom Voyages notice boards at Gold Rock City, Fort Aestrin, and Dragon
    /// Cliffs, with a depth-tested chart display quad that keeps the player's last-viewed race or world chart
    /// pinned in-world and clickable <see cref="GoPointerButton"/> directly on the backing mesh.
    /// </summary>
    internal static class CapitalBoards
    {
        private readonly struct Placement
        {
            public readonly Vector3 Pos;
            public readonly Vector3 Euler;
            public Placement(float x, float y, float z, float rx, float ry, float rz)
            {
                Pos = new Vector3(x, y, z);
                Euler = new Vector3(rx, ry, rz);
            }
        }

        private static readonly Dictionary<int, Placement> Presets = new Dictionary<int, Placement>
        {
            [1] = new Placement(-2.2566f, -0.7034f, 9.0651f, 0f, 82.70f, 0f),
            [9] = new Placement(8.9790f, -1.2850f, 1.1933f, 0.05f, 270.66f, 0f),
            [15] = new Placement(3.3204f, -0.4496f, -1.8458f, 0f, 3.50f, 0f)
        };

        private static readonly Dictionary<int, GameObject> spawnedByIsland = new Dictionary<int, GameObject>();
        private static readonly List<Material> displayMaterials = new List<Material>();
        private static readonly List<Renderer> woodRenderers = new List<Renderer>();
        private static Material sharedTimberMaterial;
        private static Texture2D pinnedChart;
        private static Texture2D defaultChart;
        private static Texture2D woodTexture;
        private static bool boardsVisible = true;

        internal static void SetVisible(bool visible)
        {
            boardsVisible = visible;
            foreach (var pair in spawnedByIsland)
                if (pair.Value != null) pair.Value.SetActive(visible);
        }

        internal static void PinChartTexture(Texture2D chart)
        {
            if (chart == null) return;
            pinnedChart = chart;
            for (int i = displayMaterials.Count - 1; i >= 0; i--)
            {
                if (displayMaterials[i] == null) displayMaterials.RemoveAt(i);
                else displayMaterials[i].mainTexture = pinnedChart;
            }
        }

        /// <summary>
        /// Ensures all three capital boards are spawned once the world is playing (catches ports whose
        /// <c>Port.Start</c> ran before <c>Refs.islands</c> finished registering).
        /// </summary>
        internal static void EnsureAllSpawned()
        {
            if (Port.ports == null) return;
            foreach (Port port in Port.ports)
            {
                if (port == null) continue;
                try { TryAttach(port); }
                catch (Exception ex) { Plugin.LogOnce("Voyage Recorder could not place a capital board: " + ex); }
            }
        }

        [HarmonyPatch(typeof(Port), "Start")]
        private static class PortStartPatch
        {
            private static void Postfix(Port __instance)
            {
                if (__instance == null) return;
                try { TryAttach(__instance); }
                catch (Exception ex) { Plugin.LogOnce("Voyage Recorder could not place a capital board: " + ex); }
            }
        }

        private static void TryAttach(Port port)
        {
            int island = Discoveries.IslandOf(port);
            if (!Presets.TryGetValue(island, out Placement preset)) return;
            if (spawnedByIsland.TryGetValue(island, out GameObject existing) && existing != null) return;

            var boardRoot = new GameObject("VoyageRecorderCapitalBoard");
            boardRoot.transform.SetParent(port.transform, false);

            Vector3 lossy = port.transform.lossyScale;
            boardRoot.transform.localScale = new Vector3(
                1f / Mathf.Max(0.01f, Mathf.Abs(lossy.x)),
                1f / Mathf.Max(0.01f, Mathf.Abs(lossy.y)),
                1f / Mathf.Max(0.01f, Mathf.Abs(lossy.z)));

            boardRoot.transform.localPosition = preset.Pos;
            boardRoot.transform.localEulerAngles = preset.Euler;

            Shader matte = Shader.Find("Legacy Shaders/Diffuse");
            if (matte == null) matte = Shader.Find("Standard");
            // Borrow Dragon Cliffs' clean native timber material whenever available (avoids GRC's atlas props
            // and Fort Aestrin's dark red wood), falling back to fog-aware matte procedural timber.
            if (sharedTimberMaterial == null)
            {
                if (island == 9) sharedTimberMaterial = FindNativeWoodMaterial(port);
                else if (Port.ports != null)
                {
                    foreach (Port p in Port.ports)
                    {
                        if (p != null && Discoveries.IslandOf(p) == 9)
                        {
                            sharedTimberMaterial = FindNativeWoodMaterial(p);
                            break;
                        }
                    }
                }
                if (sharedTimberMaterial != null)
                {
                    for (int i = woodRenderers.Count - 1; i >= 0; i--)
                    {
                        if (woodRenderers[i] == null) woodRenderers.RemoveAt(i);
                        else woodRenderers[i].sharedMaterial = sharedTimberMaterial;
                    }
                }
            }

            Material woodMat = sharedTimberMaterial;
            if (woodMat == null)
            {
                woodMat = new Material(matte) { color = Color.white, mainTexture = EnsureWoodTexture() };
                if (woodMat.HasProperty("_Glossiness")) woodMat.SetFloat("_Glossiness", 0.04f);
                if (woodMat.HasProperty("_Metallic")) woodMat.SetFloat("_Metallic", 0f);
            }

            var displayMat = new Material(matte) { color = new Color(0.95f, 0.93f, 0.89f, 1f) };
            if (displayMat.HasProperty("_Glossiness")) displayMat.SetFloat("_Glossiness", 0.02f);
            if (displayMat.HasProperty("_Metallic")) displayMat.SetFloat("_Metallic", 0f);
            displayMat.mainTexture = pinnedChart != null ? pinnedChart : EnsureDefaultChart();
            displayMaterials.Add(displayMat);

            // Framed weathered timber notice board with posts planted firmly into the dock/ground.
            Part(boardRoot.transform, "PostLeft", new Vector3(-0.58f, 0.68f, 0f), new Vector3(0.09f, 1.84f, 0.09f), woodMat, keepCollider: false);
            Part(boardRoot.transform, "PostRight", new Vector3(0.58f, 0.68f, 0f), new Vector3(0.09f, 1.84f, 0.09f), woodMat, keepCollider: false);
            // Clickable GoPointerButton MUST sit on a GameObject with both MeshRenderer and Collider so native
            // Outline + GoPointer raycast work reliably.
            var backing = Part(boardRoot.transform, "Backing", new Vector3(0f, 1.22f, 0f), new Vector3(1.16f, 0.84f, 0.05f), woodMat, keepCollider: true);
            Part(boardRoot.transform, "RailTop", new Vector3(0f, 1.66f, 0.02f), new Vector3(1.26f, 0.07f, 0.09f), woodMat, keepCollider: false);
            Part(boardRoot.transform, "RailBottom", new Vector3(0f, 0.78f, 0.02f), new Vector3(1.26f, 0.07f, 0.09f), woodMat, keepCollider: false);
            Part(boardRoot.transform, "RailLeft", new Vector3(-0.60f, 1.22f, 0.02f), new Vector3(0.06f, 0.88f, 0.09f), woodMat, keepCollider: false);
            Part(boardRoot.transform, "RailRight", new Vector3(0.60f, 1.22f, 0.02f), new Vector3(0.06f, 0.88f, 0.09f), woodMat, keepCollider: false);

            var chartFace = GameObject.CreatePrimitive(PrimitiveType.Quad);
            chartFace.name = "ChartDisplay";
            chartFace.transform.SetParent(boardRoot.transform, false);
            chartFace.transform.localPosition = new Vector3(0f, 1.22f, 0.032f);
            chartFace.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            chartFace.transform.localScale = new Vector3(1.08f, 0.74f, 1f);
            var faceCol = chartFace.GetComponent<Collider>();
            if (faceCol != null) UnityEngine.Object.Destroy(faceCol);
            var chartRenderer = chartFace.GetComponent<Renderer>();
            if (chartRenderer != null) chartRenderer.sharedMaterial = displayMat;

            var interact = backing.AddComponent<CapitalBoardButton>();
            interact.lookText = "Chartroom Voyages";
            interact.description = "";

            boardRoot.SetActive(boardsVisible);
            spawnedByIsland[island] = boardRoot;
        }

        private static Material FindNativeWoodMaterial(Port port)
        {
            if (port == null) return null;
            Transform[] roots = port.transform.parent != null
                ? new[] { port.transform, port.transform.parent }
                : new[] { port.transform };

            Material fallbackOpaque = null;
            foreach (Transform searchRoot in roots)
            {
                var renderers = searchRoot.GetComponentsInChildren<MeshRenderer>(true);
                foreach (var r in renderers)
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    string goName = r.gameObject.name.ToLowerInvariant();
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || m.shader == null) continue;
                        string sName = m.shader.name.ToLowerInvariant();
                        if (sName.Contains("transparent") || sName.Contains("particle") || sName.Contains("water")
                            || sName.Contains("gui") || sName.Contains("ui/") || sName.Contains("sprite") || sName.Contains("text"))
                            continue;
                        string mName = m.name.ToLowerInvariant();
                        if (mName.Contains("wood") || mName.Contains("plank") || mName.Contains("timber")
                            || mName.Contains("dock") || mName.Contains("pier") || mName.Contains("board")
                            || goName.Contains("dock") || goName.Contains("pier") || goName.Contains("wood") || goName.Contains("plank"))
                            return m;
                        if (fallbackOpaque == null && (mName.Contains("crate") || mName.Contains("barrel") || mName.Contains("post") || mName.Contains("sign")))
                            fallbackOpaque = m;
                    }
                }
                if (fallbackOpaque != null) return fallbackOpaque;
            }
            return null;
        }

        private static Texture2D EnsureWoodTexture()
        {
            if (woodTexture != null) return woodTexture;
            const int w = 64, h = 128;
            var pixels = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    double grain = Math.Sin(x * 0.55 + Math.Sin(y * 0.08) * 2.2) * 0.5 + 0.5;
                    double fine = Math.Sin(x * 1.9 + y * 0.05) * 0.25 + 0.25;
                    double shade = 0.78 + grain * 0.16 + fine * 0.06;
                    if (x == 0 || x == 32) shade *= 0.68;
                    int idx = (y * w + x) * 4;
                    pixels[idx] = (byte)Math.Min(255, Math.Round(96 * shade));
                    pixels[idx + 1] = (byte)Math.Min(255, Math.Round(66 * shade));
                    pixels[idx + 2] = (byte)Math.Min(255, Math.Round(42 * shade));
                    pixels[idx + 3] = 255;
                }
            }
            woodTexture = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false);
            woodTexture.filterMode = FilterMode.Bilinear;
            woodTexture.wrapMode = TextureWrapMode.Repeat;
            woodTexture.LoadRawTextureData(pixels);
            woodTexture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return woodTexture;
        }

        private static Texture2D EnsureDefaultChart()
        {
            if (defaultChart != null) return defaultChart;
            const int w = 360, h = 248;
            byte[] rgba = ChartPreview.RenderDefaultBoardChart(w, h);
            defaultChart = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false);
            defaultChart.filterMode = FilterMode.Bilinear;
            defaultChart.wrapMode = TextureWrapMode.Clamp;
            defaultChart.LoadRawTextureData(rgba);
            defaultChart.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return defaultChart;
        }

        private static GameObject Part(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, bool keepCollider)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = pos;
            cube.transform.localScale = scale;
            var renderer = cube.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = mat;
                woodRenderers.Add(renderer);
            }
            if (!keepCollider)
            {
                var col = cube.GetComponent<Collider>();
                if (col != null) UnityEngine.Object.Destroy(col);
            }
            return cube;
        }
    }

    internal sealed class CapitalBoardButton : GoPointerButton
    {
        public override void OnActivate()
        {
            if (Plugin.CanOpenBoardFromWorld()) Plugin.OpenBoardFromWorld();
        }
    }
}
