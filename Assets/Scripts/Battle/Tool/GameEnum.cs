using System;
using Sirenix.OdinInspector;

/// <summary>
/// 伤害类别
/// </summary>
public enum DamageType
{
    [LabelText("动能")]
    Melee = 1,// 近战
    [LabelText("热能")]Ranged = 2,// 远程
    [LabelText("火种")]Electric = 3,// 电子
}
// 编写静态扩展类
public static partial class EnumExtensions
{
    public static string ToChinese(this DamageType type)
    {
        switch (type)
        {
            case DamageType.Melee: return "动能";
            case DamageType.Ranged:     return "热能";
            case DamageType.Electric:      return "火种";
            default:                  return type.ToString();
        }
    }
    // 辅助方法：将枚举转换为更易读的中文（可根据你的项目实际枚举修改）
    public static string ToChinese(this SkillTarget target)
    {
        switch (target)
        {
            case SkillTarget.Self: return "自身";
            case SkillTarget.Enemy: return "敌方";
            case SkillTarget.Ally: return "友方";
            case SkillTarget.All: return "所有";
            case SkillTarget.Area: return "区域";
            case SkillTarget.EnemyAll: return "敌方全体";
            default: return target.ToString();
        }
    }
    // buff类型转换
    public static string ToChinese(this BuffType type)
    {
        switch (type)
        {
            case BuffType.Charge: return "充能";
            case BuffType.AutoHeal: return "自动治疗";
            case BuffType.Shield: return "防护";
            case BuffType.Conceal: return "隐蔽";
            case BuffType.Disrupt: return "干扰";
            case BuffType.Overload: return "过载";
            case BuffType.Bind: return "束缚";
            case BuffType.Burn: return "燃烧";
            case BuffType.Frail: return "脆弱";
            case BuffType.CognitiveProtection: return "认知防护";
            case BuffType.SlowingField: return "阻速场";
            case BuffType.OffensiveCognitiveProtection: return "进攻性认知防护";
            case BuffType.SpontaneousMemeticAttack: return "自发模因攻击";
            case BuffType.MemeticRetaliation: return "认知反噬";
            case BuffType.Stun: return "眩晕";
            case BuffType.ElectronicInterference: return "电子干扰";
            case BuffType.MoveSlow: return "减速";
            default: return type.ToString();
        }
    }

    public static string ToChinese(this ItemTag tag)
    { 
        // 转换为中文
        switch (tag)
        {
            case ItemTag.All:
                return "全部";
                break;
            case ItemTag.Consumables:return "消耗品";
                break;
            case ItemTag.Plugins:
                return "插件";
                break;
            case ItemTag.Materials:
                return "材料";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(tag), tag, null);
        }
    }
    public static string ToChinese(this UseType type)
    {
        switch (type)
        {
            case UseType.InBattle:
                return "战斗中使用";
                break;
            case UseType.OutOfBattle:
                return "战斗外使用";
                break;
            case UseType.WhenEnergyNotFull:
                return "能量未满时使用";
                break;
            case UseType.WhenHpNotFull:
                return "血量未满时使用";
                break;
            case UseType.WhenStaminaNotFull: return "行动力未满时使用";
                break;
            case UseType.ActiveInBattle:
                return "战斗中主动使用";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, null);
        }
    }
}

