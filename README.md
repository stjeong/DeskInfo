# DeskInfo

**Claude**와 **ChatGPT(Codex)** 구독 플랜의 사용량을 바탕화면 한쪽에 작게 띄워 보여 주는 Windows 프로그램입니다.
두 서비스 모두 **Current session(5시간 한도)** 과 **This week(주간 한도)** 를 보여 주고, 지금까지 흐른 시간에 비해 사용량이 많은지 적은지도 함께 알려 줍니다.

- 대상: Windows 10 1809 이상 / Windows 11
- 기술: C# · .NET 9 · Windows Forms (PerMonitorV2 DPI 대응)

## 주요 기능

### 사용량 표시

서비스마다 다음 정보를 보여 줍니다.

| 항목 | 내용 |
| --- | --- |
| 사용률 | `42%`처럼 큰 글씨로 표시합니다. 막대는 70% 미만이면 서비스 색(Claude 주황, ChatGPT 초록), 70% 이상이면 주황색, 90% 이상이면 빨간색입니다. |
| 시간 대비 사용량 | 막대 위의 어두운 눈금과 회색 영역이 "지금까지 흐른 시간만큼"의 적정 사용량을 나타냅니다. 예를 들어 주간 한도에서 하루가 지났다면 적정 사용량은 약 14%입니다. 아래 줄에 `시간 14% 경과 · 적정 14% 대비 9%p 초과`처럼 차이를 표시합니다. 5%p 이상 초과하면 빨간색, 5%p 이상 여유가 있으면 초록색입니다. |
| 소진 예상 | 지금까지의 평균 속도라면 초기화 전에 한도를 다 쓰게 될 때 `이 속도면 1일 3시간 뒤 소진 (초기화 2일 4시간 전)`처럼 알려 줍니다. |
| 초기화 시각 | `2시간 17분 후 초기화 · 오후 4:00`처럼 남은 시간과 시각을 보여 줍니다. 남은 시간은 1초마다 갱신됩니다. |
| 제목의 사용률 | Claude는 제목에도 `Claude (C 8/90, W 53/87)`처럼 Current session(C)과 This week(W)의 **사용률/막대의 검은 눈금 위치(흐른 시간 %)** 를 보여 줍니다. 사용률이 눈금에 가까워질수록 글자색이 검은색(다크 테마에서는 흰색)에서 빨간색으로 바뀌고, 눈금에 닿거나 넘으면 빨간색입니다. 영역을 접어도 보입니다. |
| 상태 줄 | 마지막 갱신 시각과 플랜 이름(Pro, Max 5x, Plus 등), 또는 오류 메시지를 표시합니다. |

#### Claude Max 요금제의 추가 정보

서버가 해당 정보를 보내 줄 때만 Claude 영역에 다음 줄이 추가됩니다. 지금은 Max 요금제에서만 보입니다.

| 항목 | 내용 |
| --- | --- |
| 모델별 주간 한도 | `This week · Fable`처럼 특정 모델에만 걸리는 주간 한도를 일반 주간 한도와 같은 형식(사용률, 막대, 시간 대비 사용량, 초기화 시각)으로 보여 줍니다. |
| 이번 주 사용처 | `이번 주 사용처 · Claude Code 61% · Chats 12%`처럼 사용처별로 주간 한도를 얼마나 썼는지 보여 줍니다. 쓰지 않은 사용처는 생략합니다. |
| 추가 사용량(크레딧) | 플랜 한도를 넘었을 때 쓰는 추가 사용량이 켜져 있으면 `추가 사용량(크레딧) $3.20 / $50.00 · 6%`처럼 사용 금액과 한도를 보여 줍니다. |

사용량은 **3분마다** 자동으로 새로 가져옵니다. 창을 더블클릭하거나 메뉴의 **지금 새로 고침**으로 바로 갱신할 수도 있습니다.

### 다른 모니터로 자동 이동

모니터가 여러 대일 때 창은 항상 **마우스 커서가 없는 모니터의 오른쪽 위 모서리**에 붙습니다. 작업 중인 화면을 가리지 않게 하기 위해서입니다.

