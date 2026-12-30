
    using UnityEngine;

    public class DiceCheckManager: MonoBehaviour
    {
        public CheckDicePanel checkDicePanel;
        private const int TrainingGreenThreshold = 10; // 3D6 至少掷出 10 的概率是 135/216，约 62.5%。

        /// <summary>只有正在滚动或停留展示结果的面板才阻塞战斗结算。</summary>
        public bool IsPresenting => checkDicePanel != null && checkDicePanel.IsPresenting;

        /// <summary>对抗与模式识别共用 3D6。接管不触发模式识别被动，也不回改已经结算的伤害。</summary>
        internal static int Roll3D6(out int[] dice)
        {
            dice = new[] { BattleRandom.Range(1, 7), BattleRandom.Range(1, 7), BattleRandom.Range(1, 7) };
            return dice[0] + dice[1] + dice[2];
        }

        /// <summary>模式识别只掷一次 3D6。训练中绿的成功门槛封顶，必暴仍取目标原始对抗值。</summary>
        public CheckResult ModeRecognitionCheck(PieceController attacker, PieceController defender, bool showPresentation = true)
        {
            var battle = BattleScene.Ins.BM;
            int counterAttr = defender.unitAttrCenter.CON;
            bool trainingGreen = attacker.isPlayerPiece && (attacker.pieceID == 2 || attacker.pieceID == 102) &&
                (battle.Training != null && battle.Training.isActiveAndEnabled ||
                 battle.AppleTraining != null && battle.AppleTraining.isActiveAndEnabled);
            int threshold = trainingGreen ? Mathf.Min(counterAttr, TrainingGreenThreshold) : counterAttr;

            int diceSum = Roll3D6(out var diceResult);
            bool isSuccess = diceSum >= threshold;

            // 骰面、成功事件与伤害分支共用同一次判定，关闭演出也不改变结果。
            if (showPresentation && checkDicePanel != null)
                checkDicePanel.ShowResult(diceResult.Length, diceResult, isSuccess);
            if (!isSuccess) return CheckResult.DamageReduced;

            battle.characterSkillManager.NotifyPatternRecognitionPassed(attacker.gameObject);
            return diceSum >= 1.5f * counterAttr ? CheckResult.MustCrit : CheckResult.DamageIncreased;
        }
    }
    public enum CheckResult
    {
        None,            // 无效果
        DamageReduced,   // 伤害减少
        DamageIncreased, // 伤害增加
        MustCrit         // 必定暴击
    }
