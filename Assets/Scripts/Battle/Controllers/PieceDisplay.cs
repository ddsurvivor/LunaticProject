using System;using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Sirenix.OdinInspector;
using Sirenix.Serialization;
using UnityEngine;
using UnityEngine.Events;
using System.Linq;

public class PieceDisplay : SerializedMonoBehaviour
{
    
    // 棋子图片控制脚本，有一个SpriteRenderer用于显示棋子图片
    public SpriteRenderer pieceSpriteRenderer;
    [LabelText("头顶 UI 锚点")] public Transform overheadAnchor; // 随棋子预制体保存，按不同身高手动调整。
    // 所有美术资源现已全部统一为 List<Sprite> 序列帧
    public List<Sprite> idleSprite;
    public List<Sprite> moveSprite;
    public List<Sprite> meleeSprites;
    public List<Sprite> rangeSprites;
    public List<Sprite> dodgeSprite;
    public List<Sprite> hitSprite;
    public List<Sprite> deathSprites;
    [OdinSerialize]
    public List<List<Sprite>> skillSpriteList = new();
    [LabelText("技能持续待机")] public List<Sprite> skillIdleSprites = new();
    [LabelText("技能结束 / 散热")] public List<Sprite> skillOverSprites = new();
    [LabelText("装置范围 / 常态")] public List<Sprite> deviceAuraSprites = new();
    [LabelText("装置范围 / 模因")] public List<Sprite> deviceMemeAuraSprites = new();
    [LabelText("出手时机覆盖")] public List<ActionReleaseTiming> releaseTimings = new();

    // 每次播放独立持有进度和回调，旧播放不能完成新动作。
    public sealed class Playback
    {
        public bool IsDone { get; internal set; }
        public bool IsCancelled { get; internal set; }
        public bool HasReleased { get; internal set; }
        internal List<Sprite> Frames;
        internal float Elapsed, FrameDuration, Duration, ReleaseTime;
        internal PieceAnimationTimeline Timeline;
        internal bool Loop, ReturnToIdle;
        internal UnityAction Release, Finish;
    }

    public const float FramesPerSecond = 12f; // 兼容旧调用的技能默认帧率，实际播放读取全局配置。
    public const float FrameDuration = 1f / FramesPerSecond;
    private List<Sprite> idleOverride; // 仅当前实例，动作结束后按装置状态回待机。
    private Playback playback;
    private PieceDisplayState state;
    private Vector3 dodgeOrigin; // 闪避位移前的位置，结束或中断时必须恢复。
    private bool dodgeOffset;
    private int dodgeStartFrame; // 避免发起闪避当帧再次消耗整帧时间。
    private float dodgeDistance; // 仅移动显示层，按图宽限制闪身幅度。
    private bool sustainedSkill; // 持续技能只替换待机，不抢占施放、移动或受击。
    private bool pendingSkillEnd; // 同次破盾的溢出伤害可先触发受击，之后仍需散热。
    private bool pendingReaction;
    private PieceDisplayState pendingReactionState;
    private bool pendingReactionReturns;
    private bool capturedOpacity;
    private float initialOpacity; // 首次初始化时的预制体透明度，复用时保留原有美术配置。
    public bool BurstFrozen { get; private set; }
    internal bool WorldPaused { get; set; } // 只暂停时钟，退出时保留当前帧内进度。
    public bool IsPlayingOneShot => !WorldPaused && !BurstFrozen && playback != null && !playback.Loop && !playback.IsDone;
    private bool IsAction => state == PieceDisplayState.Attack || state == PieceDisplayState.Shoot || state == PieceDisplayState.Skill;

    /// <summary>棋子初始化时停止上一生命的动画及淡出，恢复首次初始化的精灵透明度。</summary>
    public void ResetForReuse()
    {
        sustainedSkill = pendingSkillEnd = false;
        idleOverride = null;
        StopAnimation();
        if (pieceSpriteRenderer == null) return;
        var color = pieceSpriteRenderer.color;
        if (!capturedOpacity) { initialOpacity = color.a; capturedOpacity = true; }
        // 旧死亡淡出必须先取消，避免重新初始化后仍回写透明度或停用棋子。
        pieceSpriteRenderer.DOKill();
        color.a = initialOpacity;
        pieceSpriteRenderer.color = color;
    }

