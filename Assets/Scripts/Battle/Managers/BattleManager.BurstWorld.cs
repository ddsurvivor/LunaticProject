using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using DG.Tweening;

public partial class BattleManager
{
    private sealed class ExplosiveBody
    {
        internal Transform Transform;
        internal Vector3 Position, Velocity, AngularVelocity;
        internal Quaternion Rotation;
        internal Rigidbody Body;
        internal bool Kinematic, AgentStopped, AgentCaptured;
        internal NavMeshAgent Agent;
        internal PieceController Piece;
        internal int Life;
        internal bool IsCurrent => Transform != null && (ReferenceEquals(Piece, null) || Piece != null && Piece.BattleLifeVersion == Life);
    }
    private readonly Dictionary<Transform, ExplosiveBody> explosiveBodies = new(); // 爆炸物的物理与导航快照。

    private void FreezeExplosiveBodies()
    {
        foreach (var target in EnemyExplosiveTargets.Active)
            if (target.Piece != null && !IsBurstActor(target.Piece)) FreezeExplosiveBody(target.Piece.transform);
        foreach (var summon in FindObjectsOfType<SelfExploreSummonPiece>())
            if (!IsBurstActor(summon.GetComponent<PieceController>())) FreezeExplosiveBody(summon.transform);
    }

    private void FreezeExplosiveBody(Transform root)
    {
        if (root == null || root.gameObject.scene != gameObject.scene || explosiveBodies.ContainsKey(root)) return;
        var state = new ExplosiveBody { Transform = root, Position = root.position, Rotation = root.rotation,
            Body = root.GetComponent<Rigidbody>(), Agent = root.GetComponent<NavMeshAgent>(),
            Piece = root.GetComponent<PieceController>() };
        state.Life = state.Piece != null ? state.Piece.BattleLifeVersion : 0;
        if (state.Body != null)
        {
            state.Kinematic = state.Body.isKinematic;
            state.Velocity = state.Body.velocity;
            state.AngularVelocity = state.Body.angularVelocity;
            state.Body.isKinematic = true;
        }
        if (state.Agent != null && state.Agent.enabled && state.Agent.isOnNavMesh)
        { state.AgentCaptured = true; state.AgentStopped = state.Agent.isStopped; state.Agent.isStopped = true; }
        explosiveBodies.Add(root, state);
    }

    /// <summary>爆炸物停用或棋子重建前归还物理快照，下一次启用按新位置登记。</summary>
    public void ReleaseExplosiveBody(Transform root)
    {
        if (root == null || !explosiveBodies.TryGetValue(root, out var state)) return;
        RestoreExplosiveBody(state);
        explosiveBodies.Remove(root);
    }

    private void RestoreExplosiveBody(ExplosiveBody state)
    {
        if (!state.IsCurrent) return;
        if (state.Body != null)
        {
            state.Body.isKinematic = state.Kinematic;
            if (!state.Kinematic) { state.Body.velocity = state.Velocity; state.Body.angularVelocity = state.AngularVelocity; }
        }
        if (state.AgentCaptured && state.Agent != null)
        {
            var lifetime = state.Transform.GetComponent<BattleEffectLifetime>();
            if (lifetime == null) lifetime = state.Transform.gameObject.AddComponent<BattleEffectLifetime>();
            lifetime.RestoreAgent(state.Agent, state.AgentStopped);
        }
    }

    private void RestoreExplosiveBodies()
    {
        foreach (var state in explosiveBodies.Values) RestoreExplosiveBody(state);
        explosiveBodies.Clear();
    }

    private readonly Dictionary<Component, System.Action> animationRestores = new(); // 仅记录本次实际暂停的组件。
    private readonly HashSet<Tween> pausedWorldTweens = new();
    private float nextAnimationScan;
    private float pausedAt, pausedRealtime, elapsedPause, elapsedRealtimePause;
    internal float ThreatPulseTime => (BurstWorldPaused ? pausedRealtime : Time.unscaledTime) - elapsedRealtimePause;

    /// <summary>全场时钟仅在行动阶段暂停，释放队列仍有效时已可播放受击与死亡。</summary>
    public bool BurstWorldPaused { get; private set; }

    internal bool ShouldPauseWorld(Component component)
    {
        if (!BurstWorldPaused || component.gameObject.scene != gameObject.scene ||
            component.GetComponentInParent<Canvas>() != null || component.TryGetComponent<Camera>(out _)) return false;
        var owner = component.GetComponentInParent<PieceController>();
        if (owner != null && IsBurstActor(owner)) return false;
        for (var node = component.transform; node != null; node = node.parent)
        {
            if (node.TryGetComponent<BattleEffectLifetime>(out var lease) && lease.ActionEffect &&
                (owner == null || !owner.transform.IsChildOf(node))) return false;
            if (owner != null && node == owner.transform) break;
        }
        return true;
    }

