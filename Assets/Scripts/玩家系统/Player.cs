
using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEngine.Serialization;

public enum AttrOp { Get=0, Add=1, Set=2,Sub=3 } // 定义操作：读取、累加、赋值、减少
[System.Serializable]
/// <summary>
/// 玩家棋子存档数据
/// </summary>
public class Player
{
    [System.NonSerialized]
    private Dictionary<object, int[]> temporaryAttributeBonuses; // 仅运行时按来源持有，不进入存档或战前快照。

    /// <summary>设置五项基础属性的临时加值；来源重复设置时替换，调用方负责刷新对应棋子。</summary>
    internal void SetTemporaryAttributeBonuses(object source, int[] bonuses)
    {
        if (source == null || bonuses == null || bonuses.Length != 5) return;
        temporaryAttributeBonuses ??= new Dictionary<object, int[]>();
        temporaryAttributeBonuses[source] = (int[])bonuses.Clone();
    }

    /// <summary>移除指定来源的临时属性，保留其他来源及基础值；调用方负责刷新对应棋子。</summary>
    internal void RemoveTemporaryAttributeBonuses(object source) => temporaryAttributeBonuses?.Remove(source);

    private int TemporaryAttributeBonus(int index)
    {
        int bonus = 0;
        if (temporaryAttributeBonuses != null)
            foreach (var values in temporaryAttributeBonuses.Values) bonus += values[index];
        return bonus;
    }

    public SkillLoadoutState skills = new(); // 学习与配置结果随玩家存档保存。
    /// <summary>返回存档中配置的主动技能；旧存档首次读取时继承角色初始配置。</summary>
    public List<SkillPack> GetConfiguredSkills(PieceData data)
    {
        skills ??= new SkillLoadoutState();
        skills.Initialize(data);
        var configured = data?.skillLibrary != null ? skills.Resolve(data.skillLibrary) : data?.DefaultSkills ?? new List<SkillPack>();
        // 成年与少年绿共用存档，角色界面同样只在成年形态显示骇入。
        if (data?.pieceId != 102) configured.RemoveAll(skill => skill != null && skill.skillId == SkillPack.AdultGreenHackId);
        return configured;
    }
    public int pieceId;
    [ShowInInspector]private string name;
    [ShowInInspector]private int hp;
    [ShowInInspector]private int _hpmax;
    [ShowInInspector]private int staying;//耐力
    [ShowInInspector]private int stayingMax;//体力
    [ShowInInspector]private int yizhi;//意志
    [ShowInInspector]private int tactics;//作战
    [ShowInInspector]int Physique;//体能
    [ShowInInspector]private int Talk;//沟通
    [ShowInInspector]private int Recognition;//模式识别

    public int curHealth;// 当前血量
    public int curAmmo;// 当前弹药
    public int curMana;// 当前能量
    public int deadCount;// 死亡次数
    public string spriteName;

    /// <summary>战外队员槽与战斗共用角色存档，按剧情切换后的立绘区分成年棋子。</summary>
    public int GetPieceIdForSlot(int slot)
    {
        int id = slot + 1;
        return spriteName == $"PC0{id}01" ? id + 100 : id;
    }
    
    [ShowInInspector]private int skillPoints; // 当前可用点数
    [ShowInInspector]private int level;
    
    // 存储 ID：3个普通槽位，2个武器槽位
    public int[] normalSlots = new int[3]; 
    public int[] weaponSlots = new int[2];
    public int[] memeSlots = new int[MemeEquipment.SlotCount]; // 仅保存两个自由装配词条的编号。

    public int SkillPoints
    {
        get => skillPoints;
        set => skillPoints = value;
    }

    public int Level
    {
        get => level;
        set => level = value;
    }

    public int Exp
    {
        get => exp;
        set => exp = value;
    }

    [ShowInInspector][ReadOnly]private int exp;
    
    
    /// <summary>
    /// 统一属性访问器
    /// 0意志，1作战，2体能，3沟通，4模式识别
    /// </summary>
    /// <param name="index">属性编号</param>
    /// <param name="op">操作类型</param>
    /// <param name="val">操作数值 (仅在Add和Set模式下有效)</param>
    /// <returns>返回操作后的最终数值</returns>
    public int AccessAttribute(int index, AttrOp op, int val = 0) {
        if (op == AttrOp.Get && index >= 0 && index <= 4)
            return BaseAttribute(index) + ComponentEquipment.AttributeBonus(this, index) + TemporaryAttributeBonus(index);
        // 先获取目标属性的引用
        switch (index) {
            
            // 自动读取属性系列
            case 0: return Execute(ref yizhi, op, val);//意志
            case 1: return Execute(ref tactics, op, val);
            case 2: return Execute(ref Physique, op, val);
            case 3: return Execute(ref Talk, op, val);
            case 4: return Execute(ref Recognition, op, val);

            // 手动修改属性系列
            case 21: return Execute(ref skillPoints, op, val);
            case 22: return ExecuteExp(ref exp, op, val);
            case 23: return Execute(ref level, op, val);
            case 24: return Execute(ref curHealth, op, val);// 当前生命值
            case 25: return Execute(ref curMana, op, val);// 当前能量
            default: return 0;
        }
    }

