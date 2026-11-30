# DanbooruTagGen

- 컨셉·레시피·풀·모순 규칙 작업은 `danbooru` MCP 도구로 한다. 시작할 때와 대화가 압축된 뒤에는 `status`부터 부른다.
- `data/presets`와 `data/conflicts.csv`를 셸이나 편집기로 직접 고치지 않는다(git에 없어 되돌릴 길이 서버 기록뿐이다).
- 컨셉 작업 중에는 git 명령을 쓰지 않는다. 프로그램 코드를 고치는 일에는 해당하지 않는다.
- 프로그램 코드를 고치고 검증이 끝나면 따로 말하지 않아도 루트 `Build.cmd`를 실행한다. 루트 `DanbooruTagGen.exe`가 그 빌드를 연다. 앱이 켜져 있어 실패하면 강제로 끄지 말고 꺼 달라고 한다. 미완성 변경이 있으면 실행하지 않는다.
- 도구가 안 보이면 `mcp/install.cmd`를 실행하고 세션을 다시 연다. 서버 설명은 `mcp/README.md`.
