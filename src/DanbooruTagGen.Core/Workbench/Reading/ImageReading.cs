using System.Text.Json.Serialization;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>언어 모델이 그림 한 장(만화 한 쪽·CG 한 장)을 읽은 결과. 작업대 부가 파일에 이미지와 함께 남아
/// 다시 분석할 때 쪽마다 모델을 다시 돌리지 않게 한다.</summary>
public sealed class ImageReading
{
    /// <summary>그림 속 글(대사·효과음·나레이션). 이야기 추리에만 쓰고 문장에는 넣지 않는다.</summary>
    public List<string> Text { get; set; } = new();

    /// <summary>모델이 고른 쪽 종류("sex scene" · "story/setup" · "cover/extra"). 참고용이다 — 넣을지는 장면 문장의 판정으로 정한다.</summary>
    public string PageType { get; set; } = "";

    /// <summary>보이는 장면을 그리는 영어 문장(프롬프트에 들어갈 것).</summary>
    public string Scene { get; set; } = "";

    public string SceneKo { get; set; } = "";

    /// <summary>이 쪽에서 이야기가 어떻게 흘러가는지 — 전제를 고를 때 사용자에게 보인다.</summary>
    public string StoryKo { get; set; } = "";

    /// <summary>금지어를 고쳐 넣었다(소녀→여자 등). 다시 읽을 때 참고용.</summary>
    public bool AdultFixed { get; set; }

    /// <summary>그림 속 글 · 쪽 종류 · 줄거리를 읽은 모델(<see cref="ReadMode.Model"/>). 빈 값은 이 표시 전에 읽은 것.</summary>
    public string ReadBy { get; set; } = "";

    /// <summary>장면 묘사(<see cref="Scene"/>)를 쓴 모델 — 글 모델이거나 그림 설명 모델(<see cref="ReadMode.CaptionId"/> · <see cref="ReadMode.ToriiId"/>). 빈 값은 이 표시 전에 읽은 것.</summary>
    public string DescribedBy { get; set; } = "";

    /// <summary>장면 묘사를 물은 길이(설계 2026-12-27 N — <see cref="SceneLengths"/>). null은 이 표시 전에 읽은 것 — 그때 묻던 길이는 <see cref="SceneLength.Short"/>와 같다.</summary>
    public SceneLength? DescribedAs { get; set; }

    /// <summary>묘사를 물은 길이(표시 전에 읽은 것은 짧게). 저장하지 않는다.</summary>
    [JsonIgnore]
    public SceneLength DescribedLength => DescribedAs is { } size ? SceneLengths.Known(size) : SceneLength.Short;

    /// <summary>고쳐 쓸 사본(그림 속 글 목록도 새로) — 기록의 것은 되돌리기를 위해 제자리에서 바꾸지 않는다.</summary>
    public ImageReading Copy()
    {
        var copy = (ImageReading)MemberwiseClone();
        copy.Text = Text.ToList();
        return copy;
    }
}
