# MiniMini 개발 문서

## 구조

```
pc\     Windows 프로그램(C# .NET Framework 4.8, 단일 exe)
web\    화면(app.html)과 업적 · 포인트 · 통계 계산, 배지
probe\  펜 입력 · 포토샵 작업 내역 진단 도구
```

창은 Edge의 앱 창(주소창 없는 창)으로 뜨고, 내용은 MiniMini가 이 PC 안(`127.0.0.1:47215`)에서만 내줍니다. 기록과 설정은 `%LOCALAPPDATA%\MiniMini`에 있습니다.

## 재는 방법

1초마다 세 가지를 보고, 모두 맞는 초만 그림 시간으로 셉니다.

1. 맨 앞 창이 포토샵입니다.
2. 45초 안에 펜 입력이 있었습니다. 마우스 · 키보드만 움직인 시간은 세지 않습니다.
3. 5분 안에 캔버스가 바뀌었습니다.

펜 입력은 디지타이저 · 와콤 전용 보고 · 와콤 마우스(Wintab) · Windows Ink 네 길을 모두 봅니다. 포토샵이 앞에 있을 때만 듣습니다.
와콤 전용 보고는 펜이 멀리 있어도 2초에 1건쯤 상태 보고가 오므로, 50ms 안쪽 간격으로 3건 넘게 이어질 때만 펜 입력으로 봅니다(그릴 때는 초당 200건쯤).

캔버스 변화는 포토샵 작업 내역 로그로 확인합니다. 포토샵 환경 설정에서 작업 내역 로그(History Log)를 텍스트 파일 · 간결하게(Concise)로 켜고, MiniMini 설정의 "작업 내역 로그 → 고르기"에서 그 파일을 고릅니다. 고르지 않으면 펜으로 그은 획을 캔버스 변화로 봅니다.

## 목표 · 포인트 · 업적

- 목표는 하루(분), 한 주(그린 날 수), 한 달 · 한 해(시간)이고, 바꾼 목표는 다음 날 새벽 4시부터 적용됩니다.
- 기본값은 하루 6시간 · 주 5일입니다. 한 달 · 한 해의 0(자동)은 하루 × 주 목표에 4주 · 50주를 곱한 값입니다(기본값이면 120시간 · 1,500시간). 직접 정한 목표가 생기면 기본값은 쓰지 않습니다. 달 · 해 도중에 처음 정했어도 그 달 · 그 해 목표부터 바로 따라갑니다.
- 0.5.0까지의 기본값은 하루 2시간, 자동은 지난 기록 × 1.1이었습니다. `GOAL_FROM`(2026-12-28 새벽 4시) 전의 기록은 옛 기준으로 판정해서 이미 얻은 점수와 배지가 줄지 않습니다. 이 날짜는 0.6.0을 내는 날에 맞춥니다.
- 인정된 1분마다 10점, 하루 첫 10분은 두 배, 25분 넘게 이어 그린 부분은 1.5배(하루 120분까지)입니다.
- 링(하루 목표)을 채우면 목표 분만큼, 주간 목표를 채우면 그린 날 수 × 60점을 더 받습니다.
- 되풀이 업적은 ×5 · ×10 · ×25 · ×50 · ×100 …번째에 단계가 오르고, 누적 시간 · 링 · 그린 날 · 연속 · 획 · 월간 챌린지 횟수 업적은 끝없이 이어집니다.
- 업적 · 포인트는 원장에서 매번 다시 계산합니다(`web/lib/achievements.js`).

## 옷장