    /// <summary>由持续技能的实际生效、结束和离场驱动。待机循环不占行动锁，正常结束才播放收尾。</summary>
    internal void SetSustainedSkill(bool active, bool playEnd = false)
    {
        sustainedSkill = active && skillIdleSprites?.Any(frame => frame != null) == true;
        pendingSkillEnd = !active && playEnd && skillOverSprites?.Any(frame => frame != null) == true;
        if (!isActiveAndEnabled || BurstFrozen || WorldPaused || IsPlayingOneShot) return;
        if (pendingSkillEnd || state == PieceDisplayState.Idle || state == PieceDisplayState.SkillIdle)
            ChangeDisplayState(PieceDisplayState.Idle);
    }

    /// <summary>
    /// 保留旧调用签名和序列帧数据。一次性动画的正 duration 仅表示播完回待机，
    /// 不再启动另一个计时器截断动画；循环动画仍可按 duration 结束。
    /// </summary>
    public void ChangeDisplayState(PieceDisplayState next, bool back = false, float duration = -1f,
        UnityAction finish = null, int index = 0)
    {
        if (BurstFrozen || WorldPaused && (playback != null || next != PieceDisplayState.Idle)) return;
        if (IsPlayingOneShot)
        {
            // 移动/选择结束的 Idle 请求不得剪掉攻击、受击或死亡动画。
            if (next == PieceDisplayState.Idle || next == PieceDisplayState.Move) return;
            if ((next == PieceDisplayState.Hit || next == PieceDisplayState.Dodge) && IsAction)
            {
                pendingReaction = true;
                pendingReactionState = next;
                pendingReactionReturns = back || duration > 0f;
                return;
            }
            // 同一帧的多种伤害包只启动一次受击，不反复从第一帧播放。
            if ((next == PieceDisplayState.Hit || next == PieceDisplayState.Dodge) && state == next) return;
        }
        if (next == PieceDisplayState.Idle)
        {
            if (pendingSkillEnd) { next = PieceDisplayState.SkillOver; back = true; }
            else if (sustainedSkill) next = PieceDisplayState.SkillIdle;
        }
        StartPlayback(next, GetFrames(next, index), back || duration > 0f, finish, null, duration, GetTimeline(next, index));
    }

    /// <summary>使用角色技能覆盖或动画默认出手点；未配置时保留序列中点，每次播放快照计时。</summary>
    public Playback PlayAction(PieceDisplayState next, UnityAction release, int index = 0, string skillId = null)
    {
        var current = StartPlayback(next, GetFrames(next, index), true, null, release, -1f, GetTimeline(next, index, skillId));
        current.ReleaseTime = GetReleaseTime(next, index, skillId);
        return current;
    }

    /// <summary>获取正式动作序列，供战斗与编辑器预览共用；返回列表只供读取。</summary>
    public List<Sprite> GetFrames(PieceDisplayState next, int index = 0)
    {
        switch (next)
        {
            case PieceDisplayState.Idle: return idleOverride ?? idleSprite;
            case PieceDisplayState.Move: return moveSprite;
            case PieceDisplayState.Attack: return meleeSprites;
            case PieceDisplayState.Shoot: return rangeSprites;
            case PieceDisplayState.Dodge:
                if (dodgeSprite != null && dodgeSprite.Any(sprite => sprite != null)) return dodgeSprite;
                // 缺图时只借用一张有效待机帧，避免整个待机循环占用受击等待时间。
                var idle = GetFrames(PieceDisplayState.Idle)?.FirstOrDefault(sprite => sprite != null);
                if (idle == null && pieceSpriteRenderer != null) idle = pieceSpriteRenderer.sprite;
                return idle == null ? null : new List<Sprite>(1) { idle };
            case PieceDisplayState.Hit: return hitSprite;
            case PieceDisplayState.Death: return deathSprites;
            case PieceDisplayState.SkillIdle: return skillIdleSprites;
            case PieceDisplayState.SkillOver: return skillOverSprites;
            case PieceDisplayState.Skill:
                return skillSpriteList != null && index >= 0 && index < skillSpriteList.Count
                    ? skillSpriteList[index] : null;
            default: return null;
        }
    }

