using System;
using System.IO;
using Hyperway.World;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Hyperway.Tests
{
    public class ExplorationProfileTests
    {
        private readonly NodeId _node = new NodeId("station", "operational");
        private string _directory;
        private string _path;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "hyperway-profile-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_directory);
            _path = Path.Combine(_directory, "exploration.json");
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_directory, true);

        [Test]
        public void NewSessionRestoresPreferencesVisitsPathAndOnlyTheCurrentTraceWindow()
        {
            using (var profile = new ExplorationProfile(_path))
            {
                Assert.That(profile.TutorialDone, Is.False);
                profile.FinishTutorial();
                profile.SetPreferences(true, false, 0.65f, true);
                Assert.That(profile.Visit(_node), Is.True);
                Assert.That(profile.Visit(_node), Is.False);
                Assert.That(profile.MarkPath("entry-station"), Is.True);
                Assert.That(profile.MarkPath("entry-station"), Is.False);
                for (int i = 0; i < 260; i++)
                    Assert.That(profile.AddFootprint(_node, new Vector3(i, 2, -1)), Is.True);
                Assert.That(profile.AddFootprint(_node, new Vector3(259, 2, -1)), Is.False);
            }
            using var loaded = new ExplorationProfile(_path);
            Assert.That(loaded.TutorialDone && loaded.LowQuality && loaded.ComfortTurn, Is.True);
            Assert.That(loaded.PreviewVisible, Is.False);
            Assert.That(loaded.Sensitivity, Is.EqualTo(0.65f));
            Assert.That(loaded.Visited(_node) && loaded.Walked("entry-station"), Is.True);
            Assert.That(loaded.Visited(new NodeId("station", "early")), Is.False);
            var points = loaded.Footprints(_node);
            Assert.That(points.Count, Is.EqualTo(256));
            Assert.That(points[0], Is.EqualTo(new Vector3(4, 2, -1)));
            Assert.That(points[255], Is.EqualTo(new Vector3(259, 2, -1)));
        }

        [Test]
        public void InterruptedWriteAndCorruptPrimaryRestoreLastCompleteBackup()
        {
            using (var profile = new ExplorationProfile(_path))
            {
                profile.Visit(_node);
                profile.Flush();
                profile.FinishTutorial();
            }
            string backup = File.ReadAllText(_path + ".bak");
            var bad = JObject.Parse(File.ReadAllText(_path));
            bad["footprints"] = new JObject { ["station/operational"] = new JArray(42) };
            File.WriteAllText(_path, bad.ToString());
            File.WriteAllText(_path + ".tmp", "{");
            using (var recovered = new ExplorationProfile(_path))
            {
                Assert.That(recovered.Notice, Does.Contain("备份"));
                Assert.That(recovered.Visited(_node), Is.True);
                Assert.That(recovered.TutorialDone, Is.False);
            }
            Assert.That(File.ReadAllText(_path + ".bak"), Is.EqualTo(backup));
            using var repaired = new ExplorationProfile(_path);
            Assert.That(repaired.Visited(_node), Is.True);
            Assert.That(repaired.Notice, Is.Empty);
        }

        [Test]
        public void MigratesPreferencesAndVisitsFromV1AndKeepsTheOriginalBackup()
        {
            var legacy = new JObject
            {
                ["schemaVersion"] = 1,
                ["lowQuality"] = true,
                ["previewVisible"] = false,
                ["tutorialDone"] = true,
                ["visited"] = new JArray("station/operational"),
            }.ToString();
            File.WriteAllText(_path, legacy);
            using (var profile = new ExplorationProfile(_path))
            {
                Assert.That(profile.Notice, Does.Contain("旧版"));
                Assert.That(
                    profile.LowQuality && profile.TutorialDone && profile.Visited(_node),
                    Is.True
                );
                Assert.That(profile.PreviewVisible || profile.ComfortTurn, Is.False);
                Assert.That(profile.Sensitivity, Is.EqualTo(1f));
            }
            Assert.That(File.ReadAllText(_path + ".bak"), Is.EqualTo(legacy));
            Assert.That(
                (int)JObject.Parse(File.ReadAllText(_path))["schemaVersion"],
                Is.EqualTo(3)
            );
        }

        [Test]
        public void V2RetainsPriorDataAndOnlyNewTaskAwardsCountAfterReload()
        {
            var legacy = new JObject
            {
                ["schemaVersion"] = 2,
                ["lowQuality"] = true,
                ["previewVisible"] = true,
                ["tutorialDone"] = true,
                ["comfortTurn"] = true,
                ["sensitivity"] = 1.25f,
                ["musicLevel"] = 1,
                ["visited"] = new JArray("station/operational"),
                ["paths"] = new JArray("entry-station"),
                ["footprints"] = new JObject
                {
                    ["station/operational"] = new JArray { new JArray(4, 5, 6) },
                },
            }.ToString();
            File.WriteAllText(_path, legacy);
            using (var profile = new ExplorationProfile(_path))
            {
                Assert.That(profile.TutorialDone && profile.Visited(_node), Is.True);
                Assert.That(profile.Walked("entry-station") && profile.ComfortTurn, Is.True);
                Assert.That(profile.Footprints(_node)[0], Is.EqualTo(new Vector3(4, 5, 6)));
                Assert.That(profile.Sensitivity, Is.EqualTo(1.25f));
                Assert.That(profile.MusicLevel, Is.EqualTo(1));
                Assert.That(profile.Experience, Is.Zero);
                Assert.That(profile.ReachTaskCheckpoint("tower/before"), Is.True);
                Assert.That(profile.CompleteTask("tower-comparison", 100), Is.True);
                Assert.That(profile.CompleteTask("tower-comparison", 999), Is.False);
                Assert.That(profile.Rank, Is.EqualTo("回廊寻迹者"));
            }

            Assert.That(File.ReadAllText(_path + ".bak"), Is.EqualTo(legacy));
            using var loaded = new ExplorationProfile(_path);
            Assert.That(loaded.TaskCheckpoint("tower/before"), Is.True);
            Assert.That(loaded.CompletedTask("tower-comparison"), Is.True);
            Assert.That(loaded.CompletedTaskCount, Is.EqualTo(1));
            Assert.That(loaded.Experience, Is.EqualTo(100));
            Assert.That(loaded.Rank, Is.EqualTo("回廊寻迹者"));
            Assert.That(loaded.CompleteTask("tower-comparison", 100), Is.False);
        }

        [Test]
        public void RecentExitsExpireInOrderAndPermanentMarksSurviveRestart()
        {
            var time = DateTimeOffset.UnixEpoch;
            using (var profile = new ExplorationProfile(_path))
            {
                profile.AddBookmark(new RevisitPoint(_node, new Vector3(1, 2, 3), time));
                for (int i = 0; i < 4; i++)
                    profile.RecordExit(
                        new RevisitPoint(_node, new Vector3(i, 0, 0), time.AddSeconds(i))
                    );
            }

            using var loaded = new ExplorationProfile(_path);
            Assert.That(loaded.RecentExits.Count, Is.EqualTo(3));
            Assert.That(loaded.RecentExits[0].LocalPosition.x, Is.EqualTo(3));
            Assert.That(loaded.RecentExits[2].LocalPosition.x, Is.EqualTo(1));
            Assert.That(loaded.Bookmarks.Count, Is.EqualTo(1));
            Assert.That(loaded.Bookmarks[0].Node, Is.EqualTo(_node));
            Assert.That(loaded.Bookmarks[0].RecordedAt, Is.EqualTo(time));
            Assert.That(loaded.RemoveBookmark(0), Is.True);
            Assert.That(loaded.RecentExits.Count, Is.EqualTo(3));
        }

        [Test]
        public void NewerVersionSurvivesAndTwoBrokenCopiesRecoverToPlayableDefaults()
        {
            const string future = "{\"schemaVersion\":77}";
            File.WriteAllText(_path, future);
            using (var profile = new ExplorationProfile(_path))
            {
                profile.FinishTutorial();
                Assert.That(profile.Notice, Does.Contain("更新版本"));
            }
            Assert.That(File.ReadAllText(_path), Is.EqualTo(future));
            File.WriteAllText(_path, "{");
            File.WriteAllText(_path + ".bak", "{ } garbage");
            using (var profile = new ExplorationProfile(_path))
            {
                Assert.That(profile.Notice, Does.Contain("初始"));
                Assert.That(profile.TutorialDone || profile.Visited(_node), Is.False);
                profile.Visit(_node);
            }
            using var restarted = new ExplorationProfile(_path);
            Assert.That(restarted.Visited(_node), Is.True);
        }

        [Test]
        public void FailedWriteCanRetryWithoutLosingThePriorCompleteSnapshot()
        {
            using var profile = new ExplorationProfile(_path);
            profile.Visit(_node);
            profile.Flush();
            string before = File.ReadAllText(_path);
            Directory.CreateDirectory(_path + ".tmp");
            profile.FinishTutorial();
            profile.Flush();
            Assert.That(profile.Notice, Does.Contain("重试"));
            Assert.That(File.ReadAllText(_path), Is.EqualTo(before));
            Directory.Delete(_path + ".tmp");
            profile.Flush();
            Assert.That(profile.Notice, Is.Empty);
            Assert.That(File.ReadAllText(_path + ".bak"), Is.EqualTo(before));
            string second = File.ReadAllText(_path);
            profile.MarkPath("entry-station");
            profile.Flush();
            Assert.That(File.ReadAllText(_path + ".bak"), Is.EqualTo(second));
        }

        [Test]
        public void SecondWindowDoesNotOverwriteTheActiveWritersProgress()
        {
            using (var writer = new ExplorationProfile(_path))
            {
                writer.Visit(_node);
                writer.Flush();
                using var second = new ExplorationProfile(_path);
                Assert.That(second.Visited(_node), Is.True);
                Assert.That(second.Notice, Does.Contain("不可写"));
                second.FinishTutorial();
                writer.MarkPath("entry-station");
            }
            using var restarted = new ExplorationProfile(_path);
            Assert.That(restarted.Walked("entry-station"), Is.True);
            Assert.That(restarted.TutorialDone, Is.False);
        }
    }
}
