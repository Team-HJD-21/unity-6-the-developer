// Core 난수 전체 흐름을 기존 체크포인트 실행기에 연결합니다.
// Feature의 날씨·스폰 상태와 구분해 seed/알고리즘/난수 진행 상태만 저장합니다.
// 안전장치 복귀 시에는 현재 예고를 만든 날씨 난수만 유지하고 다른 흐름은 저장 시점으로 되돌립니다.

using System;
using System.IO;
using System.Linq;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Application
{
    public sealed class RandomCheckpointParticipant : ICheckpointParticipant
    {
        private readonly MatchId _match;
        private readonly RandomService _random;

        public string Key => "core/random";
        public int Version => 1;
        public CheckpointSectionKind Kind => CheckpointSectionKind.World;
        public int RestoreOrder => 0;

        /// <summary>Core 조립부가 현재 Match와 해당 Match가 소유한 난수 서비스를 연결합니다.</summary>
        public RandomCheckpointParticipant(MatchId match, RandomService random)
        {
            if (match.IsEmpty)
                throw new ArgumentException("A Match ID is required.", nameof(match));
            _match = match;
            _random = random ?? throw new ArgumentNullException(nameof(random));
        }

        /// <inheritdoc />
        public CheckpointSection Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
        {
            RequireMatch(context);
            var state = _random.Capture();
            return codec.Write(Key, Version, Kind, writer =>
            {
                writer.Write(state.AlgorithmVersion);
                writer.Write(state.Seed);
                writer.Write(state.Streams.Count);
                foreach (var stream in state.Streams)
                {
                    codec.WriteText(writer, stream.StreamId, 128);
                    writer.Write(stream.State);
                }
            });
        }

        /// <inheritdoc />
        public ICheckpointRestoreStep PrepareRestore(
            CheckpointRestoreContext context,
            CheckpointSection section,
            ICheckpointPayloadCodec codec)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            RequireMatch(context.Current);
            if (section == null || section.Key != Key || section.Kind != Kind)
                throw new InvalidDataException("Unexpected random checkpoint section.");
            var target = codec.Read(section, Version, reader =>
            {
                int version = reader.ReadInt32(),
                    seed = reader.ReadInt32(),
                    count = codec.ReadCount(reader, RandomStateSnapshot.MaximumStreams);
                try
                {
                    var streams = new RandomStreamState[count];
                    for (int i = 0; i < count; i++)
                        streams[i] = new RandomStreamState(codec.ReadText(reader, 128), reader.ReadUInt64());
                    return new RandomStateSnapshot(version, seed, streams);
                }
                catch (ArgumentException error)
                {
                    throw new InvalidDataException("Invalid random state.", error);
                }
            });
            if (target.Seed != _random.Seed)
                throw new InvalidDataException("Random checkpoint seed does not match the current Match.");
            var backup = _random.Capture();
            if (context.Policy.PreservesWeather)
            {
                // 저장 후에 날씨가 연결되거나 해제된 경우에도 현재 흐름의 존재 여부까지 유지합니다.
                // 원본 백업은 그대로 남겨야 이후 항목에서 실패해도 모든 흐름을 복귀 직전으로 되돌릴 수 있습니다.
                var restored = target.Streams.Where(stream => stream.StreamId != WeatherStateKeys.RandomStream);
                // 씬 재진입 시 백업에는 새 씬이 초기 예고를 만든 직후의 난수가 들어 있습니다.
                // 이때는 앱이 보관한 이전 매치의 흐름을 이어가고, 새 씬의 백업은 롤백에만 사용합니다.
                var currentWeather = context.RecoveryWeather?.Random.Streams ??
                    backup.Streams.Where(stream => stream.StreamId == WeatherStateKeys.RandomStream);
                target = new RandomStateSnapshot(target.AlgorithmVersion, target.Seed, restored.Concat(currentWeather));
            }
            return new CheckpointRestoreStep(() => _random.Restore(target), () => _random.Restore(backup));
        }

        private void RequireMatch(CheckpointCaptureContext context)
        {
            if (context == null ||
                context.Config.MatchId != _match ||
                context.Config.RandomSeed != _random.Seed ||
                !_random.IsAvailable)
                throw new InvalidOperationException("Use the random writer only in its current authority Match.");
        }
    }
}