    /// <summary>按角色技能覆盖、角色动画默认、中点的优先级解析出手秒数。</summary>
    public float GetReleaseTime(PieceDisplayState next, int index = 0, string skillId = null)
    {
        var timeline = GetTimeline(next, index, skillId);
        var timing = FindReleaseTiming(next, index, skillId);
        if (timing == null && !string.IsNullOrEmpty(skillId)) timing = FindReleaseTiming(next, index, null);
        return timing == null ? timeline.GetFrameStart(timeline.Count / 2) : timing.GetSeconds(timeline);
    }

    /// <summary>快照每张图的停留时长。空项使用全局帧率，单帧闪避另设默认时长下限。</summary>
    public PieceAnimationTimeline GetTimeline(PieceDisplayState next, int index = 0, string skillId = null)
    {
        var timing = FindReleaseTiming(next, index, skillId);
        if (timing?.frameDurations == null || timing.frameDurations.Count == 0)
            timing = FindReleaseTiming(next, index, null);
        return new PieceAnimationTimeline(GetFrames(next, index)?.Count ?? 0, timing?.frameDurations, next);
    }

    /// <summary>读取指定作用域的配置，不自动回退；空技能 ID 表示该动画的默认配置。</summary>
    public ActionReleaseTiming FindReleaseTiming(PieceDisplayState next, int index, string skillId)
    {
        return releaseTimings?.Find(t => t != null && t.action == next &&
            (next != PieceDisplayState.Skill || t.animationIndex == index) &&
            string.Equals(t.skillId ?? "", skillId ?? "", StringComparison.Ordinal));
    }

    private Playback StartPlayback(PieceDisplayState next, List<Sprite> frames, bool back,
        UnityAction finish, UnityAction release, float duration, PieceAnimationTimeline timeline = null)
    {
        StopAnimation();
        if (next == PieceDisplayState.Death) sustainedSkill = pendingSkillEnd = false;
        state = next;
        playback = new Playback
        {
            Frames = frames, FrameDuration = BattleAnimationSettings.FrameDuration(next),
            Timeline = timeline ?? new PieceAnimationTimeline(frames?.Count ?? 0, null, next),
            Loop = next == PieceDisplayState.Idle || next == PieceDisplayState.Move || next == PieceDisplayState.SkillIdle,
            ReturnToIdle = back, Finish = finish, Release = release, Duration = duration
        };
        if (pieceSpriteRenderer != null && frames != null && frames.Count > 0 && frames[0] != null)
            pieceSpriteRenderer.sprite = frames[0];
        if (next == PieceDisplayState.Dodge && pieceSpriteRenderer != null)
        {
            dodgeStartFrame = Time.frameCount;
            var visual = pieceSpriteRenderer.transform;
            dodgeOrigin = visual.localPosition;
            float width = pieceSpriteRenderer.sprite != null ? pieceSpriteRenderer.sprite.bounds.size.x : 0f;
            dodgeDistance = Mathf.Clamp(width * Mathf.Abs(visual.localScale.x) * 0.08f, 0.3f, 0.8f);
            dodgeOffset = true;
        }
        return playback;
    }

    /// <summary>单独切换待机时保留当前动作。指定过渡序列时立即接管播放，结束后进入新待机。</summary>
    internal void SetStateIdle(List<Sprite> frames, List<Sprite> transition = null)
    {
        idleOverride = frames?.Count > 0 ? frames : null;
        if (BurstFrozen || WorldPaused || state == PieceDisplayState.Death) return;
        if (transition?.Count > 0)
            StartPlayback(PieceDisplayState.Skill, transition, true, null, null, -1f);
        else if (state == PieceDisplayState.Idle && playback?.Frames != GetFrames(PieceDisplayState.Idle))
            ChangeDisplayState(PieceDisplayState.Idle);
    }

