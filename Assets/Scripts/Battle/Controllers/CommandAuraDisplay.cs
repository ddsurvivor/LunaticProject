using UnityEngine;

/// <summary>指挥光环独立于棋子本体播放，使用同一来源的判定半径和模因状态。</summary>
[DisallowMultipleComponent, RequireComponent(typeof(CommandAura))]
public sealed class CommandAuraDisplay : MonoBehaviour
{
    // INST5 两组原图均为 1500 方图，按全部非透明粒子的联合包围圆校准，避开透明留白。
    private static readonly Vector2 Center = new Vector2(756f, 789f) / 1500f; // 以图片左下角为原点。
    private const float RadiusFraction = 652f / 1500f;
    private static readonly Quaternion Ground = Quaternion.Euler(90f, 0f, 0f);
    private CommandAura aura;
    private SpriteRenderer particles;
    private int life;
    private float phase; // 两套图使用同一帧相位，切换模因时不重置粒子位置。

    private void Awake() => aura = GetComponent<CommandAura>();

    private void LateUpdate()
    {
        var owner = aura != null && aura.IsAvailable ? aura.Owner : null;
        var display = owner != null ? owner.pieceDisplay : null;
        var body = display != null ? display.pieceSpriteRenderer : null;
        float radius = owner != null ? aura.Radius : 0f;
        if (owner == null || BattleScene.Ins?.BM?.SpeedTurnsActive != true || body == null || !body.enabled ||
            !body.gameObject.activeInHierarchy || body.forceRenderingOff || body.color.a <= 0f ||
            !(radius > 0f) || float.IsInfinity(radius))
        {
            Hide();
            return;
        }

        // 聚能期间保留非行动者当前的整帧，包括模因状态切换前的图。
        bool paused = display.WorldPaused || display.BurstFrozen || Time.timeScale == 0f ||
            BattleScene.Ins?.BM?.ShouldPauseWorld(this) == true;
        if (paused && life == owner.BattleLifeVersion && particles != null && particles.enabled) return;

        var frames = aura.UseMemeAura && display.deviceMemeAuraSprites?.Count > 0
            ? display.deviceMemeAuraSprites : display.deviceAuraSprites;
        if (frames == null || frames.Count == 0)
        {
            Hide();
            return;
        }
        if (life != owner.BattleLifeVersion)
        {
            life = owner.BattleLifeVersion;
            phase = 0f;
        }
        else if (!paused)
            phase += Time.deltaTime / BattleAnimationSettings.FrameDuration(PieceDisplayState.Idle);
        phase = Mathf.Repeat(phase, frames.Count);
        var sprite = frames[(int)phase];
        if (sprite == null)
        {
            Hide();
            return;
        }

        if (particles == null)
        {
            particles = new GameObject("CommandAuraFX").AddComponent<SpriteRenderer>();
            particles.transform.SetParent(transform, false);
            particles.sortingLayerID = body.sortingLayerID;
            particles.sortingOrder = body.sortingOrder - 1;
            particles.color = new Color(1f, 1f, 1f, .65f);
            SceneBattleDevice.BindAuraFloors(particles);
        }
        particles.sprite = sprite;
        particles.enabled = true;

        // 两套图的 PPU 与轴心不同，分别用原图矩形还原同一世界圆心和直径。
        var size = sprite.rect.size;
        float span = radius / RadiusFraction;
        var offset = new Vector3(sprite.pivot.x / size.x - Center.x, 0f, sprite.pivot.y / size.y - Center.y);
        var visual = particles.transform;
        visual.SetPositionAndRotation(owner.transform.position + Vector3.up * .08f + offset * span, Ground);
        visual.localScale = new Vector3(
            transform.InverseTransformVector(Vector3.right).magnitude * span * sprite.pixelsPerUnit / size.x,
            transform.InverseTransformVector(Vector3.forward).magnitude * span * sprite.pixelsPerUnit / size.y, 1f);
    }

    private void Hide()
    {
        if (particles != null) particles.enabled = false;
    }

    private void OnDisable()
    {
        Hide();
        life = 0;
    }
}
