using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>태거가 분석한 참고 이미지 한 장. 원본 이미지는 복사하지 않고(사용자 파일) 경로·점수·썸네일만 부가 파일에 둔다.
/// 점수를 남겨 두는 이유: 기준(고정 비율·확신도)을 바꿔 다시 나눌 때 모델을 다시 돌리지 않으려고.</summary>
public sealed class AnalyzedImage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; set; } = "";
    public string Model { get; set; } = "";
    public DateTime AnalyzedAt { get; set; }
    public Dictionary<string, float> General { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, float> Character { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, float> Rating { get; set; } = new(StringComparer.Ordinal);

    /// <summary>분석할 때의 원본 경로. 문장 분석이 원본 해상도로 다시 읽는다(썸네일로는 대사를 못 읽는다).
    /// 이 기능 전에 분석한 이미지는 비어 있다.</summary>
    public string? SourcePath { get; set; }

    /// <summary>그림 내용(픽셀)의 지문. 똑같은 그림을 다시 넣을 때 알아본다. 이 기능 전에 분석한 이미지는 비어 있다.</summary>
    public string? PixelHash { get; set; }

    /// <summary>언어 모델이 이 이미지를 읽은 결과. 아직 안 읽었으면 null.</summary>
    public ImageReading? Reading { get; set; }

    /// <summary>읽은 내용만 바꾼 사본(점수 표는 함께 쓴다). 되돌리기 단계는 이미지 객체를 함께 쓰므로, 되돌릴 수 있게 바꾸려면
    /// 그 자리에 이 사본을 넣는다(읽은 내용 고치기 · 다시 읽기). 문장 분석의 첫 읽기는 되돌려도 남기려고 제자리에서 바꾼다.</summary>
    public AnalyzedImage WithReading(ImageReading? reading)
    {
        var copy = (AnalyzedImage)MemberwiseClone();
        copy.Reading = reading;
        return copy;
    }
}