/// <summary>
/// 棋子行动类型
/// </summary>
[Newtonsoft.Json.JsonConverter(typeof(ActionTypeJsonConverter))]
public enum ActionType
{
    [LabelText("移动"), System.Runtime.Serialization.EnumMember(Value = "移动")] Move = 1,
    [LabelText("近战攻击"), System.Runtime.Serialization.EnumMember(Value = "近战攻击")] MeleeAttack = 2,
    [LabelText("远程攻击"), System.Runtime.Serialization.EnumMember(Value = "远程攻击")] RangedAttack = 3,
    [LabelText("重新装填"), System.Runtime.Serialization.EnumMember(Value = "重新装填")] Reload = 4,
    [LabelText("扫描"), System.Runtime.Serialization.EnumMember(Value = "扫描")] Scan = 6,
    [LabelText("解除束缚"), System.Runtime.Serialization.EnumMember(Value = "解除束缚")] ReleaseBind = 7,
    [LabelText("攀爬"), System.Runtime.Serialization.EnumMember(Value = "攀爬")] Climb = 8,
    [LabelText("技能"), System.Runtime.Serialization.EnumMember(Value = "技能")] Skill = 10,
    [LabelText("道具"), System.Runtime.Serialization.EnumMember(Value = "道具")] Item = 11,
    [LabelText("交互"), System.Runtime.Serialization.EnumMember(Value = "交互")] Interact = 12,
    [LabelText("轨道轰炸"), System.Runtime.Serialization.EnumMember(Value = "轨道轰炸")] OrbitalStrike = 13,
    [LabelText("对话"), System.Runtime.Serialization.EnumMember(Value = "对话")] Talk = 14,
    [LabelText("警戒指令"), System.Runtime.Serialization.EnumMember(Value = "警戒指令")] GuardOrder = 15,
    [LabelText("待机"), System.Runtime.Serialization.EnumMember(Value = "待机")] Wait = 20,
    [LabelText("使用道具"), System.Runtime.Serialization.EnumMember(Value = "使用道具")] UseItem = 30,
}

// 棋子属性种类
public enum PieceElementType
{
    None = 0,
    // 机械
    Mechanical = 1,
    // 生物
    Biological = 2,
}

public enum BuffType
{
    [LabelText("充能")]// 充能
    Charge = 1,
    [LabelText("自动治疗")]// 自动治疗
    AutoHeal = 2,
    [LabelText("防护")]// 防护
    Shield = 3,
    [LabelText("隐蔽")]// 隐蔽
    Conceal = 4,
    [LabelText("认知防护")] CognitiveProtection = 5,
    [LabelText("阻速场")] SlowingField = 6,
    [LabelText("进攻性认知防护")] OffensiveCognitiveProtection = 7,
    
    // 100以后为Debuff
    [LabelText("干扰")]// 干扰
    Disrupt = 101,
    [LabelText("过载")]// 过载
    Overload = 102,
    [LabelText("束缚")]// 束缚
    Bind = 103,
    [LabelText("燃烧")]
    Burn = 104,
    [LabelText("脆弱")]
    Frail = 105,
    [LabelText("自发模因攻击")] SpontaneousMemeticAttack = 106,
    [LabelText("认知反噬")] MemeticRetaliation = 107,
    [LabelText("眩晕")] Stun = 108,
    [LabelText("电子干扰")] ElectronicInterference = 109,
    [LabelText("减速")] MoveSlow = 110,
}

/// <summary>
/// buff加成属性类型
/// </summary>
public enum BuffAttrType
{
    None = 0,
    // 闪避率
    EvasionRate = 1,
    // 命中率
    HitRate = 2,
    // 伤害减免
    DamageReduction = 3,
    // 伤害增加
    DamageIncrease = 4,
    // 移动范围百分比
    MoveRangePercent = 5,
    // 动能护甲剩余倍率，100 为完整护甲，70 为剩余 70%
    MeleeArmorPercent = 6,
    SingleTargetHitRate = 7,
}

public enum BattleItemType
{
    HealKit = 1,// 治疗包
    // 能量包
    EnergyPack = 2,
}

public enum EnemyAIType
{
    // 远离目标
    [LabelText("射击型")]
    Shoot = 2,
    [LabelText("技能型")]
    SkillUser = 3,
    [LabelText("混合型")]
    Combine = 5,// 根据当前距离选择近战还是远程，但优先近战
    [LabelText("特殊型")]
    Special = 6,// 特殊行为由关卡设计决定
    [LabelText("1·就近追击（范围内优先弱血量）")] NearestAdaptive = 10,
    [LabelText("2·低防射击（半射程规避）")] WeakestDefenseShooter = 11,
    [LabelText("3·伤害仇敌（群体优先范围攻击）")] DamageHunterAOE = 12,
    [LabelText("4·伤害仇敌（远程技能概率）")] DamageHunterRangedSkill = 13,
    [LabelText("5·伤害仇敌（近战技能概率）")] DamageHunterMeleeSkill = 14,
    [LabelText("6·伤害仇敌（仅近战）")] DamageHunterMeleeOnly = 15,
    [LabelText("7·弱者追击（仅近战）")] FragileMeleeOnly = 16,
    [LabelText("8·回复支援优先")] HealingSupport = 17,
    [LabelText("9·残血攻击后撤离")] WoundedRetreat = 18,
}