- 물건 · 값 · 레벨 잠금은 `web/lib/closet.js`에 있습니다. 레벨은 모은 점수 합계로 정하고, 지갑은 모은 점수에서 산 값의 합을 뺀 것이라 따로 저장하지 않습니다.
- 산 것은 `%LOCALAPPDATA%\MiniMini\closet.jsonl`에 해시를 이어 한 줄씩 적고(`pc/src/Closet.cs`), 걸친 것은 settings.json의 `Wear`에 둡니다. 여러 PC를 합치면 산 것은 합집합입니다(`web/api/account.js`).
- 그림은 `art/closet.py`(Blender 렌더: 낮 · 밤 · 법선)와 `art/pack.py`(자르기 · 색 베레 · `closet.js`의 `BOX` 갱신)로 만듭니다. 새 옷은 `closet.py`에 형태를, `closet.js`의 `ITEMS`에 이름과 값을 더하면 됩니다.
- 부품 사이의 그늘은 그림에 굽지 않습니다. `app.html`의 `shadeOf()`가 윤곽을 흐려 만들고, 아래 부품 위에만 얹습니다. 그림에 구우면 모자가 움직일 때 그늘이 방 배경에도 묻습니다.

## 명령

| 할 일 | 명령 |
| --- | --- |
| 빌드 | `powershell -ExecutionPolicy Bypass -File pc\build.ps1` |
| PC 시험 | `pc\bin\MiniMini.exe --selftest` |
| 웹 시험 | `cd web` 후 `npm test` |
| 예시 기록으로 창 보기 | `pc\bin\MiniMini.exe --demo --open` (원장에 쓰지 않음) |
| 화면만 브라우저로 | `web\app.html`을 바로 엽니다(예시 기록) |
| 화면 고치며 보기 | 환경 변수 `MINIMINI_WEB`에 `web` 폴더를 주면 exe에 넣은 것 대신 디스크에서 읽습니다 |
| 업데이트 확인(출력만) | `pc\bin\MiniMini.exe --check-update` |
| 펜 · 필압 시험 | `probe\pen-test.cmd` (앱의 실제 측정 코드로 `--pentest`를 띄움, 기본 120초) |
| 펜 경로 정밀 진단 | `probe\pen-test.cmd --probe` (PenProbe: 장치 목록 · 경로별 보고 수) |
| 와콤 Windows Ink 켜기 · 끄기 | `powershell -ExecutionPolicy Bypass -File probe\wacom-ink.ps1 off` (`on`, `restore`, 인자 없으면 상태. 와콤 서비스를 잠깐 껐다 켬) |

빌드에는 Visual Studio 2022 또는 Build Tools가 필요합니다. 앱 아이콘은 `pc\src\Icons.cs`가 그리며, 고친 뒤에는 `pc\assets\MiniMini.ico`를 지우고 빌드하면 다시 만들어집니다.

## 업데이트 동작

새 릴리스가 나오면 앱이 먼저 묻습니다. **업데이트**는 받은 파일을 SHA-256으로 확인한 뒤 바꾸고 다시 시작하며, 새 버전이 20초 안에 정상으로 뜨지 않으면 이전 버전으로 되돌립니다. **나중에**는 하루 뒤, **이 버전 건너뛰기**는 다음 버전까지 묻지 않습니다. 확인은 시작 30초 뒤와 그 뒤 6시간마다 합니다.

## 공유 · 아이폰 · 친구 (Vercel)

```
PC(Share.cs) ──PUT gzip──▶ minimini-view.vercel.app/api/data ──▶ 비공개 Vercel Blob v1/<k>.json.gz
아이폰(app.html, ?k=) ◀──GET gzip── /api/data?k=   (화면이 DecompressionStream으로 풀어 PC와 같은 코드로 계산)
```

- 쓰기 열쇠는 PC의 settings.json(`ShareKey`)에만 있습니다. 읽기 열쇠 `k`는 sha256(쓰기 열쇠) 앞 20바이트의 base32(`web/api/_key.js`, `Share.ReadKey`)이고, 저장 이름이기도 해서 다른 열쇠로는 남의 사본을 덮지 못합니다.
- PC는 기록이 바뀌었을 때 10분에 한 번까지만 올립니다(무료 요금제의 쓰기 횟수를 아끼려고). 끄면 DELETE로 지우고 열쇠도 버립니다.
- 서버 주소는 `Share.DefaultServer`이고, settings.json의 `ShareServer`로 바꿀 수 있습니다.
- Vercel 프로젝트 `minimini-view`(루트 = `web`, 함수와 Blob 모두 서울 `icn1`)입니다. 배포는 `cd web` 후 `vercel deploy --prod`입니다(GitHub와 연결되어 있지 않아 손으로 배포).
- 공유는 처음 켤 때 기본으로 켜집니다(`SharingChosen`). 그 뒤로는 사용자가 고른 대로 둡니다.

