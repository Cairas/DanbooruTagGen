using System.Security.Cryptography;
using System.Text;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Meaning;

/// <summary>한국어 뜻 검색에 넣을 태그 글(설계 2026-12-11): 한글 별칭이나 설명이 있는 태그만.</summary>
public static class TagMeaningDocs
{
    /// <summary>태그마다 <c>"{이름(_는 공백)} | {한글 별칭, …} | {설명}"</c> — 빈 부분은 뺀다. 이름순(서수).</summary>
    public static IReadOnlyList<(string Name, string Text)> From(IEnumerable<Tag> tags)
    {
        var docs = new List<(string Name, string Text)>();
        foreach (var tag in tags)
        {
            var aliases = tag.Aliases.Where(ReadingParser.HasHangul).Distinct(StringComparer.Ordinal).ToList();
            var description = (tag.Description ?? "").Trim();
            if (aliases.Count == 0 && !ReadingParser.HasHangul(description)) continue;
            var parts = new List<string> { tag.Name.Replace('_', ' ') };
            if (aliases.Count > 0) parts.Add(string.Join(", ", aliases));
            if (description.Length > 0) parts.Add(description);
            docs.Add((tag.Name, string.Join(" | ", parts)));
        }
        docs.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return docs;
    }

    /// <summary>색인의 지문: 글 · 모델 파일 이름 · 차원. 사전이나 모델이 바뀌면 달라져 다시 만든다. SHA-256 앞 16자.</summary>
    public static string Fingerprint(IReadOnlyList<(string Name, string Text)> docs, string modelFile, int dims)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes($"{modelFile}\n{dims}\n"));
        foreach (var (name, text) in docs) sha.AppendData(Encoding.UTF8.GetBytes(name + "\t" + text + "\n"));
        return Convert.ToHexStringLower(sha.GetHashAndReset())[..16];
    }
}
