using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

public class SkillReleaseTimingWindow : EditorWindow
{
    [SerializeField] private PieceDisplay targetDisplay;
    [SerializeField] private SkillPackListSO library;
    [SerializeField] private PieceDisplayState action = PieceDisplayState.Skill;
    [SerializeField] private int animationIndex;
    [SerializeField] private string skillId = "";
    [SerializeField] private bool skillOverride;
    private ActionReleaseTiming draft; // 仅保存按钮提交草稿，预览不会改动源资产。
    private PieceDisplayState? previewGroup; // 只读预览与出手草稿分别保留选择。
    private int previewIndex;
    private PieceDisplay preview;
    private PieceDisplay.Playback playback;
    private bool playing, dirty, loop = true;
    private float elapsed, speed = 1f, interval = 0.4f, wait;
    private double lastTick, flashUntil;
    private Slider timeline;
    private Label status, positionLabel;
    private PopupField<string> skills;
    private EnumField modeField;
    private IntegerField frameField;
    private FloatField secondsField;
    private Button saveButton;
    private List<SkillPack> choices = new();
    private float projectileSpeedDraft = SkillPack.DefaultProjectileSpeed, targetDistance = 5f;

    /// <summary>从菜单打开调节器，并尝试定位当前选中的棋子。</summary>
    [MenuItem("Tools/角色动画/技能出手调节")]
    public static void Open() => ShowFor(Selection.activeGameObject == null ? null :
        Selection.activeGameObject.GetComponentInChildren<PieceDisplay>(true));

    /// <summary>打开角色出手调节器，使用独立精灵对象在场景中预览，不运行棋子战斗逻辑。</summary>
    public static void ShowFor(PieceDisplay target)
    {
        var window = GetWindow<SkillReleaseTimingWindow>("技能出手调节");
        window.ChangeTarget(target);
        window.minSize = new Vector2(480, 520);
        window.Show();
    }

    private void OnEnable()
    {
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Undo.undoRedoPerformed += OnUndo;
        SceneView.duringSceneGui += DrawSceneMarker;
        AssemblyReloadEvents.beforeAssemblyReload += DestroyPreview;
    }

    private void OnDisable()
    {
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        Undo.undoRedoPerformed -= OnUndo;
        SceneView.duringSceneGui -= DrawSceneMarker;
        AssemblyReloadEvents.beforeAssemblyReload -= DestroyPreview;
        DestroyPreview();
    }