- 모니터는 왼쪽부터 순서를 매기며, 커서가 i번 모니터에 있으면 창은 i+1번 모니터로 갑니다(마지막 다음은 첫 번째). 모니터가 두 대면 항상 "다른 쪽"입니다.
- 모니터가 한 대뿐이면 그 모니터의 오른쪽 위에 머뭅니다.
- **Alt 키를 누르고 있는 동안**에는 창이 움직이지 않으므로, 마우스를 창 위로 가져갈 수 있습니다. 커서가 창 위에 있는 동안에는 Alt를 놓아도 그 자리에 있습니다.
- 모니터를 연결하거나 해제하는 등 배치가 바뀌면 위치를 다시 계산합니다.
- 배율이 다른 모니터로 옮겨 가도 창의 보이는 테두리가 모서리에 딱 맞게 붙습니다.

### 창 고정

창 아래쪽의 **창 고정** 체크박스(또는 메뉴 항목)를 켜면 자동 이동을 멈추고 지금 위치에 그대로 둡니다. 고정한 상태에서는 창을 원하는 곳으로 끌어다 놓을 수 있고, 그 위치는 종료할 때 저장됩니다.

### 영역 순서 바꾸기

영역 제목(Claude, ChatGPT, Asana, GitHub, syncthing, Programs)을 마우스로 위아래로 끌면 그 영역을 옮길 수 있습니다. 제목 위에서는 이동 커서가 나타나고, 끄는 동안 놓을 자리에 파란 선이 표시됩니다. 바뀐 순서는 바로 저장되어 다음에 실행할 때도 유지됩니다.

### 영역 접기/펼치기

**Claude**, **ChatGPT**, **Asana**, **syncthing**, **Programs** 이름 오른쪽의 삼각형을 누르면 그 서비스의 영역을 접거나 펼칩니다. 펼친 상태에서는 ▼, 접은 상태에서는 ▶ 모양입니다. 접으면 이름 줄만 남고 창 높이가 줄어들며, 창 너비는 그대로 유지됩니다. 접힘 상태는 바로 저장되어 다음 실행 때도 그대로 적용됩니다.

### Asana 내 작업