    private void Update()
    {
        // 新启用或新生成的棋子在第一次推进前补登记。
        if (!WorldPaused && BattleScene.Ins?.BM?.BurstWorldPaused == true)
            BattleScene.Ins.BM.PausePieceDisplay(this);
        float delta = Time.deltaTime;
        if (dodgeOffset)
        {
            if (Time.frameCount == dodgeStartFrame) return;
            // 倍速下仍给默认单帧闪避留出可见时间，暂停和显式逐帧配置照旧。
            if (playback.Timeline.UsesDefaultDodgeHold)
                delta = Mathf.Min(delta, Time.unscaledDeltaTime * 1.5f);
        }
        AdvancePlayback(delta);
    }

    /// <summary>推进正式动画时钟；编辑器仅对未绑定战斗回调的独立预览对象调用。</summary>
    public void AdvancePlayback(float deltaTime)
    {
        if (BurstFrozen || WorldPaused) return;
        // 聚能暂停时可能换边，解冻前保持原画面。
        if (state == PieceDisplayState.Idle && playback != null && playback.Frames != GetFrames(state))
            ChangeDisplayState(state);
        var current = playback;
        if (current == null || current.IsDone || deltaTime <= 0f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime)) return;
        current.Elapsed += deltaTime;
        int count = pieceSpriteRenderer != null && current.Frames != null ? current.Frames.Count : 0;
        int frame = current.Timeline.GetFrame(current.Elapsed, current.Loop);
        if (dodgeOffset)
        {
            // 单张或缺失闪避素材时也用横移表达闪身，且不改变棋子的碰撞与导航位置。
            float progress = Math.Min(1f, current.Elapsed / Math.Max(current.FrameDuration, current.Timeline.Duration));
            float direction = pieceSpriteRenderer.transform.localScale.x < 0 ? 1f : -1f;
            pieceSpriteRenderer.transform.localPosition = dodgeOrigin + Vector3.right *
                ((float)Math.Sin(progress * Math.PI) * dodgeDistance * direction);
        }
        if (count > 0)
        {
            var sprite = current.Frames[current.Loop ? frame % count : Mathf.Min(frame, count - 1)];
            if (sprite != null) pieceSpriteRenderer.sprite = sprite;
        }

        // 即使低帧率跳过出手帧，仍只发送一次出手事件。空动画在下一次有效更新正常出手。
        if (!current.HasReleased && (count == 0 || current.Elapsed >= current.ReleaseTime))
        {
            current.HasReleased = true;
            current.Release?.Invoke();
            if (playback != current) return;
        }
        bool finished = count == 0 || (!current.Loop && current.Elapsed >= current.Timeline.Duration) ||
            (current.Loop && current.Duration > 0f && current.Elapsed >= current.Duration);
        if (!finished) return;
        current.IsDone = true;
        if (state == PieceDisplayState.SkillOver) pendingSkillEnd = false;
        RestoreDodgePosition();
        playback = null;
        bool reaction = pendingReaction;
        bool reactionReturns = pendingReactionReturns;
        pendingReaction = false;
        if (reaction) ChangeDisplayState(pendingReactionState, reactionReturns);
        else if (current.ReturnToIdle) ChangeDisplayState(PieceDisplayState.Idle);
        // 先提交完成状态，再执行外部回调，允许回调安全地开启另一段动画。
        current.Finish?.Invoke();
    }

    public void Dead() => pieceSpriteRenderer.DOFade(0f, 0.5f);

    public void PlayFrame(List<Sprite> sprites, UnityAction finish = null)
    {
        StartPlayback(PieceDisplayState.Skill, sprites, false, finish, null, -1f);
    }

    public void FaceRight(bool faceRight)
    {
        Vector3 scale = pieceSpriteRenderer.transform.localScale;
        scale.x = Mathf.Abs(scale.x) * (faceRight ? 1 : -1);
        pieceSpriteRenderer.transform.localScale = scale;
    }

    /// <summary>冻结受击/死亡首帧，不占用一次性播放锁；逻辑回调由聚能队列持有。</summary>
    public void FreezeBurstFirstFrame(PieceDisplayState next)
    {
        if (BurstFrozen && state == PieceDisplayState.Death && next != PieceDisplayState.Death) return;
        StartPlayback(next, GetFrames(next, 0), next != PieceDisplayState.Death, null, null, -1, GetTimeline(next));
        BurstFrozen = true;
    }

    /// <summary>清理取消的聚能首帧，避免对象池复用后继续冻结。</summary>
    public void CancelBurstFreeze()
    {
        if (!BurstFrozen) return;
        StopAnimation();
        ChangeDisplayState(PieceDisplayState.Idle);
    }

    public void StopAnimation()
    {
        BurstFrozen = false;
        RestoreDodgePosition();
        if (playback != null && !playback.IsDone)
        {
            playback.IsCancelled = true;
            playback.IsDone = true;
        }
        playback = null;
        pendingReaction = false;
    }

    private void RestoreDodgePosition()
    {
        if (dodgeOffset && pieceSpriteRenderer != null)
            pieceSpriteRenderer.transform.localPosition = dodgeOrigin;
        dodgeOffset = false;
    }

    private void OnDisable()
    {
        WorldPaused = false;
        sustainedSkill = pendingSkillEnd = false;
        StopAnimation();
    }


}