    private void CaptureAnimation(Component target, System.Action restore)
    {
        // 停用时立即交还本租期的速度，旧快照不跨越对象池复用。
        if (!target.TryGetComponent<BattleEffectLifetime>(out var lease))
            lease = target.gameObject.AddComponent<BattleEffectLifetime>();
        void Release()
        {
            if (lease != null) lease.Disabled -= Release;
            if (animationRestores.Remove(target) && target != null) restore();
        }
        animationRestores.Add(target, Release);
        lease.Disabled += Release;
    }

    internal void PauseWorldTween(Tween tween)
    {
        if (!BurstWorldPaused || tween == null || !tween.IsActive() || !tween.IsPlaying()) return;
        tween.Pause();
        pausedWorldTweens.Add(tween);
    }

    internal void ReleasePieceAnimations(PieceController piece)
    {
        if (!BurstWorldPaused) return;
        foreach (var component in piece.GetComponentsInChildren<Component>(true))
            if (component != null && animationRestores.TryGetValue(component, out var restore)) restore();
    }

    internal void PausePieceDisplay(PieceDisplay display)
    {
        if (!BurstWorldPaused || display == null || animationRestores.ContainsKey(display) ||
            !display.isActiveAndEnabled || !ShouldPauseWorld(display)) return;
        display.WorldPaused = true;
        CaptureAnimation(display, () => display.WorldPaused = false);
    }

    private void PauseBurstAnimations()
    {
        if (!BurstWorldPaused)
        {
            pausedAt = Time.time;
            pausedRealtime = Time.unscaledTime;
            BurstWorldPaused = true;
        }
        nextAnimationScan = Time.unscaledTime + .1f;
        // 按动画所在对象判断归属，不禁用场景父节点和视差脚本。
        foreach (var display in FindObjectsOfType<PieceDisplay>()) PausePieceDisplay(display);
        foreach (var animator in FindObjectsOfType<Animator>())
        {
            if (!animator.isActiveAndEnabled || animator.speed == 0 || animationRestores.ContainsKey(animator) || !ShouldPauseWorld(animator)) continue;
            float speed = animator.speed;
            animator.speed = 0;
            CaptureAnimation(animator, () => animator.speed = speed);
        }
        foreach (var animation in FindObjectsOfType<Animation>())
        {
            if (!animation.isPlaying || animationRestores.ContainsKey(animation) || !ShouldPauseWorld(animation)) continue;
            var speeds = new Dictionary<AnimationState, float>();
            foreach (AnimationState state in animation)
            {
                if (!state.enabled || state.speed == 0) continue;
                speeds.Add(state, state.speed);
                state.speed = 0;
            }
            CaptureAnimation(animation, () =>
            {
                foreach (var pair in speeds) if (pair.Key != null) pair.Key.speed = pair.Value;
            });
        }
        foreach (var particle in FindObjectsOfType<ParticleSystem>())
        {
            if (!particle.isPlaying || animationRestores.ContainsKey(particle) || !ShouldPauseWorld(particle)) continue;
            particle.Pause(false);
            CaptureAnimation(particle, () => { if (particle.isPaused) particle.Play(false); });
        }
        foreach (var piece in FindObjectsOfType<PieceController>())
            if (piece.HitShake != null && ShouldPauseWorld(piece)) PauseWorldTween(piece.HitShake);
        foreach (var timer in FindObjectsOfType<LifeTime>())
            if (timer.Expiry != null && ShouldPauseWorld(timer)) PauseWorldTween(timer.Expiry);
        foreach (var fog in FindObjectsOfType<FogArea>())
            if (ShouldPauseWorld(fog)) PauseWorldTween(fog.Fade);
        foreach (var animation in FindObjectsOfType<DOTweenAnimation>())
            if (ShouldPauseWorld(animation)) PauseWorldTween(animation.tween);
    }

    private void RestoreBurstAnimations()
    {
        if (!BurstWorldPaused) return;
        elapsedPause += Time.time - pausedAt;
        elapsedRealtimePause += Time.unscaledTime - pausedRealtime;
        BurstWorldPaused = false;
        foreach (var release in new List<System.Action>(animationRestores.Values)) release();
        foreach (var tween in pausedWorldTweens)
            if (tween.IsActive()) tween.Play();
        pausedWorldTweens.Clear();
    }

    private void LateUpdate()
    {
        if (BurstWorldPaused)
        {
            FreezeExplosiveBodies();
            if (Time.unscaledTime >= nextAnimationScan) PauseBurstAnimations();
            foreach (var state in explosiveBodies.Values)
                if (state.IsCurrent)
                {
                    state.Transform.SetPositionAndRotation(state.Position, state.Rotation);
                    if (state.Body != null) { state.Body.position = state.Position; state.Body.rotation = state.Rotation; }
                    if (state.Agent != null && state.Agent.enabled && state.Agent.isOnNavMesh) state.Agent.nextPosition = state.Position;
                }
        }
        // 仇恨线使用战场自身的时间，不影响 UI、弹道或其他着色器。
        Shader.SetGlobalFloat("_LunaticThreatTime", (BurstWorldPaused ? pausedAt : Time.time) - elapsedPause);
        UpdateBurstVisuals();
        UpdateMoveUndo();
    }
}
