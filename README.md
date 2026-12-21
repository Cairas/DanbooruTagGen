# DanbooruTagGen

danbooru 태그 조합으로 **와일드카드(랜덤 프롬프트) 줄**을 생성하는 .NET 9 WPF 앱.
"레시피"를 슬롯으로 구성하면, Stable Diffusion 계열에 바로 넣을 수 있는 프롬프트 줄을
매번 다르게 N개 뽑아준다.

## 구조

```
src/DanbooruTagGen.Core/   순수 로직 (WPF 의존 없음, 테스트 대상)
  Models/                  Recipe, Slot(다형성), Pool, GenerationOptions
  Generation/              WildcardGenerator, TagKey, ConflictRules, RequiresRules,
                           RecipeValidator, HookApplier, TagOrdering, VarietyAnalyzer
  Persistence/             JsonStore, PoolStore, RecipeLibraryStore, PresetSeeder
  Tags/                    TagDatabase, CsvTagParser
  Output/                  WildcardWriter

src/DanbooruTagGen.App/    WPF UI (MVVM, CommunityToolkit.Mvvm)
tests/                     xUnit — Core만 테스트

data/*.csv                 태그 사전 (danbooru 원본 + 한국어 별칭·카테고리)
```

## 핵심 모델 — Slot 다형성

레시피는 `Slots` 목록이고, 각 슬롯은 JSON `"type"` 필드로 셋 중 하나다:

| type | 동작 |
|---|---|
| `fixed` | 안의 태그가 **항상 전부** 나간다. 레시피의 정체성. |
| `randomPool` | 인라인 후보 + 공용 풀의 후보를 합쳐 매 줄 `Min~Max`개를 비복원 추출. |
| `alternative` | 그룹 중 **정확히 하나를 통째로** 뽑는다. 서로 섞이면 안 되는 상태 묶음에 쓴다. |

`alternative`의 그룹에는 `weight`를 줄 수 있다(0이면 절대 안 뽑힘). 랜덤 풀 후보 앞의
`N::`는 후보별 추첨 배율, `implies:태그`는 출력되지 않고 판정(모순 검사)에만 쓰이는 표식이다.

## 출력

태그를 쉼표로 나열한 한 줄씩 쓴다(`_`→공백 변환, 태그명 속 괄호는 `\(` `\)`로 이스케이프).
생성 직전 훅(사용자 정의 슬롯)이 복사본 레시피에 끼워지고, 모순 규칙(`data/conflicts.csv`)에
걸리는 줄은 재추첨한다. 여러 레시피를 한 번에 뽑아 한 파일 또는 레시피별 파일로 쓸 수 있다.

## 빠른 시작

```
dotnet test
dotnet run --project src/DanbooruTagGen.App
```

평소에는 저장소 폴더의 `DanbooruTagGen.exe`를 더블클릭해 실행한다. Release 빌드를 여는 작은 실행기라 `Build.cmd`로
빌드하기만 하면 새 버전이 열린다(앱은 먼저 닫는다). 실행기도 Release 빌드 때 저장소 폴더로 복사된다(git에는 올리지 않는다).

`Build.cmd`는 빌드하기 전에 화면 점검(`tests/DanbooruTagGen.ScreenCheck`)을 돌린다. 임시 폴더에 만든 큰 가짜 자료로 주요 화면을
화면 밖에서 열어 보고, 오래 멈추거나 목록을 통째로 그리는 곳이 있으면 빌드를 멈춘다(앱은 이전 빌드 그대로 열린다).
새 화면이나 목록을 만들면 그 프로젝트의 `Checks*.cs`에 한 줄 더한다.

## 데이터에 관하여

이 저장소에는 **태그 사전(`data/*.csv`)만** 들어 있다.
레시피·공용 풀·모순 규칙과 제작 문서는 로컬에만 두고 git에 올리지 않는다
(`.gitignore` 참고).

해당 파일이 없어도 앱은 정상 기동한다 — 번들 프리셋이 비어 있고 모순 검사가 비활성화될
뿐이다. 레시피와 풀은 앱 안에서 직접 만들 수 있고, `%APPDATA%\DanbooruTagGen\`에 저장된다.

번들 프리셋(`data/presets`)은 처음 한 번만 사용자 데이터로 시딩되고(`settings.json`의
seededIds), 앱이 켜져 있는 동안 `data/presets/*.json`·`conflicts.csv`·`requires.csv` 변경은
파일 감시로 자동 반영된다.

### 캐릭터 자료

[캐릭터 만들기] 탭은 처음 쓸 때 아래 자료(약 52 MB)를 내려받아 이 PC에서만 찾는다.
저장소에는 들어 있지 않다.

- [Mexes/booru-tags-to-natural-language](https://huggingface.co/datasets/Mexes/booru-tags-to-natural-language) — CC BY 4.0
- [Laxhar/noob-wiki](https://huggingface.co/datasets/Laxhar/noob-wiki) — Apache-2.0
