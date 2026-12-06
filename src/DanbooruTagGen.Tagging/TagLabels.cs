using System.Text;

namespace DanbooruTagGen.Tagging;

/// <summary>selected_tags.csv의 한 줄. 모델 출력의 같은 위치 값이 이 태그의 확률이다.</summary>
public sealed record TagLabel(string Name, int Category);

/// <summary>WD 태거의 라벨 파일(머리줄 <c>tag_id,name,category,count</c>) 읽기.</summary>
public static class TagLabels
{
    public const int RatingCategory = 9;
    public const int GeneralCategory = 0;
    public const int CharacterCategory = 4;

    public static IReadOnlyList<TagLabel> Load(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8);
        return Parse(reader);
    }

    /// <summary>머리줄을 건너뛰고 name·category만 읽는다. 이름에 쉼표가 있으면 따옴표로 싸여 오므로 따옴표 필드를 지원한다.
    /// 줄 순서가 곧 출력 인덱스라서 형식이 어긋난 줄은 건너뛰지 않고 예외로 알린다(건너뛰면 그 뒤 태그가 전부 한 칸씩 밀린다).</summary>
    public static IReadOnlyList<TagLabel> Parse(TextReader csv)
    {
        var labels = new List<TagLabel>();
        if (csv.ReadLine() is null) return labels;
        int lineNo = 1;
        while (csv.ReadLine() is { } line)
        {
            lineNo++;
            if (line.Length == 0) continue;
            var fields = SplitCsv(line);
            if (fields.Count < 3 || !int.TryParse(fields[2], out var category))
                throw new InvalidDataException($"selected_tags.csv {lineNo}번째 줄 형식이 잘못되었습니다: {line}");
            labels.Add(new TagLabel(fields[1], category));
        }
        return labels;
    }

    private static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }
}
