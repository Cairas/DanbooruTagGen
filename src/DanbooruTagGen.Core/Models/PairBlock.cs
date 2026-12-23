namespace DanbooruTagGen.Core.Models;

/// <summary>한 줄에 같이 나오지 않게 한 장면 카드와 축 후보(<see cref="Recipe.PairBlocks"/>). 글로 맞춘다
/// (<see cref="Generation.PairText"/>) — 문장을 고치면 저절로 풀리고, 비중만 바꾸면 남는다.</summary>
public sealed record PairBlock(string Card, string Option);
