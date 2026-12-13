using System;
using UnityEngine;

namespace BattleDialogue
{
    /// <summary>
    /// 触发类型枚举
    /// </summary>
    public enum ETriggerType
    {
        BattleStart,     // 战斗开始
        BattleEnd,       // 战斗结束
        CharacterDeath,  // 关键角色死亡
        TurnNumStart,      // 第N回合开始
        Custom,           // 自定义/额外扩展调用
        BustReady,       // 聚能完成
    }

    /// <summary>
    /// 纯C#配置数据类（可在Inspector中序列化展现）
    /// </summary>
    [Serializable]
    public class DialogueTriggerData
    {
        [SerializeField] private ETriggerType triggerType;
        [SerializeField] private string characterId; // 仅在角色死亡时使用
        [SerializeField] private string logName;     // 对应的对话剧本名称
        
        public int turnNum; // 仅在回合开始时使用，表示第N回合
        [SerializeField] private SceneBattleDevice[] wakeDevices; // 本轮对白开始时同步唤醒的场景装置。

        /// <summary>唤醒本批预置装置，已初始化或被摧毁的装置不重复投放。</summary>
        public void WakeDevices()
        {
            if (wakeDevices == null) return;
            foreach (var device in wakeDevices)
            {
                // 预置装置初始化前生命值为零，不能用 isDead 判断是否已经投放。
                if (device == null || device.IsInitialized) continue;
                device.gameObject.SetActive(true);
                device.InitializeDevice();
            }
        }

        public ETriggerType TriggerType => triggerType;
        public string CharacterId => characterId;
        public string LogName => logName;
    }
}