public enum EnemySkillRole
{
    [LabelText("群体护盾")] RangeBarrier = 4,
    [LabelText("自动识别")] Auto = 0,
    [LabelText("远程攻击技能")] RangedAttack = 1,
    [LabelText("近战攻击技能")] MeleeAttack = 2,
    [LabelText("回复技能")] Healing = 3
}

public enum EnemyHealthPriority
{
    [LabelText("当前生命值较低")] CurrentHealth = 0,
    [LabelText("最大生命值较低")] MaximumHealth = 1
}

public enum EnemyFragilePriority
{
    [LabelText("最大生命值最低")] MaximumHealth = 0,
    [LabelText("防御力最低")] Defense = 1
}

#region 技能枚举

public enum SkillTarget
{
    Enemy = 1,// 单体敌人
    Ally = 2,// 单体友军
    Self = 3,// 自身
    EnemyAll = 4,// 全体敌人
    Area = 5,// 区域
    All = 6,// 全体单位
    FarthestEnemy = 7,// 最远敌人
    AllyBody = 8,// 友军尸体
}


public enum RangeType
{
    [LabelText("圆形")]
    Circle = 1,// 圆形
    
    [LabelText("扇形")]// 扇形
    Fan = 2,
    [LabelText("手雷")]// 手雷
    Grenade = 3,
    
    [LabelText("爆炸")]
    Nova = 4,// 爆炸
    
    [LabelText("弧线")]
    // 弧线
    Arc = 5,
}

public enum SkillEffect
{
    RangeBarrier = 5,
    HealArea = 1,// 区域治疗
    Blink = 2,// 瞬移
    SpaceBomb = 3,// 轨道轰炸
    Summon = 4,// 召唤
}

public enum Daytime
{
    上午 = 0 ,
    黄昏 = 1,
    夜晚 = 2,
    轰炸 = 3,
}


/// <summary>
/// 单位属性类型枚举
/// </summary>
public enum UnitAttrType
{
    [LabelText("无")]
    None = 0,

    [LabelText("当前生命")]
    CurHealth = 1,
    
    [LabelText("最大生命")]
    MaxHealth = 2,
    
    [LabelText("当前能量")]
    CurMana = 3,
    
    [LabelText("最大能量")]
    MaxMana = 4,
    
    [LabelText("当前行动点")]
    CurMovePoint = 5,
    
    [LabelText("最大行动点")]
    MaxMovePoint = 6,
    
    [LabelText("移动范围")]
    MoveRange = 7,
    
    [LabelText("嘲讽值")]
    TauntValue = 8,
    
    [LabelText("当前弹药")]
    CurAmmo = 9,
    
    [LabelText("最大弹药")]
    MaxAmmo = 10,
    
    [LabelText("暴击率")]
    CritRate = 11,
    
    [LabelText("暴击伤害")]
    CritDamageRate = 12,
    
    [LabelText("攻击力")]
    ATK = 13,
        
    [LabelText("对抗")] 
    CON = 14,
}

/// <summary>
/// 被动能力
/// </summary>
public enum PassiveType
{
    [LabelText("无")] // 原生 Unity 支持的显示名称
    // [LabelText("无")] // Odin 支持的标签
    None = 0,

    [LabelText("鞭挞")]
    Lash = 1,

    [LabelText("长远利益")]
    LongTermInterests = 2,
    
    [LabelText("内爆")]
    Implosion = 3,
    [LabelText("蛛丝")] SpiderSilk = 4,
}

public enum PassiveTriggerType
{
    OnMeleeAttack = 1,// 攻击时触发
    OnRangedAttack = 2,// 远程攻击时触发
    OnDamaged = 3,// 受伤时触发
    OnSkillUse = 4,// 使用技能时触发
}



#endregion

