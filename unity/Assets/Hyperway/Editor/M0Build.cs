using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Hyperway.World;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Hyperway.Editor
{
    public static class M0Build
    {
        private const string ScenePath = "Assets/Hyperway/Scenes/M0Integration.unity";
        private const string RouteScenePath = "Assets/External/M0Route/M0Route.unity";
        private const string StationSha256 =
            "003ed9b3d7e2b3ff00fe79bc9c1238d5cab86a855672911290a3126fdd012d2a";

        public static void Configure()
        {
            Directory.CreateDirectory("Assets/Hyperway/Settings");
            Directory.CreateDirectory("Assets/Hyperway/Scenes");
            AssetDatabase.Refresh();
            const string rendererPath = "Assets/Hyperway/Settings/ForwardRenderer.asset";
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, rendererPath);
            }
            const string pipelinePath = "Assets/Hyperway/Settings/M0Pipeline.asset";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                pipelinePath
            );
            if (pipeline == null)
            {
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                pipeline.msaaSampleCount = 2;
                pipeline.supportsHDR = true;
                AssetDatabase.CreateAsset(pipeline, pipelinePath);
            }
            GraphicsSettings.defaultRenderPipeline = pipeline;
            const string lowPath = "Assets/Hyperway/Settings/M0LowPipeline.asset";
            var low = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(lowPath);
            if (low == null)
            {
                low = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(low, lowPath);
            }
            low.renderScale = 0.75f;
            low.msaaSampleCount = 1;
            low.supportsHDR = false;
            low.shadowDistance = 10;
            EditorUtility.SetDirty(low);
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = pipeline;
            }
            QualitySettings.SetQualityLevel(2, false);
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.SetScriptingBackend(
                BuildTargetGroup.Standalone,
                ScriptingImplementation.Mono2x
            );
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.runInBackground = false;
            EditorSettings.serializationMode = SerializationMode.ForceText;
            const string materialPath = "Assets/Hyperway/Settings/M0Lit.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(material, materialPath);
            }
            const string portalPath = "Assets/Hyperway/Settings/M0Portal.mat";
            var portal = AssetDatabase.LoadAssetAtPath<Material>(portalPath);
            if (portal == null)
            {
                portal = new Material(Shader.Find("Hyperway/PortalView"));
                AssetDatabase.CreateAsset(portal, portalPath);
            }
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("M0 integration fixture")
                .AddComponent<M0Sandbox>()
                .SetFixtureMaterials(material, portal, pipeline, low);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
        }

        public static void Windows()
        {
            Configure();
            BuildWindows(ScenePath, "windows-m0", BuildOptions.Development);
        }

        public static void WindowsRoute()
        {
            if (!File.Exists(M0Corridor.StationAssetPath))
                throw new FileNotFoundException(
                    "Restore the sealed orbital gallery before building the route.",
                    M0Corridor.StationAssetPath
                );
            using (var input = File.OpenRead(M0Corridor.StationAssetPath))
            using (var sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                if (!actual.Equals(StationSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(
                        "The orbital gallery does not match its sealed export."
                    );
            }
            var station = AssetDatabase.LoadAssetAtPath<GameObject>(M0Corridor.StationAssetPath);
            var partNames =
                station == null
                    ? Array.Empty<string>()
                    : station
                        .GetComponentsInChildren<MeshFilter>()
                        .Where(part => part.sharedMesh != null)
                        .Select(part => part.name)
                        .ToArray();
            string[] required =
            {
                "station.gallery.promenade",
                "station.gallery.pressure-arc",
                M0Corridor.CartridgeId,
            };
            if (required.Any(id => partNames.Count(name => name == id) != 1))
                throw new InvalidDataException(
                    "The orbital gallery import is missing route geometry."
                );

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("M1 exploration").AddComponent<M0Sandbox>();
            host.SetFixtureMaterials(
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Hyperway/Settings/M0Lit.mat"),
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Hyperway/Settings/M0Portal.mat"),
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                    "Assets/Hyperway/Settings/M0Pipeline.asset"
                ),
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                    "Assets/Hyperway/Settings/M0LowPipeline.asset"
                )
            );
            host.SetRouteAsset(station);
            if (!EditorSceneManager.SaveScene(scene, RouteScenePath))
                throw new IOException("Could not save the Windows route scene.");
            Debug.Log($"M0 sealed orbital gallery: {StationSha256} ({partNames.Length} meshes).");
            BuildWindows(RouteScenePath, "windows-m1-exploration", BuildOptions.None);
        }

        public static void WindowsInterior() => BuildInterior(false);

        public static void WindowsLayout() => BuildInterior(true);

        private static void BuildInterior(bool layout)
        {
            const string dir = "Assets/External/Interior/";
            GameObject Load(string path) =>
                AssetDatabase.LoadAssetAtPath<GameObject>(path)
                ?? throw new FileNotFoundException(path);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            var host = new GameObject("Hyperway");
            var assets = host.AddComponent<InteriorAssets>();
            assets.LayoutReview = layout;
            {
                string fiber = dir + "layout-fiber.mat";
                assets.FiberMaterial = AssetDatabase.LoadAssetAtPath<Material>(fiber);
                if (assets.FiberMaterial == null)
                {
                    assets.FiberMaterial = new Material(
                        AssetDatabase.LoadAssetAtPath<Shader>(
                            "Assets/Hyperway/Shaders/HistoryFiber.shader"
                        )
                    );
                    AssetDatabase.CreateAsset(assets.FiberMaterial, fiber);
                }
            }
            assets.BeamLight =
                AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Hyperway/Settings/BeamLight.png")
                ?? throw new FileNotFoundException("Missing baked scene light atlas");
            assets.Bedroom = Load(dir + "origin-bedroom.glb");
            assets.Gate = Load(dir + "yongdingmen-modern.glb");
            assets.GateGuardians = Load(dir + "yongdingmen-modern-guardians.glb");
            assets.Court = Load(dir + "tide-court.glb");
            assets.Stages = new[]
            {
                "yongdingmen-before-demolition",
                "yongdingmen-tower-absent",
                "station-construction",
                "station-retired",
                "ruin-intact",
                "ruin-eroded",
                "station-operational",
            }
                .Select(id => Load(dir + id + ".glb"))
                .ToArray();
            var station = Load(M0Corridor.StationAssetPath);
            assets.Walls = HistoryWallBaker.Bake(assets, station);
            assets.WorldSky = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Hyperway/Shaders/DestinationSky.shader"
            );
            assets.WorldGround = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Hyperway/Shaders/DestinationLandscape.shader"
            );
            assets.TidalWater =
                AssetDatabase.LoadAssetAtPath<Shader>("Assets/Hyperway/Shaders/TidalWater.shader")
                ?? throw new FileNotFoundException("Missing court water shader");
            var window = OrbitalGlazingBaker.Create(
                station.transform,
                AssetDatabase.LoadAssetAtPath<Shader>(
                    "Assets/Hyperway/Shaders/OrbitalGlazing.shader"
                )
            );
            if (window == null)
                throw new InvalidOperationException(
                    "The cabin requires its authored window backdrop."
                );
            string windowFile = dir + "habitat-window.mat";
            assets.StationWindow = AssetDatabase.LoadAssetAtPath<Material>(windowFile);
            if (assets.StationWindow == null)
            {
                AssetDatabase.CreateAsset(window, windowFile);
                assets.StationWindow = window;
            }
            else
            {
                EditorUtility.CopySerialized(window, assets.StationWindow);
                EditorUtility.SetDirty(assets.StationWindow);
                UnityEngine.Object.DestroyImmediate(window);
            }
            assets.EpochWorlds = DestinationWorldBaker.Build(assets, station, dir);
            assets.SceneSlices = LocationSliceBaker.Build(assets.EpochWorlds, dir);
            AssetDatabase.SaveAssets();
            var game = host.AddComponent<M0Sandbox>();
            game.SetRouteAsset(Load(M0Corridor.StationAssetPath));
            game.SetFixtureMaterials(
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Hyperway/Settings/M0Lit.mat"),
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Hyperway/Settings/M0Portal.mat"),
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                    "Assets/Hyperway/Settings/M0Pipeline.asset"
                ),
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                    "Assets/Hyperway/Settings/M0LowPipeline.asset"
                )
            );
            const string path = dir + "Interior.unity";
            if (!EditorSceneManager.SaveScene(scene, path))
                throw new IOException(path);
            PlayerSettings.resizableWindow = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            BuildWindows(
                path,
                layout ? "windows-fiber-layout" : "windows-interior",
                BuildOptions.None
            );
        }

        private static void BuildWindows(string scene, string outputFolder, BuildOptions options)
        {
            const string iconPath = "Assets/Hyperway/Resources/HyperwayMark.png";
            var mark = AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath);
            if (mark == null)
                throw new FileNotFoundException(iconPath);
            foreach (var target in new[] { BuildTargetGroup.Unknown, BuildTargetGroup.Standalone })
            {
                var sizes = PlayerSettings.GetIconSizesForTargetGroup(target);
                var icons = sizes
                    .Select(size =>
                    {
                        if (size > 32)
                            return mark;
                        var path =
                            $"Assets/Hyperway/Editor/HyperwayMark{(size <= 16 ? 16 : 32)}.png";
                        return AssetDatabase.LoadAssetAtPath<Texture2D>(path)
                            ?? throw new FileNotFoundException(path);
                    })
                    .ToArray();
                if (icons.Length > 0)
                    PlayerSettings.SetIconsForTargetGroup(target, icons);
            }
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            string directory = Path.Combine(root, "dist", outputFolder);
            Directory.CreateDirectory(directory);
            var report = BuildPipeline.BuildPlayer(
                new BuildPlayerOptions
                {
                    scenes = new[] { scene },
                    locationPathName = Path.Combine(directory, "Hyperway.exe"),
                    target = BuildTarget.StandaloneWindows64,
                    options = options,
                }
            );
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException(
                    "Windows build failed: " + report.summary.result
                );
            File.WriteAllText(
                Path.Combine(Path.GetDirectoryName(report.summary.outputPath), "version.txt"),
                PlayerSettings.bundleVersion
            );
            Debug.Log("Hyperway Windows build succeeded.");
        }
    }
}
