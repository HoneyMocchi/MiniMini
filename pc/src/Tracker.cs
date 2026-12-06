using System;

namespace MiniMini
{
    // 그림 시간으로 인정하는 규칙입니다. 설정으로 내놓지 않고 상수로 둡니다.
    static class Rules
    {
        public const int InputGraceMs = 45000;     // 손을 멈춘 뒤에도 인정하는 시간
        public const int CanvasGraceMs = 300000;   // 캔버스가 바뀐 뒤 인정하는 시간
        public const int DayStartHour = 4;         // 하루가 바뀌는 시각

        // 나이는 "마지막으로 있었던 때부터 지난 시간"이고, 한 번도 없었으면 음수입니다.
        public static bool Counts(bool photoshopFront, long inputAgeMs, long canvasAgeMs)
        {
            return photoshopFront
                && inputAgeMs >= 0 && inputAgeMs <= InputGraceMs
                && canvasAgeMs >= 0 && canvasAgeMs <= CanvasGraceMs;
        }
    }

    // 1분 단위 기록입니다.
    sealed class Beat
    {
        public long Minute;    // 유닉스 시각(초) / 60
        public int Seconds;    // 그 분에 인정된 초(0 ~ 60)
        public int Strokes;    // 그 분에 캔버스가 바뀐 횟수
    }

    // 1초마다 신호를 받아 분 단위 기록으로 모읍니다. 신호를 어디서 얻는지는 모릅니다.
    sealed class Tracker
    {
        long minute = -1;
        int seconds, strokes;

        public int SecondsThisMinute { get { return seconds; } }

        // 분이 넘어가면 끝난 분의 기록을 돌려줍니다. 인정 초와 캔버스 변화가 모두 없으면 null입니다.
        public Beat Tick(long unixSeconds, bool photoshopFront, long inputAgeMs, long canvasAgeMs, int canvasEvents)
        {
            Beat done = null;
            long m = unixSeconds / 60;
            if (m != minute)
            {
                done = Flush();
                minute = m;
            }
            strokes += canvasEvents;
            if (seconds < 60 && Rules.Counts(photoshopFront, inputAgeMs, canvasAgeMs)) seconds++;
            return done;
        }

        // 끝낼 때 남은 분을 내보냅니다.
        public Beat Flush()
        {
            Beat b = null;
            if (minute >= 0 && (seconds > 0 || strokes > 0)) b = new Beat { Minute = minute, Seconds = seconds, Strokes = strokes };
            seconds = 0; strokes = 0;
            return b;
        }
    }
}
