using NetPulse.Design.Settings;
using Xunit;

namespace NetPulse.Design.Tests;

/// <summary>
/// 업데이트 알림 동의의 저장·표식 규칙 (G4 M13 2~4라운드): 설정 저장 실패(파일을 바꾸기 전·바꾼 뒤 검증)와 표식 쓰기·지우기 실패를
/// 모두 조합해, 다시 시작했을 때 사용자가 고르지 않은 켜짐이 되면 반드시 <see cref="ConsentOutcome.AtRisk"/>로 알렸는지 본다.
/// </summary>
public sealed class M13UpdateConsentFlowTests
{
    /// <summary>저장 한 번의 결과: 바꾸기 전 실패(디스크 그대로), 바꾼 뒤 검증 실패(디스크는 새 값), 성공</summary>
    public enum SaveMode { Ok, FailBefore, FailAfter }

    private sealed class FakeStore : IUpdateConsentStore
    {
        public bool? Memory;
        public bool? Disk;
        public bool Marker;
        public bool MarkerWriteFails, MarkerDeleteFails;
        public readonly Queue<SaveMode> Saves = new();

        public bool? Check => Memory;

        public SettingsSaveResult Save(bool? check)
        {
            Memory = check;   // 실제 저장소처럼 메모리는 먼저 바뀐다
            var mode = Saves.Count > 0 ? Saves.Dequeue() : SaveMode.Ok;
            if (mode != SaveMode.FailBefore) Disk = check;
            return mode == SaveMode.Ok ? SettingsSaveResult.Saved : SettingsSaveResult.Failed;
        }

        public bool MarkerPresent() => Marker;
        public bool TryWriteMarker() { if (MarkerWriteFails) return false; Marker = true; return true; }
        public bool TryDeleteMarker() { if (MarkerDeleteFails) return !Marker; Marker = false; return true; }

        /// <summary>다시 시작: 디스크 값과 표식만 남는다. 그 실행에서 동의로 접속하는가</summary>
        public bool ConsentedAfterRestart()
        {
            var next = new FakeStore { Memory = Disk, Disk = Disk, Marker = Marker };
            bool forced = UpdateConsentFlow.Start(next);
            return !forced && next.Memory == true;
        }
    }

    private static readonly SaveMode[] Modes = [SaveMode.Ok, SaveMode.FailBefore, SaveMode.FailAfter];
    private static readonly bool?[] Befores = [null, false, true];

    [Fact]
    public void TurningOffNeverSilentlyComesBackOn()
    {
        foreach (var before in Befores)
        foreach (var save in Modes)
        foreach (bool marker in new[] { false, true })
        foreach (bool writeFails in new[] { false, true })
        foreach (bool deleteFails in new[] { false, true })
        {
            var s = new FakeStore { Memory = before, Disk = before, Marker = marker, MarkerWriteFails = writeFails, MarkerDeleteFails = deleteFails };
            s.Saves.Enqueue(save);
            var r = UpdateConsentFlow.TurnOff(s);
            string at = $"before={before} save={save} marker={marker} write={writeFails} delete={deleteFails}";
            Assert.True(r.ForcedOff || s.Memory != true, at);                 // 이번 실행은 꺼짐
            if (!r.AtRisk) Assert.False(s.ConsentedAfterRestart(), at);       // 알리지 않았으면 다음 실행도 꺼짐
            if (save == SaveMode.Ok) Assert.Equal(ConsentNotice.None, r.Notice);
        }
    }

    [Fact]
    public void AFailedTurnOnNeverSilentlyComesBackOn()
    {
        foreach (var before in Befores)   // 이전 값이 켜짐인 경우도 (되돌린 값이 켜짐이면 표식이 없을 때 알려야 한다, G4 5라운드)
        foreach (var save in Modes)
        foreach (var rollback in Modes)
        foreach (bool marker in new[] { false, true })
        foreach (bool writeFails in new[] { false, true })
        foreach (bool deleteFails in new[] { false, true })
        {
            var s = new FakeStore { Memory = before, Disk = before, Marker = marker, MarkerWriteFails = writeFails, MarkerDeleteFails = deleteFails };
            s.Saves.Enqueue(save);
            s.Saves.Enqueue(rollback);
            var r = UpdateConsentFlow.TurnOn(s);
            string at = $"before={before} save={save} rollback={rollback} marker={marker} write={writeFails} delete={deleteFails}";
            if (!r.ForcedOff)
            {
                // 켜졌다고 했으면 다음 실행도 켜짐 (저장 성공·표식 없음)
                Assert.Equal(SaveMode.Ok, save);
                Assert.True(s.ConsentedAfterRestart(), at);
                continue;
            }
            Assert.NotEqual(ConsentNotice.None, r.Notice);
            if (!r.AtRisk) Assert.False(s.ConsentedAfterRestart(), at);   // 켜지 못했다고 했으면 다음 실행도 꺼짐 (아니면 카드가 계속 알림)
        }
    }

    [Fact]
    public void TheCaseFromReviewRoundFourIsFlagged()
    {
        // 켜기: 파일을 바꾼 뒤 검증 실패 + 표식 쓰기 실패 + 되돌림이 바꾸기 전 실패 → 디스크는 켜짐. 메모리는 이전 값(false)이라 메모리로는 알 수 없다
        var s = new FakeStore { Memory = false, Disk = false, MarkerWriteFails = true };
        s.Saves.Enqueue(SaveMode.FailAfter);
        s.Saves.Enqueue(SaveMode.FailBefore);
        var r = UpdateConsentFlow.TurnOn(s);
        Assert.True(r.ForcedOff);
        Assert.True(r.AtRisk);
        Assert.Equal(false, s.Memory);
        Assert.True(s.ConsentedAfterRestart());   // 그래서 카드가 계속 알려야 한다
    }

    [Fact]
    public void StartRetriesTheOffSaveAndClearsTheMarker()
    {
        var s = new FakeStore { Memory = true, Disk = true, Marker = true };
        Assert.True(UpdateConsentFlow.Start(s));
        Assert.Equal(false, s.Disk);
        Assert.False(s.Marker);
        var failing = new FakeStore { Memory = true, Disk = true, Marker = true };
        failing.Saves.Enqueue(SaveMode.FailBefore);
        Assert.True(UpdateConsentFlow.Start(failing));
        Assert.True(failing.Marker);   // 저장이 안 되면 표식이 계속 끄기를 지킨다
    }
}
