namespace DanbooruTagGen.Core.Workbench;

/// <summary>작업대의 네 칸. 레시피 슬롯 종류의 보기다(고정 = FixedSlot, 장면 = AlternativeSlot, 변주 = RandomPoolSlot).
/// 제외는 레시피에 없고 작업대 부가 파일에만 있다.</summary>
public enum WorkbenchColumn { Fixed, Scene, Variation, Excluded }