ChatGPT 아래에 [Asana](https://app.asana.com/)의 **내 작업** 중 완료하지 않은 작업과 마감일을 보여 줍니다. 마감일이 지난 작업은 날짜가 빨간색입니다. 8개가 넘으면 목록 안에서 스크롤합니다. 작업이 있으면 제목 옆에 `Asana (15개)`처럼 작업 수를 함께 보여 주며, 영역을 접어도 보입니다.

작업을 누르면 별도 창이 열려 담당자, 마감일, 프로젝트, 사용자 지정 필드, 설명, 하위 작업, 첨부 파일, 댓글을 보여 줍니다. 읽기 전용이며, **Asana에서 열기**를 누르면 브라우저에서 엽니다.

처음 한 번 연결이 필요합니다.

1. Asana 영역의 **Asana 연결 설정…** 링크(또는 메뉴 항목)를 누릅니다.
2. **토큰 만드는 페이지 열기**를 눌러 개인 액세스 토큰(Personal access token)을 만듭니다.
3. 토큰을 붙여 넣고 **연결**을 누릅니다.

토큰은 DPAPI로 암호화해 설정 파일에 저장하므로 같은 Windows 계정에서만 풀 수 있습니다. 저장한 토큰이 없으면 `ASANA_ACCESS_TOKEN` 환경 변수를 사용합니다. 영역을 접어 두어도 제목의 작업 수를 위해 계속 조회합니다.

### 웹 페이지 열기

각 영역 제목 왼쪽의 지구본 아이콘을 누르면 기본 브라우저에서 해당 웹 페이지를 엽니다.

- Claude: <https://claude.ai/>
- ChatGPT: <https://chatgpt.com/>
- Asana: <https://app.asana.com/>
- GitHub: <https://github.com/>
- syncthing: 이 PC의 Syncthing 웹 GUI

### Syncthing 폴더 상태

이 PC에서 [Syncthing](https://syncthing.net/)이 실행 중이면 GitHub 아래에 `syncthing (9/10)`처럼 **최신 상태인 폴더 수/전체 폴더 수**를 보여 줍니다. 모든 폴더가 최신 상태이면 파란색, 아니면 빨간색입니다. 30초마다 다시 확인합니다.

`(9/10)` 링크를 누르면 메뉴처럼 작은 창이 열려 최신 상태가 아닌 폴더와 그 이유(동기화 중, 실패한 항목, 일시 중지됨, 공유 안 됨 등)를 보여 줍니다. 실패한 파일이 있으면 폴더마다 최대 5개까지 경로와 오류를 함께 보여 줍니다. 창 밖을 누르거나 Esc를 누르면 닫힙니다.

`(9/10)` 오른쪽의 삼각형으로 공유된 폴더 목록을 펼치거나 접습니다. 펼치면 폴더마다 이름과 상태(`최신 상태`, 또는 빨간색으로 `동기화 중`, `실패한 항목 2개` 같은 이유)를 한 줄씩 보여 줍니다. 폴더 이름에 마우스를 올리면 경로가 보이고, 누르면 [TinyExplorer](https://github.com/stjeong/TinyExplorer)로 그 폴더를 엽니다(`TinyExplorer.exe --add <경로>`, 실행 중이면 그 창에 탭으로 열림).

- TinyExplorer는 실행 중인 프로세스, 그때 기억해 둔 경로(`TinyExplorerPath`), `PATH`, DeskInfo와 같은 폴더, DeskInfo 폴더 옆의 `TinyExplorer\bin`(예: `E:\utils\DeskInfo\bin` → `E:\utils\TinyExplorer\bin`) 순서로 찾습니다. 찾지 못하면 Windows 탐색기로 엽니다.
- 제목 왼쪽의 지구본 아이콘을 누르면 기본 브라우저에서 이 PC의 Syncthing 웹 GUI를 엽니다.
- "최신 상태"의 기준은 Syncthing 웹 GUI와 같습니다.
- 연결 정보는 `%LOCALAPPDATA%\Syncthing\config.xml`(`STCONFDIR`/`STHOMEDIR` 환경 변수가 있으면 그 폴더)의 GUI 주소와 API 키를 읽어 사용합니다. `STGUIADDRESS`, `STGUIAPIKEY` 환경 변수로 바꿀 수 있습니다.
- 설정 파일이 없으면(설치되지 않았으면) 이 줄은 표시하지 않습니다.

### Programs (프로세스 덤프)

명령줄로 등록한 프로세스를 맨 아래 **Programs** 영역에 들여 써서 보여 줍니다. **Dump** 버튼은 메모리 덤프를 만들고, PID 링크를 누르면 그 프로세스의 메인 창으로 전환합니다(창을 앞으로 가져오고, 최소화되어 있으면 복원).

```powershell
DeskInfo.exe --add-program "My Server" 1234   # 이름과 PID로 추가
DeskInfo.exe --del-program 1234               # 삭제
```

- 같은 이름으로 PID가 2개 이상이면 이름 아래에 PID를 한 줄씩, 하나뿐이면 이름과 같은 줄에 보여 줍니다.
- 별도 스레드가 5초마다 프로세스가 실행 중인지 확인해 끝난 프로세스는 목록에서 자동으로 지웁니다. 프로세스 시작 시각도 함께 비교하므로 같은 PID가 다른 프로세스에 재사용되어도 지워집니다.
- **Dump**는 전체 메모리 덤프(핸들, 스레드 정보 포함)를 `%LOCALAPPDATA%\DeskInfo\Dumps\이름_PID_날짜_시각.dmp`로 만들고 탐색기에서 그 파일을 선택해 보여 줍니다. 관리자 권한으로 실행 중인 프로세스는 DeskInfo도 관리자 권한이어야 덤프할 수 있습니다. 덤프는 잠깐 실행되는 별도 DeskInfo 프로세스(`DeskInfo.exe --write-dump`)가 쓰고 끝나므로, 덤프한 .NET 프로그램의 `mscordaccore.dll` 같은 파일이 DeskInfo에 잠긴 채 남지 않습니다.
- 목록은 설정 파일에 저장되어 DeskInfo를 다시 시작하면 복원됩니다. 복원할 때 같은 PID의 프로세스가 아직 실행 중인지(시작 시각까지) 확인해 없으면 화면에 보이기 전에 지웁니다.
- DeskInfo가 이미 실행 중이면 `--add-repo`처럼 실행 중인 창에 전달하고 바로 끝납니다. 실행 중이 아니면 `--add-program`은 DeskInfo를 시작하고, `--del-program`은 저장된 목록에서만 지우고 끝납니다.
- 종료 코드: 0 성공, 1 실패(또는 등록되지 않은 PID), 2 잘못된 인수, 3 해당 PID의 프로세스가 없음.

#### WM_COPYDATA로 추가/삭제

다른 프로그램은 DeskInfo 창에 `WM_COPYDATA`를 보내 같은 일을 할 수 있습니다. `COPYDATASTRUCT.dwData`로 명령을 고르고, `lpData`에 JSON(UTF-8 권장, UTF-16LE도 됨)을 담습니다.

| 상수 | dwData | lpData |
| --- | --- | --- |
| `CMD_ADD_PROGRAM` | 1 | `{ "name": "<program_name>", "pid": <process_id> }` |
| `CMD_DEL_PROGRAM` | 2 | `{ "pid": <process_id> }` |

- `SendMessage`의 반환값은 성공하면 1, 실패하면 0입니다(잘못된 JSON, 해당 PID의 프로세스가 없음, 등록되지 않은 PID 등).
- 끝의 NUL 문자는 있어도 되고 없어도 됩니다. 크기는 4096바이트까지입니다.
- DeskInfo 창을 찾는 방법은 아래 "다른 프로그램과 테마 맞추기"를 참고하세요.

### 최신 버전 업데이트

창 고정 체크박스 오른쪽의 **최신 버전 업데이트** 링크(또는 메뉴 항목)를 누르면 GitHub의 최신 릴리스를 확인합니다. 새 버전이 있으면 확인을 받은 뒤 내려받아 설치합니다. 실행 직후 한 번, 그리고 실행 중에는 하루마다 백그라운드에서 새 버전을 확인하며, 새 버전이 있으면 이 링크가 깜빡입니다.

- **zip으로 실행한 경우**: 실행 파일 옆의 파일을 새 버전으로 바꾸고 프로그램을 다시 시작합니다. 폴더에 쓰기 권한이 없으면(예: `Program Files`) 실패하며, 이때는 릴리스 페이지를 열어 줍니다.
- **msix로 설치한 경우**: 새 msix를 내려받아 Windows 앱 설치 관리자로 엽니다. 거기서 **업데이트**를 누르면 됩니다.

### 메뉴와 트레이 아이콘

창이나 알림 영역(트레이) 아이콘을 마우스 오른쪽 버튼으로 누르면 메뉴가 열립니다.

- **지금 새로 고침**
- **항상 위에 표시**: 기본으로 켜져 있습니다.
- **창 고정**
- **다크 테마**: 모든 창을 어두운 색으로 바꿉니다. 누르면 바로 바뀌고, 다음에 실행할 때도 유지됩니다. Programs 제목 오른쪽의 "다크 테마" 체크박스도 같은 설정입니다.
- **Asana 연결 설정…**: 토큰을 입력하거나 바꾸거나 지웁니다.
- **최신 버전 업데이트**
- **종료**

트레이 아이콘을 더블클릭해도 새로 고칩니다.

### 다른 프로그램과 테마 맞추기

다른 프로그램이 DeskInfo의 다크 테마 설정을 따를 수 있도록 두 개의 전역 윈도우 메시지를 씁니다. `RegisterWindowMessage`로 아래 이름을 등록해 번호를 얻습니다.

| 메시지 | 이름 | 내용 |
| --- | --- | --- |
| `WM_USER_GET_CURRENT_THEME` | `sysnet.DeskInfo.GetCurrentTheme` | DeskInfo 창에 보내면, wParam의 HWND로 `WM_USER_SET_CURRENT_THEME`을 보내 답합니다. |
| `WM_USER_SET_CURRENT_THEME` | `sysnet.DeskInfo.SetCurrentTheme` | wParam이 1이면 다크 테마, 0이면 밝은 테마입니다. lParam은 DeskInfo 창의 HWND입니다. 설정이 바뀔 때마다 모든 최상위 창에 브로드캐스트합니다. |

- 메시지는 `PostMessage`로 보내므로 받는 쪽이 바빠도 DeskInfo가 멈추지 않습니다.
- DeskInfo 창은 제목이 `<컴퓨터 이름> Info`로 시작하는 창입니다. 예: `FindWindow(null, ...)` 대신 창 목록에서 프로세스 이름으로 찾는 편이 안전합니다.
- 메시지 전용 창(`HWND_MESSAGE`)은 브로드캐스트를 받지 못합니다. 받으려면 일반 최상위 창(숨겨진 창도 됨)을 쓰세요.

### 고해상도(DPI) 대응

PerMonitorV2 모드로 동작합니다. 배율이 다른 모니터로 창을 옮기거나 Windows의 배율 설정을 바꾸면 글꼴, 여백, 막대 크기를 모두 새 배율에 맞게 다시 계산합니다. 배율을 여러 번 바꿔도 레이아웃이 조금씩 틀어지지 않습니다.

## 데이터를 가져오는 방법

Claude와 ChatGPT는 따로 로그인하지 않습니다. 이 PC에서 **Claude Code**와 **Codex CLI**가 이미 저장해 둔 로그인 정보를 읽기만 합니다.
토큰을 갱신하거나 파일에 다시 쓰지 않으므로 두 도구의 로그인 상태에 영향을 주지 않습니다.

### Claude

- 로그인 정보: `%USERPROFILE%\.claude\.credentials.json` (`CLAUDE_CONFIG_DIR` 환경 변수가 있으면 그 폴더)
- 조회 주소: `https://api.anthropic.com/api/oauth/usage` (Claude Code의 `/usage`가 사용하는 주소)
- Claude 구독 계정(Pro/Max)으로 Claude Code에 로그인되어 있어야 합니다. 토큰이 만료되면 Claude Code를 한 번 실행해 갱신하라는 안내가 나옵니다.

### ChatGPT (Codex)

다음 두 방법을 차례로 시도합니다.

1. **실시간 조회**: `%USERPROFILE%\.codex\auth.json`(`CODEX_HOME` 환경 변수가 있으면 그 폴더)의 토큰으로 `https://chatgpt.com/backend-api/wham/usage`를 조회합니다. Codex가 사용하는 주소입니다.
2. **로컬 기록**: 실시간 조회가 실패하면 Codex가 `~\.codex\sessions\**\*.jsonl`에 남긴 가장 최근의 사용량 기록을 읽습니다. 이때 상태 줄에 `Codex 로컬 기록 11/27 14:05 기준`처럼 기록 시각을 표시합니다. 기록 이후 한도가 초기화되었다면 0%로 보여 줍니다.

Codex CLI에 ChatGPT 계정으로 로그인되어 있어야 합니다.

> **참고:** 두 조회 주소 모두 공개 문서가 없는 내부 API입니다. 서비스 쪽에서 예고 없이 바뀌면 사용량이 표시되지 않을 수 있습니다.

## 설치

[Releases](../../releases) 페이지에서 내려받습니다. 두 형식 모두 .NET 런타임을 포함하고 있어 따로 설치할 필요가 없습니다.

- **`DeskInfo-<버전>-x64.zip`**: 압축을 풀고 `DeskInfo.exe`를 실행합니다.
- **`DeskInfo-<버전>-x64.msix`**: 더블클릭해서 설치합니다. 릴리스에 `DeskInfo.cer`가 함께 있다면 자체 서명 패키지입니다. 이때는 설치하기 전에 관리자 권한 PowerShell에서 인증서를 신뢰 목록에 추가해야 합니다.

  ```powershell
  Import-Certificate -FilePath DeskInfo.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
  ```

## 설정 파일

창 위치, 항상 위에 표시, 창 고정 여부는 종료할 때 `%LOCALAPPDATA%\DeskInfo\settings.json`에 저장됩니다. 영역 접힘 상태는 삼각형을 누를 때마다 바로 저장됩니다.

```json
{
  "X": 1520,
  "Y": 40,
  "TopMost": true,
  "FollowMouse": true,
  "DarkTheme": false,
  "CollapsedPanels": [ "claude" ],
  "IntervalSeconds": 180
}
```

- `FollowMouse`: `true`면 다른 모니터로 자동 이동, `false`면 창 고정.
- `DarkTheme`: `true`면 어두운 색을 사용합니다.
- `CollapsedPanels`: 접어 둔 영역 이름 목록(`claude`, `chatgpt`, `asana`, `syncthing`, `programs`).
- `TinyExplorerPath`: 실행 중일 때 확인한 TinyExplorer.exe 경로. syncthing 폴더를 열 때 TinyExplorer가 실행 중이 아니면 사용합니다.
- `SectionOrder`: 위에서 아래로의 영역 순서(`claude`, `chatgpt`, `asana`, `github`, `syncthing`, `programs`). 빠진 이름은 기본 순서대로 뒤에 붙습니다.
- `AsanaTokenProtected`: 암호화한 Asana 토큰. 직접 고치지 말고 **Asana 연결 설정…**을 사용하세요.
- `Programs`: Programs 영역에 등록한 프로세스(이름, PID, 시작 시각).
- `IntervalSeconds`: 갱신 주기(초). 서버의 요청 제한 때문에 30초보다 짧게 설정해도 30초로 동작합니다.

MSIX로 설치한 경우 Windows가 이 파일을 패키지 전용 폴더로 옮겨 저장합니다.

테스트용으로 `DESKINFO_PROFILE` 환경 변수(영문자와 숫자)를 지정하면 `profiles\<이름>\settings.json`을 쓰고 평소 쓰는 DeskInfo와 별개의 인스턴스로 동작합니다. 명령줄 옵션도 같은 프로필의 인스턴스에만 전달됩니다.

## 빌드

필요한 것: .NET 9 SDK. Visual Studio 2022에서 `DeskInfo.sln`을 열어도 됩니다.

```powershell
dotnet build src/DeskInfo.csproj -c Release
```

### 배포 파일 만들기

`tools/build-release.ps1`은 단일 실행 파일로 게시한 뒤 zip과 서명된 msix를 `artifacts/`에 만듭니다. msix를 만들려면 Windows 10/11 SDK가 필요합니다.

```powershell
pwsh -File tools/build-release.ps1                     # csproj의 <Version> 사용, 자체 서명
pwsh -File tools/build-release.ps1 -Version 1.2.3 -CertPfx sign.pfx -CertPassword '...'
```

### GitHub Actions

`.github/workflows/release.yml`이 위 스크립트를 실행합니다.

- `v1.2.3` 형식의 태그를 푸시하면 빌드 후 GitHub Release를 만들고 zip, msix를 첨부합니다.
- Actions 탭에서 수동 실행하면 빌드만 하고 결과는 워크플로 아티팩트로 남깁니다.
- 저장소 Secret에 `MSIX_CERT_PFX_BASE64`(pfx 파일의 base64)와 `MSIX_CERT_PASSWORD`를 등록하면 그 인증서로 서명합니다. 없으면 자체 서명 인증서를 만들어 쓰고 `DeskInfo.cer`를 함께 첨부합니다.

### 아이콘

`src/Assets/DeskInfo.ico`는 스크립트로 그린 것입니다. 다시 만들려면 다음을 실행합니다.

```powershell
pwsh -File tools/make-icon.ps1 -Out src/Assets/DeskInfo.ico
```

## 자체 점검 명령

개발과 테스트용 명령줄 옵션입니다. 네트워크를 쓰지 않고 결과를 텍스트 파일로 남깁니다. 종료 코드는 통과하면 0, 실패하면 1입니다.

| 명령 | 하는 일 |
| --- | --- |
| `DeskInfo.exe --dpi-selftest [report.txt]` | 샘플 데이터로 창을 띄우고 175% → 100% → 175% 배율 변경을 흉내 내어 레이아웃이 원래대로 돌아오는지 확인합니다. |
| `DeskInfo.exe --dpi-selftest-syncthing [report.txt]` | 같은 DPI 점검을 syncthing `(N/N)` 링크로 여는 폴더 목록 창에 대해 실행합니다. |
| `DeskInfo.exe --dpi-selftest-asana [report.txt]` | Asana 작업 목록을 100~200% 배율로 바꿔 가며 글자 잘림, 스크롤바, 스크롤 위치, 접기/펼치기를 점검하고 배율별 PNG를 보고서 옆에 저장합니다. |
| `DeskInfo.exe --follow-selftest [report.txt]` | 실제로 연결된 각 모니터에 커서가 있다고 가정하고 창이 다른 모니터의 오른쪽 위 모서리에 정확히 붙는지 확인합니다. |
| `DeskInfo.exe --codex-local [report.txt]` | Codex 로컬 기록에서 읽은 사용량을 출력합니다. |

## 프로젝트 구조

```
src/
  Program.cs             진입점, 자체 점검 명령 처리
  MainForm.cs            메인 창: 레이아웃, DPI 처리, 주기적 갱신, 메뉴
  MainForm.Follow.cs     다른 모니터로 자동 이동, Alt 일시 정지, 창 고정, 트레이 아이콘
  MainForm.Update.cs     "최신 버전 업데이트" 링크와 업데이트 진행
  MainForm.Web.cs        제목 왼쪽 지구본 아이콘: 웹 페이지 열기
  MainForm.Syncthing.cs  "syncthing (9/10)" 줄, 공유 폴더 목록(TinyExplorer로 열기)과 주기적 확인
  MainForm.Sections.cs   영역 순서: 제목 끌어서 옮기기, 순서 저장/복원
  MainForm.ThemeMessages.cs  다크 테마 상태를 다른 프로그램에 알리는 전역 윈도우 메시지
  MainForm.Programs.cs   Programs 영역: 등록/삭제, 목록 표시, Dump 버튼
  ProgramProcess.cs      프로세스 확인과 덤프(자식 프로세스에서 MiniDumpWriteDump), 5초 주기 감시 스레드
  InstanceCommandPipe.cs 명령줄 옵션을 실행 중인 DeskInfo에 전달하는 파이프
  MainForm.Asana.cs      Asana 영역: 토큰 보관, 주기적 조회, 작업 창 열기
  AsanaPanel.cs          내 작업 목록 표시
  AsanaClient.cs         Asana REST API 조회
  AsanaTaskForm.cs       작업 상세 창
  AsanaTokenForm.cs      연결 설정 창
  AsanaFormBase.cs       Asana 창들의 공통 DPI 처리
  SyncthingSource.cs     Syncthing REST API로 폴더 상태 조회
  GlobeGlyph.cs          웹 페이지를 여는 지구본 아이콘
  SyncthingPopup.cs      최신 상태가 아닌 폴더 목록 팝업
  Updater.cs             GitHub 릴리스 확인, 다운로드, 파일 교체
  ProviderPanel.cs       서비스 하나(Claude/ChatGPT)의 표시 영역과 시간 대비 사용량 계산
  CollapseGlyph.cs       영역 접기/펼치기 삼각형
  ColoredText.cs         여러 색의 글자를 한 줄로 그리는 컨트롤(Claude 제목의 사용률)
  ControlFont.cs         핸들 생성 때 WinForms가 폰트를 한 번 더 조정하는 것을 되돌림(DPI)
  UsageBar.cs            사용률 막대와 적정 사용량 눈금
  ClaudeUsageSource.cs   Claude 사용량 조회
  CodexUsageSource.cs    ChatGPT(Codex) 사용량 조회와 로컬 기록 읽기
  UsageModels.cs         공통 데이터 형식
  Theme.cs               밝은/어두운 테마 색
  AppSettings.cs         settings.json 읽기/쓰기
  DpiSelfTest.cs, FollowSelfTest.cs   자체 점검
packaging/AppxManifest.xml           msix 매니페스트 템플릿
tools/build-release.ps1              zip/msix 생성
tools/make-icon.ps1                  아이콘 생성
```
