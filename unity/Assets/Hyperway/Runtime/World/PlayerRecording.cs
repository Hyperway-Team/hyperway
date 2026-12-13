using System;
using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Hyperway.World
{
    // Opt-in recording of what the ordinary player sees and hears.
    [RequireComponent(typeof(AudioListener))]
    public sealed class PlayerRecording : MonoBehaviour
    {
        private const double FrameInterval = 1.0 / 8;
        private const int JpegQuality = 84;
        private readonly BlockingCollection<AudioBlock> _audio = new BlockingCollection<AudioBlock>(
            64
        );
        private long _started;
        private long _audioSample;
        private int _sampleRate;
        private int _droppedAudioBlocks;
        private int _nextFrame;
        private string _folder;
        private Task _videoWriter = Task.CompletedTask;
        private Task _audioWriter = Task.CompletedTask;
        private volatile bool _running;
        private volatile bool _audioEnabled;

        internal void Begin(string observationFolder)
        {
            _folder = Path.Combine(observationFolder, "recording");
            if (Directory.Exists(_folder) && Directory.GetFileSystemEntries(_folder).Length != 0)
                throw new IOException(
                    "Select an empty folder for the player recording: " + _folder
                );
            Directory.CreateDirectory(_folder);
            using (
                var manifest = new StreamWriter(
                    File.Open(Path.Combine(_folder, "frames.tsv"), FileMode.CreateNew)
                )
            )
                manifest.Write("seconds\tfile\n");
            _sampleRate = AudioSettings.outputSampleRate;
            _started = Stopwatch.GetTimestamp();
            _running = true;
            _audioEnabled = _sampleRate > 0;
            _audioWriter = Task.Run(WriteAudio);
            StartCoroutine(CaptureFrames());
        }

        private double Seconds() =>
            (Stopwatch.GetTimestamp() - _started) / (double)Stopwatch.Frequency;

        private IEnumerator CaptureFrames()
        {
            var endOfFrame = new WaitForEndOfFrame();
            double next = 0;
            while (_running)
            {
                if (Seconds() < next || !_videoWriter.IsCompleted)
                {
                    yield return null;
                    continue;
                }
                if (_videoWriter.IsFaulted)
                    yield break;
                yield return endOfFrame;
                double time = Seconds();
                next = time + FrameInterval;
                var screenshot = ScreenCapture.CaptureScreenshotAsTexture();
                if (screenshot == null)
                    continue;
                try
                {
                    var pixels = screenshot.GetRawTextureData();
                    uint width = (uint)screenshot.width,
                        height = (uint)screenshot.height;
                    var format = screenshot.graphicsFormat;
                    string name = $"frame-{_nextFrame++:D6}.jpg";
                    _videoWriter = Task.Run(() =>
                    {
                        byte[] jpeg = ImageConversion.EncodeArrayToJPG(
                            pixels,
                            format,
                            width,
                            height,
                            0,
                            JpegQuality
                        );
                        File.WriteAllBytes(Path.Combine(_folder, name), jpeg);
                        File.AppendAllText(
                            Path.Combine(_folder, "frames.tsv"),
                            FormattableString.Invariant($"{time:F6}\t{name}\n")
                        );
                    });
                }
                finally
                {
                    Destroy(screenshot);
                }
            }
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_running || !_audioEnabled || channels <= 0 || data.Length % channels != 0)
                return;
            double time = Seconds();
            long sample = _audioSample;
            _audioSample += data.Length / channels;
            float[] copy = ArrayPool<float>.Shared.Rent(data.Length);
            Array.Copy(data, copy, data.Length);
            try
            {
                if (_audio.TryAdd(new AudioBlock(copy, data.Length, channels, sample, time)))
                    return;
            }
            catch (InvalidOperationException)
            {
                // A callback entered just before the recorder finished.
            }
            ArrayPool<float>.Shared.Return(copy);
            Interlocked.Increment(ref _droppedAudioBlocks);
        }

        private void WriteAudio()
        {
            BinaryWriter writer = null;
            byte[] pcm = Array.Empty<byte>();
            var silence = new byte[8192];
            int channels = 0,
                peak = 0;
            long origin = 0,
                written = 0;
            double first = 0,
                lastEnd = 0;
            var clockAnchors = new List<double[]>();
            try
            {
                foreach (var block in _audio.GetConsumingEnumerable())
                {
                    try
                    {
                        if (writer == null)
                        {
                            writer = new BinaryWriter(
                                File.Create(Path.Combine(_folder, "mix.wav"))
                            );
                            channels = block.Channels;
                            origin = block.Sample;
                            first = block.Time;
                            WriteWaveHeader(writer, channels, _sampleRate, 0);
                        }
                        if (block.Channels != channels)
                        {
                            Interlocked.Increment(ref _droppedAudioBlocks);
                            continue;
                        }
                        long sample = block.Sample - origin;
                        if (
                            clockAnchors.Count == 0
                            || block.Time - clockAnchors[clockAnchors.Count - 1][1] >= 4.0
                        )
                            clockAnchors.Add(new[] { (double)sample, block.Time });
                        lastEnd = block.Time + (double)(block.Count / channels) / _sampleRate;
                        long pad = sample - written;
                        long paddingBytes = pad * channels * 2;
                        while (paddingBytes > 0)
                        {
                            int count = (int)Math.Min(paddingBytes, silence.Length);
                            writer.Write(silence, 0, count);
                            paddingBytes -= count;
                        }
                        int bytes = block.Count * 2;
                        if (pcm.Length < bytes)
                            pcm = new byte[bytes];
                        for (int i = 0; i < block.Count; i++)
                        {
                            int value = (int)(Math.Max(-1f, Math.Min(1f, block.Data[i])) * 32767f);
                            peak = Math.Max(peak, Math.Abs(value));
                            pcm[i * 2] = (byte)value;
                            pcm[i * 2 + 1] = (byte)(value >> 8);
                        }
                        writer.Write(pcm, 0, bytes);
                        written += pad + block.Count / channels;
                    }
                    finally
                    {
                        ArrayPool<float>.Shared.Return(block.Data);
                    }
                }
                if (writer != null)
                {
                    clockAnchors.Add(new[] { (double)written, lastEnd });
                    writer.Seek(0, SeekOrigin.Begin);
                    WriteWaveHeader(
                        writer,
                        channels,
                        _sampleRate,
                        checked((uint)(written * channels * 2))
                    );
                }
            }
            finally
            {
                _audioEnabled = false;
                writer?.Dispose();
                while (_audio.TryTake(out var extra))
                    ArrayPool<float>.Shared.Return(extra.Data);
            }
            File.WriteAllText(
                Path.Combine(_folder, "audio.json"),
                JsonConvert.SerializeObject(
                    new
                    {
                        seconds = first,
                        clockAnchors,
                        sampleRate = _sampleRate,
                        channels,
                        sampleFrames = written,
                        peak,
                        droppedBlocks = _droppedAudioBlocks,
                    }
                )
            );
        }

        private static void WriteWaveHeader(BinaryWriter writer, int channels, int rate, uint bytes)
        {
            writer.Write(0x46464952u); // RIFF
            writer.Write(checked(36u + bytes));
            writer.Write(0x45564157u); // WAVE
            writer.Write(0x20746D66u); // fmt
            writer.Write(16u);
            writer.Write((ushort)1); // PCM
            writer.Write((ushort)channels);
            writer.Write(rate);
            writer.Write(rate * channels * 2);
            writer.Write((ushort)(channels * 2));
            writer.Write((ushort)16);
            writer.Write(0x61746164u); // data
            writer.Write(bytes);
        }

        private void OnApplicationQuit() => Finish();

        private void OnDestroy() => Finish();

        private void Finish()
        {
            if (!_running)
                return;
            double end = Seconds();
            _running = false;
            _audio.CompleteAdding();
            try
            {
                if (Task.WaitAll(new[] { _videoWriter, _audioWriter }, 3000))
                    File.WriteAllText(
                        Path.Combine(_folder, "duration.txt"),
                        end.ToString("F6", CultureInfo.InvariantCulture)
                    );
                else
                    Debug.LogWarning(
                        "The player recording did not finish writing all files before shutdown."
                    );
            }
            catch (Exception error)
            {
                Debug.LogWarning("The player recording could not finish: " + error.Message);
            }
        }

        private readonly struct AudioBlock
        {
            public readonly float[] Data;
            public readonly int Count;
            public readonly int Channels;
            public readonly long Sample;
            public readonly double Time;

            public AudioBlock(float[] data, int count, int channels, long sample, double time)
            {
                Data = data;
                Count = count;
                Channels = channels;
                Sample = sample;
                Time = time;
            }
        }
    }
}
