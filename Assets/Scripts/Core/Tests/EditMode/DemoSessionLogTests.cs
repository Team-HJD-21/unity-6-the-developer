using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap.Diagnostics;
using UnityEngine;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class DemoSessionLogTests
    {
        private string _directory;
        [SetUp] public void SetUp() =>
            _directory = Path.Combine(Path.GetTempPath(), "TeamHJD-Diagnostics-" + Guid.NewGuid().ToString("N"));
        [TearDown] public void TearDown()
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
            if (File.Exists(_directory)) File.Delete(_directory);
        }

        [TestCase(null, false)]
        [TestCase("-teamhjd-steam", false)]
        [TestCase("-teamhjd-diag=false", false)]
        [TestCase("-teamhjd-diag", true)]
        public void LoggingOnlyStartsOnExplicitRequest(string option, bool expected)
        {
            Assert.That(DemoSessionRecorder.Requested(new[] { "game", option }), Is.EqualTo(expected));
        }

        [Test]
        public void ErrorsAreCountedAcrossThreadsWithoutWritingUserText()
        {
            var issues = new SessionIssues();
            Parallel.For(0, 200, _ => issues.Observe("private-message", "private-stack", LogType.Error));
            foreach (LogType type in new[] { LogType.Warning, LogType.Assert, LogType.Exception, LogType.Log })
                issues.Observe("private-input", "private-stack", type);

            var counts = issues.Take();
            Assert.That(counts.errors, Is.EqualTo(200));
            Assert.That(counts.warnings, Is.EqualTo(1));
            Assert.That(counts.asserts, Is.EqualTo(1));
            Assert.That(counts.exceptions, Is.EqualTo(1));
            Assert.That(JsonUtility.ToJson(counts), Does.Not.Contain("private"));
            Assert.That(issues.Take().errors, Is.Zero);
        }

        [Test]
        public void ClosingDrainsEachRunIntoItsOwnFile()
        {
            for (int i = 0; i < 2; i++)
            {
                var log = new DemoSessionLog(_directory);
                log.Append("{\"kind\":\"start\"}");
                log.Append("{\"kind\":\"end\"}");
                log.Dispose();
                log.Dispose();
                Assert.That(log.Failed, Is.False);
            }
            var paths = Directory.GetFiles(_directory, "coop-*.jsonl");
            Assert.That(paths, Has.Length.EqualTo(2));
            foreach (string path in paths)
                Assert.That(File.ReadAllLines(path), Is.EqualTo(new[] { "{\"kind\":\"start\"}", "{\"kind\":\"end\"}" }));
        }

        [Test]
        public void SizeLimitNeverLeavesHalfARecord()
        {
            using (var log = new DemoSessionLog(_directory, 64))
            {
                log.Append("{}");
                log.Append("{\"scene\":\"크기를 초과한 긴 로그 항목입니다\"}");
            }
            string path = Directory.GetFiles(_directory)[0];
            Assert.That(new FileInfo(path).Length, Is.LessThanOrEqualTo(64));
            Assert.That(File.ReadAllLines(path), Is.EqualTo(new[] { "{}", "{\"kind\":\"sizeLimit\"}" }));
        }

        [Test]
        public void DirectoryFailureOnlyStopsLogging()
        {
            File.WriteAllText(_directory, "existing file");
            var log = new DemoSessionLog(_directory);
            log.Append("{}");
            log.Dispose();
            Assert.That(log.Failed, Is.True);
            Assert.That(File.ReadAllText(_directory), Is.EqualTo("existing file"));
        }
    }
}
