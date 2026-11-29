namespace DanbooruTagGen.Mcp.Services;

/// <summary>미리보기에서 준 확인 번호. 같은 작업·같은 대상·같은 내용일 때만 한 번 통한다.
/// 에이전트가 미리보기를 건너뛰거나 다른 대상에 실행하는 것을 막는다. 프로세스 메모리에만 있어 재시작하면 다시 미리보기부터다.</summary>
public sealed class ConfirmTokens(Func<DateTime>? clock = null)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private readonly Func<DateTime> _clock = clock ?? (() => DateTime.UtcNow);
    private readonly Dictionary<string, (string Op, string Payload, string State, DateTime At)> _issued = [];
    private readonly Lock _gate = new();

    public string Issue(string op, string payload, string stateHash)
    {
        lock (_gate)
        {
            var token = Guid.NewGuid().ToString("N")[..6];
            _issued[token] = (op, payload, stateHash, _clock());
            return token;
        }
    }

    public void Redeem(string token, string op, string payload, string stateHash)
    {
        lock (_gate)
        {
            if (!_issued.TryGetValue(token, out var t)) throw new ToolError("확인 번호가 없거나 이미 썼습니다. 미리보기를 다시 해서 사용자에게 보여 주세요.");
            if (_clock() - t.At > Lifetime)
            {
                _issued.Remove(token);
                throw new ToolError("확인 번호가 10분이 지났습니다. 미리보기를 다시 해 주세요.");
            }
            if (t.Op != op || t.Payload != payload) throw new ToolError("미리보기한 것과 대상이나 작업이 다릅니다. 미리보기를 다시 해 주세요.");
            if (t.State != stateHash) throw new ToolError("미리보기한 뒤 내용이 바뀌었습니다. 미리보기를 다시 해 주세요.");
            _issued.Remove(token);
        }
    }
}