### 저장소 배치(비공개 Blob, `web/api/_store.js`)

| 경로 | 내용 | 누가 보나 |
|---|---|---|
| `v1/<k>.json.gz` | PC가 올린 사본 전체(분 기록 · 목표 · 별명) | 본인 아이폰(`/?k=`), 관리자 |
| `v1/s/<k>.json` | 요약(`_summary.js`): 별명 · 오늘 · 이번 주 · 연속 · 레벨 · 최근 업적 3개(날짜만) | 친구, 관리자 |
| `v1/f/<k>.json` | 친구들의 `k` 목록 | 서버 안에서만(밖으로는 `fid` = sha256("friend:"+k) 16글자) |
| `v1/i/<CODE>.json` | 초대 코드(만든 사람 `k`, 만료) | 서버 안에서만, 7일 · 한 번 쓰면 지움 |

- PUT `/api/data`가 사본과 요약을 함께 씁니다. DELETE는 사본 · 요약 · 친구 목록을 지우고, 친구들의 목록에서도 나를 뺍니다.
- `/api/friends`: GET(쓰기 열쇠 머리글, 또는 아이폰의 `?k=`) → `{on, me, friends}`. POST(쓰기 열쇠만) `invite` · `accept` · `remove`. PC 화면은 MiniMini(`GET/POST api/friends`)를 거쳐 부릅니다.
- 친구는 최대 50명, 서로 맺어집니다. 요약에는 분 단위 시각이 들어가지 않습니다(`test/server.test.mjs`가 확인).

### 아이폰 화면 미리보기

`cd web && npm run phone`을 실행하면 배포하지 않고 아이폰 크기의 창 하나로 볼 수 있습니다. 켜져 있는 MiniMini의 기록을 쓰고, 기록이 없으면 예시를 보여 줍니다.

### 관리자

- `/admin.html` → `/api/admin`. Vercel 환경 변수 `ADMIN_TOKEN`과 같은 비밀번호를 넣어야 하고, 없으면 503(꺼짐)입니다. 비밀번호는 브라우저 탭이 열려 있는 동안만 기억합니다.
- 목록의 **전체 기록**은 `/?k=…&admin=1`로 열려서, 관리자의 브라우저가 그 링크를 자기 것으로 기억하지 않습니다.
- 설정: `cd web` → `vercel env add ADMIN_TOKEN production` → 다시 배포.

### 버전

- `web/app.html`의 `WEB_VERSION`은 `pc/src/Program.cs`의 버전과 같아야 합니다(`app.smoke.test.mjs`가 확인). 아이폰 화면 아래에 "MiniMini 웹버전 · PC 버전"으로 나옵니다.

## 릴리스

1. `pc\src\Program.cs`의 `AssemblyFileVersion`과 `AssemblyInformationalVersion`을 함께 올립니다.
2. 커밋을 `main`에 올리고 태그 `vX.Y.Z`를 올립니다(또는 Actions 탭에서 "릴리스" 실행).

Actions가 시험 → 빌드 → 셀프테스트를 거쳐 다음 세 파일을 릴리스에 올리고, 본문은 `.github/release-notes.md`를 씁니다.

- `MiniMini-X.Y.Z.zip`, `MiniMini-X.Y.Z.zip.sha256`: 앱 안 업데이트가 이 이름에 기댑니다.
- `MiniMini.zip`: 같은 파일의 버전 없는 이름입니다. README의 받기 링크(`releases/latest/download/MiniMini.zip`)가 늘 최신을 가리키게 합니다.
