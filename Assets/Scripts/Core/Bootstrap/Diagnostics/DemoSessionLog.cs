using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;

namespace TeamHJD.Game.Bootstrap.Diagnostics
{
    /// <summary>한 번의 실행을 한 JSONL 파일에 기록한다. 디스크가 밀리면 게임을 대기시키지 않는다.</summary>
    internal sealed class DemoSessionLog : IDisposable
    {
        private readonly BlockingCollection<string> _lines = new(32);
        private readonly Thread _thread;
        private readonly string _directory;
        private readonly int _byteLimit;
        private volatile bool _failed;
        private volatile bool _full;
        private int _closed;

        internal bool Failed => _failed;
        internal bool Full => _full;
        internal int Dropped { get; private set; }

        internal DemoSessionLog(string directory, int byteLimit = 8 * 1024 * 1024)
        {
            _directory = directory;
            _byteLimit = byteLimit;
            _thread = new Thread(WriteLoop) { IsBackground = true, Name = "DemoSessionLog" };
            _thread.Start();
        }

        // 큐 추가와 종료 요청은 메인 스레드에서만 한다.
        internal void Append(string json)
        {
            if (_closed == 0 && !_failed && !_full && !_lines.TryAdd(json)) Dropped++;
        }

        private void WriteLoop()
        {
            try
            {
                Directory.CreateDirectory(_directory);
                var name = $"coop-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.jsonl";
                using var file = new FileStream(Path.Combine(_directory, name), FileMode.CreateNew,
                    FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(file, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                const string limit = "{\"kind\":\"sizeLimit\"}";
                foreach (string line in _lines.GetConsumingEnumerable())
                {
                    // 마지막 줄로 중단 이유를 남긴다. 이전 실행 파일은 삭제하지 않는다.
                    if (file.Position + Encoding.UTF8.GetByteCount(line) + limit.Length + 2 > _byteLimit)
                    {
                        writer.WriteLine(limit);
                        _full = true;
                        return;
                    }
                    writer.WriteLine(line);
                }
            }
            catch (Exception)
            {
                // 이벤트 콜백 재진입을 막기 위해 Unity 로그는 메인 스레드에서 한 번만 출력한다.
                _failed = true;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            _lines.CompleteAdding();
            // 디스크 오류로 게임 종료가 무한 대기하지 않도록 제한한다.
            if (_thread.Join(750)) _lines.Dispose();
        }
    }
}
