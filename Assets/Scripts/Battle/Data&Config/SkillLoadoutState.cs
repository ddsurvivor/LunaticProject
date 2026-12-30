using System;
using System.Collections.Generic;

/// <summary>角色的技能学习与配置存档，只保存 ID，不修改共享技能 SO。</summary>
[Serializable]
public sealed class SkillLoadoutState
{
    public bool initialized; // 区分旧存档和玩家主动清空的技能配置。
    public bool adultGreenHackGranted; // 仅兼容旧存档，不再据此补发强制接管。
    public List<string> learned = new();
    public List<string> equipped = new();

    /// <summary>首次初始化继承角色初始技能；已有存档保留学习和配置结果。</summary>
    public void Initialize(PieceData data)
    {
        learned ??= new List<string>();
        equipped ??= new List<string>();
        // 旧版把强制接管写进了成年绿的永久配置。训练关在战斗中单独授予，不再写入存档。
        learned.RemoveAll(id => id == SkillPack.AdultGreenHackId);
        equipped.RemoveAll(id => id == SkillPack.AdultGreenHackId);
        if (initialized || data?.skillLibrary == null) return;
        foreach (string id in data.initialSkillIds ?? new List<string>())
            if (!learned.Contains(id)) Learn(id, data.skillLibrary, true);
        initialized = true;
    }

    /// <summary>学习技能库中的技能；可选择立即加入配置，不重复学习或装配。</summary>
    public bool Learn(string id, SkillPackListSO library, bool equip = false)
    {
        if (id == SkillPack.AdultGreenHackId || library == null || library.GetById(id) == null) return false;
        learned ??= new List<string>();
        equipped ??= new List<string>();
        if (!learned.Contains(id)) learned.Add(id);
        if (equip && !equipped.Contains(id)) equipped.Add(id);
        return true;
    }

    /// <summary>整组替换已配置技能；未学习、失效或重复 ID 会使整次变更失败，允许空配置。</summary>
    public bool Configure(IEnumerable<string> ids, SkillPackListSO library, int pieceId = 0)
    {
        if (ids == null || library == null) return false;
        var next = new List<string>();
        foreach (string id in ids)
        {
            if (id == SkillPack.AdultGreenHackId || library.GetById(id) == null || learned == null) return false;
            // 面板使用当前形态的技能 ID，保存时保留共用存档实际学会的 ID。
            var stored = learned.Find(known => ResolveForm(known, pieceId) == id);
            if (stored == null || next.Contains(stored)) return false;
            next.Add(stored);
        }
        equipped = next;
        return true;
    }

    // 童年绿和成年绿共用一份存档，只转换已装配的目击系技能，不重新装备玩家卸下的技能。
    private static string ResolveForm(string id, int pieceId) => (pieceId, id) switch
    {
        (2, SkillPack.WitnessArtId) => SkillPack.WitnessId,
        (102, SkillPack.WitnessId) => SkillPack.WitnessArtId,
        _ => id
    };

    /// <summary>按当前形态解析已装配的技能，不修改共用存档或技能库。</summary>
    public List<SkillPack> Resolve(SkillPackListSO library, int pieceId = 0)
    {
        var result = new List<SkillPack>();
        if (library == null || equipped == null) return result;
        foreach (string id in equipped)
        {
            if (id == SkillPack.AdultGreenHackId || learned == null || !learned.Contains(id)) continue;
            var skill = library.GetById(ResolveForm(id, pieceId));
            if (skill != null && !result.Contains(skill)) result.Add(skill);
        }
        return result;
    }
}