    // 内部私有处理函数，进一步精简逻辑
    private int Execute(ref int field, AttrOp op, int val) {
        if (op == AttrOp.Add) field += val;
        else if (op == AttrOp.Set) field = val;
        else if (op == AttrOp.Sub) field -= val;
        return field; // Get 模式直接返回
    }
    private int ExecuteExp(ref int exp, AttrOp op, int val) {
        if(level >= 30) return exp; // 等级已满，经验不再增加
        // 经验值特殊处理：根据数据判定升级，并奖励技能点
        if (op == AttrOp.Add) {
            exp += val;
            int levelUpExp = GM.Ins.DM.levelUpConfig.GetRequiredExpForLevel(level + 1);
            if (exp >= levelUpExp)
            {
                exp = 0;// 升级后经验重置
                level++;
                skillPoints += GM.Ins.DM.levelUpConfig.GetReward(level);
            }
        } 
        else if (op == AttrOp.Set) exp = val;
        return exp;
     }
    
    /// <summary>
    /// 获取属性名称的快捷方法
    /// </summary>
    public string GetAttrName(int index)
    {
        return index switch
        {
            0 => "意志",
            1 => "作战",
            2 => "体能",
            3 => "沟通",
            4 => "模式识别",
            
            21 => "技能点",
            22 => "经验值",
            23 => "等级",
            _ => "未知" // 默认处理
        };
    }
    
    
    

    public void Equip(int id)
    {
        TryEquip(id);
    }

    public bool TryEquip(int id)
    {
        ComponentData data = GM.Ins.DM.componentConfig.GetData(id);
        if (data == null || (data.type != ComponentType.Normal && data.type != ComponentType.Weapon) ||
            !GM.Ins.PLAYERPROFILE.componentInventory.Contains(id) || IsEquipped(id)) return false;

        normalSlots ??= new int[3]; weaponSlots ??= new int[2];

        int[] targetSlots = (data.type == ComponentType.Normal) ? normalSlots : weaponSlots;

        for (int i = 0; i < targetSlots.Length; i++)
        {
            if (targetSlots[i] == 0) // 寻找空格子
            {
                targetSlots[i] = id;
                GM.Ins.PLAYERPROFILE.componentInventory.Remove(id); // 从背包移除
                ComponentEquipment.RefreshBattle(this);
                GM.Ins.AM.PlayAudio(AudioCueType.Equip);
                return true;
            }
        }
        return false;
    }

    public void Unequip(int id)
    {
        TryUnequip(id);
    }

    public bool IsEquipped(int id) => id > 0 &&
        ((normalSlots != null && System.Array.IndexOf(normalSlots, id) >= 0) ||
         (weaponSlots != null && System.Array.IndexOf(weaponSlots, id) >= 0));

    public bool TryUnequip(int id)
    {
        if (!IsEquipped(id)) return false;
        foreach (var slots in new[] { normalSlots, weaponSlots })
            if (slots != null)
                for (int i = 0; i < slots.Length; i++) if (slots[i] == id) slots[i] = 0;
        if (!GM.Ins.PLAYERPROFILE.componentInventory.Contains(id)) GM.Ins.PLAYERPROFILE.componentInventory.Add(id);
        ComponentEquipment.RefreshBattle(this);
        GM.Ins.AM.PlayAudio(AudioCueType.Cancel);
        return true;
    }

    private int BaseAttribute(int index) => index switch
    {
        0 => yizhi, 1 => tactics, 2 => Physique, 3 => Talk, 4 => Recognition, _ => 0
    };

    

    #region 属性
    
    public string NAME
    {
        get { return name; }
        set { name = value; }
    }
    public int HPMAX
    {
        get { return _hpmax; }
        set { _hpmax = value; }
    }


    public int HP
    {
        get { return hp; }
        set { hp = value; }
    }
    public int STAYING
    {
        get { return staying; }
        set { staying = value; }
    }
    public int STAYINGMAX
    {
        get { return stayingMax; }
        set { stayingMax = value; }
    }
    public int YIZHI
    {
        get { return yizhi; }
        set { yizhi = value; }
    }
    public int TACTICS
    {
        get { return tactics; }
        set { tactics = value; }
    }
    public int PHYSIQUE
    {
        get { return Physique; }
        set { Physique = value; }
    }
    public int TALK
    {
        get { return Talk; }
        set { Talk = value; }
    }

    public int RECOGNITION
    {
        get { return Recognition; }
        set { Recognition = value; }    
    }
    
    #endregion
}
