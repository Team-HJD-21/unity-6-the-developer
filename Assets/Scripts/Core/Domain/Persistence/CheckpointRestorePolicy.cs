// 체크포인트를 불러올 때 복원 목적과 재화 정책에 따라 적용할 항목을 판별합니다.
// 저장 데이터는 그대로 두고, 복원을 요청한 쪽에서 선택한 정책으로 각 항목의 적용 여부를 결정합니다.
using System;

namespace TeamHJD.Game.Domain
{
    /// <summary>전장·성장·재화의 복원 기준과 안전장치 복귀 시 제외할 전장 항목을 정의합니다.</summary>
    public sealed class CheckpointRestorePolicy
    {
        /// <summary>별도 지정이 없으면 일반 이어하기로 처리하고 현재 재화와 성장을 유지합니다.</summary>
        public static readonly CheckpointRestorePolicy Default = new();

        /// <summary>안전장치로 복귀할 때 저장된 날씨를 제외하고 현재 재화와 성장을 유지합니다.</summary>
        public static readonly CheckpointRestorePolicy SafetyRecovery = new(mode: CheckpointRestoreMode.SafetyRecovery);

        /// <summary>같은 전장 데이터에서 이번 요청에 적용할 항목을 구분하는 복원 목적입니다.</summary>
        public CheckpointRestoreMode Mode { get; }

        /// <summary>현재 날씨와 예고를 유지할 때 다음 추첨에 사용하는 난수도 같은 지점에서 이어갑니다.</summary>
        public bool PreservesWeather => Mode == CheckpointRestoreMode.SafetyRecovery;

        /// <summary>현재 재화를 유지할지 체크포인트의 재화를 적용할지 결정하는 기준입니다.</summary>
        public CurrencyRestorePolicy Currency { get; }

        /// <summary>복원 목적과 재화 처리 방식을 독립적으로 지정합니다.</summary>
        /// <param name="currency">기존 호출에서 사용하던 재화 복원 기준입니다.</param>
        /// <param name="mode">지정하지 않으면 일반 이어하기의 복원 범위를 사용합니다.</param>
        /// <exception cref="ArgumentOutOfRangeException">정의되지 않은 재화 정책이나 복원 목적을 전달하면 발생합니다.</exception>
        public CheckpointRestorePolicy(
            CurrencyRestorePolicy currency = CurrencyRestorePolicy.PreserveCurrent,
            CheckpointRestoreMode mode = CheckpointRestoreMode.Resume)
        {
            if (!Enum.IsDefined(typeof(CurrencyRestorePolicy), currency))
                throw new ArgumentOutOfRangeException(nameof(currency));
            if (!Enum.IsDefined(typeof(CheckpointRestoreMode), mode))
                throw new ArgumentOutOfRangeException(nameof(mode));

            Currency = currency;
            Mode = mode;
        }

        /// <summary>분류 전체의 복원 가능 여부만 확인합니다. 개별 항목을 적용할 때는 키도 함께 전달합니다.</summary>
        /// <param name="kind">저장된 데이터의 분류입니다.</param>
        /// <returns>전장 데이터와 명시적으로 복원을 요청한 재화만 대상이 됩니다. 성장 데이터는 항상 현재 값을 유지합니다.</returns>
        /// <exception cref="ArgumentOutOfRangeException">정의되지 않은 분류를 전달하면 발생합니다.</exception>
        public bool ShouldRestore(CheckpointSectionKind kind)
        {
            if (!Enum.IsDefined(typeof(CheckpointSectionKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));

            return kind == CheckpointSectionKind.World ||
                   (kind == CheckpointSectionKind.Currency && Currency == CurrencyRestorePolicy.RestoreCheckpoint);
        }

        /// <summary>필수 항목의 담당자가 없어 분류를 알 수 없을 때도 키만으로 복원 제외 여부를 확인합니다.</summary>
        /// <param name="key">필수 항목 목록 또는 등록된 담당자가 제공한 키입니다.</param>
        /// <returns>안전장치 복귀에서 날씨 항목의 등록과 적용을 생략할 때만 참입니다.</returns>
        /// <exception cref="ArgumentException">항목을 식별할 키가 없으면 발생합니다.</exception>
        public bool IsSectionExcluded(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("A checkpoint section key is required.", nameof(key));

            return PreservesWeather && key == WeatherStateKeys.CheckpointSection;
        }

        /// <summary>복원할 항목을 검증하고 적용하기 전에 분류와 키로 이번 요청의 대상을 판별합니다.</summary>
        /// <param name="kind">저장 항목 또는 복원 담당자가 선언한 데이터 분류입니다.</param>
        /// <param name="key">같은 분류 안에서 날씨와 낮밤 등 개별 항목을 구분하는 키입니다.</param>
        /// <returns>분류별 기준을 통과하고 안전장치 복귀에서 제외하는 날씨 항목이 아니면 참입니다.</returns>
        /// <exception cref="ArgumentException">항목을 식별할 키가 없으면 발생합니다.</exception>
        /// <exception cref="ArgumentOutOfRangeException">정의되지 않은 분류를 전달하면 발생합니다.</exception>
        public bool ShouldRestore(CheckpointSectionKind kind, string key)
        {
            bool excluded = IsSectionExcluded(key);
            return ShouldRestore(kind) && !excluded;
        }
    }
}
