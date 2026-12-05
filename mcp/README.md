# DanbooruTagGen MCP 서버

Claude Code 같은 CLI 에이전트가 레시피(컨셉)·풀·모순 규칙을 다루는 서버. 앱과 같은 `DanbooruTagGen.Core`를 써서
점검과 생성 결과가 앱과 같다. 앱이 꺼져 있어도 동작하고, 켜져 있으면 앱이 파일 변경을 알아서 반영한다.

## 설치와 갱신

```
mcp\install.cmd
```

실행본을 `%APPDATA%\DanbooruTagGen\mcp\bin\<버전>`에 만든다. 저장소 밖이라 서버가 켜져 있어도 앱 빌드를 막지 않는다.
코드나 룰을 고친 뒤 다시 실행하고 세션을 새로 열면 바뀐다. `.mcp.json`이 저장소에 있어 Claude Code는 자동으로 찾는다
(처음 한 번 사용 승인을 묻는다).

## 무엇이 어디에

| 저장소(git 추적) | `%APPDATA%\DanbooruTagGen\mcp` (git 밖) |
|---|---|
| 서버 코드, 운영 룰(`rules/`), 테스트 | 실행본, 초안, 작업 기록, 이전 버전, 휴지통, 보고서, 로그, 제작 원칙 룰, 제안 |

서버가 쓰는 곳은 위 AppData 폴더, `data/presets`, `data/conflicts.csv`(모두 git 제외)와 그 빌드 출력뿐이다.
모든 쓰기는 `Services/WriteGate.cs` 하나를 지난다. 서버는 git을 실행하지 않는다.
앱에서 사용자가 만든 것(앱 전용 레시피·풀, 훅, 설정, 묶음)은 서버 안에서 계산에만 쓰고 결과에는 개수만 낸다(`PrivacyTests`). 저장소의 `.claude/settings.json`은 Claude Code가 그 파일을 직접 읽지 못하게 막는다.

## 룰

- `rules/00-core.md`는 서버 안내문으로 항상 들어간다. 클라이언트가 자르므로 2,000자를 넘기지 않는다(테스트가 막는다).
- 나머지 운영 룰은 `rules_get`으로 단계별로 읽는다. 컨셉 내용은 여기 적지 않는다 — 로컬 룰(`rule_add`)에 쌓인다.
- 로컬 룰은 `rule_edit`로 고치고 `rule_archive`로 보관하며 `rule_restore`로 되살린다. 고치거나 보관하기 전 글은
  `%APPDATA%\DanbooruTagGen\mcp\rules-history\{id}\`에, 보관한 룰은 `rules-archive\`에 남는다(`rules_get(archived: true)`로 목록).
- 세션 시작과 압축 뒤에는 `.claude/settings.json`의 훅이 진행 중인 작업을 다시 넣어 준다.

## 개발

```
dotnet test tests/DanbooruTagGen.Mcp.Tests
```

테스트는 임시 폴더에 저장소와 앱 데이터를 만들어 쓰고 실제 데이터는 건드리지 않는다.
환경 변수 `DTG_MCP_HOME`, `DTG_APPDATA`, `DTG_REPO`로 위치를 바꿀 수 있다.