public enum ActionReleaseMode { Frame, Seconds }

[Serializable]
public class ActionReleaseTiming
{
    public PieceDisplayState action = PieceDisplayState.Skill;
    public int animationIndex;
    public string skillId; // 空值是动画默认，否则仅覆盖这个角色的指定技能。
    public ActionReleaseMode mode;
    public int frame = 1; // 从1开始，选定帧开始时出手。
    public float seconds;
    public List<float> frameDurations = new(); // 各帧秒数，空列表或非正数使用动作默认时长。

    /// <summary>将配置换算为秒；旧配置越界时限于末帧开始，空序列立即出手。</summary>
    public float GetSeconds(int frameCount)
    {
        return GetSeconds(new PieceAnimationTimeline(frameCount, null, action));
    }

    /// <summary>帧模式累加前面各图时长；旧秒模式保留绝对秒数，不随停留时长重映射。</summary>
    public float GetSeconds(PieceAnimationTimeline timeline)
    {
        float maximum = timeline.GetFrameStart(timeline.Count - 1);
        if (mode == ActionReleaseMode.Frame)
            return timeline.GetFrameStart(frame - 1);
        return float.IsNaN(seconds) || float.IsInfinity(seconds) ? 0f : Mathf.Clamp(seconds, 0f, maximum);
    }
}

public sealed class PieceAnimationTimeline
{
    private readonly float[] ends; // 每次播放持有独立累计时间，修改配置不影响在途动作。
    internal bool UsesDefaultDodgeHold { get; } // 仅默认单帧闪避限制快进速度。
    public int Count => ends.Length;
    public float Duration => Count == 0 ? 0f : ends[Count - 1];

    public PieceAnimationTimeline(int count, IList<float> durations = null, PieceDisplayState action = PieceDisplayState.Skill)
    {
        ends = new float[Math.Max(0, count)];
        for (int i = 0; i < ends.Length; i++)
        {
            float duration = durations != null && i < durations.Count ? durations[i] : 0f;
            if (duration <= 0f || float.IsNaN(duration) || float.IsInfinity(duration))
            {
                duration = BattleAnimationSettings.FrameDuration(action);
                if (action == PieceDisplayState.Dodge && count == 1)
                {
                    UsesDefaultDodgeHold = true;
                    duration = Mathf.Max(duration, 0.32f);
                }
            }
            ends[i] = (i == 0 ? 0f : ends[i - 1]) + duration;
        }
    }

    /// <summary>返回从0开始的图片开始秒数，越界限定到首末帧；空序列返回0。</summary>
    public float GetFrameStart(int index) => Count == 0 || index <= 0 ? 0f : ends[Math.Min(index, Count - 1) - 1];

    /// <summary>正式播放与编辑器共用的累计时间取帧，末图会保持至其停留时间结束。</summary>
    public int GetFrame(float seconds, bool loop = false)
    {
        if (Count == 0) return 0;
        if (loop && Duration > 0f) seconds %= Duration;
        for (int i = 0; i < Count; i++) if (seconds < ends[i]) return i;
        return Count - 1;
    }
}

public enum PieceDisplayState
{
    Idle,
    Move,
    Attack,
    Shoot,
    Dodge,
    Hit,
    Death,
    TrueDeath,
    Skill,
    SkillIdle,
    SkillOver
}
