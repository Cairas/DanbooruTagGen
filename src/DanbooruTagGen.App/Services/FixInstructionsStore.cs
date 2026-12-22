using DanbooruTagGen.Core.Fixing;

namespace DanbooruTagGen.App.Services;

/// <summary>"말로 고치기"에 자주 쓰는 말(<see cref="FixInstructions"/>)을 설정에 남긴다 — 앱에 하나, 모든 창이 함께 쓴다. 바뀔 때마다 저장한다.</summary>
public sealed class FixInstructionsStore
{
    private readonly Settings _settings;
    private readonly Action _save;
    private readonly FixInstructions _list;

    /// <param name="save">설정 저장(실패는 부르는 쪽이 알린다).</param>
    public FixInstructionsStore(Settings settings, Action save)
    {
        (_settings, _save) = (settings, save);
        _list = new FixInstructions(settings.FixSaved, settings.FixRecent);
    }

    public IReadOnlyList<string> Saved => _list.Saved;

    public IReadOnlyList<string> Recent => _list.Recent;

    public event Action? Changed;

    public void Used(string text)
    {
        _list.Used(text);
        Persist();
    }

    /// <summary>저장한다. 다 찼으면(<see cref="FixInstructions.MaxSaved"/>) false.</summary>
    public bool Save(string text)
    {
        bool ok = _list.Save(text);
        Persist();
        return ok;
    }

    public void Remove(string text)
    {
        _list.Remove(text);
        Persist();
    }

    private void Persist()
    {
        _settings.FixSaved = _list.Saved.ToList();
        _settings.FixRecent = _list.Recent.ToList();
        _save();
        Changed?.Invoke();
    }
}
