using System;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    /// <summary>Diagnostic-only bounded samples, excluding the first ten seconds of startup.</summary>
    public sealed class PlayerMetrics
    {
        [Serializable]
        public sealed class Report
        {
            public double seconds;
            public int warmupSeconds = 10;
            public long steadyFrames;
            public int storedFrameSamples;
            public double p50FrameMs,
                p95FrameMs,
                p99FrameMs,
                maxFrameMs;
            public long peakWorkingSetBytes,
                finalWorkingSetBytes,
                managedBytes;
            public int firstObjects,
                finalObjects,
                firstMaterials,
                finalMaterials;
            public int firstCameras,
                finalCameras,
                firstRenderTextures,
                finalRenderTextures;
            public long renderedWorldFaces,
                renderedWorldFaceTargetPixels,
                fullyCoveredWorldFaces;
            public int maxWorldFacesInFrame;
            public string graphicsApi,
                gpu;
            public int width,
                height;
        }

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly float[] _samples = new float[36000];
        private int _count;
        private int _next;
        private double _lastMemory = -1;
        private bool _hasBaseline;
        public Report Result { get; } = new Report();

        private int _frameFaces;
        private long _framePixels;

        public PlayerMetrics()
        {
            RenderPipelineManager.endCameraRendering += CameraRendered;
        }

        private void CameraRendered(ScriptableRenderContext context, Camera camera)
        {
            if (!DestinationFaceViews.IsWorldFace(camera) || camera.targetTexture == null)
                return;
            _frameFaces++;
            _framePixels += (long)camera.targetTexture.width * camera.targetTexture.height;
        }

        public void Sample(float deltaSeconds)
        {
            double now = _clock.Elapsed.TotalSeconds;
            Result.seconds = now;
            if (!_hasBaseline)
            {
                // Object/resource enumeration stalls the main thread. Take just
                // the initial and final inventory, away from steady-state timing.
                CaptureCounts();
                Result.firstObjects = Result.finalObjects;
                Result.firstMaterials = Result.finalMaterials;
                Result.firstCameras = Result.finalCameras;
                Result.firstRenderTextures = Result.finalRenderTextures;
                _hasBaseline = true;
                _frameFaces = 0;
                _framePixels = 0;
                return;
            }
            // Update samples the preceding completed render frame.
            if (now >= Result.warmupSeconds)
            {
                Result.renderedWorldFaces += _frameFaces;
                Result.renderedWorldFaceTargetPixels += _framePixels;
                Result.fullyCoveredWorldFaces += HistoryPeek.CoveredFaces;
                Result.maxWorldFacesInFrame = Math.Max(Result.maxWorldFacesInFrame, _frameFaces);
            }
            _frameFaces = 0;
            _framePixels = 0;
            if (now < Result.warmupSeconds)
                return;
            float ms = deltaSeconds * 1000;
            Result.steadyFrames++;
            _samples[_next] = ms;
            _next = (_next + 1) % _samples.Length;
            _count = Math.Min(_count + 1, _samples.Length);
            Result.maxFrameMs = Math.Max(Result.maxFrameMs, ms);
            if (now - _lastMemory < 1)
                return;
            _lastMemory = now;
            Result.finalWorkingSetBytes = WindowsMemory.WorkingSetBytes();
            Result.peakWorkingSetBytes = Math.Max(
                Result.peakWorkingSetBytes,
                Result.finalWorkingSetBytes
            );
            Result.managedBytes = GC.GetTotalMemory(false);
        }

        private void CaptureCounts()
        {
            Result.finalObjects = UnityEngine.Object.FindObjectsOfType<GameObject>(true).Length;
            Result.finalMaterials = Resources.FindObjectsOfTypeAll<Material>().Length;
            Result.finalCameras = UnityEngine.Object.FindObjectsOfType<Camera>(true).Length;
            Result.finalRenderTextures = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
        }

        public Report Finish()
        {
            RenderPipelineManager.endCameraRendering -= CameraRendered;
            Result.seconds = _clock.Elapsed.TotalSeconds;
            CaptureCounts();
            var sorted = new float[_count];
            Array.Copy(_samples, sorted, _count);
            Array.Sort(sorted);
            Result.storedFrameSamples = _count;
            if (_count > 0)
            {
                Result.p50FrameMs = sorted[(int)((_count - 1) * 0.5)];
                Result.p95FrameMs = sorted[(int)((_count - 1) * 0.95)];
                Result.p99FrameMs = sorted[(int)((_count - 1) * 0.99)];
            }
            Result.graphicsApi = SystemInfo.graphicsDeviceType.ToString();
            Result.gpu = SystemInfo.graphicsDeviceName;
            Result.width = Screen.width;
            Result.height = Screen.height;
            return Result;
        }
    }
}