    private void OnPlayModeChanged(PlayModeStateChange state)
    {
        DestroyPreview();
        if (saveButton != null) saveButton.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode);
    }

    private bool CanDiscard() => !dirty || EditorUtility.DisplayDialog("未保存的出手设置",
        "切换会丢弃当前预览草稿，是否继续？", "丢弃并继续", "留在当前设置");

    private void ChangeTarget(PieceDisplay next)
    {
        if (next == targetDisplay && draft != null) return;
        if (!CanDiscard()) return;
        DestroyPreview();
        targetDisplay = next;
        previewGroup = null;
        skillId = ""; skillOverride = false;
        var data = ActorData();
        if (data?.skillLibrary != null) library = data.skillLibrary;
        LoadDraft();
        if (rootVisualElement != null) CreateGUI();
    }

    /// <summary>构建出手配置与场景预览控制界面，输入值仅作用于草稿。</summary>
    public void CreateGUI()
    {
        rootVisualElement.Clear();
        var root = new ScrollView();
        root.style.paddingLeft = root.style.paddingRight = 12;
        root.style.paddingTop = 10;
        rootVisualElement.Add(root);
        root.Add(new HelpBox("默认帧率由全局动画配置决定，可单独设置每张图的停留秒数。帧模式在指定图开始时出手；旧秒模式保留绝对时间。角色配置保存到所选 PieceDisplay。", HelpBoxMessageType.Info));
        var target = new ObjectField("角色 PieceDisplay") { objectType = typeof(PieceDisplay), allowSceneObjects = true, value = targetDisplay };
        target.RegisterValueChangedCallback(e => { ChangeTarget(e.newValue as PieceDisplay); target.SetValueWithoutNotify(targetDisplay); });
        root.Add(target);
        DrawGroupPicker(root);
        if (!previewGroup.HasValue) DrawReleaseSettings(root);
        else root.Add(new HelpBox("只读预览。切回「当前出手设置」可继续编辑原草稿。", HelpBoxMessageType.Info));
        timeline = new Slider("时间轴（秒）", 0f, Mathf.Max(BattleAnimationSettings.FrameDuration(action), Duration));
        timeline.RegisterValueChangedCallback(e => Seek(e.newValue));
        root.Add(timeline);
        positionLabel = new Label(); root.Add(positionLabel);
        var controls = new VisualElement { style = { flexDirection = FlexDirection.Row } };
        AddButton(controls, "播放/暂停", TogglePlayback);
        AddButton(controls, "重播", () => { Seek(0); playing = preview != null; lastTick = EditorApplication.timeSinceStartup; });
        AddButton(controls, "上一帧", () => Seek(Timeline.GetFrameStart(Timeline.GetFrame(elapsed) - 1)));
        AddButton(controls, "下一帧", () => Seek(Timeline.GetFrameStart(Timeline.GetFrame(elapsed) + 1)));
        root.Add(controls);
        if (!previewGroup.HasValue) AddButton(root, "将当前帧设为出手帧", () =>
        {
            draft.mode = ActionReleaseMode.Frame;
            draft.frame = Timeline.GetFrame(elapsed) + 1;
            Changed();
        });
        var repeat = new Toggle("循环播放") { value = loop };
        repeat.RegisterValueChangedCallback(e => loop = e.newValue); root.Add(repeat);
        var rate = new Slider("预览速度", 0.1f, 2f) { value = speed, showInputField = true };
        rate.RegisterValueChangedCallback(e => speed = Mathf.Clamp(e.newValue, 0.1f, 2f)); root.Add(rate);
        var gap = new FloatField("循环间隔（秒）") { value = interval };
        gap.RegisterValueChangedCallback(e => { interval = float.IsNaN(e.newValue) || float.IsInfinity(e.newValue) ? 0f : Mathf.Max(0, e.newValue); gap.SetValueWithoutNotify(interval); }); root.Add(gap);
        AddButton(root, "在场景中定位预览", () =>
        {
            if (!EnsurePreview()) return;
            SceneView.lastActiveSceneView?.Frame(new Bounds(preview.transform.position, Vector3.one * 4), false);
        });
        saveButton = null;
        if (!previewGroup.HasValue)
        {
            saveButton = AddButton(root, "保存当前出手设置", () => Save(false));
            saveButton.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode);
            AddButton(root, "删除当前覆盖，使用回退配置", () => Save(true));
            AddButton(root, "还原未保存调整", () => { LoadDraft(); CreateGUI(); });
        }
        status = new Label { style = { whiteSpace = WhiteSpace.Normal, marginTop = 8 } }; root.Add(status);
        RefreshFields();
    }

    private void DrawGroupPicker(VisualElement root)
    {
        var groups = new List<PieceDisplayState> { PieceDisplayState.Idle, PieceDisplayState.Move,
            PieceDisplayState.Attack, PieceDisplayState.Shoot, PieceDisplayState.Dodge,
            PieceDisplayState.Hit, PieceDisplayState.Death };
        var names = new List<string> { "当前出手设置", "待机", "移动", "近战", "射击", "闪避", "受击", "死亡" };
        if (targetDisplay?.skillIdleSprites?.Count > 0)
        {
            groups.Add(PieceDisplayState.SkillIdle);
            names.Add("技能持续待机");
        }
        if (targetDisplay?.skillOverSprites?.Count > 0)
        {
            groups.Add(PieceDisplayState.SkillOver);
            names.Add("技能结束 / 散热");
        }
        int skillStart = groups.Count;
        for (int i = 0; i < (targetDisplay?.skillSpriteList?.Count ?? 0); i++)
        {
            groups.Add(PieceDisplayState.Skill);
            names.Add($"技能 [{i}]");
        }
        int selected = 0;
        for (int i = 0; i < groups.Count; i++)
        {
            int index = Mathf.Max(0, i - skillStart);
            var frames = targetDisplay?.GetFrames(groups[i], index);
            bool fallback = groups[i] == PieceDisplayState.Dodge && frames != null && frames != targetDisplay.dodgeSprite;
            names[i + 1] += $" · {frames?.Count ?? 0} 帧" + (fallback ? "（待机回退）" : "");
            if (previewGroup == groups[i] && previewIndex == index) selected = i + 1;
        }
        var picker = new PopupField<string>("动画组预览", names, selected);
        picker.RegisterValueChangedCallback(_ =>
        {
            DestroyPreview();
            elapsed = 0;
            int i = picker.index - 1;
            previewGroup = i < 0 ? (PieceDisplayState?)null : groups[i];
            previewIndex = Mathf.Max(0, i - skillStart);
            CreateGUI();
            Seek(0);
        });
        root.Add(picker);
    }

    private void DrawReleaseSettings(VisualElement root)
    {
        if (library == null) library = AssetDatabase.LoadAssetAtPath<SkillPackListSO>("Assets/ScriptableObjects/SkillPackListSO.asset");
        var source = new ObjectField("技能库") { objectType = typeof(SkillPackListSO), value = library, allowSceneObjects = false };
        source.RegisterValueChangedCallback(e =>
        {
            if (!CanDiscard()) { source.SetValueWithoutNotify(library); return; }
            library = e.newValue as SkillPackListSO; skillId = ""; LoadDraft(); CreateGUI();
        });
        root.Add(source);
        choices = library?.skillPacks?.Where(s => s != null && !string.IsNullOrEmpty(s.skillId)).ToList() ?? new List<SkillPack>();
        var names = new List<string> { "仅调整动画默认" };
        names.AddRange(choices.Select(s => s.skillName + " [" + s.skillId + "]"));
        int selected = choices.FindIndex(s => s.skillId == skillId) + 1;
        skills = new PopupField<string>("预览技能", names, Mathf.Clamp(selected, 0, names.Count - 1));
        skills.RegisterValueChangedCallback(e =>
        {
            if (!CanDiscard()) { CreateGUI(); return; }
            int index = skills.index - 1;
            skillId = index >= 0 ? choices[index].skillId : "";
            if (index >= 0)
            {
                animationIndex = choices[index].animationIndex;
                var data = ActorData();
                action = skillId == data?.meleeSkillId ? PieceDisplayState.Attack :
                    skillId == data?.rangedSkillId ? PieceDisplayState.Shoot : PieceDisplayState.Skill;
            }
            skillOverride = index >= 0; LoadDraft(); CreateGUI();
        });
        root.Add(skills);
        root.Add(new HelpBox("主动技能选择 Skill；校准普通攻击时请选择 Attack（近战）或 Shoot（射击）。同一技能在不同动作入口的配置分别保存。", HelpBoxMessageType.None));
        var actions = new PopupField<string>("动作入口", new List<string> { "Attack", "Shoot", "Skill" }, action == PieceDisplayState.Attack ? 0 : action == PieceDisplayState.Shoot ? 1 : 2);
        actions.RegisterValueChangedCallback(e =>
        {
            if (!CanDiscard()) { CreateGUI(); return; }
            action = actions.index == 0 ? PieceDisplayState.Attack : actions.index == 1 ? PieceDisplayState.Shoot : PieceDisplayState.Skill;
            LoadDraft(); CreateGUI();
        });
        root.Add(actions);
        var group = new IntegerField("技能动画索引（从0开始）") { value = animationIndex };
        group.SetEnabled(action == PieceDisplayState.Skill);
        group.RegisterValueChangedCallback(e =>
        {
            if (!CanDiscard()) { group.SetValueWithoutNotify(animationIndex); return; }
            animationIndex = Mathf.Max(0, e.newValue); LoadDraft(); CreateGUI();
        });
        root.Add(group);
        var scope = new Toggle("仅覆盖所选技能") { value = skillOverride };
        scope.SetEnabled(!string.IsNullOrEmpty(skillId));
        scope.RegisterValueChangedCallback(e =>
        {
            if (!CanDiscard()) { scope.SetValueWithoutNotify(skillOverride); return; }
            skillOverride = e.newValue; LoadDraft(); CreateGUI();
        });
        root.Add(scope);
        if (draft == null) LoadDraft();
        modeField = new EnumField("设置方式", draft.mode);
        modeField.RegisterValueChangedCallback(e =>
        {
            float seconds = draft.GetSeconds(Timeline);
            draft.mode = (ActionReleaseMode)e.newValue;
            draft.seconds = seconds;
            draft.frame = Timeline.GetFrame(seconds) + 1;
            Changed();
        });
        root.Add(modeField);
        frameField = new IntegerField("出手帧（从1开始）") { value = draft.frame };
        frameField.RegisterValueChangedCallback(e => { draft.frame = Mathf.Clamp(e.newValue, 1, Math.Max(1, Count)); Changed(); });
        root.Add(frameField);
        secondsField = new FloatField("出手延迟（秒）") { value = draft.seconds };
        secondsField.RegisterValueChangedCallback(e =>
        {
            draft.seconds = e.newValue;
            draft.seconds = draft.GetSeconds(Timeline);
            Changed();
        });
        root.Add(secondsField);
        var holds = new Foldout { text = "逐帧停留时长（0 = 动作全局默认）", value = Count <= 4 };
        for (int i = 0; i < Count; i++)
        {
            int index = i;
            var hold = new FloatField("第" + (i + 1) + "张（秒）") { value = draft.frameDurations != null && i < draft.frameDurations.Count ? draft.frameDurations[i] : 0f };
            hold.RegisterValueChangedCallback(e =>
            {
                draft.frameDurations ??= new List<float>();
                while (draft.frameDurations.Count <= index) draft.frameDurations.Add(0);
                float value = e.newValue;
                if (value < 0 || float.IsNaN(value) || float.IsInfinity(value)) value = 0;
                draft.frameDurations[index] = value; hold.SetValueWithoutNotify(value); Changed();
            });
            holds.Add(hold);
        }
        root.Add(holds);
        var selectedSkill = choices.Find(s => s.skillId == skillId);
        if (selectedSkill != null)
        {
            bool projectile = selectedSkill.bulletVFXType != ItemType.NONE;
            root.Add(new HelpBox(projectile ? "有弹道：发射帧生成子弹，到达目标才命中。速度保存到共享技能库，会影响使用该技能的角色。" : "无弹道：出手点直接命中，不附加飞行等待。", HelpBoxMessageType.Info));
            if (projectile)
            {
                var velocity = new FloatField("基础速度（实速×5）") { value = projectileSpeedDraft };
                velocity.RegisterValueChangedCallback(e => { projectileSpeedDraft = e.newValue; dirty = true; RefreshFields(); }); root.Add(velocity);
                var distance = new FloatField("预览目标距离") { value = targetDistance };
                distance.RegisterValueChangedCallback(e => { targetDistance = float.IsNaN(e.newValue) || float.IsInfinity(e.newValue) ? 0 : Mathf.Max(0, e.newValue); distance.SetValueWithoutNotify(targetDistance); RefreshFields(); }); root.Add(distance);
            }
        }
    }

    private int Count => previewGroup.HasValue ? targetDisplay?.GetFrames(previewGroup.Value, previewIndex)?.Count ?? 0 :
        targetDisplay?.GetFrames(action, animationIndex)?.Count ?? 0;
    private PieceAnimationTimeline Timeline => previewGroup.HasValue && targetDisplay != null
        ? targetDisplay.GetTimeline(previewGroup.Value, previewIndex) : new PieceAnimationTimeline(Count, draft?.frameDurations, action);
    private float Duration => Timeline.Duration;
    private float FlightDuration => choices.Find(s => s.skillId == skillId)?.bulletVFXType != ItemType.NONE &&
        choices.Any(s => s.skillId == skillId) && projectileSpeedDraft > 0 && !float.IsInfinity(projectileSpeedDraft)
        ? targetDistance / (projectileSpeedDraft * SkillPack.ProjectileSpeedMultiplier) : 0f;
    private float PreviewDuration => previewGroup.HasValue ? Duration : Mathf.Max(Duration, (draft?.GetSeconds(Timeline) ?? 0) + FlightDuration);
    private string ScopeId => skillOverride ? skillId : "";

    private PieceData ActorData()
    {
        var actor = targetDisplay == null ? null : targetDisplay.GetComponentInParent<PieceController>();
        var data = AssetDatabase.LoadAssetAtPath<PieceDataListSO>("Assets/ScriptableObjects/PieceDataListSO.asset");
        return actor == null ? null : data?.pieceDataList?.Find(p => p != null && p.pieceId == actor.pieceID);
    }

    private void LoadDraft()
    {
        DestroyPreview(); dirty = false; elapsed = 0;
        previewGroup = null;
        var existing = targetDisplay == null ? null : targetDisplay.FindReleaseTiming(action, animationIndex, ScopeId);
        float fallback = targetDisplay == null ? 0 : targetDisplay.GetReleaseTime(action, animationIndex, ScopeId);
        existing ??= targetDisplay == null ? null : targetDisplay.FindReleaseTiming(action, animationIndex, null);
        draft = existing == null ? new ActionReleaseTiming { mode = ActionReleaseMode.Frame, seconds = fallback,
                frame = Count / 2 + 1 }
            : JsonUtility.FromJson<ActionReleaseTiming>(JsonUtility.ToJson(existing));
        draft.action = action; draft.animationIndex = animationIndex; draft.skillId = ScopeId;
        draft.frameDurations ??= new List<float>();
        projectileSpeedDraft = library?.skillPacks?.Find(s => s != null && s.skillId == skillId)?.BaseProjectileSpeed ?? SkillPack.DefaultProjectileSpeed;
    }

    private void Changed()
    {
        dirty = true;
        bool resume = playing;
        if (preview != null) { ConfigurePreview(); StartPreview(elapsed); }
        playing = resume;
        RefreshFields();
    }

    private void RefreshFields()
    {
        timeline.SetValueWithoutNotify(elapsed);
        timeline.highValue = Mathf.Max(BattleAnimationSettings.FrameDuration(previewGroup ?? action), PreviewDuration);
        if (previewGroup.HasValue)
        {
            positionLabel.text = Count == 0 ? "没有可播放的序列" :
                $"{Count} 帧 · 动画 {Duration:F3} 秒 · 当前第 {Timeline.GetFrame(elapsed) + 1} 帧";
            status.text = dirty ? "已保留未保存的出手草稿。" : "";
            return;
        }
        float release = draft.GetSeconds(Timeline);
        frameField.SetValueWithoutNotify(draft.mode == ActionReleaseMode.Frame ? draft.frame : Timeline.GetFrame(release) + 1);
        secondsField.SetValueWithoutNotify(release);
        modeField.SetValueWithoutNotify(draft.mode);
        frameField.SetEnabled(draft.mode == ActionReleaseMode.Frame);
        secondsField.SetEnabled(draft.mode == ActionReleaseMode.Seconds);
        positionLabel.text = $"{Count} 帧 · 动画{Duration:F3}秒 · 当前第 {Timeline.GetFrame(elapsed) + 1} 帧 · 出手 {release:F3}秒 · 预计命中 {release + FlightDuration:F3}秒";
        status.text = Count == 0 ? "没有可播放的序列，请检查角色、动作入口和动画索引。" :
            (dirty ? "有未保存的调整。" : "草稿与当前配置一致。") + " 出手时场景显示黄色圆圈及文字；预览不扣费、不结算伤害。";
        if (draft.mode == ActionReleaseMode.Seconds && draft.seconds > Timeline.GetFrameStart(Count - 1))
            status.text += " 旧秒数超出当前末帧开始；请核对并显式选择出手帧后保存。";
    }

    private bool EnsurePreview()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || targetDisplay == null || Count == 0) return false;
        if (preview != null) return true;
        // 只复制精灵表现，不实例化棋子、导航、音源或战斗生命周期组件。
        var go = new GameObject("技能出手预览") { hideFlags = HideFlags.HideAndDontSave };
        preview = go.AddComponent<PieceDisplay>();
        preview.pieceSpriteRenderer = go.AddComponent<SpriteRenderer>();
        var source = targetDisplay.pieceSpriteRenderer;
        go.transform.position = !EditorUtility.IsPersistent(targetDisplay) ?
            (source != null ? source.transform.position + Vector3.right * (source.bounds.size.x + 1f) : targetDisplay.transform.position + Vector3.right * 2f) :
            SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        if (source != null)
        {
            go.transform.rotation = source.transform.rotation;
            go.transform.localScale = source.transform.lossyScale;
            preview.pieceSpriteRenderer.sharedMaterial = source.sharedMaterial;
            preview.pieceSpriteRenderer.color = source.color;
            preview.pieceSpriteRenderer.flipX = source.flipX;
            preview.pieceSpriteRenderer.flipY = source.flipY;
            preview.pieceSpriteRenderer.sortingLayerID = source.sortingLayerID;
            preview.pieceSpriteRenderer.sortingOrder = source.sortingOrder + 1;
        }
        ConfigurePreview(); StartPreview(elapsed);
        return true;
    }

    private void ConfigurePreview()
    {
        preview.idleSprite = targetDisplay.idleSprite;
        preview.moveSprite = targetDisplay.moveSprite;
        preview.dodgeSprite = targetDisplay.dodgeSprite;
        preview.hitSprite = targetDisplay.hitSprite;
        preview.deathSprites = targetDisplay.deathSprites;
        preview.meleeSprites = targetDisplay.meleeSprites;
        preview.rangeSprites = targetDisplay.rangeSprites;
        preview.skillSpriteList = targetDisplay.skillSpriteList;
        preview.skillIdleSprites = targetDisplay.skillIdleSprites;
        preview.skillOverSprites = targetDisplay.skillOverSprites;
        preview.releaseTimings = previewGroup.HasValue ? targetDisplay.releaseTimings : new List<ActionReleaseTiming> { JsonUtility.FromJson<ActionReleaseTiming>(JsonUtility.ToJson(draft)) };
    }

    private void StartPreview(float time)
    {
        wait = 0;
        if (previewGroup.HasValue)
        {
            preview.StopAnimation();
            preview.ChangeDisplayState(previewGroup.Value, index: previewIndex);
        }
        else playback = preview.PlayAction(action, () => flashUntil = EditorApplication.timeSinceStartup + 0.25, animationIndex, skillId);
        elapsed = Mathf.Clamp(time, 0, PreviewDuration);
        if (elapsed > 0) AdvancePreview(elapsed);
        lastTick = EditorApplication.timeSinceStartup;
    }

    // 待机和移动在战斗中无限循环，预览按单轮时间轴停在末图。
    private void AdvancePreview(float delta)
    {
        preview.AdvancePlayback(delta);
        if (previewGroup.HasValue && elapsed >= Duration)
            preview.pieceSpriteRenderer.sprite = preview.GetFrames(previewGroup.Value, previewIndex)[Count - 1];
    }

    private void TogglePlayback()
    {
        if (!EnsurePreview()) return;
        if (!playing && elapsed >= PreviewDuration) StartPreview(0);
        playing = !playing; lastTick = EditorApplication.timeSinceStartup;
    }

    private void Seek(float time)
    {
        playing = false;
        if (!EnsurePreview()) return;
        StartPreview(time); RefreshFields(); SceneView.RepaintAll();
    }

    private void Tick()
    {
        if (!playing || preview == null) return;
        double now = EditorApplication.timeSinceStartup;
        float delta = (float)(now - lastTick) * speed; lastTick = now;
        if (previewGroup.HasValue ? elapsed >= Duration : playback.IsDone)
        {
            if (elapsed < PreviewDuration) { elapsed = Mathf.Min(PreviewDuration, elapsed + delta); RefreshFields(); SceneView.RepaintAll(); return; }
            if (!loop) { playing = false; RefreshFields(); return; }
            wait += delta;
            if (wait >= interval) StartPreview(0);
        }
        else { elapsed = Mathf.Min(PreviewDuration, elapsed + delta); AdvancePreview(delta); }
        RefreshFields(); SceneView.RepaintAll();
    }

    private void DrawSceneMarker(SceneView view)
    {
        if (preview == null || previewGroup.HasValue) return;
        Vector3 point = preview.transform.position;
        bool released = EditorApplication.timeSinceStartup < flashUntil;
        Handles.color = released ? Color.yellow : Color.gray;
        Handles.DrawWireDisc(point, view.camera.transform.forward, 0.4f);
        Handles.Label(point + Vector3.up * 0.6f, released ? "出手！" : "技能出手预览");
        if (FlightDuration > 0)
        {
            var target = point + Vector3.right * targetDistance;
            float release = draft.GetSeconds(Timeline);
            Handles.DrawLine(point, target);
            Handles.DrawWireDisc(target, view.camera.transform.forward, .3f);
            if (elapsed >= release)
            {
                float progress = Mathf.Clamp01((elapsed - release) / FlightDuration);
                Handles.color = progress >= 1f ? Color.red : Color.yellow;
                Handles.DrawSolidDisc(Vector3.Lerp(point, target, progress), view.camera.transform.forward, .1f);
                Handles.Label(target + Vector3.up * .6f, progress >= 1f ? "到达命中" : "飞行中");
            }
        }
    }

    private void Save(bool remove)
    {
        if (previewGroup.HasValue || targetDisplay == null || Count == 0 || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (skillOverride && string.IsNullOrEmpty(skillId)) return;
        var selectedSkill = library?.skillPacks?.Find(s => s != null && s.skillId == skillId);
        if (selectedSkill != null && selectedSkill.bulletVFXType != ItemType.NONE &&
            (projectileSpeedDraft <= 0 || float.IsNaN(projectileSpeedDraft) || float.IsInfinity(projectileSpeedDraft * SkillPack.ProjectileSpeedMultiplier)))
        { status.text = "子弹速度必须为有限正数，未保存。"; return; }
        if (!remove && draft.mode == ActionReleaseMode.Seconds && draft.seconds > Timeline.GetFrameStart(Count - 1))
        { status.text = "旧秒数超出末帧开始，请先选择出手帧或修正秒数，再保存。"; return; }
        // 由 Unity 序列化保存新增配置，保留原序列及 Odin 数据；场景实例只登记自身覆盖。
        Undo.RegisterCompleteObjectUndo(targetDisplay, "调整技能出手时机");
        var list = targetDisplay.releaseTimings ?? new List<ActionReleaseTiming>();
        list.RemoveAll(t => t != null && t.action == action &&
            (action != PieceDisplayState.Skill || t.animationIndex == animationIndex) && (t.skillId ?? "") == ScopeId);
        if (!remove)
        {
            draft.frame = Mathf.Clamp(draft.frame, 1, Math.Max(1, Count));
            draft.seconds = draft.GetSeconds(Timeline);
            list.Add(JsonUtility.FromJson<ActionReleaseTiming>(JsonUtility.ToJson(draft)));
        }
        targetDisplay.releaseTimings = list;
        if (!remove && selectedSkill != null && selectedSkill.bulletVFXType != ItemType.NONE &&
            selectedSkill.BaseProjectileSpeed != projectileSpeedDraft)
        {
            Undo.RecordObject(library, "调整技能子弹速度");
            selectedSkill.projectileSpeed = projectileSpeedDraft;
            ((ISerializationCallbackReceiver)library).OnBeforeSerialize();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
        }
        EditorUtility.SetDirty(targetDisplay);
        if (EditorUtility.IsPersistent(targetDisplay)) PrefabUtility.SavePrefabAsset(targetDisplay.transform.root.gameObject);
        else
        {
            if (PrefabUtility.IsPartOfPrefabInstance(targetDisplay)) PrefabUtility.RecordPrefabInstancePropertyModifications(targetDisplay);
            EditorSceneManager.MarkSceneDirty(targetDisplay.gameObject.scene);
        }
        LoadDraft(); CreateGUI();
    }

    private void OnUndo() { LoadDraft(); CreateGUI(); }

    private void DestroyPreview()
    {
        playing = false; playback = null; flashUntil = 0;
        if (preview != null) DestroyImmediate(preview.gameObject);
        preview = null;
    }

    private static Button AddButton(VisualElement root, string text, Action action)
    {
        var button = new Button(action) { text = text };
        root.Add(button); return button;
    }
}
