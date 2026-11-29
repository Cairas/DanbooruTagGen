---
stage: format
---
# 레시피 형식
- `fixed`: 태그가 항상 전부 나온다. 컨셉의 정체성만 둔다.
- `randomPool`: 인라인 태그와 풀(poolId, extraPoolIds)을 합쳐 minCount~maxCount개를 뽑는다. chancePercent는 이 슬롯이 나올 확률(0~100).
- `alternative`: 그룹 하나를 통째로 뽑는다. 섞이면 안 되는 상태 묶음에 쓴다. 다른 alternative 슬롯과는 따로 뽑히므로 조합이 말이 되는지 본다.
- weight, chancePercent, minCount, maxCount는 **정수만**. 소수를 넣으면 레시피가 통째로 빠진다.
- 태그는 밑줄 원형(long_hair). 공백이 있으면 자연어로 취급된다.
- 후보 앞 N::은 추첨 배율, (tag:1.2)는 출력 가중치, (tag:1.0~1.3)은 줄마다 달라지는 범위 가중치, implies:이름은 출력되지 않고 모순 판정에만 쓰이는 표식이다.
- 슬롯 순서가 우선순위다. 앞 슬롯이 먼저 뽑히고 뒤 슬롯이 맞춰진다.
- 풀 하나를 고치면 그 풀을 쓰는 모든 레시피가 바뀐다.
